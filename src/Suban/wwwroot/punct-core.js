// 相邻标点收半字的判断。只看字和量出来的数，不碰页面。

const OPENERS = '「『（《〈【〔〖［｛“‘';
const CLOSERS = '」』）》〉】〕〗］｝”’，。、；：．';
const FOLLOWERS = `${OPENERS}${CLOSERS}！？`;

/** 这两个字挨在一起时要不要量一量。叹号问号只算跟在后面的；破折号、省略号本来就占满整格，不在内。 */
export function isPair(first, second) {
  if (OPENERS.includes(first)) return OPENERS.includes(second);
  return CLOSERS.includes(first) && FOLLOWERS.includes(second);
}

/** 一段文字里每一处相邻标点中前一个字的位置（标点都在基本平面，下标就是 UTF-16 位置）。 */
export function pairsIn(text) {
  const at = [];
  for (let i = 0; i + 1 < text.length; i++) if (isPair(text[i], text[i + 1])) at.push(i);
  return at;
}

const EMPTY_SIDE = 0.4; // 空出来的一侧至少这么宽，收半字才不会碰到墨
const LOPSIDED = 0.25; // 两侧差这么多才算靠边；居中的标点两侧一样空，收了会歪
const FULL = 0.9; // 本来就窄的弯引号不用收
const ALREADY = 0.25; // 合起来比各自相加短这么多，就是浏览器或字体已经挤过

/**
 * 前一个字要不要收回半字。
 * 尺寸都以 em 计：`advance` 是占位，`left` / `right` 是墨迹到字框两边的空白；`together` 是两个字挨着排时的总宽。
 */
export function shouldTighten({ first, second, a, b, together }) {
  if (a.advance < FULL || a.advance + b.advance - together > ALREADY) return false;
  const emptyAfter = a.right >= EMPTY_SIDE && a.right - a.left >= LOPSIDED;
  if (!OPENERS.includes(second)) return emptyAfter && !OPENERS.includes(first);
  if (b.advance < FULL) return false;
  return emptyAfter || (b.left >= EMPTY_SIDE && b.left - b.right >= LOPSIDED);
}

/**
 * 从画出来的一个字里量墨迹两边的空白，单位同画布像素。
 * `rgba` 是每行 `width` 个像素的图，字从 `origin` 画起、占 `advance` 宽。一点墨都没有时返回 null。
 */
export function inkSides(rgba, width, origin, advance) {
  let min = width;
  let max = -1;
  for (let i = 3; i < rgba.length; i += 4) {
    if (rgba[i] < 64) continue; // 边上淡淡的抗锯齿不算墨
    const x = ((i - 3) / 4) % width;
    if (x < min) min = x;
    if (x > max) max = x;
  }
  return max < 0 ? null : { left: min - origin, right: origin + advance - max - 1 };
}
