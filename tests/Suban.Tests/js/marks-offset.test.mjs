import test from 'node:test';
import assert from 'node:assert/strict';
import { visiblePartsFromSegments, mergeParts, recoverMark, snapAtomBoundary } from '../../../src/Suban/wwwroot/marks-offset.js';

test('skips hidden inline-note raw segments while preserving exact character offsets after it', () => {
  // 原文: "大便反鞕（音硬下同），名曰陰結也。"
  // 索引:  0 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16
  // 假设块起始 at = 100；读者选区覆盖了整段可见字（横跨被收起的夹注 4..10）
  const segments = [
    { text: '大便反鞕', hidden: false, selFrom: 0, selTo: 4 },
    { text: '（音硬下同）', hidden: true, selFrom: 0, selTo: 6 },
    { text: '，名曰陰結也。', hidden: false, selFrom: 0, selTo: 7 },
  ];
  const parts = visiblePartsFromSegments(100, segments);
  // 夹注被跳过，句中逗号和句末句号都保留。
  assert.deepEqual(parts, [
    [100, 104],
    [110, 117],
  ]);
});

test('trims accidental trailing opening punctuation without shifting offsets', () => {
  const segments = [{ text: '名曰陰結「', hidden: false, selFrom: 0, selTo: 5 }];
  assert.deepEqual(visiblePartsFromSegments(20, segments), [[20, 24]]);
});

test('includes inline-note text seamlessly when expanded (not hidden)', () => {
  const segments = [
    { text: '大便反鞕', hidden: false, selFrom: 2, selTo: 4 },
    { text: '（音硬下同）', hidden: false, selFrom: 0, selTo: 6 },
    { text: '，名曰陰結也。', hidden: false, selFrom: 0, selTo: 3 },
  ];
  const parts = visiblePartsFromSegments(50, segments);
  // 合并连续可见段 [52, 54] + [54, 60] + [60, 63] => [52, 63]
  assert.deepEqual(parts, [[52, 63]]);
});

test('handles supplementary-plane CJK runes (surrogate pairs) accurately', () => {
  // 𥙷 (U+25677) 在 UTF-16 里占 2 个 code unit，但按 Rune 只算 1 个字
  const segments = [
    { text: '甲𥙷乙', hidden: false, selFrom: 0, selTo: 3 },
    { text: '（注）', hidden: true, selFrom: 0, selTo: 3 },
    { text: '丙丁', hidden: false, selFrom: 0, selTo: 2 },
  ];
  const parts = visiblePartsFromSegments(10, segments);
  assert.deepEqual(parts, [
    [10, 13],
    [16, 18],
  ]);
});

test('mergeParts unions overlapping and adjacent ranges', () => {
  assert.deepEqual(mergeParts([[10, 14], [14, 18], [20, 22], [21, 25]]), [[10, 18], [20, 25]]);
});


test('重排后只按同卷同字体、附近唯一的旧引文恢复，不改原记录', () => {
  const mark = { volume: '03', lang: 'zh-Hant', parts: [[6, 8], [9, 10]], text: '𥙷乙丁', note: '记' };
  const quote = s => parts => parts.map(([a, b]) => [...s].slice(a, b).join('')).join('');
  const here = quote('一二𥙷乙丙丁三四五六七八');
  const restored = recoverMark(mark, '03', 'zh-Hant', here);
  assert.deepEqual(restored, { ...mark, parts: [[2, 4], [5, 6]] });
  assert.equal(mark.parts[0][0], 6);
  assert.equal(recoverMark(mark, '03', 'zh-Hans', here), mark);
  assert.equal(recoverMark(mark, '04', 'zh-Hant', here), mark);
  assert.equal(recoverMark(mark, '03', 'zh-Hant', quote('一二𥙷乙丙丁甲𥙷乙丙丁')), mark);
  assert.equal(recoverMark(mark, '03', 'zh-Hant', quote('𥙷丙丁')), mark);
  assert.equal(recoverMark(restored, '03', 'zh-Hant', here), restored);
});

test('skips collapsed textbook footnote raw marker segments while keeping exact rune offsets', () => {
  // 模拟 `独立寒秋②，湘江北去。` 中 `②` 被收起为 .fnref-raw (hidden: true)
  const parts = visiblePartsFromSegments(50, [
    { text: '独立寒秋', hidden: false, selFrom: 0, selTo: 4 },
    { text: '②', hidden: true, selFrom: 0, selTo: 1 },
    { text: '，湘江北去。', hidden: false, selFrom: 0, selTo: 6 },
  ]);
  assert.deepEqual(parts, [[50, 54], [55, 61]]);
});

