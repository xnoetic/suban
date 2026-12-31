import test from 'node:test';
import assert from 'node:assert/strict';
import {
  alignSentencePairs,
  columnRatios,
  normalizeMobileMode,
  normalizeProfile,
  shouldDefaultParallel,
  splitParallelTitle,
  splitSentences,
  stripExplicitBreaks,
} from '../../../src/Suban/wwwroot/parallel-core.js';

test('columnRatios applies optical ratios and swaps cleanly', () => {
  assert.deepEqual(columnRatios('classical-modern', false), { left: 44, right: 56 });
  assert.deepEqual(columnRatios('classical-modern', true), { left: 56, right: 44 });
  assert.deepEqual(columnRatios('en-zh', false), { left: 53, right: 47 });
  assert.deepEqual(columnRatios('en-zh', true), { left: 47, right: 53 });
  assert.deepEqual(columnRatios('equal', false), { left: 50, right: 50 });
});

test('normalizeProfile and normalizeMobileMode sanitize unknown values', () => {
  assert.equal(normalizeProfile('classical-modern', 'en', 'zh-Hans'), 'classical-modern');
  assert.equal(normalizeProfile('invalid', 'en', 'zh-Hans'), 'en-zh');
  assert.equal(normalizeProfile('', 'classical', 'zh-Hans'), 'classical-modern');
  assert.equal(normalizeProfile('', 'modern', 'en'), 'en-zh');
  assert.equal(normalizeProfile('', 'modern', 'zh-Hans'), 'equal');

  assert.equal(normalizeMobileMode('peek'), 'peek');
  assert.equal(normalizeMobileMode('sentence'), 'sentence');
  assert.equal(normalizeMobileMode('unknown'), 'para');
});

test('splitSentences segments Chinese sentences with exact Unicode rune ranges and quotes', () => {
  const text = '青，取之于蓝，而青于蓝；冰，水为之，而寒于水。木直中绳，𫐓以为轮，其曲中规。';
  const sents = splitSentences(text, 'zh-Hans');
  assert.equal(sents.length, 3);
  assert.equal(sents[0].text, '青，取之于蓝，而青于蓝；');
  assert.equal(sents[1].text, '冰，水为之，而寒于水。');
  assert.equal(sents[2].text, '木直中绳，𫐓以为轮，其曲中规。');
  // 含扩展 B 区字符「𫐓」时按码点计数精确一致
  const runes = [...text];
  for (const s of sents) {
    assert.equal(runes.slice(s.startRune, s.endRune).join(''), s.text);
  }
});

test('splitSentences segments English while respecting abbreviations, decimals, and contractions', () => {
  const text = "Dr. J. Smith read 3.14 pages before noon. 'Tis devoutly to be wish'd. Did he finish? Yes, e.g. the first chapter!";
  const sents = splitSentences(text, 'en');
  assert.equal(sents.length, 4);
  assert.equal(sents[0].text, 'Dr. J. Smith read 3.14 pages before noon.');
  assert.equal(sents[1].text, "'Tis devoutly to be wish'd.");
  assert.equal(sents[2].text, 'Did he finish?');
  assert.equal(sents[3].text, 'Yes, e.g. the first chapter!');
});

