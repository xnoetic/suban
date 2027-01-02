import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { isPair, pairsIn, shouldTighten, inkSides } from '../../../src/Suban/wwwroot/punct-core.js';

const source = (name) => readFileSync(new URL(`../../../src/Suban/${name}`, import.meta.url), 'utf8');

// 数字是在 macOS 的 Chrome 里量出来的，以 em 计：[占位, 左侧空白, 右侧空白]
const box = ([advance, left, right]) => ({ advance, left, right });
const tightens = (first, second, a, b, together) => shouldTighten({ first, second, a: box(a), b: box(b), together });
const SONGTI = { '》': [1, .07, .47], '」': [1, .14, .63], '）': [1, .14, .63], '，': [1, .18, .67], '。': [1, .1, .6], '：': [1, .18, .67], '「': [1, .63, .14], '（': [1, .63, .14] };
const songti = (pair) => tightens(pair[0], pair[1], SONGTI[pair[0]], SONGTI[pair[1]], 2);

test('finds every adjacent pair in the sentence, first character only', () => {
  const text = '他把《山居杂记》，连同（夹在里面的「旧信」）：「都还给你。」一起推了过来。';
  assert.deepEqual(pairsIn(text).map((at) => text.slice(at, at + 2)), ['》，', '」）', '）：', '：「', '。」']);
});

test('only pairs whose first character can give up a blank half are considered', () => {
  for (const pair of ['》「', '）。', '，（', '」！', '（「', '。”']) assert.ok(isPair(...pair), pair);
  // 叹号问号、破折号、省略号后面不收；开括号后面跟的不是开括号，前一个字右边没有空白
  for (const pair of ['？」', '！」', '——', '……', '」—', '（。', '字，', '，字', ', ']) assert.ok(!isPair(pair[0], pair[1]), pair);
  assert.deepEqual(pairsIn(''), []);
  assert.deepEqual(pairsIn('。'), []);
});

test('takes back half an em where the font leaves both characters full width', () => {
  for (const pair of ['》，', '」）', '）：', '：「', '。」', '》「', '（「']) assert.ok(songti(pair), pair);
});

test('leaves the pair alone when the font or browser has already tightened it', () => {
  assert.equal(tightens('）', '：', SONGTI['）'], SONGTI['：'], 1.5), false);
  assert.equal(tightens('》', '「', SONGTI['》'], SONGTI['「'], 1.5), false);
});

test('leaves centred punctuation alone, as in Traditional Chinese fonts', () => {
  const centred = [1, .42, .42];
  assert.equal(tightens('，', '）', centred, SONGTI['）'], 2), false);
  assert.equal(tightens('。', '」', centred, SONGTI['」'], 2), false);
  // 前一个居中，后一个开括号自己左边空着，收的是后一个的空白
  assert.equal(tightens('，', '「', centred, SONGTI['「'], 2), true);
});

test('leaves proportional curly quotes alone', () => {
  const narrow = [.44, .08, .08];
  assert.equal(tightens('”', '，', narrow, SONGTI['，'], 1.44), false);
  assert.equal(tightens('：', '“', SONGTI['：'], narrow, 1.44), false);
});

test('is bundled ahead of the scripts that measure or wrap the text', () => {
  const bundler = source('Assets/AssetBundler.cs');
  const at = (name) => bundler.indexOf(`"${name}"`);
  assert.ok(at('punct.js') > 0);
  for (const later of ['read.js', 'marks.js', 'parallel.js']) assert.ok(at('punct.js') < at(later), later);
});

test('note markers are placed outside the wrapper, so they never inherit its negative spacing', () => {
  const marks = source('wwwroot/marks.js');
  assert.match(marks, /last\.closest\('sb-punct'\) \?\? last/);
  assert.match(marks, /el\.matches\('[^']*\bsb-punct\b[^']*'\)/);
  assert.match(source('wwwroot/read.css'), /sb-punct\.tight \{ letter-spacing: -0\.5em; \}/);
});

test('a parallel translation redrawn once the formula library arrives is tightened again', () => {
  assert.match(source('wwwroot/parallel.js'), /loadKatex\(\)\.then\([\s\S]*?renderRichText\(container, content, katex\);\s*tighten\(container\);/);
});

test('reads the blank on each side of a drawn character from its pixels', () => {
  const width = 20;
  const draw = (...columns) => {
    const rgba = new Uint8ClampedArray(width * 3 * 4);
    for (const [x, alpha] of columns) rgba[(width + x) * 4 + 3] = alpha; // 画在第二行
    return rgba;
  };
  // 字从第 5 列起、占 10 列
  assert.deepEqual(inkSides(draw([6, 255], [8, 255]), width, 5, 10), { left: 1, right: 6 });
  assert.deepEqual(inkSides(draw([5, 255], [14, 255]), width, 5, 10), { left: 0, right: 0 });
  assert.deepEqual(inkSides(draw([3, 255], [16, 255]), width, 5, 10), { left: -2, right: -2 }, 'ink outside the box');
  assert.deepEqual(inkSides(draw([6, 255], [12, 20]), width, 5, 10), { left: 1, right: 8 }, 'faint antialiasing');
  assert.equal(inkSides(draw(), width, 5, 10), null);
});
