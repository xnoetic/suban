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
  computeLuck,
  computeAnnualDecade,
  computeMonthly,
  computeDailyXun,
  DEFAULT_DAILY_XUNS,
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

test('自动大运顺逆与流年十年推算', () => {
  // 辛未(年干7) 辛卯(月柱7,3) 庚戌(日干6) 壬午
  const male = computeLuck(7, 7, 3, 6, false);
  assert.deepEqual(male.map((s) => s.text), ['庚寅', '己丑', '戊子', '丁亥', '丙戌', '乙酉', '甲申', '癸未']);
  const female = computeLuck(7, 7, 3, 6, true);
  assert.deepEqual(female.map((s) => s.text), ['壬辰', '癸巳', '甲午', '乙未', '丙申', '丁酉', '戊戌', '己亥']);

  // 流年自年柱辛未起 1 岁，第 61 岁回归辛未
  const dec0 = computeAnnualDecade(7, 7, 6, 0);
  assert.equal(dec0.label, '1–10岁');
  assert.equal(dec0.years[0].text, '辛未');
  assert.equal(dec0.years[1].text, '壬申');
  const dec6 = computeAnnualDecade(7, 7, 6, 6);
  assert.equal(dec6.years[0].age, 61);
  assert.equal(dec6.years[0].text, '辛未');
});

test('六柱（四柱+大运+流年）与单流年五柱的刑冲合会与标记', () => {
  const natal = ['辛未', '辛卯', '庚戌', '壬午'].map((gz, i) => ({ ...p(gz), role: 'natal', name: ['年', '月', '日', '时'][i] }));
  // 只选流年丁亥（无大运）：第 5 柱应标作「岁」且触发亥卯未合木（流年引动）
  const annualOnly = [...natal, { ...p('丁亥'), role: 'annual', name: '岁' }];
  const tAnnual = computeTies(annualOnly);
  const wood = tAnnual.find((t) => t.label === '亥卯未合木');
  assert.ok(wood);
  assert.equal(wood.fromLuck, false);
  assert.equal(wood.fromAnnual, true);
  assert.ok(describeTie(annualOnly, wood).includes('流年引动'));
  assert.ok(describeFocus(annualOnly, 8, tAnnual).startsWith('岁干丁属火'));

  // 同时选大运丁亥 + 流年丙戌：6 柱并参
  const six = [
    ...natal,
    { ...p('丁亥'), role: 'luck', name: '运' },
    { ...p('丙戌'), role: 'annual', name: '岁' },
  ];
  const tSix = computeTies(six);
  const bingXin = tSix.find((t) => t.label === '丙辛合水');
  assert.ok(bingXin);
  assert.equal(bingXin.fromAnnual, true);
  const dingRen = tSix.find((t) => t.label === '丁壬合木');
  assert.ok(dingRen);
  assert.equal(dingRen.fromLuck, true);
});

test('五虎遁流月、六旬六十甲子流日与八柱同排刑冲合会', () => {
  // 丙年(2) 寅月起庚寅、丑月止辛丑；戊年(4) 寅月起甲寅
  const mBing = computeMonthly(2, 6);
  assert.equal(mBing.length, 12);
  assert.equal(mBing[0].label, '正月');
  assert.equal(mBing[0].text, '庚寅');
  assert.equal(mBing[11].label, '腊月');
  assert.equal(mBing[11].text, '辛丑');
  assert.equal(computeMonthly(4, 6)[0].text, '甲寅');
  assert.deepEqual(computeMonthly(10, 6), []);

  // 六旬六十甲子
  const all = [];
  for (let x = 0; x < DEFAULT_DAILY_XUNS; x++) {
    const xun = computeDailyXun(6, x);
    assert.ok(xun);
    assert.equal(xun.days.length, 10);
    all.push(...xun.days);
  }
  assert.equal(all.length, 60);
  assert.equal(all[0].text, '甲子');
  assert.equal(all[59].text, '癸亥');
  assert.equal(new Set(all.map((d) => d.text)).size, 60);
  assert.equal(computeDailyXun(6, 6), null);

  // 八柱（四柱 + 运 + 岁 + 流月 + 流日）刑冲合会与流月/流日独立引动标记
  const natal = ['辛卯', '丁酉', '庚午', '丙子'].map((gz, i) => ({ ...p(gz), role: 'natal', name: ['年', '月', '日', '时'][i] }));
  const eight = [
    ...natal,
    { ...p('甲午'), role: 'luck', name: '运' },
    { ...p('丙辰'), role: 'annual', name: '岁' },
    { ...p('庚寅'), role: 'month', name: '流月' },
    { ...p('乙未'), role: 'day', name: '流日' },
  ];
  const ties = computeTies(eight);
  const yiGeng = ties.find((t) => t.label === '乙庚合金');
  assert.ok(yiGeng);
  assert.equal(yiGeng.fromMonth, true);
  assert.equal(yiGeng.fromDay, true);
  assert.ok(describeTie(eight, yiGeng).includes('岁运并动'));
  assert.ok(describeFocus(eight, 12, ties).startsWith('流月干庚属金'));
  assert.ok(describeFocus(eight, 14, ties).startsWith('流日干乙属木'));
});
