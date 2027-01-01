// 多看式行内弹出注释、校勘异文浮标与跨书互引气泡（桌面智能避边浮层 / 手机底部注笺抽屉）。
import { icon } from './icon.js';
import { bring, closeOnOtherPanel, headerBottom as getHeaderBottom, openPanel, pager } from './reader-ui.js';
import { computePopoverPosition } from './popover-pos.js';
import { getReaderMeta, getVariantsSync, loadVariants } from './reader-meta.js';
import { hasKatexAssets, loadKatex, renderRichText } from './math-render.js';

const text = document.querySelector('.text');
const metaEl = document.getElementById('reader-meta');
if (text && metaEl) {
  const meta = getReaderMeta();

  const bookName = text.dataset.name || '';
  const volTitle = text.dataset.title || '';
  const xrefsById = new Map((meta.xrefs || []).map((x) => [x.id, x]));
  const footnotesById = new Map((meta.footnotes || []).map((f) => [f.id, f]));
  const mobileQuery = matchMedia('(max-width: 699px)');

  // 单实例弹出注释卡片
  const pop = document.createElement('aside');
  pop.className = 'ann-pop';
  pop.setAttribute('role', 'dialog');
  pop.setAttribute('aria-modal', 'false');
  pop.setAttribute('aria-label', '注释详情');
  pop.setAttribute('aria-describedby', 'ann-content');
  pop.hidden = true;
  pop.innerHTML = `
    <i class="ann-arrow" aria-hidden="true"></i>
    <div class="ann-pop-head">
      <span class="ann-pop-kind"></span>
      <span class="ann-pop-badge" hidden></span>
      <button type="button" class="plain sign shut ann-pop-close" title="关上" aria-label="关上注释"></button>
    </div>
    <div class="ann-pop-body" id="ann-content" aria-live="polite"></div>
    <div class="ann-credit" role="note" hidden></div>
    <div class="ann-pop-foot">
      <div class="ann-pop-nav">
        <button type="button" class="plain ann-prev" aria-label="上一条">← 上一条</button>
        <span class="ann-counter"></span>
        <button type="button" class="plain ann-next" aria-label="下一条">下一条 →</button>
      </div>
      <div class="ann-pop-actions">
        <button type="button" class="plain ann-copy" aria-live="polite">复制</button>
      </div>
    </div>
  `;
  document.body.append(pop);

  const arrowEl = pop.querySelector('.ann-arrow');
  const kindEl = pop.querySelector('.ann-pop-kind');
  const badgeEl = pop.querySelector('.ann-pop-badge');
  const bodyEl = pop.querySelector('.ann-pop-body');
  const creditEl = pop.querySelector('.ann-credit');
  const prevBtn = pop.querySelector('.ann-prev');
  const nextBtn = pop.querySelector('.ann-next');
  const counterEl = pop.querySelector('.ann-counter');
  const copyBtn = pop.querySelector('.ann-copy');
  const closeBtn = pop.querySelector('.ann-pop-close');
  closeBtn.append(icon('shut'));

  let active = null; // { kind: 'inote'|'fnref'|'vref'|'xref'|'others', hostEl, triggerEl, copyText }

  function visibleAnchorsOf(kind) {
    return [...text.querySelectorAll(`.${kind} > .${kind}-pin`)]
      .filter(pin => pin.getClientRects().length)
      .map(pin => pin.parentElement);
  }

  function renderMathAwareText(target, content, hostEl) {
    renderRichText(target, content, window.katex);
    if (content.includes('$') && !window.katex && hasKatexAssets()) {
      loadKatex().then((katex) => {
        if (!katex || !target.isConnected || active?.hostEl !== hostEl) return;
        renderRichText(target, content, katex);
        refit(hostEl);
      });
    }
  }

  // 弹窗只重排原句、读者的朱线和正文里的链接。注标、按钮、笔记内容都不复制到弹窗里。
  function renderInlineNote(raw, paragraph) {
    if (!raw) return '';
    const walk = document.createTreeWalker(raw, NodeFilter.SHOW_TEXT);
    const nodes = [];
    while (walk.nextNode()) {
      const node = walk.currentNode;
      if (node.length && !node.parentElement.closest('[data-ui]')) nodes.push(node);
    }
    for (const [i, node] of nodes.entries()) {
      let part = node.data;
      if (i === 0) part = part.replace(/^（/, '');
      if (i === nodes.length - 1) part = part.replace(/）$/, '');
      if (!part) continue;
      const link = node.parentElement.closest('.text-link');
      let into = paragraph;
      if (link) {
        const a = document.createElement('a');
        a.href = link.getAttribute('href') || link.href;
        if (link.title) a.title = link.title;
        if (link.classList.contains('case-ref')) a.className = 'text-link case-ref';
        if (link.dataset.caseTarget) a.dataset.caseTarget = link.dataset.caseTarget;
        if (link.dataset.caseIdx !== undefined) a.dataset.caseIdx = link.dataset.caseIdx;
        into = a;
      }
      if (node.parentElement.closest('mark[data-id]')) {
        const mark = document.createElement('mark');
        mark.textContent = part;
        into.append(mark);
      } else into.append(part);
      if (link) paragraph.append(into);
    }
    return paragraph.textContent;
  }

  const SVG_NS = 'http://www.w3.org/2000/svg';
  const creditText = meta.annotationCredit || '';
  const creditModel = meta.annotationModel || '';
  const creditVersion = meta.annotationVersion || '';
  const hasAnnotationCredit = Boolean(creditText || creditModel || creditVersion);

  if (hasAnnotationCredit) {
    const label = creditText || [creditModel, creditVersion].filter(Boolean).join(' ');
    creditEl.setAttribute('aria-label', label);
    const badge = document.createElement('span');
    badge.className = 'ann-credit-badge';
    badge.title = label;

    if (creditModel || creditVersion) {
      const tag = document.createElement('span');
      tag.className = 'ann-credit-tag';
      const mark = document.createElementNS(SVG_NS, 'svg');
      mark.setAttribute('class', 'ann-credit-mark');
      mark.setAttribute('viewBox', '0 0 16 16');
      mark.setAttribute('aria-hidden', 'true');
      const path = document.createElementNS(SVG_NS, 'path');
      path.setAttribute('d', 'M8 1.5C8.45 5.25 10.75 7.55 14.5 8C10.75 8.45 8.45 10.75 8 14.5C7.55 10.75 5.25 8.45 1.5 8C5.25 7.55 7.55 5.25 8 1.5Z');
      mark.append(path);
      const tagText = document.createElement('span');
      tagText.textContent = 'AI';
      tag.append(mark, tagText);
      badge.append(tag);

      if (creditModel) {
        const modelEl = document.createElement('span');
        modelEl.className = 'ann-credit-model';
        modelEl.textContent = creditModel;
        badge.append(modelEl);
      }
      if (creditVersion) {
        const verEl = document.createElement('span');
        verEl.className = 'ann-credit-ver';
        verEl.textContent = creditVersion;
        badge.append(verEl);
      }
    } else {
      badge.classList.add('is-plain');
      const dot = document.createElement('span');
      dot.className = 'ann-credit-dot';
      dot.setAttribute('aria-hidden', 'true');
      const txt = document.createElement('span');
      txt.className = 'ann-credit-text';
      txt.textContent = creditText;
      badge.append(dot, txt);
    }
    creditEl.append(badge);
  }

  function showAnnotationCredit(kind) {
    creditEl.hidden = !((kind === 'inote' || kind === 'fnref') && hasAnnotationCredit);
  }

  function renderBody(kind, hostEl) {
    bodyEl.replaceChildren();
    badgeEl.hidden = true;
    badgeEl.textContent = '';
    showAnnotationCredit(kind);

    if (kind === 'inote') {
      pop.dataset.tone = 'zhe';
      kindEl.textContent = meta.inlineNoteName || '原书夹注';
      const p = document.createElement('p');
      p.className = 'ann-inote-text';
      p.lang = text.lang;
      const clean = renderInlineNote(hostEl.querySelector('.inote-raw'), p);
      if (clean.includes('$') && !p.querySelector('mark')) renderMathAwareText(p, clean, hostEl);
      bodyEl.append(p);
      return clean;
    }

    if (kind === 'fnref') {
      const fn = footnotesById.get(hostEl.dataset.fnid);
      if (!fn) return '';
      pop.dataset.tone = fn.tone || 'zhe';
      kindEl.textContent = fn.label || '注释';
      if (fn.badge) {
        badgeEl.hidden = false;
        badgeEl.textContent = fn.badge;
      }
      if (fn.lemma) {
        const lemma = document.createElement('p');
        lemma.className = 'ann-fn-lemma';
        lemma.lang = text.lang;
        renderMathAwareText(lemma, fn.lemma, hostEl);
        bodyEl.append(lemma);
      }
      const p = document.createElement('p');
      p.className = 'ann-fn-text';
      p.lang = text.lang;
      renderMathAwareText(p, fn.body || '', hostEl);
      bodyEl.append(p);
      return fn.lemma ? `〔${fn.lemma}〕${fn.body}` : (fn.body || '');
    }

    if (kind === 'vref') {
      const v = getVariantsSync()?.byId.get(hostEl.dataset.vid);
      if (!v) return '';
      pop.dataset.tone = 'qing';
      kindEl.textContent = v.omission ? '校勘 · 脱文' : '校勘异文';
      if (v.verdict) {
        badgeEl.hidden = false;
        badgeEl.textContent = v.verdict;
      }

      const grid = document.createElement('dl');
      grid.className = 'ann-diff';

      const dt1 = document.createElement('dt');
      dt1.textContent = '底本';
      const dd1 = document.createElement('dd');
      dd1.lang = text.lang;
      dd1.textContent = v.omission ? '（脱此字）' : (v.base || '—');
      if (v.omission) dd1.className = 'is-muted';

      const dt2 = document.createElement('dt');
      dt2.textContent = v.note ? '校语' : '对校本';
      const dd2 = document.createElement('dd');
      dd2.lang = text.lang;
      dd2.textContent = v.note || (v.compare ? v.compare : '（无此字）');

      grid.append(dt1, dd1, dt2, dd2);
      bodyEl.append(grid);

      if (v.evidence) {
        const ev = document.createElement('p');
        ev.className = 'ann-evidence';
        ev.textContent = v.evidence;
        bodyEl.append(ev);
      }

      const parts = [
        `底本：${v.omission ? '脱' : v.base}`,
        v.note ? `校语：${v.note}` : `对校本：${v.compare || '无'}`,
        v.verdict ? `判断：${v.verdict}` : '',
        v.evidence ? `依据：${v.evidence}` : '',
      ].filter(Boolean);
      return parts.join('；');
    }

    if (kind === 'others') {
      window.__dengxiaOthers?.fill({ host: hostEl, kindEl, badgeEl, bodyEl, refit });
      return '';
    }

    if (kind === 'xref') {
      const x = xrefsById.get(hostEl.dataset.xid);
      if (!x) return '';
      pop.dataset.tone = 'dai';
      kindEl.textContent = '跨书互引';
      if (x.era) {
        badgeEl.hidden = false;
        badgeEl.textContent = x.era;
      }

      const head = document.createElement('div');
      head.className = 'ann-xref-head';
      const title = document.createElement('strong');
      title.lang = text.lang;
      title.textContent = `《${x.title}》`;
      const by = document.createElement('span');
      by.textContent = x.by;
      head.append(title, by);
      bodyEl.append(head);

      if (x.says) {
        const says = document.createElement('p');
        says.className = 'ann-xref-says';
        says.textContent = `${x.says}（本卷 ${x.countInVolume} 处）`;
        bodyEl.append(says);
      }
      if (x.phrase) {
        const phrase = document.createElement('p');
        phrase.className = 'ann-xref-phrase';
        phrase.lang = text.lang;
        phrase.textContent = x.phrase;
        bodyEl.append(phrase);
      }
      const links = document.createElement('div');
      links.className = 'ann-xref-links';
      const go = document.createElement('a');
      go.href = x.targetUrl;
      go.textContent = `前往《${x.title}》`;
      const star = document.createElement('a');
      star.href = '/books?v=yuanliu';
      star.textContent = '看源流图谱';
      links.append(go);
      // 同处「珞琭子」可能引向两部注本，不必去辨认两个紧挨着的小角标。
      const group = hostEl.parentElement.closest('.xref') ?? hostEl;
      for (const other of [group, ...group.querySelectorAll('.xref')]) {
        const related = xrefsById.get(other.dataset.xid);
        if (!related || related === x || other.textContent !== hostEl.textContent) continue;
        const link = document.createElement('a');
        link.href = related.targetUrl;
        link.textContent = `另见《${related.title}》`;
        links.append(link);
      }
      links.append(star);
      bodyEl.append(links);

      return `《${x.title}》（${x.era} · ${x.by}）：${x.says}`;
    }

    return '';
  }

  function positionPop(anchorEl) {
    const headerBottom = getHeaderBottom();
    const anchorRect = anchorEl.getBoundingClientRect();
    pop.classList.toggle('is-sheet', mobileQuery.matches);
    pop.style.removeProperty('--ann-room');
    if (mobileQuery.matches) {
      pop.style.left = '';
      pop.style.top = '';
      pop.removeAttribute('data-placement');
      // 把原句移到真正空着的上半屏，给页头和底部抽屉都留出空白。
      const bottom = innerHeight - pop.offsetHeight - 16;
      if (pager()) pager().lift(anchorRect, { top: headerBottom + 8, bottom });
      else if (anchorRect.bottom > bottom || anchorRect.top < headerBottom + 8) {
        scrollBy({
          top: anchorRect.top + anchorRect.height / 2 - (headerBottom + bottom) / 2,
          behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth',
        });
      }
      return;
    }
    const above = anchorRect.top - headerBottom;
    const below = innerHeight - anchorRect.bottom;
    pop.style.setProperty('--ann-room', `${Math.max(144, Math.max(above, below) - 22)}px`);
    // 入场动效改变视觉矩形，用未缩放的尺寸定位，弹出后不会再跳。
    const pos = computePopoverPosition(
      anchorRect,
      { width: pop.offsetWidth, height: pop.offsetHeight },
      { width: document.documentElement.clientWidth, height: innerHeight, headerBottom },
    );
    pop.dataset.placement = pos.placement;
    pop.style.left = `${pos.left}px`;
    pop.style.top = `${pos.top}px`;
    arrowEl.style.left = `${pos.arrowX}px`;
  }

  /** 内容是后到的，到了再量一次。 */
  function refit(hostEl) {
    if (pop.hidden || active?.hostEl !== hostEl) return;
    positionPop(active.triggerEl);
    bodyEl.tabIndex = bodyEl.scrollHeight > bodyEl.clientHeight ? 0 : -1;
  }

  function clearActive() {
    if (!active) return;
    active.hostEl.classList.remove('ann-active');
    active.triggerEl?.setAttribute('aria-expanded', 'false');
    active = null;
  }

  function closePop({ restoreFocus = false } = {}) {
    if (pop.hidden) return;
    const returnTo = restoreFocus ? active?.returnTo : null;
    clearActive();
    pop.hidden = true;
    pager()?.lift(null);
    returnTo?.focus({ preventScroll: true });
  }

  let pendingPopTicket = 0;

  function openPop(kind, hostEl, triggerEl, { scrollIntoView = false, returnTo = triggerEl } = {}) {
    if (document.documentElement.dataset.pure === '1') return;
    if (kind === 'vref' && !getVariantsSync()) {
      const ticket = ++pendingPopTicket;
      loadVariants().then(() => {
        if (ticket === pendingPopTicket && hostEl.isConnected)
          openPop(kind, hostEl, triggerEl, { scrollIntoView, returnTo });
      });
      return;
    }
    pendingPopTicket++;
    const list = visibleAnchorsOf(kind);
    const idx = list.indexOf(hostEl);
    if (idx < 0) return;
    openPanel('annotation');
    clearActive();

    const copyText = renderBody(kind, hostEl);
    if (!copyText && bodyEl.childNodes.length === 0) return;

    active = { kind, hostEl, triggerEl, returnTo, copyText, list, idx };
    hostEl.classList.add('ann-active');
    triggerEl?.setAttribute('aria-expanded', 'true');

    const hasNav = list.length > 1 && idx >= 0;
    prevBtn.disabled = !hasNav || idx <= 0;
    nextBtn.disabled = !hasNav || idx >= list.length - 1;
    counterEl.textContent = idx >= 0 ? `${idx + 1} / ${list.length}` : '';
    copyBtn.textContent = '复制';
    copyBtn.hidden = kind === 'others';

    pop.hidden = false;
    bodyEl.scrollTop = 0;
    if (scrollIntoView && (pager() || !mobileQuery.matches)) bring(hostEl);
    positionPop(triggerEl);
    bodyEl.tabIndex = bodyEl.scrollHeight > bodyEl.clientHeight ? 0 : -1;
    if (!pop.contains(document.activeElement) || document.activeElement.disabled)
      closeBtn.focus({ preventScroll: true });
  }

  function step(delta) {
    if (!active || active.idx < 0) return;
    const nextIdx = active.idx + delta;
    if (nextIdx < 0 || nextIdx >= active.list.length) return;
    const target = active.list[nextIdx];
    const trig = target.querySelector(`:scope > .${active.kind}-pin`);
    openPop(active.kind, target, trig, { scrollIntoView: true });
  }

  // 折叠的「本篇注释」收展切换，以及从左侧目录跳入注释小节时自动展开
  text.addEventListener('click', (e) => {
    const toggle = e.target.closest('.fn-section-toggle');
    if (toggle) {
      const sec = toggle.closest('.fn-section');
      if (!sec) return;
      const open = sec.classList.toggle('is-open');
      toggle.setAttribute('aria-expanded', String(open));
      window.__dengxiaMarks?.place?.();
      return;
    }

    if (document.documentElement.dataset.pure === '1') return;
    if (!getSelection().isCollapsed) return;

    // 点击按钮时优先匹配它自己的图层，文内点击已划线的字则交给笔记工具。
    const explicit = e.target.closest('.inote-pin, .fnref-pin, .vref-pin, .xref-pin, .others-pin');
    if (!explicit?.matches('.others-pin, .fnref-pin') && e.target.closest('.dot, mark[data-id]')) return;
    let host = explicit?.parentElement ?? e.target.closest('.vref, .xref');
    if (!host) return;
    const kind = host.classList.contains('others') ? 'others'
      : host.classList.contains('fnref') ? 'fnref'
      : host.classList.contains('inote') ? 'inote'
      : host.classList.contains('vref') ? 'vref'
      : 'xref';
    let pin = host.querySelector(`:scope > .${kind}-pin`);
    if (!pin && (kind === 'vref' || kind === 'xref')) {
      const attr = kind === 'vref' ? 'data-vid' : 'data-xid';
      const id = CSS.escape(host.getAttribute(attr));
      const block = host.closest('table') ?? host.closest('[data-at]');
      pin = block?.querySelector(`[${attr}="${id}"] > .${kind}-pin`);
      if (pin) host = pin.parentElement;
    }
    if (!pin?.getClientRects().length) return;
    e.preventDefault();
    e.stopPropagation();
    if (active?.hostEl === host) closePop({ restoreFocus: true });
    else openPop(kind, host, pin);
  });

  function expandFnSectionForHash() {
    if (!location.hash || location.hash.length < 2) return;
    const id = decodeURIComponent(location.hash.slice(1));
    const target = document.getElementById(id);
    const sec = target?.closest?.('.fn-section');
    if (!sec) return;
    sec.classList.add('is-open');
    sec.querySelector('.fn-section-toggle')?.setAttribute('aria-expanded', 'true');
  }
  addEventListener('hashchange', expandFnSectionForHash);
  expandFnSectionForHash();

  prevBtn.addEventListener('click', () => step(-1));
  nextBtn.addEventListener('click', () => step(1));
  closeBtn.addEventListener('click', () => closePop({ restoreFocus: true }));
  let copyTimer;
  copyBtn.addEventListener('click', async () => {
    const entry = active;
    if (!entry) return;
    let feedback;
    try {
      await navigator.clipboard.writeText(`${entry.copyText}\n——《${bookName}》${volTitle}`);
      feedback = '已复制';
    } catch {
      feedback = '请选字复制';
    }
    if (active !== entry) return;
    copyBtn.textContent = feedback;
    clearTimeout(copyTimer);
    copyTimer = setTimeout(() => {
      if (active === entry) copyBtn.textContent = '复制';
    }, 2000);
  });

  // 键盘操作：Esc 关上并归还焦点，左右方向键连续翻注
  document.addEventListener('keydown', (e) => {
    if (pop.hidden || e.isComposing) return;
    if (e.key === 'Escape') {
      e.preventDefault();
      closePop({ restoreFocus: true });
    } else if (e.key === 'ArrowLeft' && !e.metaKey && !e.ctrlKey && !e.altKey) {
      e.preventDefault();
      step(-1);
    } else if (e.key === 'ArrowRight' && !e.metaKey && !e.ctrlKey && !e.altKey) {
      e.preventDefault();
      step(1);
    }
  });

  // 点外部正文收起气泡（允许在气泡内自由划选文字复制）
  document.addEventListener('pointerdown', (e) => {
    if (pop.hidden) return;
    if (pop.contains(e.target) || e.target.closest('.inote-pin, .fnref-pin, .others-pin, .vref, .xref')) return;
    closePop();
  });

  // 滚屏/改尺寸/切换版式/打开其他浮层时同步处理
  let repositionQueued = false;
  const reposition = () => {
    if (pop.hidden || mobileQuery.matches || repositionQueued) return;
    repositionQueued = true;
    requestAnimationFrame(() => {
      repositionQueued = false;
      if (!active || pop.hidden) return;
      const anchor = active.triggerEl && getComputedStyle(active.triggerEl).display !== 'none' ? active.triggerEl : active.hostEl;
      const r = anchor.getBoundingClientRect();
      if (r.bottom < 0 || r.top > innerHeight || r.right < 0 || r.left > innerWidth) closePop();
      else positionPop(anchor);
    });
  };
  addEventListener('scroll', reposition, { passive: true });
  document.addEventListener('dengxia:page', reposition);

  addEventListener('resize', () => {
    if (!pop.hidden && active) positionPop(active.triggerEl || active.hostEl);
  });

  closeOnOtherPanel('annotation', closePop);
  document.addEventListener('dengxia:prefs-change', closePop);
  document.addEventListener('dengxia:flow-change', closePop);
  document.addEventListener('focusin', (event) => {
    if (!pop.hidden && !pop.contains(event.target) && !event.target.closest('.inote-pin,.fnref-pin,.others-pin,.vref,.xref'))
      closePop();
  });

  // 供后续旁批与夹片模块读取当前页元数据与控制弹窗
  window.__dengxiaAnnotations = {
    meta,
    closePop,
    openPop,
  };
}
