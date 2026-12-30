import test from 'node:test';
import assert from 'node:assert/strict';
import { visiblePartsFromSegments, mergeParts, recoverMark } from '../../../src/Suban/wwwroot/marks-offset.js';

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