test('alignSentencePairs auto-aligns matching counts and honors explicit || splits', () => {
  const src = '君子曰：学不可以已。青，取之于蓝，而青于蓝。';
  const dstAuto = '君子说：学习是不可以停止的。靛青从蓝草提取，却比蓝草更青。';
  const auto = alignSentencePairs(src, 'zh-Hans', dstAuto, 'zh-Hans', 'r1');
  assert.equal(auto.sentenceAligned, true);
  assert.equal(auto.pairs.length, 2);
  assert.equal(auto.pairs[0].sid, 'r1-s1');
  assert.equal(auto.pairs[1].dstText, '靛青从蓝草提取，却比蓝草更青。');

  // 译文把一句拆成两句时，可用 || 显式归组，渲染时不含 ||
  const dstExplicit = '君子说，学习永不止步。这道理极重要。||靛青从蓝草里提取出来，颜色却比蓝草更深。';
  const explicit = alignSentencePairs(src, 'zh-Hans', dstExplicit, 'zh-Hans', 'r2');
  assert.equal(explicit.sentenceAligned, true);
  assert.equal(explicit.pairs.length, 2);
  assert.equal(explicit.pairs[0].dstText, '君子说，学习永不止步。这道理极重要。');

  // 句数不匹配且无匹配 || 时平稳退化为整段单对
  const dstMismatch = '君子说学习不可停止，正如靛青出于蓝而胜于蓝。';
  const fallback = alignSentencePairs(src, 'zh-Hans', dstMismatch, 'zh-Hans', 'r3');
  assert.equal(fallback.sentenceAligned, false);
  assert.equal(fallback.pairs.length, 1);
  assert.equal(fallback.pairs[0].dstText, dstMismatch);
  // 中英对译中中文含分号而英文仅按句号断句时，自动回退纯句末标点对齐而不退化整段
  const enSrc = 'To be, or not to be, that is the question. To die—to sleep, no more; and by a sleep we end the heart-ache.';
  const zhDst = '生存还是毁灭，这是一个值得考虑的问题？死了——睡着了，什么都完了；在这一种睡眠里心头的创痛都会消失。';
  const enZh = alignSentencePairs(enSrc, 'en', zhDst, 'zh-Hans', 'r4');
  assert.equal(enZh.sentenceAligned, true);
  assert.equal(enZh.pairs.length, 2);
  assert.equal(enZh.pairs[0].srcText, 'To be, or not to be, that is the question.');
  assert.equal(enZh.pairs[0].dstText, '生存还是毁灭，这是一个值得考虑的问题？');
});

test('stripExplicitBreaks cleanly removes || and preserves spacing for English', () => {
  assert.equal(stripExplicitBreaks('第一句。||第二句。'), '第一句。第二句。');
  assert.equal(stripExplicitBreaks('First sentence.||Second sentence.'), 'First sentence. Second sentence.');
});

test('shouldDefaultParallel turns on foreign books by default independently of Chinese preference', () => {
  const foreignMeta = { defaultOn: true };
  const chineseMeta = { defaultOn: false };

  // 外文书默认开启双语对照，即使中文书偏好 parallel=false
  assert.equal(shouldDefaultParallel(foreignMeta, { parallel: false, parallelForeign: true, pure: false }, null), true);
  assert.equal(shouldDefaultParallel(foreignMeta, { parallel: false }, null), true);
  // 读者对外文书手动切回单栏后记住关闭
  assert.equal(shouldDefaultParallel(foreignMeta, { parallel: true, parallelForeign: false, pure: false }, null), false);
  // 中文书保持默认关闭，不因外文书默认开启而受影响
  assert.equal(shouldDefaultParallel(chineseMeta, { parallel: false, parallelForeign: true, pure: false }, null), false);
  assert.equal(shouldDefaultParallel(chineseMeta, { parallel: true, parallelForeign: false, pure: false }, null), true);
  // URL 参数与净读模式优先级
  assert.equal(shouldDefaultParallel(foreignMeta, { parallelForeign: true, pure: false }, 'single'), false);
  assert.equal(shouldDefaultParallel(chineseMeta, { parallel: false, pure: false }, 'parallel'), true);
  assert.equal(shouldDefaultParallel(foreignMeta, { parallelForeign: true, pure: true }, 'parallel'), false);
});

test('splitParallelTitle separates parent group and chapter name on interpunct', () => {
  assert.deepEqual(splitParallelTitle('第一部分 基础・第 1 章 控制'), { parent: '第一部分 基础', name: '第 1 章 控制' });
  assert.deepEqual(splitParallelTitle('导言：方法论'), { parent: null, name: '导言：方法论' });
});
