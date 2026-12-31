// 八字命例纯函数排盘核：十神、五行、地支藏干、纳音、自动大运/流年与四至六柱刑冲合会。
// 与 Suban CaseChart.cs 与灯下 Rust core/ 保持逐项一致；
// 若宿主通过 window.__subanBaziCore 注入了 Rust Wasm 内核，则自动委托底层干支关系计算。

export const STEMS = '甲乙丙丁戊己庚辛壬癸';
export const BRANCHES = '子丑寅卯辰巳午未申酉戌亥';
export const PHASES = '木火土金水';
export const TIES_REL = ['同类', '我生', '我克', '克我', '生我'];
export const TEN_GODS = ['比肩', '劫财', '食神', '伤官', '偏财', '正财', '七杀', '正官', '偏印', '正印'];
export const TEN_GOD_SHORT = ['比', '劫', '食', '伤', '才', '财', '杀', '官', '枭', '印'];
export const PILLAR_NAMES = ['年', '月', '日', '时', '运', '岁', '流月', '流日'];
export const MONTH_LABELS = ['正月', '二月', '三月', '四月', '五月', '六月', '七月', '八月', '九月', '十月', '冬月', '腊月'];
export const XUN_LABELS = ['甲子旬', '甲戌旬', '甲申旬', '甲午旬', '甲辰旬', '甲寅旬'];
export const DEFAULT_LUCK_STEPS = 8;
export const DEFAULT_ANNUAL_DECADES = 8;
export const DEFAULT_DAILY_XUNS = 6;

const INVALID_U32 = 0xFFFFFFFF;
const BRANCH_PHASES = [4, 2, 0, 0, 2, 1, 1, 2, 3, 3, 2, 4];
const HIDDEN_STEMS = [
  [9], [5, 9, 7], [0, 2, 4], [1], [4, 1, 9], [2, 6, 4],
  [3, 5], [5, 3, 1], [6, 8, 4], [7], [4, 7, 3], [8, 0],
];
const NAYIN_NAMES = [
  '海中金', '炉中火', '大林木', '路旁土', '剑锋金',
  '山头火', '涧下水', '城头土', '白蜡金', '杨柳木',
  '泉中水', '屋上土', '霹雳火', '松柏木', '长流水',
  '沙中金', '山下火', '平地木', '壁上土', '金箔金',
  '覆灯火', '天河水', '大驿土', '钗钏金', '桑柘木',
  '大溪水', '沙中土', '天上火', '石榴木', '大海水',
];
const STEM_JOIN_RESULT = ['土', '金', '水', '木', '火'];
const SEASON_LABEL = ['寅卯辰会木', '巳午未会火', '申酉戌会金', '亥子丑会水'];
const TRINE_GROUPS = [[8, 0, 4], [11, 3, 7], [2, 6, 10], [5, 9, 1]];
const TRINE_PHASE = ['水', '木', '火', '金'];

function wasmCore() {
  return typeof globalThis !== 'undefined' ? globalThis.__subanBaziCore || null : null;
}

export function parseGlyph(char, kind) {
  const i = (kind === 'stem' ? STEMS : BRANCHES).indexOf(char);
  return { kind, i };
}

export function stemPhase(s) {
  if (s < 0 || s >= 10) return -1;
  const w = wasmCore();
  if (w?.stem_phase) return w.stem_phase(s);
  return Math.floor(s / 2);
}

export function branchPhase(b) {
  if (b < 0 || b >= 12) return -1;
  const w = wasmCore();
  if (w?.branch_phase) return w.branch_phase(b);
  return BRANCH_PHASES[b];
}

export function phaseOf(g) {
  return g.kind === 'stem' ? stemPhase(g.i) : branchPhase(g.i);
}

export function phaseRelation(a, b) {
  const w = wasmCore();
  if (w?.relation) return w.relation(a, b);
  return (b + 5 - a) % 5;
}

