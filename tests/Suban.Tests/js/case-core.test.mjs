import test from 'node:test';
import assert from 'node:assert/strict';
import {
  STEMS,
  BRANCHES,
  TEN_GODS,
  stemPhase,
  branchPhase,
  tenGodIndex,
  hiddenStemsOf,
  nayinName,
  stemsJoin,
  branchesJoin,
  branchesClash,
  branchesPunish,
  branchesHarm,
  computeTies,
  describeFocus,
  describeTie,
} from '../../../src/Suban/wwwroot/case-core.js';

const p = (gz) => ({ stem: STEMS.indexOf(gz[0]), branch: BRANCHES.indexOf(gz[1]) });

test('十神计算覆盖阴阳同异与五行生克', () => {
  assert.equal(TEN_GODS[tenGodIndex(0, 0)], '比肩');
  assert.equal(TEN_GODS[tenGodIndex(0, 1)], '劫财');
  assert.equal(TEN_GODS[tenGodIndex(0, 6)], '七杀');
  assert.equal(TEN_GODS[tenGodIndex(0, 7)], '正官');
  assert.equal(TEN_GODS[tenGodIndex(1, 6)], '正官');
  assert.equal(TEN_GODS[tenGodIndex(1, 7)], '七杀');
  assert.equal(TEN_GODS[tenGodIndex(6, 2)], '七杀');
  assert.equal(TEN_GODS[tenGodIndex(6, 3)], '正官');
});

test('纳音与藏干核对', () => {
  assert.equal(nayinName(0, 0), '海中金');
  assert.equal(nayinName(7, 3), '松柏木');
  assert.equal(nayinName(6, 6), '路旁土');
  assert.equal(nayinName(9, 11), '大海水');
  assert.equal(nayinName(0, 1), '');

  assert.deepEqual(hiddenStemsOf(0).map((s) => STEMS[s]), ['癸']);
  assert.deepEqual(hiddenStemsOf(2).map((s) => STEMS[s]), ['甲', '丙', '戊']);
  assert.deepEqual(hiddenStemsOf(6).map((s) => STEMS[s]), ['丁', '己']);
  assert.deepEqual(hiddenStemsOf(11).map((s) => STEMS[s]), ['壬', '甲']);
});

test('刑冲合会与岁运引动标记', () => {
  const natal = ['辛卯', '丁酉', '庚午', '丙子'].map(p);
  const ties = computeTies(natal);
  const labels = ties.map((t) => t.label);
  assert.ok(labels.includes('丙辛合水'));
  assert.ok(labels.includes('卯酉冲'));
  assert.ok(labels.includes('子午冲'));
  assert.ok(ties.every((t) => !t.fromLuck));

  // 加入大运「辰」：原局子 + 大运辰 -> 子辰半合（岁运引动）
  const withLuck = [...natal, p('戊辰')];
  const luckTies = computeTies(withLuck);
  const half = luckTies.find((t) => t.label === '子辰半合');
  assert.ok(half);
  assert.equal(half.fromLuck, true);
  assert.ok(describeTie(withLuck, half).includes('岁运引动'));
});

test('三刑合并与三会三合识别', () => {
  const t1 = computeTies(['甲寅', '丙巳', '戊申', '庚申'].map(p));
  assert.ok(t1.some((t) => t.label === '寅巳申三刑'));
  assert.ok(!t1.some((t) => t.label === '寅巳刑'));

  const t2 = computeTies(['壬申', '壬子', '戊辰', '甲寅'].map(p));
  assert.ok(t2.some((t) => t.label === '申子辰合水'));

  const t3 = computeTies(['甲寅', '丁卯', '戊辰', '癸亥'].map(p));
  assert.ok(t3.some((t) => t.label === '寅卯辰会木'));

  assert.equal(stemsJoin(0, 5), true);
  assert.equal(branchesJoin(0, 1), true);
  assert.equal(branchesClash(0, 6), true);
  assert.equal(branchesPunish(6, 6), true);
  assert.equal(branchesHarm(0, 7), true);
  assert.equal(stemPhase(0), 0);
  assert.equal(branchPhase(0), 4);
});

test('焦点字说明文案清晰可读', () => {
  const natal = ['辛卯', '丁酉', '庚午', '丙子'].map(p);
  const ties = computeTies(natal);
  const dayText = describeFocus(natal, 4, ties);
  assert.ok(dayText.includes('日干庚属金'));
  assert.ok(dayText.includes('路旁土'));

  const branchText = describeFocus(natal, 5, ties);
  assert.ok(branchText.includes('日支午属火'));
  assert.ok(branchText.includes('子午冲'));
});
