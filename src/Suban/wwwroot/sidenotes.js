// 《S.》式五色套印图层开关、注家滤镜预览与宽屏纸侧旁批流（与读者签条统一避让）。
import { icon } from './icon.js';
import { bindPanel } from './reader-ui.js';
import { paged } from './flow.js';
import { groupDenseNotes, solveVerticalCollisions } from './margin-rail-core.js';
import { getReaderMeta, getVariantsSync, loadVariants } from './reader-meta.js';
import { hasKatexAssets, loadKatex, renderRichText } from './math-render.js';

const text = document.querySelector('.text');
const page = document.querySelector('.page');
const layersTrigger = document.querySelector('.open-layers');
const metaEl = document.getElementById('reader-meta');

if (text && page && metaEl) {
  const meta = getReaderMeta();
  const layers = Array.isArray(meta.layers) ? meta.layers : [];
  const hasOthers = text.dataset.others === 'on'; // 站上开着共读，community.js 管画线和取想法，开关在这里
  const bookId = text.dataset.book || meta.book || '';
  const xrefsById = new Map((meta.xrefs || []).map((x) => [x.id, x]));
  const footnotesById = new Map((meta.footnotes || []).map((f) => [f.id, f]));
  const wideQuery = matchMedia('(min-width: 1280px)');
  const CIRCLED = '①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳';

  const getPrefs = () => window.__dengxiaPrefs?.get() || { noteMode: 'popup', pure: false, hiddenLayers: {} };
  const hiddenSet = () => new Set(getPrefs().hiddenLayers?.[bookId] || []);

  function setHidden(nextSet) {
    const prefs = getPrefs();
    const all = { ...(prefs.hiddenLayers || {}) };
    const list = [...nextSet];
    if (list.length) all[bookId] = list;
    else delete all[bookId];
    window.__dengxiaPrefs?.update({ hiddenLayers: all });
  }

  /* ==== 1. 应用图层显隐到正文 ==== */

  const authorLayers = layers.filter((l) => l.isAuthor);
  const allAuthorKeys = authorLayers.map((l) => l.key);
  let beforeSolo = null;
  function setAuthorFilter(key) {
    text.querySelectorAll('.filter-match').forEach(n => n.classList.remove('filter-match'));
    if (!key) { delete text.dataset.filterAuthor; return; }
    text.dataset.filterAuthor = key;
    text.querySelectorAll(`[data-author="${CSS.escape(key)}"]`).forEach(n => n.classList.add('filter-match'));
  }

  function applyLayers() {
    setAuthorFilter(null);
    const prefs = getPrefs();
    const hidden = hiddenSet();
    const pure = Boolean(prefs.pure);

    text.classList.toggle('hide-inote', !pure && hidden.has('inote'));
    text.classList.toggle('hide-footnote', !pure && hidden.has('footnote'));
    text.classList.toggle('hide-margin', !pure && hidden.has('margin'));
    text.classList.toggle('hide-variant', !pure && hidden.has('variant'));
    text.classList.toggle('hide-xref', !pure && hidden.has('xref'));
    text.classList.toggle('hide-link', !pure && hidden.has('link'));

    for (const [layer, selector] of [
      ['commentary', '.commentaries'],
      ['plate', '.artifact[data-artifact="plate"]'],
      ['artifact', '.artifact:not([data-artifact="plate"])'],
    ]) {
      const off = !pure && hidden.has(layer);
      for (const el of text.querySelectorAll(selector)) el.classList.toggle('layer-hidden', off);
      if (layer === 'commentary') {
        const toggle = page.querySelector('.commentary-toggle');
        if (toggle) toggle.hidden = off;
      }
    }

    // 古注按注家显隐
    for (const el of text.querySelectorAll('[data-author]')) {
      const a = el.dataset.author;
      el.classList.toggle('layer-hidden', !pure && hidden.has(a));
    }

    // 白话层显隐（与页头 .gloss-toggle 双向同步）
    const glossHidden = !pure && hidden.has('gloss');
    const glossBoxes = [...text.querySelectorAll('details.gloss')];
    for (const g of glossBoxes) {
      g.classList.toggle('layer-hidden', glossHidden);
    }
    if (glossBoxes.length > 0) {
      document.dispatchEvent(new CustomEvent('dengxia:gloss-layer', { detail: { show: false } }));
    }

    syncLayerButtons();
    rebuildRail();
  }

  /* ==== 2. 页头「批校」面板：按书上实有的图层生成开关 ==== */

  let layersPanel = null;

  function buildLayersPanel() {
    const panel = document.createElement('section');
    panel.id = 'layers-panel';
    panel.className = 'prefs-panel layers-panel';
    panel.setAttribute('role', 'dialog');
    panel.setAttribute('aria-label', '批校');
    panel.setAttribute('popover', '');
    panel.innerHTML = `
      <div class="prefs-head">
        <strong>批校</strong>
        <button type="button" class="plain sign shut prefs-close" title="关上" aria-label="关上"></button>
      </div>
      <div class="prefs-body"><div class="layers-chips"></div></div>
      <div class="prefs-foot"><button type="button" class="prefs-pure" aria-pressed="false">净读原文</button></div>
    `;
    panel.querySelector('.prefs-close').append(icon('shut'));
    const list = panel.querySelector('.layers-chips');
    panel.querySelector('.prefs-pure').addEventListener('click', () => {
      window.__dengxiaPrefs?.update({ pure: !getPrefs().pure });
    });

    const hasMultiAuthors = authorLayers.length >= 2;

    // 注家和「单看」成行相邻，白话、校记等小开关排在后面。
    const ordered = hasMultiAuthors ? [...authorLayers, ...layers.filter(l => !l.isAuthor)] : layers;
    for (const layer of ordered) {
      const item = document.createElement('div');
      item.className = 'layer-chip-wrap';

      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'layer-chip';
      btn.dataset.layer = layer.key;
      btn.dataset.tone = layer.tone;
      btn.setAttribute('aria-pressed', 'true');
      const dot = document.createElement('i');
      dot.className = 'layer-dot';
      dot.setAttribute('aria-hidden', 'true');
      const lbl = document.createElement('span');
      lbl.textContent = layer.label;
      const cnt = document.createElement('small');
      cnt.textContent = String(layer.count);
      btn.append(dot, lbl, cnt);
      btn.addEventListener('click', () => {
        const h = hiddenSet();
        if (layer.key === 'gloss') {
          const glossBoxes = [...text.querySelectorAll('details.gloss')];
          const currentlyOn = !h.has('gloss') && (glossBoxes.length === 0 || glossBoxes.some((d) => d.open));
          if (currentlyOn) {
            h.add('gloss');
            setHidden(h);
          } else {
            h.delete('gloss');
            setHidden(h);
            document.dispatchEvent(new CustomEvent('dengxia:gloss-layer', { detail: { show: true } }));
          }
          return;
        }
        if (layer.isAuthor) beforeSolo = null;
        if (h.has(layer.key)) h.delete(layer.key);
        else h.add(layer.key);
        setHidden(h);
      });

      if (layer.isAuthor && hasMultiAuthors) {
        btn.addEventListener('pointerenter', (e) => {
          if (e.pointerType === 'mouse' && !getPrefs().pure && !hiddenSet().has(layer.key))
            setAuthorFilter(layer.key);
        });
        btn.addEventListener('pointerleave', () => {
          if (text.dataset.filterAuthor === layer.key) setAuthorFilter(null);
        });

        const solo = document.createElement('button');
        solo.type = 'button';
        solo.className = 'layer-solo';
        solo.dataset.solo = layer.key;
        solo.title = `单看${layer.label}`;
        solo.setAttribute('aria-label', solo.title);
        solo.textContent = '单看';
        solo.addEventListener('click', (e) => {
          e.stopPropagation();
          const h = hiddenSet();
          const others = allAuthorKeys.filter((k) => k !== layer.key);
          const alreadySolo = !h.has(layer.key) && others.every((k) => h.has(k));
          if (alreadySolo) {
            for (const k of allAuthorKeys) h.delete(k);
            for (const k of beforeSolo ?? []) h.add(k);
            beforeSolo = null;
          } else {
            beforeSolo ??= allAuthorKeys.filter(k => h.has(k));
            h.delete(layer.key);
            for (const k of others) h.add(k);
          }
          setAuthorFilter(null);
          setHidden(h);
        });
        item.append(btn, solo);
      } else {
        item.append(btn);
      }

      list.append(item);
    }
    if (hasOthers) {
      const item = document.createElement('div');
      item.className = 'layer-chip-wrap';
      item.innerHTML = '<button type="button" class="layer-chip" data-others data-tone="mo" aria-pressed="true"><i class="layer-dot" aria-hidden="true"></i><span>他人划线</span></button>';
      item.firstChild.addEventListener('click', () => window.__dengxiaPrefs?.update({ others: !getPrefs().others }));
      list.append(item);
    }
    return panel;
  }

  function mountLayerControls() {
    if ((layers.length === 0 && !hasOthers) || !layersTrigger || !window.__dengxiaPrefs) return;
    layersPanel = buildLayersPanel();
    (document.querySelector('.site') ?? document.body).append(layersPanel);
    bindPanel({ name: 'layers', panel: layersPanel, trigger: layersTrigger, onClose: () => setAuthorFilter(null) });
    layersTrigger.hidden = false;
  }

  function syncLayerButtons() {
    if (!layersPanel) return;
    const prefs = getPrefs();
    const hidden = hiddenSet();
    const pure = Boolean(prefs.pure);

    const pureBtn = layersPanel.querySelector('.prefs-pure');
    pureBtn.setAttribute('aria-pressed', String(pure));
    pureBtn.textContent = pure ? '退出净读' : '净读原文';

    const glossBoxes = [...text.querySelectorAll('details.gloss')];
    const anyGlossOpen = glossBoxes.length === 0 || glossBoxes.some((d) => d.open && !d.classList.contains('layer-hidden'));
    for (const btn of layersPanel.querySelectorAll('.layer-chip')) {
      const key = btn.dataset.layer;
      const on = 'others' in btn.dataset ? !pure && Boolean(prefs.others) : !pure && !hidden.has(key) && (key !== 'gloss' || anyGlossOpen);
      btn.setAttribute('aria-pressed', String(on));
      btn.disabled = pure;
    }
    for (const solo of layersPanel.querySelectorAll('.layer-solo')) {
      const key = solo.dataset.solo;
      const others = allAuthorKeys.filter((k) => k !== key);
      const isSolo = !pure && !hidden.has(key) && others.every((k) => hidden.has(k));
      solo.setAttribute('aria-pressed', String(isSolo));
      solo.disabled = pure;
      solo.textContent = isSolo ? '还原' : '单看';
      solo.title = isSolo ? '还原注家选择' : `单看${layers.find(l => l.key === key).label}`;
      solo.setAttribute('aria-label', solo.title);
    }

    // 面板平时收着，关了几层要在按钮上看得出来。
    const off = pure ? 0 : layers.filter((l) => hidden.has(l.key)).length + (hasOthers && !prefs.others ? 1 : 0);
    layersTrigger.classList.toggle('has-off', off > 0);
    layersTrigger.title = off ? `关了 ${off} 层` : '';
    layersTrigger.setAttribute('aria-label', off ? `批校，关了 ${off} 层` : '批校');
  }

  /* ==== 3. 宽屏纸侧旁批流与统一避让排版器 ==== */

  const rail = document.createElement('aside');
  rail.className = 'm-rail';
  rail.setAttribute('aria-label', '原书旁批');
  page.append(rail);

  let railCards = []; // { id, anchors: HTMLElement[], el: HTMLElement }
  const anchorToCard = new Map();
  let railLayers;

  function stripParens(s) {
    const t = s.trim();
    return t.startsWith('（') && t.endsWith('）') ? t.slice(1, -1) : t;
  }

  function shouldShowMarginNotes() {
    const prefs = getPrefs();
    return wideQuery.matches && prefs.noteMode === 'margin' && !prefs.pure && !paged() && document.documentElement.dataset.parallel !== 'on';
  }

  let variantsRequestedForRail = false;

  function collectMarginItems() {
    if (!shouldShowMarginNotes()) return [];
    const hidden = hiddenSet();
    const readyVariants = getVariantsSync();
    if (!readyVariants && meta.variantsUrl && !hidden.has('variant') && !variantsRequestedForRail) {
      variantsRequestedForRail = true;
      loadVariants().then(() => rebuildRail());
    }
    const items = [];

    let headingSeq = 0;
    for (const el of text.querySelectorAll('.inote, .fnref, .vref, .xref')) {
      const container = el.closest('[data-at], h2, h3, h4');
      if (!container || container.classList.contains('layer-hidden')) continue;
      if (container.closest('.fn-section:not(.is-open)')) continue;
      const pin = el.querySelector(':scope > button[data-ui]')?.getClientRects()[0];
      if (!pin) continue;
      const blockAt = container.dataset.at !== undefined ? Number(container.dataset.at) : -(++headingSeq);
      const y = el.getClientRects()[0]?.top ?? pin.top;
      if (el.classList.contains('inote')) {
        if (hidden.has('inote')) continue;
        const txt = stripParens(el.querySelector('.inote-raw')?.textContent || '');
        if (!txt) continue;
        items.push({ id: el.dataset.nid, blockAt, y, kind: 'inote', tone: 'zhe', tag: '夹注', text: txt, anchor: el });
      } else if (el.classList.contains('fnref')) {
        const fn = footnotesById.get(el.dataset.fnid);
        if (!fn) continue;
        if (hidden.has(fn.layer)) continue;
        const txt = fn.lemma ? `〔${fn.lemma}〕${fn.body}` : (fn.body || '');
        if (!txt) continue;
        const tag = fn.kind === 'footnote' ? (fn.marker || fn.label) : (fn.displayMark || fn.label);
        items.push({ id: `${fn.id}-${items.length}`, blockAt, y, kind: 'fnref', tone: fn.tone || 'zhe', tag, text: txt, anchor: el });
      } else if (el.classList.contains('vref')) {
        if (hidden.has('variant')) continue;
        const v = readyVariants?.byId.get(el.dataset.vid);
        if (!v) continue;
        const summary = v.omission
          ? `脱「${v.compare || v.note}」${v.evidence ? ` · ${v.evidence}` : ''}`
          : `「${v.base}」→${v.note ? v.note : `「${v.compare || '无'}」`}${v.verdict ? `（${v.verdict}）` : ''}`;
        items.push({ id: v.id, blockAt, y, kind: 'vref', tone: 'qing', tag: '校记', text: summary, anchor: el });
      } else if (el.classList.contains('xref')) {
        if (hidden.has('xref')) continue;
        const x = xrefsById.get(el.dataset.xid);
        if (!x) continue;
        items.push({ id: `${x.id}-${items.length}`, blockAt, y, kind: 'xref', tone: 'dai', tag: '互引', text: `→《${x.title}》${x.says ? `：${x.says}` : ''}`, anchor: el });
      }
    }
    return items;
  }

  let litAnchor = null;
  function setLit(anchor, on) {
    const entry = anchorToCard.get(anchor);
    if (!entry || (!on && litAnchor !== anchor)) return;
    if (on && litAnchor !== anchor) setLit(litAnchor, false);
    litAnchor = on ? anchor : null;
    entry.card.classList.toggle('is-lit', on);
    if (entry.button !== entry.card) entry.button.classList.toggle('is-lit', on);
    anchor.classList.toggle('rail-lit', on);
  }

  function rebuildRail() {
    // 一组旁批只管首条往下三行半以内的原文，长段里靠后的批注另起，贴在自己那几行旁边。
    const items = collectMarginItems();
    const lineHeight = parseFloat(getComputedStyle(text).lineHeight) || 40;
    const groups = groupDenseNotes(items, 3, lineHeight * 3.5);
    // 字号、行距、纸面等变化若没改变分组，只需重排，保留原来的按钮、焦点和已展开的长注。
    const nextLayers = shouldShowMarginNotes()
      ? JSON.stringify([[...hiddenSet()].sort(), groups.map(g => g.items.map(i => [i.kind, i.id]))])
      : null;
    if (nextLayers === railLayers) {
      window.__dengxiaMarks?.place();
      return;
    }
    railLayers = nextLayers;
    text.querySelectorAll('.rail-lit').forEach(el => el.classList.remove('rail-lit'));
    litAnchor = null;
    rail.replaceChildren();
    railCards = [];
    anchorToCard.clear();

    page.classList.toggle('margin-active', groups.length > 0);

    for (let gi = 0; gi < groups.length; gi++) {
      const g = groups[gi];
      const card = document.createElement(g.grouped ? 'div' : 'button');
      const anchors = g.items.map(it => it.anchor);
      card.className = 'm-note';
      card.dataset.tone = g.items[0].tone;
      const list = g.grouped ? document.createElement('ol') : null;
      // 密集的双字小注（如郡望）并排。其间较长的校记仍能点开读全。
      const packed = list && g.items.length >= 10 &&
        g.items.filter(it => [...it.text].length <= 2).length >= g.items.length / 2;
      if (list) {
        card.classList.add('m-note-group');
        if (packed) card.classList.add('is-packed');
        card.append(list);
      }
      g.items.forEach((item, idx) => {
        const button = list ? document.createElement('button') : card;
        button.type = 'button';
        if (list) {
          const li = document.createElement('li');
          li.dataset.tone = item.tone;
          li.append(button);
          list.append(li);
        }
        const label = document.createElement('span');
        label.className = list ? 'm-num' : 'm-tag';
        label.textContent = list ? (item.kind === 'fnref' ? item.tag : (CIRCLED[idx] ?? `${idx + 1}.`)) : item.tag;
        const body = document.createElement('span');
        body.className = 'm-txt';
        body.lang = text.lang;
        if (packed && [...item.text].length > 2) {
          body.textContent = item.tag;
          button.title = item.text;
          button.setAttribute('aria-label', label.textContent + item.tag + ' ' + item.text);
        } else if (item.text.includes('$') && hasKatexAssets()) {
          renderRichText(body, item.text, window.katex);
          if (!window.katex) {
            loadKatex().then((katex) => {
              if (!katex || !body.isConnected) return;
              renderRichText(body, item.text, katex);
              window.__dengxiaMarks?.place();
            });
          }
        } else body.textContent = item.text;
        button.append(label, body);
        const light = on => setLit(item.anchor, on);
        button.addEventListener('pointerenter', () => light(true));
        button.addEventListener('pointerleave', () => light(false));
        button.addEventListener('focus', () => light(true));
        button.addEventListener('blur', () => light(false));
        button.addEventListener('click', () => {
          if (!list && (card.classList.contains('is-expanded') || body.scrollHeight > body.clientHeight + 1)) {
            button.setAttribute('aria-expanded', String(card.classList.toggle('is-expanded')));
            window.__dengxiaMarks?.place();
            return;
          }
          const pin = item.anchor.querySelector(`:scope > .${item.kind}-pin`);
          window.__dengxiaAnnotations?.openPop(item.kind, item.anchor, pin, { scrollIntoView: true, returnTo: button });
        });
        anchorToCard.set(item.anchor, { card, button });
      });

      rail.append(card);
      railCards.push({ id: `m-${gi}`, anchors, el: card });
    }

    window.__dengxiaMarks?.place();
  }

  // 正文悬停/聚焦微标 → 右侧对应旁批亮起并微左移迎向正文
  function followAnchor(e) {
    const a = e.target.closest('.inote, .fnref, .vref, .xref');
    if (a === litAnchor) return;
    setLit(litAnchor, false);
    if (a) setLit(a, true);
  }
  text.addEventListener('pointerover', followAnchor);
  text.addEventListener('focusin', followAnchor);
  function leaveAnchor() {
    setLit(litAnchor, false);
  }
  text.addEventListener('pointerleave', leaveAnchor);
  text.addEventListener('focusout', leaveAnchor);

  // 向 marks.js 注册统一纵向避让排版器（原书旁批 + 读者签条共排，0 重叠）
  function unifiedRailLayout({ board, collectSlipRows }) {
    const inParallel = document.documentElement.dataset.parallel === 'on';
    const hasMargin = !inParallel && railCards.length > 0 && shouldShowMarginNotes();
    const hasSlips = board.children.length > 0;
    const wide = !inParallel && wideQuery.matches && (hasMargin || hasSlips);
    page.classList.toggle('has-rail', wide);

    // 切换 has-rail 后重读正文位置，确保左右留白准确
    const freshSheet = page.getBoundingClientRect();
    const freshCol = text.getBoundingClientRect();
    const room = freshSheet.right - freshCol.right - 48;
    const canSide = wide && room >= 180;
    const railWidth = canSide ? Math.min(room, 304) : freshCol.width;
    const railX = (canSide ? freshCol.right + 28 : freshCol.left) - freshSheet.left - page.clientLeft;

    board.classList.toggle('beside', canSide);
    board.style.setProperty('--w', `${railWidth}px`);
    board.style.setProperty('--x', `${railX}px`);

    rail.hidden = !(hasMargin && canSide);
    rail.style.setProperty('--w', `${railWidth}px`);
    rail.style.setProperty('--x', `${railX}px`);

    const slipRows = collectSlipRows(freshSheet, canSide);
    const entries = slipRows.map((r) => ({
      id: `slip:${r.el.dataset.id}`,
      y: r.y,
      height: r.el.offsetHeight,
      el: r.el,
    }));

    if (hasMargin && canSide) {
      for (const c of railCards) {
        const rect = c.anchors[0]?.getBoundingClientRect();
        if (!rect || rect.height === 0) {
          c.el.hidden = true;
          continue;
        }
        c.el.hidden = false;
        entries.push({
          id: c.id,
          y: rect.top - freshSheet.top - 4,
          height: c.el.offsetHeight,
          el: c.el,
        });
      }
    }

    const tail = document.querySelector('.turn').getBoundingClientRect().bottom - freshSheet.top;
    const placed = solveVerticalCollisions(entries, 12);
    for (const p of placed) {
      p.el.style.translate = `0 ${Math.round(p.top)}px`;
    }
    const last = placed.at(-1);
    const extra = last && canSide ? Math.max(0, last.top + last.height - tail) : 0;
    page.style.setProperty('--rail-tail', `${Math.ceil(extra)}px`);
  }

  mountLayerControls();
  window.__dengxiaMarks?.setRailLayout(unifiedRailLayout);
  applyLayers();

  document.addEventListener('dengxia:prefs-change', applyLayers);
  document.addEventListener('dengxia:parallel-change', rebuildRail);
  document.addEventListener('dengxia:flow-change', rebuildRail);
  document.addEventListener('dengxia:gloss-toggle', (e) => {
    const h = hiddenSet();
    if (e.detail?.open && h.has('gloss')) {
      h.delete('gloss');
      setHidden(h);
    } else {
      syncLayerButtons();
    }
  });
  document.addEventListener('dengxia:gloss-state', syncLayerButtons);
  wideQuery.addEventListener('change', rebuildRail);
  // 换字号、栏宽或字体载入后折行会变，按新的行位重新就近分组。
  let regroup = 0;
  function scheduleRegroup() {
    if (!shouldShowMarginNotes()) return;
    cancelAnimationFrame(regroup);
    regroup = requestAnimationFrame(rebuildRail);
  }
  new ResizeObserver(scheduleRegroup).observe(text);
  document.fonts?.addEventListener('loadingdone', scheduleRegroup);
}
