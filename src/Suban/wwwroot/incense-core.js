// 线香立在哪里：只算位置，不碰页面。记的是在左侧栏里的比例，窗口变宽变窄都还在栏内。
export const STICK = 118; // 香长
const SIDE = 18; // 离左侧栏两边至少留这么多
const ABOVE = 96; // 香头上面至少留这么多，看得到烟

const clamp = (n, lo, hi) => Math.max(lo, Math.min(Math.max(lo, hi), n));
const padX = (w) => Math.min(SIDE, Math.max(0, w / 2));

/** 把香脚挪到 (x, y)，出了左侧栏就收回来。 */
export function keepIn(x, y, w, h) {
  const pad = padX(w);
  return { x: clamp(x, pad, w - pad), y: clamp(y, Math.min(h, ABOVE + STICK), h) };
}

/** 没挪过的立在右下角，紧挨着纸边。 */
export function footAt(spot, w, h) {
  if (!spot) return keepIn(w - 58, h, w, h);
  const pad = padX(w);
  const top = Math.min(h, ABOVE + STICK);
  return keepIn(pad + spot.x * (w - 2 * pad), top + spot.y * (h - top), w, h);
}

export function spotOf({ x, y }, w, h) {
  const pad = padX(w);
  const top = Math.min(h, ABOVE + STICK);
  const part = (n, all) => (all > 0 ? clamp(n / all, 0, 1) : 1);
  return { x: part(x - pad, w - 2 * pad), y: part(y - top, h - top) };
}

/** 存下来的可能是坏的，坏的当没有。 */
export function readIncense(raw) {
  let v = null;
  try { v = JSON.parse(raw); } catch {}
  const ok = (n) => typeof n === 'number' && n >= 0 && n <= 1;
  return { spot: ok(v?.spot?.x) && ok(v?.spot?.y) ? { x: v.spot.x, y: v.spot.y } : null, out: v?.out === true };
}
