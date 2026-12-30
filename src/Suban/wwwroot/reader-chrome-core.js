// 阅读页沉浸式顶栏纯状态机（零 DOM 依赖，供 reader-chrome.js 与单元测试共用）。
export const EDGE_ENTER_MS = 180;
export const TOGGLE_HOVER_MS = 160;
export const BAR_LEAVE_MS = 320;
export const MOBILE_CLOSE_SCROLL_PX = 40;
export const QUIET_DOWN_PX = 64;
export const QUIET_UP_PX = 20;
export const TOP_SHOW_PX = 24;
export const PAGE_TAP_MOVE_PX = 6;
export const PAGE_TAP_SCROLL_PX = 4;
export const HEADER_PANELS = new Set(['account', 'prefs', 'layers', 'toc']);

export function isSameSpot(a, b, threshold = 6) {
  if (!a || !b) return false;
  return Math.hypot(a.x - b.x, a.y - b.y) < threshold;
}

export function isPageTapGesture(down, up, { isPaged = false } = {}) {
  if (!down || !up) return false;
  // 翻页阅读的触屏轻点由 pager.js 按左中右三区处理（两边翻页、中间出菜单），这里只接滚动阅读与鼠标单击。
  if (isPaged && down.type !== 'mouse') return false;
  // 鼠标双击是选词。手指连着点两下，浏览器也记成双击，但那是收起再展开，照样算。
  if (down.type === 'mouse' && (up.clicks ?? 1) !== 1) return false;
  if (Math.hypot(up.x - down.x, up.y - down.y) > PAGE_TAP_MOVE_PX) return false;
  if (Math.abs((up.scrollY ?? 0) - (down.scrollY ?? 0)) > PAGE_TAP_SCROLL_PX) return false;
  return true;
}

export function createChromeController({ schedule, cancel, onChange }) {
  let open = false;
  let reason = 'none';
  let focused = false;
  let hoveringBar = false;
  let leftWhileLocked = false;
  let quiet = false;
  let scrollAnchorY = 0;
  let openScrollY = null;
  let enterTimer = null;
  let leaveTimer = null;
  const openPanels = new Set();
  let lastSnapshot = null;

  const hasOpenPanel = () => openPanels.size > 0;
  const isPassiveLocked = () => hasOpenPanel() || focused;

  function snapshot() {
    return { open, reason, quiet, locked: hasOpenPanel() };
  }

  function emit() {
    const next = snapshot();
    if (
      lastSnapshot
      && lastSnapshot.open === next.open
      && lastSnapshot.reason === next.reason
      && lastSnapshot.quiet === next.quiet
      && lastSnapshot.locked === next.locked
    ) return;
    lastSnapshot = next;
    onChange?.(next);
  }

  function clearEnter() {
    if (enterTimer !== null) {
      cancel(enterTimer);
      enterTimer = null;
    }
  }

  function clearLeave() {
    if (leaveTimer !== null) {
      cancel(leaveTimer);
      leaveTimer = null;
    }
  }

  function openWith(nextReason, scrollY = null) {
    clearEnter();
    clearLeave();
    open = true;
    reason = nextReason;
    quiet = false;
    openScrollY = scrollY;
    leftWhileLocked = false;
    emit();
  }

  function closeNow() {
    clearEnter();
    clearLeave();
    if (!open) return;
    open = false;
    reason = 'none';
    focused = false;
    leftWhileLocked = false;
    openScrollY = null;
    emit();
  }

  function scheduleLeave() {
    clearLeave();
    if (!open || isPassiveLocked() || hoveringBar) return;
    leaveTimer = schedule(() => {
      leaveTimer = null;
      if (!isPassiveLocked() && !hoveringBar) closeNow();
    }, BAR_LEAVE_MS);
  }

  function scheduleEnter(ms) {
    clearLeave();
    if (open) return;
    clearEnter();
    enterTimer = schedule(() => {
      enterTimer = null;
      openWith('hover');
    }, ms);
  }

  return {
    state: snapshot,

    edgeEnter() {
      scheduleEnter(EDGE_ENTER_MS);
    },

    edgeLeave() {
      clearEnter();
    },

    toggleEnter() {
      scheduleEnter(TOGGLE_HOVER_MS);
    },

    toggleLeave() {
      clearEnter();
    },

    toggleClick(scrollY = 0) {
      clearEnter();
      clearLeave();
      if (open) {
        if (!hasOpenPanel()) closeNow();
        return;
      }
      openWith('click', scrollY);
    },

    barEnter() {
      hoveringBar = true;
      leftWhileLocked = false;
      clearEnter();
      clearLeave();
    },

    barLeave() {
      hoveringBar = false;
      // 面板开着时先记下鼠标已移走，等面板关上再收。
      leftWhileLocked = open && isPassiveLocked();
      scheduleLeave();
    },

    barFocusIn() {
      focused = true;
      clearEnter();
      clearLeave();
      if (!open) {
        open = true;
        reason = 'focus';
        quiet = false;
      }
      emit();
    },

    barFocusOut() {
      focused = false;
      if (open && !isPassiveLocked() && !hoveringBar) {
        if (reason === 'focus') closeNow();
        else if (reason === 'hover' || leftWhileLocked) scheduleLeave();
      }
      emit();
    },

    setHeaderPanel(name, isOpen) {
      if (!HEADER_PANELS.has(name)) return;
      if (isOpen) {
        openPanels.add(name);
        clearLeave();
        emit();
        return;
      }
      openPanels.delete(name);
      if (open && !hasOpenPanel()) {
        openScrollY = null;
        if (!hoveringBar) {
          if (name === 'toc') closeNow();
          else if (!focused && (reason === 'hover' || leftWhileLocked)) scheduleLeave();
        }
      }
      emit();
    },

    otherPanelOpened(name) {
      if (HEADER_PANELS.has(name)) return;
      if (open && !hasOpenPanel()) closeNow();
    },

    outsideClick() {
      if (open && !hasOpenPanel()) closeNow();
    },

    escape() {
      if (!open || hasOpenPanel()) return false;
      closeNow();
      return true;
    },

    scroll(scrollY, { isCoarse = false } = {}) {
      if (!isCoarse) {
        if (quiet) {
          quiet = false;
          emit();
        }
        return;
      }

      if (open && !hasOpenPanel()) {
        if (openScrollY === null) openScrollY = scrollY;
        else if (scrollY - openScrollY >= MOBILE_CLOSE_SCROLL_PX) {
          closeNow();
          scrollAnchorY = scrollY;
          return;
        }
      }

      if (open || scrollY <= TOP_SHOW_PX) {
        scrollAnchorY = scrollY;
        if (quiet) {
          quiet = false;
          emit();
        }
        return;
      }

      if (!quiet) {
        if (scrollY < scrollAnchorY) scrollAnchorY = scrollY;
        else if (scrollY - scrollAnchorY >= QUIET_DOWN_PX) {
          quiet = true;
          scrollAnchorY = scrollY;
          emit();
        }
      } else if (scrollY > scrollAnchorY) {
        scrollAnchorY = scrollY;
      } else if (scrollAnchorY - scrollY >= QUIET_UP_PX) {
        quiet = false;
        scrollAnchorY = scrollY;
        emit();
      }
    },

    reset(scrollY = 0) {
      clearEnter();
      clearLeave();
      openPanels.clear();
      open = false;
      reason = 'none';
      focused = false;
      hoveringBar = false;
      leftWhileLocked = false;
      quiet = false;
      openScrollY = null;
      scrollAnchorY = scrollY;
      emit();
    },
  };
}
