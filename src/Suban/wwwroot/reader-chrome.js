// 阅读页沉浸式顶栏控制器：进入即隐藏顶栏，支持阅读页单击显隐（滚动与翻页通用）、
// 桌面顶边悬停（带防误触延时）、右上角素圆角钮点按/悬停、键盘聚焦与顶栏子面板锁。
import { icon } from './icon.js';
import { paged } from './flow.js';
import { hasBox } from './reader-ui.js';
import { HEADER_PANELS, createChromeController, isPageTapGesture, isSameSpot } from './reader-chrome-core.js';

const root = document.documentElement;
const site = document.querySelector('.site');
const bar = site?.querySelector('.bar');

if (document.body.classList.contains('reading') && site && bar) {
  const fineHover = matchMedia('(hover: hover) and (pointer: fine)');
  const coarse = matchMedia('(pointer: coarse), (hover: none)');

  const zone = document.createElement('div');
  zone.className = 'chrome-zone';
  zone.setAttribute('aria-hidden', 'true');

  const toggle = document.createElement('button');
  toggle.type = 'button';
  toggle.className = 'plain sign chrome-toggle';
  toggle.title = '展开导航';
  toggle.setAttribute('aria-label', '展开导航');
  toggle.setAttribute('aria-expanded', 'false');
  if (bar.id) toggle.setAttribute('aria-controls', bar.id);
  toggle.append(icon('chrome'));

  site.after(zone, toggle);

  let lastOpen = false;
  let pointerPos = null;
  let closePos = null;

  function render(state) {
    if (lastOpen && !state.open) {
      if (pointerPos) closePos = { ...pointerPos };
      if (bar.contains(document.activeElement) && document.activeElement instanceof HTMLElement) {
        document.activeElement.blur();
      }
    }
    if (state.open) closePos = null;
    lastOpen = state.open;
    root.dataset.readerChrome = state.open ? 'open' : 'hidden';
    toggle.setAttribute('aria-expanded', String(state.open));
    toggle.setAttribute('aria-hidden', String(state.open));
    toggle.tabIndex = state.open ? -1 : 0;
    toggle.classList.toggle('is-quiet', !state.open && state.quiet);
  }

  document.addEventListener('pointermove', (e) => {
    if (e.pointerType === 'touch') return;
    pointerPos = { x: e.clientX, y: e.clientY };
    if (closePos && !isSameSpot(closePos, pointerPos)) closePos = null;
  }, { passive: true });

  const ctrl = createChromeController({
    schedule: (fn, ms) => setTimeout(fn, ms),
    cancel: (id) => clearTimeout(id),
    onChange: render,
  });

  render(ctrl.state());

  // 桌面顶边悬停与角钮悬停（过滤触屏事件和按着键拖选文字，且忽略刚收起顶栏时静止光标下的合成 pointerenter）
  const canHoverOpen = (e) => e.pointerType !== 'touch' && e.buttons === 0 && fineHover.matches && !isSameSpot(closePos, { x: e.clientX, y: e.clientY });

  zone.addEventListener('pointerenter', (e) => {
    if (canHoverOpen(e)) ctrl.edgeEnter();
  });
  zone.addEventListener('pointerleave', () => ctrl.edgeLeave());

  toggle.addEventListener('pointerenter', (e) => {
    if (canHoverOpen(e)) ctrl.toggleEnter();
  });
  toggle.addEventListener('pointerleave', () => ctrl.toggleLeave());

  toggle.addEventListener('click', (e) => {
    if (e.detail === 0 && document.activeElement === toggle) {
      // 键盘触发：展开并把焦点平滑交到顶栏首项，便于继续 Tab 浏览
      ctrl.barFocusIn();
      requestAnimationFrame(() => {
        const first = bar.querySelector('a[href], button:not([hidden]):not(:disabled)');
        first?.focus({ preventScroll: true });
      });
      return;
    }
    ctrl.toggleClick(scrollY);
  });

  bar.addEventListener('pointerenter', (e) => {
    if (e.pointerType !== 'touch' && fineHover.matches) ctrl.barEnter();
  });
  bar.addEventListener('pointerleave', (e) => {
    if (e.pointerType !== 'touch' && fineHover.matches) ctrl.barLeave();
  });

  // 键盘焦点进入/离开顶栏。鼠标点按留下的焦点不算，否则关掉面板后顶栏一直收不回去。
  // Safari 关面板时把焦点还给按钮，也算 :focus-visible，所以还要看最近一次操作是不是指针。
  let pointerLast = false;
  addEventListener('pointerdown', () => { pointerLast = true; }, true);
  addEventListener('keydown', () => { pointerLast = false; }, true);
  bar.addEventListener('focusin', (e) => {
    if (!pointerLast && e.target.matches(':focus-visible')) ctrl.barFocusIn();
  });
  bar.addEventListener('focusout', (e) => {
    if (!e.relatedTarget || !site.contains(e.relatedTarget)) ctrl.barFocusOut();
  });

  // 顶栏子面板开关锁定 & 阅读页其他浮层互斥
  let closingPanelInTick = false;
  document.addEventListener('dengxia:panel-state', (e) => {
    const { name, open } = e.detail || {};
    if (!HEADER_PANELS.has(name)) return;
    if (!open) {
      closingPanelInTick = true;
      queueMicrotask(() => { closingPanelInTick = false; });
    }
    ctrl.setHeaderPanel(name, Boolean(open));
  });
  document.addEventListener('dengxia:panel', (e) => {
    ctrl.otherPanelOpened(e.detail);
  });

  const LAYERS = [
    '.ann-pop', '.tools:not(.notice)', '.touch-sel', '.insert-drawer', '.ask',
    ':not(.beside) > .slip', '.account.open', '.toc.open', '.prefs-panel.open', '.layers-panel.open', '.sc-overlay',
  ].map((s) => `${s}:not([hidden])`).join(', ');
  const POPOVERS = CSS.supports('selector(:popover-open)') ? 'dialog[open], :popover-open' : 'dialog[open]';
  const covered = () => Boolean(document.querySelector(POPOVERS) || document.querySelector('.slip:focus-within'))
    || [...document.querySelectorAll(LAYERS)].some(hasBox);
  const zoomed = () => (window.visualViewport?.scale ?? 1) > 1.05;
  const NON_PAGE = [
    '#toc', '.site', '.chrome-toggle', '.flow-toggle', '.pg-bar', '.pg-head', '.pg-foot', '.pg-step',
    '.ask', '.ask-dock', '.toc-dock', '.insert-drawer', '.insert-tabs', '.ann-pop', '.tools', '.touch-sel',
    '.slip', '.m-rail', '.m-note', '.back-top', '.preview', '.sync-note', '.sc-overlay', 'dialog',
    '.incense-handle', '.edition-link', '.edition-note',
    'a', 'button', 'summary', 'input', 'textarea', 'select', 'option', 'label', 'canvas', 'video', 'audio',
    '[contenteditable]', '[role="button"]', '[role="tab"]', '[role="link"]', '[role="menuitem"]',
    '[role="option"]', '[role="switch"]', '[role="checkbox"]', '[role="radio"]',
    '[tabindex]:not([tabindex="-1"])', '[data-ui]:not(.math-render)',
    'mark[data-id]', '.math.has-mark', '.dot', '.fig', '.case', '.artifact',
    '.par-head', '.par-peek-bar', '.par-sent',
  ].join(', ');
  function isPageToggleTarget(target) {
    if (!(target instanceof Element)) return false;
    if (site.contains(target) || toggle.contains(target) || target.closest(NON_PAGE)) return false;
    if (root.dataset.parallel === 'on') {
      if (target.closest('.text.is-masked .par-maskable')) return false;
      if (target.closest('.par-primary [data-at]')?.__parSents?.length) return false;
    }
    if (!/^(auto|default|text)$/.test(getComputedStyle(target).cursor)) return false;
    return target === root || target === document.body || Boolean(target.closest('.reader'));
  }

  // 点顶栏与子面板之外的正文/案面立即收起；顶栏收起时记录轻点，放手后在阅读页空白/正文处单击即展开。
  let pageTap = null;
  document.addEventListener('pointerdown', (e) => {
    const target = e.target;
    if (ctrl.state().open) {
      pageTap = null;
      if (closingPanelInTick) return;
      if (site.contains(target) || toggle.contains(target) || target.closest?.('#toc, .pg-bar, .ask-dock, .toc-dock')) return;
      const hadFocus = bar.contains(document.activeElement);
      ctrl.outsideClick();
      if (hadFocus && !ctrl.state().open && document.activeElement instanceof HTMLElement) {
        document.activeElement.blur();
      }
      return;
    }
    if (
      closingPanelInTick
      || e.button
      || !e.isPrimary
      || e.metaKey
      || e.ctrlKey
      || e.shiftKey
      || e.altKey
      || zoomed()
      || covered()
      || getSelection()?.isCollapsed === false
    ) {
      pageTap = null;
      return;
    }
    pageTap = { x: e.clientX, y: e.clientY, scrollY, type: e.pointerType };
  }, true);
  document.addEventListener('pointercancel', () => { pageTap = null; }, true);
  document.addEventListener('click', (e) => {
    const from = pageTap;
    pageTap = null;
    if (!from || e.defaultPrevented || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    if (!isPageTapGesture(from, { x: e.clientX, y: e.clientY, scrollY, clicks: e.detail }, { isPaged: paged() })) return;
    if (ctrl.state().open || zoomed() || covered() || getSelection()?.isCollapsed === false) return;
    if (!isPageToggleTarget(e.target)) return;
    ctrl.toggleClick(scrollY);
  });

  // Esc 收起顶栏（子面板或全屏模态开启时交给它们先处理）
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || e.isComposing || e.defaultPrevented) return;
    if (!ctrl.state().open || ctrl.state().locked) return;
    if (document.querySelector('dialog[open], .sc-overlay:not([hidden])')) return;
    const hadFocus = bar.contains(document.activeElement);
    if (ctrl.escape()) {
      e.preventDefault();
      if (hadFocus) toggle.focus({ preventScroll: true });
    }
  });

  // 触屏端下滑收走角钮，并自动收起未锁定顶栏
  let scrollQueued = false;
  addEventListener('scroll', () => {
    if (scrollQueued) return;
    scrollQueued = true;
    requestAnimationFrame(() => {
      scrollQueued = false;
      ctrl.scroll(scrollY, { isCoarse: coarse.matches });
    });
  }, { passive: true });
  coarse.addEventListener('change', () => ctrl.scroll(scrollY, { isCoarse: coarse.matches }));

  // 返回缓存恢复时还原到沉浸收起态
  addEventListener('pageshow', (e) => { if (e.persisted) ctrl.reset(scrollY); });

  // 仅当存在管理员预览条时动态跟踪其底边，避免顶栏与角钮遮挡预览提示
  const preview = document.querySelector('.preview');
  if (preview) {
    const syncPreview = () => {
      const top = Math.max(0, Math.round(preview.getBoundingClientRect().bottom));
      root.style.setProperty('--preview-top', `${top}px`);
    };
    syncPreview();
    addEventListener('scroll', syncPreview, { passive: true });
    new ResizeObserver(syncPreview).observe(preview);
  }

  // 首屏脚本据此判断角钮是否就绪，没有就退回常显顶栏。
  window.__dengxiaReaderChrome = true;
}
