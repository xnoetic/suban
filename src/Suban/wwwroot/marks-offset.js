// 纯函数：按 Unicode 标量值（Rune）计算原文偏移，确保跳过被收起的夹注且绝不产生字符漂移。
// 被 marks.js 与单元测试共用。

export const countRunes = (s) => [...s].length;

const HEAD_PUNCT = /^[\s，。；：、？！」』”’）]*/;
const TAIL_PUNCT = /[\s「『“‘（]*$/;

/** 合并重叠或紧邻的 [start, end] 区间。 */
export function mergeParts(parts) {
  const done = [];
  for (const [s, e] of parts.toSorted((a, b) => a[0] - b[0])) {
    if (e <= s) continue;
    const last = done.at(-1);
    if (last && s <= last[1]) last[1] = Math.max(last[1], e);
    else done.push([s, e]);
  }
  return done;
}

export const touchesParts = (a, b) => a.some(([s, e]) => b.some(([x, y]) => s < y && x < e));

/**
 * 给定一段原文的文本片段序列（每个片段含 text、hidden、以及该片段中被选中的 rune 范围 [selFrom, selTo)），
 * 跳过处于收起状态的 .inote-raw 片段，返回按段落绝对偏移（blockAt 起）对齐且已掐去首尾标点的可见选区区间列表。
 */
export function visiblePartsFromSegments(blockAt, segments) {
  // 先把连续的可见已选片段拼成组，隐藏片段（如收起的夹注）强制断开成前后两段，但偏移照常累加
  const groups = [];
  let cursor = blockAt;
  let current = null;

  for (const seg of segments) {
    const runes = [...seg.text];
    const len = runes.length;
    const from = Math.max(0, Math.min(len, seg.selFrom ?? 0));
    const to = Math.max(from, Math.min(len, seg.selTo ?? 0));

    if (seg.hidden) {
      if (current) { groups.push(current); current = null; }
      cursor += len;
      continue;
    }

    if (to > from) {
      const absFrom = cursor + from;
      const absTo = cursor + to;
      const slice = runes.slice(from, to).join('');
      if (current && absFrom === current.end) {
        current.end = absTo;
        current.text += slice;
      } else {
        if (current) groups.push(current);
        current = { start: absFrom, end: absTo, text: slice };
      }
    } else if (current) {
      groups.push(current);
      current = null;
    }

    cursor += len;
  }
  if (current) groups.push(current);

  const parts = [];
  // 只裁整段选区的首尾。夹注两旁的逗号、引号仍是读者选中的可见原文。
  for (const [i, g] of groups.entries()) {
    const head = i === 0 ? countRunes(HEAD_PUNCT.exec(g.text)[0]) : 0;
    const tail = i === groups.length - 1 ? countRunes(TAIL_PUNCT.exec(g.text)[0]) : 0;
    const s = g.start + head;
    const e = g.end - tail;
    if (e > s) parts.push([s, e]);
  }
  return mergeParts(parts);
}

/**
 * 若原生选区起止端点落在已渲染公式（.math-render）或注音上标（rt / rp）内部，
 * 吸附到外层完整原子节点（.math / ruby），避免截出半边括号（如 `筠蒼（yún cāng` 缺右括号）。
 */
export function snapAtomBoundary(startEl, endEl) {
  const snap = (el) => el?.closest?.('.math-render')?.closest?.('.math') ?? el?.closest?.('rt, rp')?.closest?.('ruby') ?? null;
  return { startAtom: snap(startEl), endAtom: snap(endEl) };
}

/** 整卷删去网页残符后，只有同字体的旧引文在附近唯一完全吻合，才挪动原有划线。 */
export function recoverMark(mark, volume, lang, quote) {
  if (mark?.volume !== volume || mark.lang !== lang || !mark.text || !mark.parts?.length) return mark;
  if (quote(mark.parts) === mark.text) return mark;
  let found;
  for (let delta = -8; delta <= 8; delta++) {
    if (!delta || mark.parts[0][0] + delta < 0) continue;
    const parts = mark.parts.map(([a, b]) => [a + delta, b + delta]);
    if (quote(parts) !== mark.text) continue;
    if (found) return mark;
    found = { ...mark, parts };
  }
  return found ?? mark;
}