export function tenGodIndex(dayStem, otherStem) {
  const w = wasmCore();
  if (w?.ten_god) return w.ten_god(dayStem, otherStem);
  return phaseRelation(Math.floor(dayStem / 2), Math.floor(otherStem / 2)) * 2 + ((dayStem ^ otherStem) & 1);
}

export function hiddenStemsOf(branch) {
  if (branch < 0 || branch >= 12) return [];
  const w = wasmCore();
  if (w?.hidden_stem_count && w?.hidden_stem) {
    const n = w.hidden_stem_count(branch);
    const out = [];
    for (let k = 0; k < n; k++) out.push(w.hidden_stem(branch, k));
    return out;
  }
  return HIDDEN_STEMS[branch];
}

export function jiaziOrder(stem, branch) {
  if (stem < 0 || stem >= 10 || branch < 0 || branch >= 12 || ((stem ^ branch) & 1) !== 0) return -1;
  const w = wasmCore();
  if (w?.jiazi_order) {
    const ord = w.jiazi_order(stem, branch);
    return ord === INVALID_U32 ? -1 : ord;
  }
  return (stem * 6 - branch * 5 + 60) % 60;
}

export function nayinName(stem, branch) {
  const ord = jiaziOrder(stem, branch);
  return ord >= 0 ? NAYIN_NAMES[Math.floor(ord / 2)] : '';
}

/** 依子平顺逆法自动推算大运（阳男阴女顺行，阴男阳女逆行）。 */
export function computeLuck(yearStem, monthStem, monthBranch, dayStem, female, count = DEFAULT_LUCK_STEPS) {
  if (yearStem < 0 || yearStem >= 10 || dayStem < 0 || dayStem >= 10 || count <= 0) return [];
  const monthOrd = jiaziOrder(monthStem, monthBranch);
  if (monthOrd < 0) return [];
  const w = wasmCore();
  const forward = ((yearStem & 1) === 0) !== Boolean(female);
  const out = [];
  for (let k = 1; k <= count; k++) {
    let ord;
    if (w?.luck_step) {
      ord = w.luck_step(yearStem, monthOrd, female ? 1 : 0, k);
      if (ord === INVALID_U32) return [];
    } else {
      ord = (monthOrd + (forward ? k : -k) + 60 * count) % 60;
    }
    const stem = ord % 10;
    const branch = ord % 12;
    const text = STEMS[stem] + BRANCHES[branch];
    const stemGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, stem)];
    const branchGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, hiddenStemsOf(branch)[0])];
    out.push({
      stem,
      branch,
      text,
      stemPhase: stemPhase(stem),
      branchPhase: branchPhase(branch),
      stemGodShort,
      branchGodShort,
      nayin: nayinName(stem, branch),
    });
  }
  return out;
}

/** 推算第 decadeIndex（0..7）个十年的流年（1–10岁 .. 71–80岁，自年柱顺排六十甲子）。 */
export function computeAnnualDecade(yearStem, yearBranch, dayStem, decadeIndex) {
  if (dayStem < 0 || dayStem >= 10 || decadeIndex < 0) return null;
  const yearOrd = jiaziOrder(yearStem, yearBranch);
  if (yearOrd < 0) return null;
  const w = wasmCore();
  const startAge = decadeIndex * 10 + 1;
  const years = [];
  for (let i = 0; i < 10; i++) {
    const age = startAge + i;
    let ord;
    if (w?.annual_jiazi) {
      ord = w.annual_jiazi(yearOrd, age - 1);
      if (ord === INVALID_U32) return null;
    } else {
      ord = (yearOrd + age - 1) % 60;
    }
    const stem = ord % 10;
    const branch = ord % 12;
    const text = STEMS[stem] + BRANCHES[branch];
    const stemGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, stem)];
    const branchGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, hiddenStemsOf(branch)[0])];
    years.push({
      age,
      stem,
      branch,
      text,
      stemPhase: stemPhase(stem),
      branchPhase: branchPhase(branch),
      stemGodShort,
      branchGodShort,
      nayin: nayinName(stem, branch),
    });
  }
  return { label: `${startAge}–${startAge + 9}岁`, years };
}

