// 方案甲：经传对卷 — 灯下对照阅读交互控制器。
// 通过非破坏式节点投影把 [data-at] 实时原文块移入左栏、译文置于 data-ui="1" 右栏，
// 全程保持零字符偏移（不污染 marks.js、弹出注释、校记与公式渲染），退出时原样复原。
import { getReaderMeta } from './reader-meta.js';
import { keepPlace } from './reader-ui.js';
import { countRunes } from './marks-offset.js';
import { tighten } from './punct.js';
import { hasKatexAssets, loadKatex, renderRichText } from './math-render.js';
import { alignSentencePairs, columnRatios, normalizeMobileMode, normalizeProfile, shouldDefaultParallel, splitParallelTitle, stripExplicitBreaks } from './parallel-core.js';

const root = document.documentElement;
const text = document.querySelector('.text');
const page = document.querySelector('.page');
const metaEl = document.getElementById('reader-meta');

if (text && page && metaEl) {
  const meta = getReaderMeta();
  const parallelMeta = meta.parallel;
  const tracks = Array.isArray(parallelMeta?.tracks) ? parallelMeta.tracks : [];

  if (tracks.length > 0) {
    const barBtn = document.querySelector('.open-parallel');
    const headBtn = document.querySelector('.parallel-toggle');
    const urlParams = new URLSearchParams(location.search);
    const urlView = urlParams.get('view');
    const urlTrack = urlParams.get('track');
    const prefKey = parallelMeta?.defaultOn ? 'parallelForeign' : 'parallel';

    const getPrefs = () => window.__dengxiaPrefs?.get() || {
      parallel: false,
      parallelForeign: true,
      parallelSwap: false,
      parallelMask: false,
      parallelMobile: 'para',
      pure: false,
    };

    // 记录 .text 初始子节点次序，退出对照或切换轨道时 100% 无损归位
    const originalChildren = [...text.childNodes];
    const blockByAt = new Map();
    for (const el of text.querySelectorAll('[data-at]')) {
      const at = Number(el.dataset.at);
      if (Number.isFinite(at) && !blockByAt.has(at)) blockByAt.set(at, el);
    }

    /** 某块所在的 .text 直属子节点序号；原文块可能包在别的容器里。 */
    const topIndex = new Map(originalChildren.map((node, i) => [node, i]));
    function topIndexOf(el) {
      let node = el;
      while (node && !topIndex.has(node)) node = node.parentNode;
      return node ? topIndex.get(node) : -1;
    }

    let active = false;
    let activeTrackSlug = tracks.some((t) => t.slug === urlTrack) ? urlTrack : tracks[0].slug;
    let swapped = Boolean(getPrefs().parallelSwap);
    let masked = Boolean(getPrefs().parallelMask);
    let mobileMode = normalizeMobileMode(getPrefs().parallelMobile);
    let lastPrefParallel = Boolean(getPrefs()[prefKey]);
    let lastPure = Boolean(getPrefs().pure);
    let activeBeforePure = false;
    let lockedSid = null;
    let litSid = null;

    // CSS Custom Highlight API 零侵入高亮原文句
    const supportsHighlights = typeof CSS !== 'undefined' && 'highlights' in CSS && typeof Highlight === 'function';
    const sentRegistry = new Map(); // sid -> { rowEl, srcEl, srcStart, srcEnd, dstEl }

    let headEl = null;
    let headTitleEl = null;
    let footEl = null;
    let builtRows = [];
    let bilingualTables = [];

    function activeTrack() {
      return tracks.find((t) => t.slug === activeTrackSlug) || tracks[0];
    }

    function rawTextNodes(el) {
      const walk = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
      const nodes = [];
      while (walk.nextNode()) {
        const n = walk.currentNode;
        if (n.parentElement?.closest('[data-ui]')) continue;
        nodes.push(n);
      }
      return nodes;
    }

    function rawTextOf(el) {
      return rawTextNodes(el).map((n) => n.data).join('');
    }

    function rangeForRunes(el, startRune, endRune) {
      if (!el || startRune >= endRune) return null;
      const nodes = rawTextNodes(el);
      let at = 0;
      let startNode = null;
      let startOff = 0;
      let endNode = null;
      let endOff = 0;
      for (const node of nodes) {
        const chars = [...node.data];
        const nextAt = at + chars.length;
        if (!startNode && startRune < nextAt) {
          startNode = node;
          startOff = chars.slice(0, Math.max(0, startRune - at)).join('').length;
        }
        if (startNode && endRune <= nextAt) {
          endNode = node;
          endOff = chars.slice(0, Math.max(0, endRune - at)).join('').length;
          break;
        }
        at = nextAt;
      }
      if (!startNode) return null;
      if (!endNode) {
        endNode = nodes.at(-1);
        endOff = endNode ? endNode.data.length : 0;
      }
      const range = document.createRange();
      range.setStart(startNode, startOff);
      range.setEnd(endNode, endOff);
      return range;
    }

    function runeOffsetAtPoint(el, clientX, clientY) {
      let caretNode = null;
      let caretOffset = 0;
      if (typeof document.caretPositionFromPoint === 'function') {
        const pos = document.caretPositionFromPoint(clientX, clientY);
        if (pos) { caretNode = pos.offsetNode; caretOffset = pos.offset; }
      } else if (typeof document.caretRangeFromPoint === 'function') {
        const r = document.caretRangeFromPoint(clientX, clientY);
        if (r) { caretNode = r.startContainer; caretOffset = r.startOffset; }
      }
      if (!caretNode || caretNode.nodeType !== Node.TEXT_NODE || !el.contains(caretNode)) return -1;
      if (caretNode.parentElement?.closest('[data-ui]')) return -1;
      let at = 0;
      for (const node of rawTextNodes(el)) {
        if (node === caretNode) return at + countRunes(node.data.slice(0, caretOffset));
        at += countRunes(node.data);
      }
      return -1;
    }

    function clearHighlight(locked) {
      if (!locked) litSid = null;
      const cls = locked ? 'is-locked' : 'is-lit';
      for (const el of text.querySelectorAll(`.par-sent.${cls}`)) el.classList.remove(cls);
      for (const r of builtRows) {
        if (locked) r.classList.remove('is-locked-row');
        else r.classList.remove('is-active');
      }
      if (supportsHighlights) {
        CSS.highlights.delete(locked ? 'parallel-lock' : 'parallel-lit');
      }
    }

    function paintSentence(sid, locked = false) {
      // 指针在同一句里移动时不重画，长卷里省去每次全篇查找
      if (!locked && sid && sid === litSid) return;
      clearHighlight(locked);
      if (!locked) litSid = sid;
      if (!sid) return;
      const entry = sentRegistry.get(sid);
      if (!entry) return;
      entry.dstEl?.classList.add(locked ? 'is-locked' : 'is-lit');
      entry.rowEl?.classList.add(locked ? 'is-locked-row' : 'is-active');
      if (supportsHighlights && entry.srcEl) {
        const r = rangeForRunes(entry.srcEl, entry.srcStart, entry.srcEnd);
        if (r) CSS.highlights.set(locked ? 'parallel-lock' : 'parallel-lit', new Highlight(r));
      }
    }

    function targetStyleOf(track) {
      const lang = (track.lang || '').toLowerCase();
      if (lang && !lang.startsWith('zh')) return 'en';
      return track.profile === 'classical-modern' ? 'sans' : 'serif';
    }

    function renderTargetText(container, content) {
      if (content.includes('$') && hasKatexAssets()) {
        renderRichText(container, content, window.katex);
        if (!window.katex) {
          loadKatex().then((katex) => {
            if (!katex || !container.isConnected) return;
            renderRichText(container, content, katex);
            tighten(container); // 公式后到，整段重写过，收紧也要重来
          });
        }
      } else {
        container.textContent = content;
      }
    }

    function applyVisualVars() {
      const track = activeTrack();
      const profile = normalizeProfile(track.profile, parallelMeta.sourceKind, track.lang);
      const ratios = columnRatios(profile, swapped);

      text.dataset.parProfile = profile;
      text.dataset.parSource = parallelMeta.sourceKind || 'classical';
      // 本页没有逐句对上的译文时收起「逐句交错」，记住的偏好不改
      const hasSentences = builtRows.some((r) => r.classList.contains('has-sentences'));
      const shownMode = mobileMode === 'sentence' && !hasSentences ? 'para' : mobileMode;
      text.dataset.parMobile = shownMode;
      text.classList.toggle('is-swapped', swapped);
      text.classList.toggle('is-masked', masked);
      // 遮罩时每段译文可用键盘逐段揭开；平时不占 Tab 顺序
      for (const el of text.querySelectorAll('.par-maskable')) {
        if (masked) el.tabIndex = 0;
        else {
          el.removeAttribute('tabindex');
          el.classList.remove('is-revealed');
        }
      }
      if (track.fromGloss) root.dataset.parallelGloss = '1';
      else delete root.dataset.parallelGloss;

      text.style.setProperty('--par-left', `${ratios.left}fr`);
      text.style.setProperty('--par-right', `${ratios.right}fr`);

      for (const tbl of bilingualTables) {
        for (const trEl of tbl.querySelectorAll('.par-cell-tr[data-ui="1"]')) {
          const cell = trEl.parentElement;
          if (!cell) continue;
          if (swapped) {
            if (cell.firstElementChild !== trEl) cell.prepend(trEl);
          } else if (cell.lastElementChild !== trEl) {
            cell.append(trEl);
          }
        }
      }

      if (headEl) {
        const bar = headEl.querySelector('.par-col-bar');
        if (bar) {
          bar.classList.toggle('is-swapped', swapped);
          bar.style.setProperty('--par-left', `${ratios.left}fr`);
          bar.style.setProperty('--par-right', `${ratios.right}fr`);
        }
        headEl.querySelector('[data-par-act="swap"]')?.setAttribute('aria-pressed', String(swapped));
        for (const btn of headEl.querySelectorAll('[data-par-act="mask"]')) {
          btn.setAttribute('aria-pressed', String(masked));
        }
        for (const btn of headEl.querySelectorAll('[data-par-mmode]')) {
          btn.setAttribute('aria-pressed', String(btn.dataset.parMmode === shownMode));
          if (btn.dataset.parMmode === 'sentence') btn.hidden = !hasSentences;
        }
      }
    }

    function buildHeader(track) {
      const header = document.createElement('div');
      header.className = 'par-head';
      header.dataset.ui = '1';

      const multiTracks = tracks.length > 1;
      const trackButtons = multiTracks
        ? `<div class="par-tracks" role="group" aria-label="对照轨道">${tracks.map((t) =>
            `<button type="button" data-par-track="${t.slug}" aria-pressed="${t.slug === track.slug}">${escapeHtml(t.label)}</button>`
          ).join('')}</div>`
        : `<div class="par-col-title"><strong>${escapeHtml(track.label)}</strong>${track.badge ? `<span>${escapeHtml(track.badge)}</span>` : ''}</div>`;

      header.innerHTML = `
        <div class="par-col-bar">
          <div class="par-col-cell par-head-primary">
            <div class="par-col-title">
              <strong>${escapeHtml(parallelMeta.sourceLabel || '原文')}</strong>
              ${parallelMeta.sourceBadge ? `<span>${escapeHtml(parallelMeta.sourceBadge)}</span>` : ''}
            </div>
          </div>
          <div class="par-col-spine" aria-hidden="true"></div>
          <div class="par-col-cell par-head-secondary">
            ${trackButtons}
            <div class="par-tools">
              <button type="button" class="par-tool-btn" data-par-act="swap" aria-pressed="${swapped}" title="左右栏互换">左右互换</button>
              <button type="button" class="par-tool-btn" data-par-act="mask" aria-pressed="${masked}" title="遮罩译文，悬停或点击揭示">遮罩译文</button>
              <button type="button" class="par-tool-btn" data-par-act="exit" title="退出对照，回到单栏阅读">单栏</button>
            </div>
          </div>
        </div>
        <div class="par-mobile-bar" aria-label="手机端对照形态">
          ${multiTracks ? `<div class="par-mobile-tracks">${trackButtons}</div>` : ''}
          <div class="par-seg" role="group" aria-label="对照方式">
            <button type="button" data-par-mmode="para" aria-pressed="${mobileMode === 'para'}">逐段交错</button>
            <button type="button" data-par-mmode="peek" aria-pressed="${mobileMode === 'peek'}">点段显译</button>
            <button type="button" data-par-mmode="sentence" aria-pressed="${mobileMode === 'sentence'}">逐句交错</button>
          </div>
          <div class="par-tools">
            <button type="button" class="par-tool-btn" data-par-act="mask" aria-pressed="${masked}">遮罩</button>
            <button type="button" class="par-tool-btn" data-par-act="exit">单栏</button>
          </div>
        </div>
      `;

      header.addEventListener('click', (e) => {
        const trackBtn = e.target.closest('[data-par-track]');
        if (trackBtn && trackBtn.dataset.parTrack !== activeTrackSlug) {
          activeTrackSlug = trackBtn.dataset.parTrack;
          rebuildSpread();
          // 工具条随轨道重建，把焦点还给看得见的那一枚
          [...headEl.querySelectorAll(`[data-par-track="${activeTrackSlug}"]`)]
            .find((b) => b.getClientRects().length)?.focus({ preventScroll: true });
          return;
        }
        const mmodeBtn = e.target.closest('[data-par-mmode]');
        if (mmodeBtn) {
          mobileMode = normalizeMobileMode(mmodeBtn.dataset.parMmode);
          window.__dengxiaPrefs?.update({ parallelMobile: mobileMode });
          applyVisualVars();
          return;
        }
        const actBtn = e.target.closest('[data-par-act]');
        if (!actBtn) return;
        const act = actBtn.dataset.parAct;
        if (act === 'swap') {
          swapped = !swapped;
          window.__dengxiaPrefs?.update({ parallelSwap: swapped });
          applyVisualVars();
        } else if (act === 'mask') {
          masked = !masked;
          window.__dengxiaPrefs?.update({ parallelMask: masked });
          applyVisualVars();
        } else if (act === 'exit') {
          setParallel(false);
        }
      });

      return header;
    }

    function escapeHtml(s) {
      return String(s).replace(/[&<>"']/g, (ch) => ({
        '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', '\'': '&#39;',
      })[ch]);
    }

    function restoreOriginalDom() {
      clearHighlight(false);
      clearHighlight(true);
      lockedSid = null;
      sentRegistry.clear();
      builtRows = [];
      for (const tbl of bilingualTables) {
        for (const trEl of tbl.querySelectorAll('.par-cell-tr[data-ui="1"]')) trEl.remove();
        tbl.classList.remove('par-bi-table');
      }
      bilingualTables = [];
      if (headTitleEl) { headTitleEl.remove(); headTitleEl = null; }
      if (headEl) { headEl.remove(); headEl = null; }
      if (footEl) { footEl.remove(); footEl = null; }
      for (const g of text.querySelectorAll('details.gloss.par-folded-gloss')) {
        g.classList.remove('par-folded-gloss');
      }
      text.classList.remove('is-parallel', 'is-swapped', 'is-masked');
      delete text.dataset.parProfile;
      delete text.dataset.parSource;
      delete text.dataset.parMobile;
      text.style.removeProperty('--par-left');
      text.style.removeProperty('--par-right');

      const frag = document.createDocumentFragment();
      for (const node of originalChildren) frag.append(node);
      text.replaceChildren(frag);
    }

    function projectSpread() {
      restoreOriginalDom();
      const track = activeTrack();
      const entries = Array.isArray(track.entries) ? track.entries : [];
      if (entries.length === 0) return;

      // 建立 block element -> entry 的查找表，按原文自然顺序组装 .par-row 与双语表格块
      // 整节对读时，夹在首末两段之间的小标题、图解、古注、表格一并留在原位，不改原文次序
      const rowAt = new Map(); // 首块在 originalChildren 里的位置 -> 本行
      const tableAt = new Map(); // 表格在 originalChildren 里的位置 -> 译文表行
      const placed = new Set();
      for (const entry of entries) {
        const els = (entry.ats || []).map((at) => blockByAt.get(at)).filter(Boolean);
        const spots = els.map(topIndexOf).filter((i) => i >= 0);
        if (spots.length === 0) continue;
        if (Array.isArray(entry.rows) && entry.rows.length > 0) {
          const idx = spots[0];
          const tblEl = originalChildren[idx];
          if (tblEl?.tagName === 'TABLE' && !placed.has(idx)) {
            placed.add(idx);
            tableAt.set(idx, { entry, tableEl: tblEl });
          }
          continue;
        }
        const first = Math.min(...spots);
        const last = Math.max(...spots);
        const span = Array.from({ length: last - first + 1 }, (_, i) => first + i);
        if (span.some((i) => placed.has(i))) continue; // 同一段原文只进一行
        for (const i of span) placed.add(i);
        rowAt.set(first, { entry, els, last });
      }

      const styleKind = targetStyleOf(track);
      const headingMap = track.headings && typeof track.headings === 'object' ? track.headings : null;
      const frag = document.createDocumentFragment();
      let rowNum = 0;

      if (track.fromGloss) {
        for (const g of text.querySelectorAll('details.gloss')) g.classList.add('par-folded-gloss');
      }

      if (track.volumeTitle) {
        const h1 = page.querySelector('.page-head h1');
        if (h1) {
          const { parent, name } = splitParallelTitle(track.volumeTitle);
          headTitleEl = document.createElement('p');
          headTitleEl.className = 'par-head-title';
          headTitleEl.dataset.ui = '1';
          headTitleEl.dataset.parStyle = styleKind;
          if (track.lang) headTitleEl.lang = track.lang;
          if (parent && parent !== name) {
            const sm = document.createElement('small');
            sm.className = 'par-head-parent';
            renderTargetText(sm, parent);
            const sp = document.createElement('span');
            sp.className = 'par-head-name';
            renderTargetText(sp, name);
            headTitleEl.append(sm, sp);
          } else {
            const sp = document.createElement('span');
            sp.className = 'par-head-name';
            renderTargetText(sp, name);
            headTitleEl.append(sp);
          }
          h1.after(headTitleEl);
        }
      }

      for (let ni = 0; ni < originalChildren.length; ni++) {
        const node = originalChildren[ni];
        const tblInfo = tableAt.get(ni);
        if (tblInfo) {
          const { tableEl, entry } = tblInfo;
          tableEl.classList.add('par-bi-table');
          const trs = [...tableEl.querySelectorAll(':scope > tr, :scope > thead > tr, :scope > tbody > tr')];
          for (let r = 0; r < Math.min(trs.length, entry.rows.length); r++) {
            const cells = [...trs[r].children].filter((el) => el.tagName === 'TD' || el.tagName === 'TH');
            for (let c = 0; c < Math.min(cells.length, entry.rows[r].length); c++) {
              const cellText = entry.rows[r][c];
              if (!cellText) continue;
              const trEl = document.createElement('span');
              trEl.className = 'par-cell-tr par-maskable';
              trEl.dataset.ui = '1';
              trEl.dataset.parStyle = styleKind;
              if (track.lang) trEl.lang = track.lang;
              renderTargetText(trEl, cellText);
              if (swapped) cells[c].prepend(trEl);
              else cells[c].append(trEl);
            }
          }
          bilingualTables.push(tableEl);

          const wrap = document.createElement('div');
          wrap.className = 'par-table-block';
          const peekBar = document.createElement('div');
          peekBar.className = 'par-peek-bar par-table-peek';
          peekBar.dataset.ui = '1';
          const peekBtn = document.createElement('button');
          peekBtn.type = 'button';
          peekBtn.className = 'par-peek-btn';
          peekBtn.setAttribute('aria-expanded', 'false');
          peekBtn.dataset.parTablePeek = '1';
          peekBtn.textContent = `查看本表${track.label} ▾`;
          peekBar.append(peekBtn);
          wrap.append(tableEl, peekBar);
          frag.append(wrap);
          continue;
        }
        if (node.nodeType === Node.ELEMENT_NODE && /^H[2-4]$/.test(node.tagName) && node.id && headingMap?.[node.id]) {
          const level = node.tagName[1];
          const hRow = document.createElement('div');
          hRow.className = 'par-heading-row';
          hRow.dataset.parLevel = level;
          const hPrimary = document.createElement('div');
          hPrimary.className = 'par-heading-primary';
          if (parallelMeta.sourceLang) hPrimary.lang = parallelMeta.sourceLang;
          hPrimary.append(node);
          const hSpine = document.createElement('div');
          hSpine.className = 'par-spine';
          hSpine.dataset.ui = '1';
          hSpine.setAttribute('aria-hidden', 'true');
          const hSecondary = document.createElement('div');
          hSecondary.className = 'par-heading-secondary';
          hSecondary.dataset.ui = '1';
          hSecondary.dataset.parStyle = styleKind;
          if (track.lang) hSecondary.lang = track.lang;
          const hTr = document.createElement('div');
          hTr.className = 'par-heading-tr par-maskable';
          hTr.dataset.level = level;
          renderTargetText(hTr, headingMap[node.id]);
          hSecondary.append(hTr);
          hRow.append(hPrimary, hSpine, hSecondary);
          frag.append(hRow);
          continue;
        }
        const info = rowAt.get(ni);
        if (info) {
          rowNum++;
          const rowLabel = String(rowNum).padStart(2, '0');
          const rowEl = document.createElement('section');
          rowEl.className = 'par-row';
          // 存量白话总是整节导读，哪怕本节只有一段长文，也让译文随滚停靠
          if (track.fromGloss || info.els.length > 1) rowEl.classList.add('is-section-row');
          rowEl.dataset.parRow = String(rowNum);

          const primary = document.createElement('div');
          primary.className = 'par-primary';
          primary.append(...originalChildren.slice(ni, info.last + 1));
          ni = info.last;
          if (parallelMeta.sourceLang) primary.lang = parallelMeta.sourceLang;

          const spine = document.createElement('div');
          spine.className = 'par-spine';
          spine.dataset.ui = '1';
          spine.setAttribute('aria-hidden', 'true');
          const pivot = document.createElement('span');
          pivot.className = 'par-pivot';
          pivot.textContent = rowLabel;
          spine.append(pivot);

          const secondary = document.createElement('div');
          secondary.className = 'par-secondary';
          secondary.dataset.ui = '1';
          secondary.dataset.parallelTrack = '1';
          secondary.dataset.parStyle = styleKind;
          if (track.lang) secondary.lang = track.lang;

          const secInner = document.createElement('div');
          secInner.className = 'par-secondary-inner par-maskable';

          // 存量白话是导读概述，句数相同也不逐句配对
          const isSinglePara = !track.fromGloss && info.els.length === 1 && info.entry.texts.length === 1;
          let sentencePairs = null;

          if (isSinglePara) {
            const srcEl = info.els[0];
            const srcRaw = rawTextOf(srcEl);
            const aligned = alignSentencePairs(
              srcRaw,
              parallelMeta.sourceLang || text.lang,
              info.entry.texts[0],
              track.lang || text.lang,
              `r${rowNum}`,
            );
            const p = document.createElement('p');
            if (aligned.sentenceAligned) {
              sentencePairs = aligned.pairs;
              rowEl.classList.add('has-sentences');
              const metaList = [];
              for (const pair of aligned.pairs) {
                const span = document.createElement('span');
                span.className = 'par-sent';
                span.dataset.sid = pair.sid;
                renderTargetText(span, pair.dstText);
                // 西文句间空格写成真实字符，复制出来不会粘连
                if (styleKind === 'en' && p.childNodes.length) p.append(' ');
                p.append(span);
                sentRegistry.set(pair.sid, {
                  rowEl,
                  srcEl,
                  srcStart: pair.srcStart,
                  srcEnd: pair.srcEnd,
                  dstEl: span,
                });
                metaList.push({ sid: pair.sid, start: pair.srcStart, end: pair.srcEnd });
              }
              srcEl.__parSents = metaList;
            } else {
              const span = document.createElement('span');
              span.className = 'par-sent';
              const sid = `r${rowNum}-p`;
              span.dataset.sid = sid;
              renderTargetText(span, aligned.pairs[0].dstText);
              p.append(span);
              sentRegistry.set(sid, {
                rowEl,
                srcEl,
                srcStart: 0,
                srcEnd: countRunes(srcRaw),
                dstEl: span,
              });
              srcEl.__parSents = [{ sid, start: 0, end: countRunes(srcRaw) }];
            }
            secInner.append(p);
          } else {
            for (const para of info.entry.texts) {
              const p = document.createElement('p');
              renderTargetText(p, stripExplicitBreaks(para));
              secInner.append(p);
            }
          }
          secondary.append(secInner);

          // 手机「点段显译」底部触发条
          const peekBar = document.createElement('div');
          peekBar.className = 'par-peek-bar';
          peekBar.dataset.ui = '1';
          const peekBtn = document.createElement('button');
          peekBtn.type = 'button';
          peekBtn.className = 'par-peek-btn';
          peekBtn.setAttribute('aria-expanded', 'false');
          peekBtn.dataset.parPeek = String(rowNum);
          peekBtn.textContent = `查看本${rowEl.classList.contains('is-section-row') ? '节' : '段'}${track.label} ▾`;
          const peekNo = document.createElement('span');
          peekNo.className = 'par-peek-no';
          peekNo.textContent = `第 ${rowLabel} ${rowEl.classList.contains('is-section-row') ? '节' : '段'}`;
          peekBar.append(peekBtn, peekNo);

          rowEl.append(primary, spine, secondary, peekBar);

          // 手机「逐句交错」视图（仅在句级对齐成功时生成，标记 data-ui="1" 不影响字位）
          if (sentencePairs) {
            const il = document.createElement('div');
            il.className = 'par-il';
            il.dataset.ui = '1';
            for (const pair of sentencePairs) {
              const item = document.createElement('div');
              item.className = 'par-il-item';
              const srcDiv = document.createElement('div');
              srcDiv.className = 'par-il-src';
              srcDiv.textContent = pair.srcText;
              const dstDiv = document.createElement('div');
              dstDiv.className = 'par-il-dst par-maskable';
              dstDiv.dataset.parStyle = styleKind;
              renderTargetText(dstDiv, pair.dstText);
              item.append(srcDiv, dstDiv);
              il.append(item);
            }
            rowEl.append(il);
          }

          builtRows.push(rowEl);
          frag.append(rowEl);
          continue;
        }
        frag.append(node);
      }

      text.replaceChildren(frag);
      text.classList.add('is-parallel');

      headEl = buildHeader(track);
      text.before(headEl);

      if (track.source || track.model) {
        footEl = document.createElement('p');
        footEl.className = 'par-meta-foot';
        footEl.dataset.ui = '1';
        const parts = [`对照轨道：${track.label}`];
        if (track.source) parts.push(`来源：${track.source}`);
        if (track.model) parts.push(`模型：${track.model}`);
        footEl.textContent = parts.join(' · ');
        text.append(footEl);
      }

      tighten(...page.querySelectorAll('.par-head-title, .par-cell-tr, .par-heading-secondary, .par-secondary, .par-il'));
      applyVisualVars();
    }

    function syncTriggerButtons() {
      if (barBtn) {
        barBtn.hidden = false;
        barBtn.setAttribute('aria-pressed', String(active));
        barBtn.title = active ? '退出对照阅读' : '开启经传对卷对照阅读';
      }
      if (headBtn) {
        headBtn.hidden = false;
        headBtn.setAttribute('aria-pressed', String(active));
        headBtn.textContent = active ? '退出对照' : '对照阅读';
      }
    }

    function rebuildSpread() {
      if (!active) return;
      keepPlace(() => {
        projectSpread();
        window.__dengxiaMarks?.place();
      });
    }

    // 从 ?view=parallel 或 ?view=single 进来的，主动切换后刷新应以新选择为准
    function dropUrlView() {
      const url = new URL(location.href);
      const v = url.searchParams.get('view');
      if (v !== 'parallel' && v !== 'single') return;
      url.searchParams.delete('view');
      url.searchParams.delete('track');
      history.replaceState(history.state, '', url);
    }

    function setParallel(on, { save = true } = {}) {
      // 净读时主动选「双栏对卷」，先退出净读，不让按钮点了没有反应
      if (on && save && getPrefs().pure) {
        activeBeforePure = true;
        window.__dengxiaPrefs?.update({ pure: false, [prefKey]: true });
        return;
      }
      const next = Boolean(on) && !getPrefs().pure;
      if (next === active) {
        syncTriggerButtons();
        return;
      }
      // 宽屏的对照要左右两栏一起滚。翻页阅读先换成滚动再并排，退出来再换回去
      if (next) window.__dengxiaPager?.sync(true);
      keepPlace(() => {
        active = next;
        if (active) {
          root.dataset.parallel = 'on';
          projectSpread();
        } else {
          delete root.dataset.parallel;
          delete root.dataset.parallelGloss;
          restoreOriginalDom();
        }
        syncTriggerButtons();
        if (save) {
          lastPrefParallel = active;
          window.__dengxiaPrefs?.update({ [prefKey]: active });
          dropUrlView();
        }
        document.dispatchEvent(new CustomEvent('dengxia:parallel-change', { detail: { active } }));
        window.__dengxiaMarks?.place();
      });
      if (!next) window.__dengxiaPager?.sync(false);
    }

    // 悬停与点击联动：右侧 .par-sent 与左侧实时 [data-at] 双向呼应
    text.addEventListener('pointerover', (e) => {
      if (!active || e.pointerType === 'touch') return;
      const dst = e.target.closest('.par-sent');
      if (dst) {
        paintSentence(dst.dataset.sid, false);
        return;
      }
      const row = e.target.closest('.par-row');
      if (row) {
        if (!row.classList.contains('is-active')) clearHighlight(false);
        for (const r of builtRows) r.classList.toggle('is-active', r === row);
      }
    });

    text.addEventListener('pointermove', (e) => {
      if (!active || e.pointerType === 'touch') return;
      const primary = e.target.closest('.par-primary');
      if (!primary) return;
      const blockEl = e.target.closest('[data-at]');
      if (!blockEl || !blockEl.__parSents) return;
      const offset = runeOffsetAtPoint(blockEl, e.clientX, e.clientY);
      if (offset < 0) return;
      const hit = blockEl.__parSents.find((s) => offset >= s.start && offset < s.end);
      if (hit) paintSentence(hit.sid, false);
    });

    text.addEventListener('pointerout', (e) => {
      if (!active || e.pointerType === 'touch') return;
      if (!e.relatedTarget || !e.relatedTarget.closest('.par-row')) {
        clearHighlight(false);
      }
    });

    text.addEventListener('click', (e) => {
      if (!active) return;

      // 手机「点段显译」— 表格
      const tblPeekBtn = e.target.closest('[data-par-table-peek]');
      if (tblPeekBtn) {
        const wrap = tblPeekBtn.closest('.par-table-block');
        if (wrap) {
          const opened = wrap.classList.toggle('is-peeked');
          tblPeekBtn.setAttribute('aria-expanded', String(opened));
          const label = activeTrack().label;
          tblPeekBtn.textContent = opened ? `收起本表${label} ▴` : `查看本表${label} ▾`;
        }
        return;
      }

      // 手机「点段显译」
      const peekBtn = e.target.closest('[data-par-peek]');
      if (peekBtn) {
        const row = peekBtn.closest('.par-row');
        const opened = row.classList.toggle('is-peeked');
        peekBtn.setAttribute('aria-expanded', String(opened));
        const label = activeTrack().label;
        const unit = peekBtn.closest('.par-row')?.classList.contains('is-section-row') ? '节' : '段';
        peekBtn.textContent = opened ? `收起本${unit}${label} ▴` : `查看本${unit}${label} ▾`;
        return;
      }

      // 正在选字、点到划线或批注时，不触发揭示与锁定
      if (getSelection()?.toString()) return;
      if (e.target.closest('mark[data-id], .dot, .tools')) return;

      // 遮罩自测逐段/逐句揭示
      if (masked) {
        const maskBox = e.target.closest('.par-maskable');
        if (maskBox) {
          maskBox.classList.toggle('is-revealed');
          return;
        }
      }

      // 右侧句级点击锁定
      const dst = e.target.closest('.par-sent');
      if (dst) {
        const sid = dst.dataset.sid;
        if (lockedSid === sid) {
          lockedSid = null;
          clearHighlight(true);
        } else {
          lockedSid = sid;
          paintSentence(sid, true);
        }
        return;
      }

      // 左侧句级点击锁定（避开注标/链接/选字拖选）
      if (e.target.closest('button, a, [data-ui]')) return;
      const blockEl = e.target.closest('.par-primary [data-at]');
      if (blockEl?.__parSents) {
        const offset = runeOffsetAtPoint(blockEl, e.clientX, e.clientY);
        const hit = blockEl.__parSents.find((s) => offset >= s.start && offset < s.end);
        if (hit) {
          if (lockedSid === hit.sid) {
            lockedSid = null;
            clearHighlight(true);
          } else {
            lockedSid = hit.sid;
            paintSentence(hit.sid, true);
          }
        }
      }
    });

    text.addEventListener('keydown', (e) => {
      if (!masked || (e.key !== 'Enter' && e.key !== ' ')) return;
      if (!e.target.matches('.par-maskable')) return;
      e.preventDefault();
      e.target.classList.toggle('is-revealed');
    });

    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && active && lockedSid) {
        lockedSid = null;
        clearHighlight(true);
      }
    });

    barBtn?.addEventListener('click', () => setParallel(!active));
    headBtn?.addEventListener('click', () => setParallel(!active));

    // 与「版式」面板及「净读原文」双向同步
    document.addEventListener('dengxia:prefs-change', (e) => {
      const p = e.detail?.prefs || getPrefs();
      swapped = Boolean(p.parallelSwap);
      masked = Boolean(p.parallelMask);
      mobileMode = normalizeMobileMode(p.parallelMobile);

      const nextPure = Boolean(p.pure);
      const nextPrefParallel = Boolean(p[prefKey]);
      const parallelPrefChanged = nextPrefParallel !== lastPrefParallel;
      lastPrefParallel = nextPrefParallel;

      if (nextPure !== lastPure) {
        lastPure = nextPure;
        if (nextPure) {
          activeBeforePure = active;
          if (active) setParallel(false, { save: false });
          return;
        }
        if (activeBeforePure || nextPrefParallel) {
          activeBeforePure = false;
          setParallel(true, { save: false });
          return;
        }
      }

      if (!nextPure && parallelPrefChanged && nextPrefParallel !== active) {
        setParallel(nextPrefParallel, { save: false });
        return;
      }
      if (active) applyVisualVars();
    });

    syncTriggerButtons();
    if (shouldDefaultParallel(parallelMeta, getPrefs(), urlView)) {
      setParallel(true, { save: false });
    }

    window.__dengxiaParallel = {
      isActive: () => active,
      setActive: (v) => setParallel(v),
    };
  }
}
