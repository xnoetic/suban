// 移动端触屏自绘选字的纯算法模块：字符坐标命中、词界起选、行矩形合并与边缘自动滚屏。
// 被 marks.js 与 Node 单元测试共用，不依赖 DOM。

const CLAUSE_BREAK = /[\s，。；：、？！「」『』“”‘’（）()《》〈〉—…·,.;:!?]/;
const wordSegmenter = typeof Intl !== 'undefined' && typeof Intl.Segmenter === 'function'
  ? new Intl.Segmenter('zh', { granularity: 'word' })
  : null;

/** 有效矩形判定（过滤掉换行符等 0 宽高框）。 */
function validRect(r) {
  return r && r.width > 0 && r.height > 0;
}

/** 两个字符矩形是否属于同一横排文本行。 */
export function sameLine(a, b) {
  if (!validRect(a) || !validRect(b)) return false;
  const overlap = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
  const minH = Math.min(a.height ?? (a.bottom - a.top), b.height ?? (b.bottom - b.top));
  return overlap > minH * 0.25;
}

/**
 * 在单个横排文本块（字符按行从上到下、同行从左到右排列）内，将视口坐标 (x, y)
 * 精确映射到最近的可见字符下标。完全不依赖 caretRangeFromPoint，可在 user-select: none 下使用。
 *
 * @param {number} count 块内可见字符数
 * @param {(index: number) => { top: number, bottom: number, left: number, right: number, width?: number, height?: number } | null} rectAt
 * @param {number} x 视口 clientX
 * @param {number} y 视口 clientY
 * @returns {number} 命中的字符下标（0..count-1），无有效矩形时返回 -1
 */
export function hitTestChar(count, rectAt, x, y) {
  if (count <= 0) return -1;

  const cache = new Map();
  const get = (i) => {
    if (i < 0 || i >= count) return null;
    if (cache.has(i)) return cache.get(i);
    const r = rectAt(i);
    const val = validRect(r) ? r : null;
    cache.set(i, val);
    return val;
  };

  // 从 i 起向 dir (+1 / -1) 寻找最近的有有效矩形的字符（跳过偶发零宽字符）
  const nearestValid = (i, dir) => {
    for (let k = i; k >= 0 && k < count; k += dir) {
      if (get(k)) return k;
    }
    return -1;
  };

  // 1. 按纵坐标二分找到首个 rect.bottom >= y 的字符位置
  let lo = 0;
  let hi = count - 1;
  let firstBelow = -1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    let r = get(mid);
    let probe = mid;
    if (!r) {
      probe = nearestValid(mid, 1);
      if (probe < 0 || probe > hi) probe = nearestValid(mid, -1);
      if (probe < 0 || probe < lo) break;
      r = get(probe);
    }
    if (r.bottom >= y) {
      firstBelow = probe;
      hi = probe - 1;
    } else {
      lo = probe + 1;
    }
  }

  let pivot = firstBelow;
  if (pivot < 0) pivot = nearestValid(count - 1, -1);
  if (pivot < 0) return -1;

  // 2. 如果 y 落在行距空白处，比较 pivot 所在行与上一行的垂直距离，吸附到更近的行
  const pivotRect = get(pivot);
  if (y < pivotRect.top) {
    const prev = nearestValid(pivot - 1, -1);
    if (prev >= 0) {
      const prevRect = get(prev);
      const distPrev = Math.abs((prevRect.top + prevRect.bottom) / 2 - y);
      const distCur = Math.abs((pivotRect.top + pivotRect.bottom) / 2 - y);
      if (distPrev < distCur) pivot = prev;
    }
  }

  // 3. 确定该横排行的起止范围，并在行内按 x 定位最近字符
  const rowRef = get(pivot);
  let rowStart = pivot;
  while (rowStart > 0) {
    const prev = nearestValid(rowStart - 1, -1);
    if (prev < 0 || !sameLine(rowRef, get(prev))) break;
    rowStart = prev;
  }
  let rowEnd = pivot;
  while (rowEnd < count - 1) {
    const next = nearestValid(rowEnd + 1, 1);
    if (next < 0 || !sameLine(rowRef, get(next))) break;
    rowEnd = next;
  }

  // 行内水平定位：命中字符框内直接返回，否则取水平距离最近的一字
  let best = rowStart;
  let bestDist = Infinity;
  for (let i = rowStart; i <= rowEnd; i++) {
    const r = get(i);
    if (!r) continue;
    if (x >= r.left && x <= r.right) return i;
    const d = x < r.left ? r.left - x : x - r.right;
    if (d < bestDist) {
      bestDist = d;
      best = i;
    }
  }
  return best;
}

/**
 * 长按某字符时的初始起选范围 [start, end]（闭区间，均为 chars 数组下标）。
 * 优先按标点断句 + Intl.Segmenter 选中自然词（2~8 字）；单字词在同一小句内尽量凑成 2 字，
 * 避免首尾触控手柄重叠难抓，标点自动吸附邻字。
 *
 * @param {string[]} chars 块内可见字符数组（每个元素为一个 Unicode 标量值）
 * @param {number} index 命中的字符下标
 * @returns {[number, number]} 闭区间 [first, last]
 */