/** 依五虎遁实时推算某流年（天干 yearStem）的十二个流月（寅月至丑月）。 */
export function computeMonthly(yearStem, dayStem) {
  if (yearStem < 0 || yearStem >= 10 || dayStem < 0 || dayStem >= 10) return [];
  const w = wasmCore();
  const months = [];
  for (let i = 0; i < 12; i++) {
    let ord;
    if (w?.monthly_jiazi) {
      ord = w.monthly_jiazi(yearStem, i);
      if (ord === INVALID_U32) return [];
    } else {
      ord = (yearStem * 12 + 2 + i) % 60;
    }
    const stem = ord % 10;
    const branch = ord % 12;
    const text = STEMS[stem] + BRANCHES[branch];
    const stemGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, stem)];
    const branchGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, hiddenStemsOf(branch)[0])];
    months.push({
      index: i,
      label: MONTH_LABELS[i],
      stem,
      branch,
      text,
      stemPhase: stemPhase(stem),
      branchPhase: branchPhase(branch),
      stemGodShort,
      branchGodShort,
      nayin: nayinName(stem, branch),
    });
  }
  return months;
}

/** 按六旬实时推算第 xunIdx（0..5）旬的十个流日（甲子旬至甲寅旬，合六十甲子）。 */
export function computeDailyXun(dayStem, xunIdx) {
  if (dayStem < 0 || dayStem >= 10 || xunIdx < 0 || xunIdx >= DEFAULT_DAILY_XUNS) return null;
  const w = wasmCore();
  const days = [];
  for (let i = 0; i < 10; i++) {
    let ord;
    if (w?.day_jiazi) {
      ord = w.day_jiazi(xunIdx, i);
      if (ord === INVALID_U32) return null;
    } else {
      ord = xunIdx * 10 + i;
    }
    const stem = ord % 10;
    const branch = ord % 12;
    const text = STEMS[stem] + BRANCHES[branch];
    const stemGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, stem)];
    const branchGodShort = TEN_GOD_SHORT[tenGodIndex(dayStem, hiddenStemsOf(branch)[0])];
    days.push({
      jiazi: ord,
      stem,
      branch,
      text,
      stemPhase: stemPhase(stem),
      branchPhase: branchPhase(branch),
      stemGodShort,
      branchGodShort,
      nayin: nayinName(stem, branch),
    });
  }
  return { index: xunIdx, label: XUN_LABELS[xunIdx], days };
}

export function stemsJoin(a, b) {
  if (a < 0 || b < 0 || a >= 10 || b >= 10) return false;
  const w = wasmCore();
  if (w?.stems_join) return !!w.stems_join(a, b);
  return Math.abs(a - b) === 5;
}

export function branchesJoin(a, b) {
  if (a < 0 || b < 0 || a >= 12 || b >= 12) return false;
  const w = wasmCore();
  if (w?.branches_join) return !!w.branches_join(a, b);
  return (a + b) % 12 === 1;
}

export function branchesClash(a, b) {
  if (a < 0 || b < 0 || a >= 12 || b >= 12) return false;
  const w = wasmCore();
  if (w?.branches_clash) return !!w.branches_clash(a, b);
  return Math.abs(a - b) === 6;
}

export function branchesPunish(a, b) {
  if (a < 0 || b < 0 || a >= 12 || b >= 12) return false;
  const w = wasmCore();
  if (w?.branches_punish) return !!w.branches_punish(a, b);
  const lo = Math.min(a, b), hi = Math.max(a, b);
  if ((lo === 0 && hi === 3)
    || (lo === 2 && hi === 5) || (lo === 5 && hi === 8) || (lo === 2 && hi === 8)
    || (lo === 1 && hi === 10) || (lo === 7 && hi === 10) || (lo === 1 && hi === 7)) return true;
  return lo === hi && (lo === 4 || lo === 6 || lo === 9 || lo === 11);
}

export function branchesHarm(a, b) {
  if (a < 0 || b < 0 || a >= 12 || b >= 12) return false;
  const w = wasmCore();
  if (w?.branches_harm) return !!w.branches_harm(a, b);
  return (a + b) % 12 === 7;
}

