// 翻页阅读的算法（零 DOM 依赖，供 flow.js、pager.js 与单元测试共用）。
//
// 正文照旧排版，只是分成一栏一栏横着放。量位置时把各栏上下接成一条长纸：
// 第 n 栏接在第 n-1 栏下面，原来按上下先后写的算法就能照用。

/** 没有选过的，触屏默认翻页，电脑默认滚动。 */
export function flowOf(pref, touch) {
  if (pref === 'page' || pref === 'scroll') return pref;
  return touch ? 'page' : 'scroll';
}

/** 一屏实际排几栏。和 CSS 分栏的算法一样：不超过 count，每栏不窄于 min。 */
export function columnsIn(inner, gap, min, count) {
  if (!(min > 0)) return Math.max(1, count || 1);
  const fit = Math.floor((inner + gap + 0.5) / (min + gap));
  return Math.max(1, Math.min(count || fit, fit));
}

// m 是一次量好的版面：left、top 是第一栏的左上角，period 是一栏加栏距，height 是栏高，cols 是一屏几栏。
export const columnAt = (x, m) => Math.floor((x - m.left + m.gap / 2) / m.period);
export function flattenPoint(x, y, m) {
  const col = columnAt(x, m);
  return { x: x - col * m.period, y: y + col * m.height };
}
export function flattenRect(r, m) {
  const col = columnAt(r.left, m);
  return boxOf(r.left - col * m.period, r.top + col * m.height, r.right - col * m.period, r.bottom + col * m.height);
}
export function unflattenRect(r, m) {
  const col = Math.floor((r.top - m.top + 0.5) / m.height);
  return boxOf(r.left + col * m.period, r.top - col * m.height, r.right + col * m.period, r.bottom - col * m.height);
}
const boxOf = (left, top, right, bottom) => ({ left, top, right, bottom, width: right - left, height: bottom - top });

/** 长纸上的 y 落在第几屏。 */
export const screenAt = (y, m) => Math.max(0, Math.floor(Math.floor((y - m.top + 0.5) / m.height) / m.cols));

/** 有序的 count 项里，第一个让 test 为真的下标；没有就是 count。 */
export function firstIndex(count, test) {
  let [lo, hi] = [0, count];
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (test(mid)) hi = mid; else lo = mid + 1;
  }
  return lo;
}

/** 轻点落在哪里：左右各三分之一翻页，中间叫出菜单。 */
export function tapZone(x, width) {
  if (x < width / 3) return -1;
  return x > width * 2 / 3 ? 1 : 0;
}

/** 页脚的页码。一屏两页时左右各一个，总数只写在最后一个上。 */
export function pageNumbers(screen, cols, pages) {
  const first = screen * cols + 1;
  const last = Math.min(pages, first + cols - 1);
  return Array.from({ length: last - first + 1 }, (_, i) => (first + i === last ? `${last} / ${pages}` : String(first + i)));
}

/**
 * 滚轮翻页。鼠标滚一格翻一屏；触控板一推会连着来几十下，惯性还要拖一阵，只算一次。
 * 停够 rest 毫秒，或者力道忽然又变大，才算新的一推。
 */
export function createWheelTurner({ step = 40, rest = 160, hold = 260 } = {}) {
  let sum = 0;
  let last = -Infinity;
  let turned = -Infinity;
  let peak = 0;
  return (delta, now) => {
    const size = Math.abs(delta);
    if (!size) return 0;
    const fresh = now - last > rest;
    last = now;
    if (fresh) { sum = 0; peak = 0; }
    if (now - turned < hold) { peak = size; return 0; }
    // 惯性只会越来越小。比刚才大出一截，是又推了一下。
    if (!fresh && peak && size <= peak * 1.6 + 4) { peak = Math.min(peak, size); return 0; }
    if (sum && Math.sign(sum) !== Math.sign(delta)) sum = 0;
    sum += delta;
    if (Math.abs(sum) < step) return 0;
    const way = Math.sign(sum);
    sum = 0;
    peak = size;
    turned = now;
    return way;
  };
}

/** 在头尾两页再往外拖，拖够了松手就换卷。返回 0 到 1，1 是够了。 */
export const pullOf = (dx, dy, need = 72) => (Math.abs(dx) < Math.abs(dy) * 1.4 ? 0 : Math.min(1, Math.abs(dx) / need));

const PAGE_KEYS = { ArrowRight: 1, ArrowDown: 1, PageDown: 1, ArrowLeft: -1, ArrowUp: -1, PageUp: -1 };

/** 翻页阅读的键盘快捷键：左右/上下箭头、PageUp/PageDown、空格、Home/End。 */
export function pageKeyAction(e, { onControl = false, scrollsX = false, scrollsY = false } = {}) {
  if (!e || e.defaultPrevented || e.isComposing || e.metaKey || e.ctrlKey || e.altKey) return null;
  if (e.key === ' ') {
    if (onControl) return null;
    return { type: 'turn', way: e.shiftKey ? -1 : 1, cross: !e.repeat };
  }
  if (e.shiftKey) return null;
  const way = PAGE_KEYS[e.key] ?? 0;
  if (way) {
    if (/^Arrow(Left|Right)$/.test(e.key) ? scrollsX : scrollsY) return null; // 焦点所在的图、表自己还能滚，先让它滚
    return { type: 'turn', way, cross: !e.repeat };
  }
  if (e.key === 'Home') return { type: 'edge', edge: 'first' };
  if (e.key === 'End') return { type: 'edge', edge: 'last' };
  return null;
}