test('keeps exact rune offsets across classical ruby readings, footnotes, and collapsed inline notes', () => {
  // 原文: "王公筠蒼（yún cāng）①，蒞任楚中（今湖北地）。"
  // 片段: 王公(0..2) 筠蒼(2..4) （(4..5) yún cāng(5..13) ）(13..14) ①(14..15, hidden) ，蒞任楚中(15..20) （今湖北地）(20..26, hidden) 。(26..27)
  const baseSegments = [
    { text: '王公', hidden: false, selFrom: 0, selTo: 0 },
    { text: '筠蒼', hidden: false, selFrom: 0, selTo: 0 },
    { text: '（', hidden: false, selFrom: 0, selTo: 0 },
    { text: 'yún cāng', hidden: false, selFrom: 0, selTo: 0 },
    { text: '）', hidden: false, selFrom: 0, selTo: 0 },
    { text: '①', hidden: true, selFrom: 0, selTo: 0 },
    { text: '，蒞任楚中', hidden: false, selFrom: 0, selTo: 0 },
    { text: '（今湖北地）', hidden: true, selFrom: 0, selTo: 0 },
    { text: '。', hidden: false, selFrom: 0, selTo: 0 },
  ];

  // 1. 只选中注音与脚注之后的「蒞任楚中」，偏移与 PlainText 逐字对齐（16..20）
  const afterRuby = baseSegments.map((s, i) => (i === 6 ? { ...s, selFrom: 0, selTo: 5 } : s));
  assert.deepEqual(visiblePartsFromSegments(100, afterRuby), [[116, 120]]);

  // 2. 跨过 ruby（含 <rp> 与 <rt>）、收起的脚注 ① 与收起的夹注选中整句
  const full = baseSegments.map((s) => ({ ...s, selFrom: 0, selTo: [...s.text].length }));
  assert.deepEqual(visiblePartsFromSegments(100, full), [
    [100, 114],
    [115, 120],
    [126, 127],
  ]);
});

test('keeps exact rune offsets after supplementary-plane CJK ruby readings', () => {
  // 原文: "見𬶋（héng）①，良久。"
  // 𬶋 (U+2CD8B) 占 2 个 UTF-16 码元、1 个 Rune: 見(0) 𬶋(1) （(2) héng(3..7) ）(7) ①(8, hidden) ，良久。(9..13)
  const segments = [
    { text: '見', hidden: false, selFrom: 0, selTo: 0 },
    { text: '𬶋', hidden: false, selFrom: 0, selTo: 0 },
    { text: '（', hidden: false, selFrom: 0, selTo: 0 },
    { text: 'héng', hidden: false, selFrom: 0, selTo: 0 },
    { text: '）', hidden: false, selFrom: 0, selTo: 0 },
    { text: '①', hidden: true, selFrom: 0, selTo: 0 },
    { text: '，良久。', hidden: false, selFrom: 1, selTo: 3 },
  ];
  assert.deepEqual(visiblePartsFromSegments(20, segments), [[30, 32]]);
});

test('snapAtomBoundary snaps selection endpoints inside <rt>/<rp> or .math-render to enclosing atom', () => {
  function el(tag, cls, parent = null) {
    const classes = new Set((cls || '').split(/\s+/).filter(Boolean));
    const node = {
      tag: tag.toLowerCase(),
      parentElement: parent,
      matches(sel) {
        return sel.split(',').some((raw) => {
          const s = raw.trim();
          return s.startsWith('.') ? classes.has(s.slice(1)) : node.tag === s;
        });
      },
      closest(sel) {
        for (let cur = node; cur; cur = cur.parentElement) {
          if (cur.matches(sel)) return cur;
        }
        return null;
      },
    };
    return node;
  }

  const p = el('p');
  const ruby = el('ruby', '', p);
  const rt = el('rt', '', ruby);
  const rp = el('rp', '', ruby);
  const math = el('span', 'math math-inline', p);
  const mathRender = el('span', 'math-render', math);
  const katexLeaf = el('span', 'mord', mathRender);

  // 鼠标拖拽若停在 <rt> 或 <rp> 上，起止端点吸附到完整 <ruby>，避免截出缺右括号的 `筠蒼（yún cāng`
  assert.deepEqual(snapAtomBoundary(p, rt), { startAtom: null, endAtom: ruby });
  assert.deepEqual(snapAtomBoundary(rp, p), { startAtom: ruby, endAtom: null });
  // 公式渲染节点照旧吸附到外层 .math，普通段落与 ruby 底字保持自由选字
  assert.deepEqual(snapAtomBoundary(katexLeaf, ruby), { startAtom: math, endAtom: null });
});