/** 从焦点字 a 看另一字 b 的生克与干支关系。 */
export function relatePair(a, b) {
  const pa = phaseOf(a);
  const pb = phaseOf(b);
  const rel = phaseRelation(pa, pb);
  const sameKind = a.kind === b.kind;
  const join = sameKind && (a.kind === 'stem' ? stemsJoin(a.i, b.i) : branchesJoin(a.i, b.i));
  const clash = sameKind && a.kind === 'branch' && branchesClash(a.i, b.i);
  const punish = sameKind && a.kind === 'branch' && branchesPunish(a.i, b.i);
  const harm = sameKind && a.kind === 'branch' && branchesHarm(a.i, b.i);
  return { relation: rel, join, clash, punish, harm };
}

function pillarRole(pillar, idx) {
  if (pillar.role) return pillar.role;
  if (idx < 4) return 'natal';
  return ['luck', 'annual', 'month', 'day'][idx - 4] || 'day';
}

function pillarName(pillar, idx) {
  if (pillar.name) return pillar.name;
  return PILLAR_NAMES[idx] || ({ luck: '运', annual: '岁', month: '流月', day: '流日' })[pillarRole(pillar, idx)] || '运';
}

function transitFlags(pillars, mask) {
  let fromLuck = false;
  let fromAnnual = false;
  let fromMonth = false;
  let fromDay = false;
  for (let p = 0; p < pillars.length; p++) {
    const bits = (1 << (p * 2)) | (1 << (p * 2 + 1));
    if ((mask & bits) === 0) continue;
    const role = pillarRole(pillars[p], p);
    if (role === 'luck') fromLuck = true;
    else if (role === 'annual') fromAnnual = true;
    else if (role === 'month') fromMonth = true;
    else if (role === 'day') fromDay = true;
  }
  return { fromLuck, fromAnnual, fromMonth, fromDay };
}