export function initialWordBounds(chars, index) {
  const n = chars.length;
  if (n <= 0) return [-1, -1];
  let idx = Math.max(0, Math.min(n - 1, index));

  // 长按在标点或空白上时，优先向左侧再向右侧找相邻正文汉字
  if (CLAUSE_BREAK.test(chars[idx])) {
    if (idx > 0 && !CLAUSE_BREAK.test(chars[idx - 1])) idx -= 1;
    else if (idx + 1 < n && !CLAUSE_BREAK.test(chars[idx + 1])) idx += 1;
    else return [idx, idx];
  }

  // 找出所在标点小句范围 [clauseStart, clauseEnd)
  let clauseStart = idx;
  while (clauseStart > 0 && !CLAUSE_BREAK.test(chars[clauseStart - 1])) clauseStart -= 1;
  let clauseEnd = idx + 1;
  while (clauseEnd < n && !CLAUSE_BREAK.test(chars[clauseEnd])) clauseEnd += 1;

  const clauseChars = chars.slice(clauseStart, clauseEnd);
  const relIdx = idx - clauseStart;

  if (wordSegmenter && clauseChars.length > 1) {
    const clauseText = clauseChars.join('');
    // 建立 UTF-16 code unit 到 rune 下标的映射（兼容扩展 B 区等代理对汉字）
    const u16ToRune = [];
    let u16 = 0;
    for (let i = 0; i < clauseChars.length; i++) {
      u16ToRune[u16] = i;
      u16 += clauseChars[i].length;
    }
    u16ToRune[u16] = clauseChars.length;

    for (const seg of wordSegmenter.segment(clauseText)) {
      const s = u16ToRune[seg.index] ?? 0;
      const e = u16ToRune[seg.index + seg.segment.length] ?? clauseChars.length;
      if (relIdx >= s && relIdx < e) {
        const len = e - s;
        if (len >= 2 && len <= 8) return [clauseStart + s, clauseStart + e - 1];
        if (len > 8) return [clauseStart + Math.max(s, relIdx - 1), clauseStart + Math.min(e - 1, relIdx + 2)];
        break;
      }
    }
  }

  // 单字词或无分词器：在同一小句内优先带紧邻一字凑成双字，便于抓住首尾两个手柄
  if (idx + 1 < clauseEnd) return [idx, idx + 1];
  if (idx - 1 >= clauseStart) return [idx - 1, idx];
  return [idx, idx];
}

/**
 * 归一化触屏选区的首尾位置（均以全局 rune 闭区间表示，支持反向拖过另一端无缝翻转）。
 *
 * @param {'longpress' | 'start' | 'end'} mode 当前拖动模式
 * @param {number} pos 手指当前命中的 rune 位
 * @param {{ initFirst: number, initLast: number, fixed: number }} anchor
 * @returns {[number, number]} 闭区间 [first, last]
 */
export function updateSelectionSpan(mode, pos, anchor) {
  if (mode === 'longpress') {
    if (pos < anchor.initFirst) return [pos, anchor.initLast];
    if (pos > anchor.initLast) return [anchor.initFirst, pos];
    return [anchor.initFirst, anchor.initLast];
  }
  return pos <= anchor.fixed ? [pos, anchor.fixed] : [anchor.fixed, pos];
}

/**
 * 把同一行被内联标签（<b>、<mark>、.vref、.xref 等）切碎的多个矩形合并成整行条带，
 * 避免半透明选区底色在标签接缝处叠加变深。
 *
 * @param {Array<{ left: number, top: number, right: number, bottom: number, width?: number, height?: number }>} rects
 * @returns {Array<{ left: number, top: number, right: number, bottom: number, width: number, height: number }>}
 */
export function mergeLineRects(rects) {
  const valid = rects
    .filter(validRect)
    .map((r) => ({
      left: r.left,
      top: r.top,
      right: r.right,
      bottom: r.bottom,
      width: r.right - r.left,
      height: r.bottom - r.top,
    }));
  if (!valid.length) return [];

  const merged = [];
  for (const r of valid) {
    const prev = merged.at(-1);
    // 同一行且水平紧邻或重叠（容许 3px 子像素/微标间隙；过大空白视为独立单元格不合并）
    if (prev && sameLine(prev, r) && r.left <= prev.right + 4 && r.right >= prev.left - 4) {
      prev.left = Math.min(prev.left, r.left);
      prev.right = Math.max(prev.right, r.right);
      prev.top = Math.min(prev.top, r.top);
      prev.bottom = Math.max(prev.bottom, r.bottom);
      prev.width = prev.right - prev.left;
      prev.height = prev.bottom - prev.top;
    } else {
      merged.push({ ...r });
    }
  }
  return merged;
}

/**
 * 拖动手柄靠近视口上/下边缘时的平滑滚屏速度（px/帧），不靠边时返回 0。
 */
export function autoScrollSpeed(y, topEdge, bottomEdge, zone = 56, maxSpeed = 14) {
  if (y < topEdge + zone) {
    const ratio = Math.min(1, Math.max(0, (topEdge + zone - y) / zone));
    return -Math.max(2, Math.round(ratio * maxSpeed));
  }
  if (y > bottomEdge - zone) {
    const ratio = Math.min(1, Math.max(0, (y - (bottomEdge - zone)) / zone));
    return Math.max(2, Math.round(ratio * maxSpeed));
  }
  return 0;
}
