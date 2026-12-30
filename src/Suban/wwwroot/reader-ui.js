// 一个阅读页同一时刻只展开一种工具。目录和账户菜单也参加，原生 popover
// 与旧浏览器的后备实现共用同样的开关次序。
let latest = 0;
export function openPanel(name) {
  const ticket = ++latest;
  document.dispatchEvent(new CustomEvent('dengxia:panel', { detail: name }));
  return () => ticket === latest;
}

export function closeOnOtherPanel(name, close) {
  document.addEventListener('dengxia:panel', (event) => {
    if (event.detail !== name) close();
  });
}

// 通知顶栏等协调器某个子面板已打开或收起（兼容原生 popover 与旧版 .open 双轨）。
export function setPanelOpen(name, open) {
  document.dispatchEvent(new CustomEvent('dengxia:panel-state', { detail: { name, open: Boolean(open) } }));
}

// 顶栏（及管理员预览条）露出的底边；沉浸阅读页收起顶栏时返回 0。
// 沉浸阅读页按开合状态算，不量滑动途中的位置。
export function headerBottom() {
  const site = document.querySelector('.site');
  const bar = site?.querySelector('.bar') ?? site;
  const rect = bar?.getBoundingClientRect();
  const chrome = document.documentElement.dataset.readerChrome;
  let barBottom = rect && rect.height > 0 ? Math.max(0, rect.bottom) : 0;
  if (chrome === 'hidden') barBottom = 0;
  else if (chrome === 'open') barBottom = site.getBoundingClientRect().top + bar.offsetHeight;
  const preview = document.querySelector('.preview');
  const previewBottom = preview ? Math.max(0, preview.getBoundingClientRect().bottom) : 0;
  return Math.max(barBottom, previewBottom);
}

// 页头按钮打开的面板（版式、批校）。优先用原生 popover，旧版 Safari 用 .open。
export function bindPanel({ name, panel, trigger, onClose }) {
  const native = 'popover' in HTMLElement.prototype
    && typeof panel.showPopover === 'function'
    && CSS.supports?.('selector(:popover-open)');
  const isOpen = () => (native ? panel.matches(':popover-open') : panel.classList.contains('open'));
  function opened(open) {
    trigger.setAttribute('aria-expanded', String(open));
    setPanelOpen(name, open);
    if (open) panel.querySelector('.prefs-close').focus({ preventScroll: true });
    else onClose?.();
  }
  function setOpen(open) {
    if (isOpen() === open) return;
    if (native) {
      if (open) panel.showPopover();
      else panel.hidePopover();
    } else {
      if (open) openPanel(name);
      panel.classList.toggle('open', open);
      opened(open);
    }
  }
  panel.querySelector('.prefs-close').addEventListener('click', () => { setOpen(false); trigger.focus(); });
  if (native) {
    // 原生触发器会处理再次点击和 Escape，避免轻触关闭后又收到同一次 click 打开。
    trigger.setAttribute('popovertarget', panel.id);
    panel.addEventListener('beforetoggle', (e) => { if (e.newState === 'open') openPanel(name); });
    panel.addEventListener('toggle', () => opened(isOpen()));
  } else {
    trigger.addEventListener('click', () => setOpen(!isOpen()));
    document.addEventListener('pointerdown', (e) => {
      if (isOpen() && !panel.contains(e.target) && !trigger.contains(e.target)) setOpen(false);
    });
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && isOpen()) { setOpen(false); trigger.focus(); }
    });
  }
  closeOnOtherPanel(name, () => setOpen(false));
  return { setOpen };
}

export function hasBox(element) {
  return element && [...element.getClientRects()].some(r => r.width > 0 && r.height > 0);
}

// 阅读工具关闭后，下一次 Tab 从原句附近继续，不把正文永久加进 Tab 顺序。
export function focusPassage(element) {
  if (!hasBox(element)) return;
  if (!element.hasAttribute('tabindex')) {
    element.setAttribute('tabindex', '-1');
    element.addEventListener('blur', () => element.removeAttribute('tabindex'), { once: true });
  }
  element.focus({ preventScroll: true });
}

// 明确打开的笔记、引文或校记可能整条都藏在一个收起的图层中。
// 只临时露出目标所在的原句，切换版式或选择下一处时复原，不改读者的设置。
export function clearReveal() {
  document.querySelectorAll('.text .passage-reveal').forEach(el => el.classList.remove('passage-reveal'));
}

export function revealPassage(elements) {
  clearReveal();
  const visible = elements.find(hasBox);
  if (visible) return visible;
  const first = elements[0];
  first?.closest('[data-author]')?.classList.add('passage-reveal');
  first?.closest('.inote')?.classList.add('passage-reveal');
  first?.closest('.fnref')?.classList.add('passage-reveal');
  first?.closest('.fn-def-block')?.classList.add('passage-reveal');
  first?.closest('.fn-section')?.classList.add('passage-reveal');
  return first;
}

/** 翻页阅读时是 pager.js 给的那几样，滚动阅读时是 null。 */
export const pager = () => (window.__dengxiaPager?.on() ? window.__dengxiaPager : null);

/** 把原文里的一处带到眼前：翻页阅读翻到那一页，滚动阅读滚过去。 */
export function bring(el, { block = 'center', behavior = 'instant' } = {}) {
  if (pager()) pager().show(el, { instant: behavior !== 'smooth' });
  else el?.scrollIntoView({ block, behavior });
}

/** 翻页阅读没有目录那一栏可借，侧边的面板打开时书往右让出 px；0 是关上了。 */
export function makeRoom(px) {
  const { style } = document.documentElement;
  if (px && pager()) style.setProperty('--pg-side', `${px}px`);
  else style.removeProperty('--pg-side');
}

// 记住视口里读到的那个字。换字号、切批注后优先保住它距页头的距离。
// 只在读到正文后使用，避免页首的标题和书名被滚出屏幕。
export function keepPlace(change) {
  if (pager()) return pager().keep(change);
  const text = document.querySelector('.text');
  const head = headerBottom();
  const column = text?.getBoundingClientRect();
  if (!column || column.top >= head || column.bottom < head) return change();
  const x = (column.left + column.right) / 2;
  const y = head + 48;
  const pos = document.caretPositionFromPoint?.(x, y);
  let range;
  if (pos) {
    range = new Range();
    range.setStart(pos.offsetNode, pos.offset);
    range.collapse(true);
  } else range = document.caretRangeFromPoint?.(x, y);
  const anchor = range?.startContainer;
  if (!anchor || !text.contains(anchor)) return change();
  const block = anchor.parentElement?.closest('[data-at]');
  const next = block?.nextElementSibling;
  const targets = [range, block, next].filter(el => el?.getBoundingClientRect().height).map(el => [el, el.getBoundingClientRect().top]);
  change();
  const after = targets.find(([el]) => el.getBoundingClientRect().height);
  if (after) scrollBy({ top: after[0].getBoundingClientRect().top - after[1], behavior: 'instant' });
}