/** 计算给定若干柱（4 柱原局，或 5–8 柱含大运/流年/流月/流日）的全部刑冲合会关系。 */
export function computeTies(pillars) {
  const stems = pillars.map((p) => p.stem);
  const branches = pillars.map((p) => p.branch);
  const n = pillars.length;
  const found = [];

  const merge = (kind, label, mask, detail) => {
    const flags = transitFlags(pillars, mask);
    const prev = found.find((t) => t.label === label);
    if (prev) {
      prev.mask |= mask;
      prev.fromLuck = prev.fromLuck || flags.fromLuck;
      prev.fromAnnual = prev.fromAnnual || flags.fromAnnual;
      prev.fromMonth = prev.fromMonth || flags.fromMonth;
      prev.fromDay = prev.fromDay || flags.fromDay;
    } else {
      found.push({ kind, label, mask, detail, ...flags });
    }
  };

  // 天干五合
  for (let i = 0; i < n; i++) {
    for (let j = i + 1; j < n; j++) {
      if (stemsJoin(stems[i], stems[j])) {
        const lo = Math.min(stems[i], stems[j]), hi = Math.max(stems[i], stems[j]);
        const label = `${STEMS[lo]}${STEMS[hi]}合${STEM_JOIN_RESULT[lo]}`;
        merge('join', label, (1 << (i * 2)) | (1 << (j * 2)), `${STEMS[lo]}${STEMS[hi]}天干五合，化气属${STEM_JOIN_RESULT[lo]}。`);
      }
    }
  }

  // 地支三会方
  for (let q = 0; q < 4; q++) {
    let mask = 0, seen = 0, count = 0;
    for (let i = 0; i < n; i++) {
      if (Math.floor(((branches[i] + 10) % 12) / 3) === q) {
        mask |= 1 << (i * 2 + 1);
        if (!(seen & (1 << branches[i]))) { seen |= 1 << branches[i]; count++; }
      }
    }
    if (count === 3) merge('join', SEASON_LABEL[q], mask, `${SEASON_LABEL[q]}，一方专旺之气。`);
  }

  // 地支三合 / 半合
  for (let g = 0; g < 4; g++) {
    const grp = TRINE_GROUPS[g];
    let mask = 0, seen = 0, count = 0, hasCenter = false;
    for (let i = 0; i < n; i++) {
      const b = branches[i];
      if (b === grp[0] || b === grp[1] || b === grp[2]) {
        mask |= 1 << (i * 2 + 1);
        if (!(seen & (1 << b))) { seen |= 1 << b; count++; }
        if (b === grp[1]) hasCenter = true;
      }
    }
    if (count === 3) {
      const label = `${BRANCHES[grp[0]]}${BRANCHES[grp[1]]}${BRANCHES[grp[2]]}合${TRINE_PHASE[g]}`;
      merge('join', label, mask, `${label}，长生、帝旺、墓库三合聚气。`);
    } else if (count === 2 && hasCenter) {
      const first = (seen & (1 << grp[0])) ? grp[0] : grp[1];
      const second = (seen & (1 << grp[0])) ? grp[1] : grp[2];
      const label = `${BRANCHES[first]}${BRANCHES[second]}半合`;
      merge('join', label, mask, `${BRANCHES[first]}${BRANCHES[second]}半合${TRINE_PHASE[g]}局。`);
    }
  }

  // 地支六合
  for (let i = 0; i < n; i++) {
    for (let j = i + 1; j < n; j++) {
      if (branchesJoin(branches[i], branches[j])) {
        const lo = Math.min(branches[i], branches[j]), hi = Math.max(branches[i], branches[j]);
        merge('join', `${BRANCHES[lo]}${BRANCHES[hi]}合`, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1)), `${BRANCHES[lo]}${BRANCHES[hi]}地支六合。`);
      }
    }
  }

  // 地支六冲
  for (let i = 0; i < n; i++) {
    for (let j = i + 1; j < n; j++) {
      if (branchesClash(branches[i], branches[j])) {
        const lo = Math.min(branches[i], branches[j]), hi = Math.max(branches[i], branches[j]);
        merge('clash', `${BRANCHES[lo]}${BRANCHES[hi]}冲`, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1)), `${BRANCHES[lo]}${BRANCHES[hi]}地支六冲，方位对冲。`);
      }
    }
  }

  // 地支相刑（含三刑合并与自刑）
  for (let i = 0; i < n; i++) {
    for (let j = i + 1; j < n; j++) {
      if (branchesPunish(branches[i], branches[j])) {
        const lo = Math.min(branches[i], branches[j]), hi = Math.max(branches[i], branches[j]);
        const mask = (1 << (i * 2 + 1)) | (1 << (j * 2 + 1));
        if (lo === hi) merge('punish', `${BRANCHES[lo]}${BRANCHES[lo]}自刑`, mask, `${BRANCHES[lo]}${BRANCHES[lo]}地支自刑。`);
        else merge('punish', `${BRANCHES[lo]}${BRANCHES[hi]}刑`, mask, `${BRANCHES[lo]}${BRANCHES[hi]}地支相刑。`);
      }
    }
  }
  for (const three of ['寅巳申', '丑未戌']) {
    let pairCount = 0, unionMask = 0;
    for (const t of found) {
      if (t.label.length === 3 && t.label[2] === '刑' && three.includes(t.label[0]) && three.includes(t.label[1])) {
        pairCount++;
        unionMask |= t.mask;
      }
    }
    if (pairCount < 3) continue;
    for (let i = found.length - 1; i >= 0; i--) {
      const lb = found[i].label;
      if (lb.length === 3 && lb[2] === '刑' && three.includes(lb[0]) && three.includes(lb[1])) found.splice(i, 1);
    }
    const flags = transitFlags(pillars, unionMask);
    found.push({ kind: 'punish', label: `${three}三刑`, mask: unionMask, detail: `${three}三刑俱全。`, ...flags });
  }

  // 地支六害
  for (let i = 0; i < n; i++) {
    for (let j = i + 1; j < n; j++) {
      if (branchesHarm(branches[i], branches[j])) {
        const lo = Math.min(branches[i], branches[j]), hi = Math.max(branches[i], branches[j]);
        merge('harm', `${BRANCHES[lo]}${BRANCHES[hi]}害`, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1)), `${BRANCHES[lo]}${BRANCHES[hi]}地支六害。`);
      }
    }
  }

  return found;
}

/** 构造焦点字（0..11）的易读说明：五行、十神/藏干、与其他字的合冲刑害。 */
export function describeFocus(pillars, focusIdx, ties) {
  const pIdx = Math.floor(focusIdx / 2);
  const isStem = focusIdx % 2 === 0;
  const pillar = pillars[pIdx];
  const dayStem = pillars[2].stem;
  const g = isStem ? { kind: 'stem', i: pillar.stem } : { kind: 'branch', i: pillar.branch };
  const ch = isStem ? STEMS[g.i] : BRANCHES[g.i];
  const phase = PHASES[phaseOf(g)];
  const place = `${pillarName(pillar, pIdx)}${isStem ? '干' : '支'}`;
  const isDayMaster = focusIdx === 4;

  const headParts = [`${place}${ch}属${phase}`];
  if (isDayMaster) {
    const ny = nayinName(pillar.stem, pillar.branch);
    headParts.push(ny ? `为日主（日柱纳音${ny}）` : '为日主');
  } else if (isStem) {
    headParts.push(`对日主为${TEN_GODS[tenGodIndex(dayStem, g.i)]}`);
  } else {
    const hs = hiddenStemsOf(g.i).map((s) => `${STEMS[s]}（${TEN_GODS[tenGodIndex(dayStem, s)]}）`);
    headParts.push(`藏${hs.join('、')}`);
  }

  const bit = 1 << focusIdx;
  const relevantTies = ties.filter((t) => (t.mask & bit) !== 0).map((t) => t.label);
  if (relevantTies.length) {
    return `${headParts.join('，')}。牵涉：${relevantTies.join('、')}。`;
  }

  // 无刑冲合会时简述生克重心
  const groups = [[], [], [], [], []];
  for (let i = 0; i < pillars.length * 2; i++) {
    if (i === focusIdx) continue;
    const op = pillars[Math.floor(i / 2)];
    const og = i % 2 === 0 ? { kind: 'stem', i: op.stem } : { kind: 'branch', i: op.branch };
    const r = relatePair(g, og);
    const oc = og.kind === 'stem' ? STEMS[og.i] : BRANCHES[og.i];
    if (!groups[r.relation].includes(oc)) groups[r.relation].push(oc);
  }
  const relParts = [4, 0, 1, 2, 3]
    .filter((k) => groups[k].length)
    .map((k) => `${TIES_REL[k]}：${groups[k].join('、')}`);
  return `${headParts.join('，')}。${relParts.join('；')}。`;
}

/** 构造某条刑冲合会关系签被选中时的解读，明确指出涉及哪几柱。 */
export function describeTie(pillars, tie) {
  const spots = [];
  for (let i = 0; i < pillars.length * 2; i++) {
    if (!(tie.mask & (1 << i))) continue;
    const pIdx = Math.floor(i / 2);
    const isStem = i % 2 === 0;
    const p = pillars[pIdx];
    const ch = isStem ? STEMS[p.stem] : BRANCHES[p.branch];
    spots.push(`${pillarName(p, pIdx)}${isStem ? '干' : '支'}${ch}`);
  }
  const transitCount = Number(Boolean(tie.fromLuck)) + Number(Boolean(tie.fromAnnual)) + Number(Boolean(tie.fromMonth)) + Number(Boolean(tie.fromDay));
  const transitNote = transitCount >= 2
    ? '（岁运并动）'
    : tie.fromDay
      ? '（流日引动）'
      : tie.fromMonth
        ? '（流月引动）'
        : tie.fromAnnual
          ? '（流年引动）'
          : tie.fromLuck
            ? '（岁运引动）'
            : '';
  return `${tie.label}${transitNote}：${spots.join('与')}。${tie.detail}`;
}
