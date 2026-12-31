// 八字命例交互排盘（素版公共组件）。
// 原局四柱框内定盘，支持自动大运（性别未注明时男女并排）、代码实时推算流年/流月（五虎遁）/流日（六旬）、
// 跨十年选流年时大运自动修正、四至八柱同排 FLIP 动效、刑冲合会关系签聚焦、素盘切换、多造合排切换与正文命例锚点联动。
import {
  STEMS,
  BRANCHES,
  TIES_REL,
  TEN_GODS,
  TEN_GOD_SHORT,
  DEFAULT_ANNUAL_DECADES,
  DEFAULT_DAILY_XUNS,
  parseGlyph,
  stemPhase,
  branchPhase,
  tenGodIndex,
  hiddenStemsOf,
  nayinName,
  computeLuck,
  computeAnnualDecade,
  computeMonthly,
  computeDailyXun,
  relatePair,
  computeTies,
  describeFocus,
  describeTie,
} from './case-core.js';

const EASE = 'cubic-bezier(0.2, 0.8, 0.2, 1)';
const NATAL_NAMES = ['年', '月', '日', '时'];
const reducedMotion = () => typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;

function snapPositions(els) {
  return els.map((e) => {
    const r = e.getBoundingClientRect();
    return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
  });
}

function glide(els, before, duration = 260) {
  if (reducedMotion() || !els.length) return;
  for (let i = 0; i < els.length; i++) {
    const el = els[i];
    if (typeof el.animate !== 'function') continue;
    el.getAnimations?.().forEach((a) => a.cancel());
    const r = el.getBoundingClientRect();
    const dx = before[i].x - (r.left + r.width / 2);
    const dy = before[i].y - (r.top + r.height / 2);
    if (Math.abs(dx) + Math.abs(dy) > 0.5) {
      el.animate(
        [{ transform: `translate(${dx}px, ${dy}px)` }, { transform: 'none' }],
        { duration, easing: EASE },
      );
    }
  }
}

function flyIn(el, srcPos) {
  if (!el || !srcPos || reducedMotion() || typeof el.animate !== 'function') return;
  el.getAnimations?.().forEach((a) => a.cancel());
  const r = el.getBoundingClientRect();
  const dx = srcPos.x - (r.left + r.width / 2);
  const dy = srcPos.y - (r.top + r.height / 2);
  el.animate(
    [{ opacity: 0.25, transform: `translate(${dx}px, ${dy}px) scale(0.86)` }, { opacity: 1, transform: 'none' }],
    { duration: 300, easing: EASE },
  );
}

function setGlyphVisual(btn, char, phase, subText) {
  let glyph = btn.querySelector('.glyph');
  if (!glyph) {
    glyph = document.createElement('span');
    glyph.className = 'glyph';
    btn.prepend(glyph);
  }
  glyph.textContent = char;
  for (let p = 0; p < 5; p++) glyph.classList.toggle(`wx-${p}`, p === phase);

  let sub = btn.querySelector('i');
  if (!sub) {
    sub = document.createElement('i');
    btn.append(sub);
  }
  sub.textContent = subText;
}

function fillHiddenStems(el, branch, dayStem) {
  if (!el) return;
  el.replaceChildren();
  for (const s of hiddenStemsOf(branch)) {
    const item = document.createElement('span');
    item.className = 'cg';
    const b = document.createElement('b');
    b.className = `wx-${stemPhase(s)}`;
    b.textContent = STEMS[s];
    const em = document.createElement('em');
    em.textContent = TEN_GOD_SHORT[tenGodIndex(dayStem, s)];
    item.append(b, em);
    el.append(item);
  }
}

function makeLuckButton(step, trackKind, stepIdx) {
  const btn = document.createElement('button');
  btn.type = 'button';
  btn.setAttribute('aria-pressed', 'false');
  btn.dataset.luck = step.text;
  btn.dataset.track = trackKind;
  btn.dataset.step = String(stepIdx);
  const gz = document.createElement('span');
  gz.className = 'luck-gz';
  const sp = document.createElement('span');
  sp.className = `wx-${step.stemPhase}`;
  sp.textContent = STEMS[step.stem];
  const bp = document.createElement('span');
  bp.className = `wx-${step.branchPhase}`;
  bp.textContent = BRANCHES[step.branch];
  gz.append(sp, bp);
  btn.append(gz);
  if (step.stemGodShort) {
    const god = document.createElement('small');
    god.className = 'luck-god';
    god.textContent = `${step.stemGodShort}${step.branchGodShort}`;
    btn.append(god);
  }
  return btn;
}

function makeAnnualButton(y, isSelected) {
  const btn = document.createElement('button');
  btn.type = 'button';
  btn.setAttribute('aria-pressed', String(isSelected));
  btn.dataset.annual = y.text;
  btn.dataset.age = String(y.age);
  const gz = document.createElement('span');
  gz.className = 'luck-gz';
  const sp = document.createElement('span');
  sp.className = `wx-${y.stemPhase}`;
  sp.textContent = STEMS[y.stem];
  const bp = document.createElement('span');
  bp.className = `wx-${y.branchPhase}`;
  bp.textContent = BRANCHES[y.branch];
  gz.append(sp, bp);
  const god = document.createElement('small');
  god.className = 'luck-god';
  god.textContent = `${y.stemGodShort}${y.branchGodShort}`;
  const age = document.createElement('small');
  age.className = 'annual-age';
  age.textContent = `${y.age}岁`;
  btn.append(gz, god, age);
  return btn;
}

function makeMonthButton(m, isSelected) {
  const btn = document.createElement('button');
  btn.type = 'button';
  btn.setAttribute('aria-pressed', String(isSelected));
  btn.dataset.month = m.text;
  btn.dataset.monthIdx = String(m.index);
  btn.dataset.monthLabel = m.label;
  const gz = document.createElement('span');
  gz.className = 'luck-gz';
  const sp = document.createElement('span');
  sp.className = `wx-${m.stemPhase}`;
  sp.textContent = STEMS[m.stem];
  const bp = document.createElement('span');
  bp.className = `wx-${m.branchPhase}`;
  bp.textContent = BRANCHES[m.branch];
  gz.append(sp, bp);
  const god = document.createElement('small');
  god.className = 'luck-god';
  god.textContent = `${m.stemGodShort}${m.branchGodShort}`;
  const lbl = document.createElement('small');
  lbl.className = 'annual-age';
  lbl.textContent = m.label;
  btn.append(gz, god, lbl);
  return btn;
}

function makeDayButton(d, isSelected) {
  const btn = document.createElement('button');
  btn.type = 'button';
  btn.setAttribute('aria-pressed', String(isSelected));
  btn.dataset.day = d.text;
  btn.dataset.jiazi = String(d.jiazi);
  const gz = document.createElement('span');
  gz.className = 'luck-gz';
  const sp = document.createElement('span');
  sp.className = `wx-${d.stemPhase}`;
  sp.textContent = STEMS[d.stem];
  const bp = document.createElement('span');
  bp.className = `wx-${d.branchPhase}`;
  bp.textContent = BRANCHES[d.branch];
  gz.append(sp, bp);
  const god = document.createElement('small');
  god.className = 'luck-god';
  god.textContent = `${d.stemGodShort}${d.branchGodShort}`;
  const seq = document.createElement('small');
  seq.className = 'annual-age';
  seq.textContent = `${d.jiazi + 1}`;
  btn.append(gz, god, seq);
  return btn;
}

export function bindCase(el) {
  if (!el || el.dataset.caseBound === '1') return;
  el.dataset.caseBound = '1';

  const natalWrap = el.querySelector('.case-natal');
  const luckCol = el.querySelector('.pillar.added[data-slot="luck"]') || el.querySelector('.pillar.added');
  const annualCol = el.querySelector('.pillar.added[data-slot="annual"]');
  const monthCol = el.querySelector('.pillar.added[data-slot="month"]');
  const dayCol = el.querySelector('.pillar.added[data-slot="day"]');
  const natalPillarsEl = [...el.querySelectorAll('.case-natal .pillar')];
  const natalButtons = [...el.querySelectorAll('.case-natal .pillar button[data-kind]')];
  const luckColButtons = luckCol ? [...luckCol.querySelectorAll('button[data-kind]')] : [];
  const annualColButtons = annualCol ? [...annualCol.querySelectorAll('button[data-kind]')] : [];
  const monthColButtons = monthCol ? [...monthCol.querySelectorAll('button[data-kind]')] : [];
  const dayColButtons = dayCol ? [...dayCol.querySelectorAll('button[data-kind]')] : [];
  const allPillarButtons = [...natalButtons, ...luckColButtons, ...annualColButtons, ...monthColButtons, ...dayColButtons];
  const tiesWrap = el.querySelector('.case-ties');
  const luckGroup = el.querySelector('.luck-group');
  const annualWrap = el.querySelector('.annual');
  const annualRangeEl = annualWrap?.querySelector('.annual-range');
  const annualTrackEl = annualWrap?.querySelector('.annual-track');
  const annualStepBtns = annualWrap ? [...annualWrap.querySelectorAll('.annual-step')] : [];
  const monthlyWrap = el.querySelector('.monthly');
  const monthlyTrackEl = monthlyWrap?.querySelector('.monthly-track');
  const dailyWrap = el.querySelector('.daily');
  const dailyRangeEl = dailyWrap?.querySelector('.daily-range');
  const dailyTrackEl = dailyWrap?.querySelector('.daily-track');
  const dailyStepBtns = dailyWrap ? [...dailyWrap.querySelectorAll('.daily-step')] : [];
  const statusEl = el.querySelector('.status');
  const pureBtn = el.querySelector('.case-pure-btn');
  const furtherLink = el.querySelector('.further a');
  const switcherBtns = [...el.querySelectorAll('.case-sw-btn')];

  if (natalButtons.length < 8) return;

  let entries = null;
  if (el.dataset.cases) {
    try {
      const parsed = JSON.parse(el.dataset.cases);
      if (Array.isArray(parsed) && parsed.length > 1) entries = parsed;
    } catch { }
  }

  const glyphOfBtn = (btn) => {
    const gEl = btn.querySelector('.glyph');
    const raw = (gEl ? gEl.textContent : btn.firstChild?.data || '').trim();
    return parseGlyph(raw[0] || '', btn.dataset.kind);
  };

  let natalPillars = [];
  let dayStem = 0;
  let activeLuck = null;   // { stem, branch, text, track, step } | null
  let preferredTrack = null; // 用户明确选过的大运轨道（超出原书大运步数暂停显示后再翻回可自动恢复）
  let activeAnnual = null; // { stem, branch, text, age } | null
  let activeMonth = null;  // { stem, branch, text, index, label } | null
  let activeDay = null;    // { stem, branch, text, jiazi } | null
  let currentDecade = 0;
  let currentXun = 0;
  let activeEntryIdx = 0;
  let focusBtn = natalButtons[4];
  let activeTieLabel = null;

  function readNatalFromDom() {
    const odd = natalButtons.findIndex((b) => glyphOfBtn(b).i < 0);
    if (odd >= 0) {
      const base = odd - (odd % 2);
      const pair = [natalButtons[base], natalButtons[base + 1]]
        .map((b) => (b.querySelector('.glyph')?.textContent || b.firstChild?.data || '').trim())
        .join('');
      if (statusEl) statusEl.textContent = `底本这里印作「${pair}」，不成干支，所以不排关系。`;
      return false;
    }
    natalPillars = [];
    for (let i = 0; i < 4; i++) {
      natalPillars.push({
        stem: glyphOfBtn(natalButtons[i * 2]).i,
        branch: glyphOfBtn(natalButtons[i * 2 + 1]).i,
        role: 'natal',
        name: NATAL_NAMES[i],
      });
    }
    dayStem = natalPillars[2].stem;
    return true;
  }

  if (!readNatalFromDom()) return;

  const activePillars = () => {
    const list = [...natalPillars];
    if (activeLuck) list.push({ stem: activeLuck.stem, branch: activeLuck.branch, role: 'luck', name: '运' });
    if (activeAnnual) list.push({ stem: activeAnnual.stem, branch: activeAnnual.branch, role: 'annual', name: '岁' });
    if (activeMonth) list.push({ stem: activeMonth.stem, branch: activeMonth.branch, role: 'month', name: '流月' });
    if (activeDay) list.push({ stem: activeDay.stem, branch: activeDay.branch, role: 'day', name: '流日' });
    return list;
  };

  const visibleButtons = () => {
    const list = [...natalButtons];
    if (activeLuck && luckColButtons.length === 2) list.push(...luckColButtons);
    if (activeAnnual && annualColButtons.length === 2) list.push(...annualColButtons);
    if (activeMonth && monthColButtons.length === 2) list.push(...monthColButtons);
    if (activeDay && dayColButtons.length === 2) list.push(...dayColButtons);
    return list;
  };

  function syncTransitClasses() {
    const count = Number(Boolean(activeLuck)) + Number(Boolean(activeAnnual)) + Number(Boolean(activeMonth)) + Number(Boolean(activeDay));
    el.classList.toggle('has-luck-col', Boolean(activeLuck));
    el.classList.toggle('has-annual-col', Boolean(activeAnnual));
    el.classList.toggle('has-month-col', Boolean(activeMonth));
    el.classList.toggle('has-day-col', Boolean(activeDay));
    el.classList.toggle('has-both-transits', count >= 2);
    el.classList.toggle('has-many-transits', count >= 3);
  }

  function renderTies(pillars, ties) {
    if (!tiesWrap) return;
    tiesWrap.replaceChildren();
    if (!ties.length) {
      tiesWrap.hidden = true;
      return;
    }
    tiesWrap.hidden = false;
    for (const tie of ties) {
      const btn = document.createElement('button');
      btn.type = 'button';
      const transitCount = Number(Boolean(tie.fromLuck)) + Number(Boolean(tie.fromAnnual)) + Number(Boolean(tie.fromMonth)) + Number(Boolean(tie.fromDay));
      const isTransit = transitCount > 0;
      btn.className = `tie-chip tie-${tie.kind}${isTransit ? ' is-luck' : ''}`;
      btn.setAttribute('aria-pressed', String(activeTieLabel === tie.label));
      btn.textContent = tie.label;
      if (isTransit) {
        const tag = document.createElement('span');
        tag.className = 'tie-luck-mark';
        if (transitCount >= 2) {
          tag.textContent = '岁运';
          tag.classList.add('is-both');
        } else if (tie.fromDay) {
          tag.textContent = '日';
          tag.classList.add('is-day');
        } else if (tie.fromMonth) {
          tag.textContent = '月';
          tag.classList.add('is-month');
        } else if (tie.fromAnnual) {
          tag.textContent = '岁';
          tag.classList.add('is-annual');
        } else {
          tag.textContent = '运';
        }
        btn.append(tag);
      }
      btn.addEventListener('click', () => {
        activeTieLabel = activeTieLabel === tie.label ? null : tie.label;
        render();
      });
      tiesWrap.append(btn);
    }
  }

  function render() {
    const pillars = activePillars();
    const ties = computeTies(pillars);
    const activeTie = activeTieLabel ? ties.find((t) => t.label === activeTieLabel) || null : null;
    if (!activeTie) activeTieLabel = null;

    const btns = visibleButtons();
    let focusIdx = btns.indexOf(focusBtn);
    if (focusIdx < 0) {
      focusBtn = natalButtons[4];
      focusIdx = 4;
    }

    const focalPillar = pillars[Math.floor(focusIdx / 2)];
    const focalGlyph = focusIdx % 2 === 0
      ? { kind: 'stem', i: focalPillar.stem }
      : { kind: 'branch', i: focalPillar.branch };
    const isDayFocus = focusIdx === 4;

    let litMask = activeTie ? activeTie.mask : 0;
    if (!activeTie && !isDayFocus) {
      litMask = 1 << focusIdx;
      for (const t of ties) {
        if (t.mask & (1 << focusIdx)) litMask |= t.mask;
      }
      if (litMask === (1 << focusIdx)) litMask = 0;
    }

    el.classList.toggle('is-lit', litMask !== 0);

    for (let i = 0; i < btns.length; i++) {
      const btn = btns[i];
      const pIdx = Math.floor(i / 2);
      const isStem = i % 2 === 0;
      const p = pillars[pIdx];
      const g = isStem ? { kind: 'stem', i: p.stem } : { kind: 'branch', i: p.branch };
      const own = !activeTie && i === focusIdx;
      const rel = relatePair(focalGlyph, g);

      btn.setAttribute('aria-pressed', String(own));
      const inTie = Boolean(litMask & (1 << i));
      btn.classList.toggle('is-hit', inTie);

      const tiedWithFocus = !activeTie && !own && (rel.join || rel.clash || rel.punish || rel.harm);
      btn.classList.toggle('tied', tiedWithFocus);
      btn.classList.toggle('tied-clash', tiedWithFocus && (rel.clash || rel.punish || rel.harm));

      let label;
      if (activeTie || isDayFocus) {
        if (i === 4) {
          label = '日主';
        } else if (isStem) {
          label = TEN_GODS[tenGodIndex(dayStem, p.stem)];
        } else {
          const mainStem = hiddenStemsOf(p.branch)[0];
          label = TEN_GODS[tenGodIndex(dayStem, mainStem)];
        }
        if (!activeTie && isDayFocus && !own && isStem && rel.join) {
          label += ' · 合';
        }
      } else if (own) {
        label = '我';
      } else {
        const marks = [];
        if (rel.join) marks.push('合');
        if (rel.clash) marks.push('冲');
        if (rel.punish) marks.push('刑');
        if (rel.harm) marks.push('害');
        label = marks.length ? `${TIES_REL[rel.relation]} · ${marks.join('')}` : TIES_REL[rel.relation];
      }

      const sub = btn.querySelector('i');
      if (sub) sub.textContent = label;
    }

    renderTies(pillars, ties);

    if (statusEl) {
      statusEl.textContent = activeTie
        ? describeTie(pillars, activeTie)
        : describeFocus(pillars, focusIdx, ties);
    }
  }

  function renderAnnualDecade(decadeIdx) {
    if (!annualWrap || !annualTrackEl) return;
    currentDecade = Math.max(0, Math.min(DEFAULT_ANNUAL_DECADES - 1, decadeIdx));
    annualWrap.dataset.decade = String(currentDecade);
    const dec = computeAnnualDecade(natalPillars[0].stem, natalPillars[0].branch, dayStem, currentDecade);
    if (!dec) {
      annualWrap.hidden = true;
      return;
    }
    annualWrap.hidden = false;
    if (annualRangeEl) annualRangeEl.textContent = dec.label;
    for (const stepBtn of annualStepBtns) {
      const dir = Number(stepBtn.dataset.dir);
      stepBtn.disabled = dir < 0 ? currentDecade <= 0 : currentDecade >= DEFAULT_ANNUAL_DECADES - 1;
    }
    annualTrackEl.replaceChildren();
    for (const y of dec.years) {
      const selected = Boolean(activeAnnual && activeAnnual.age === y.age && activeAnnual.text === y.text);
      const btn = makeAnnualButton(y, selected);
      btn.addEventListener('click', () => selectAnnual(btn));
      annualTrackEl.append(btn);
    }
  }

  function allLuckButtons() {
    return [...el.querySelectorAll('.luck button[data-luck]')];
  }

  function fillTransitCol(col, title, s, b) {
    if (!col) return;
    const whenEl = col.querySelector('.when');
    if (whenEl) whenEl.textContent = title;
    const sBtn = col.querySelector('button[data-kind="stem"]');
    const bBtn = col.querySelector('button[data-kind="branch"]');
    const cgEl = col.querySelector('.canggan');
    const nyEl = col.querySelector('.nayin');
    if (sBtn) setGlyphVisual(sBtn, STEMS[s], stemPhase(s), TEN_GODS[tenGodIndex(dayStem, s)]);
    if (bBtn) setGlyphVisual(bBtn, BRANCHES[b], branchPhase(b), TEN_GODS[tenGodIndex(dayStem, hiddenStemsOf(b)[0])]);
    fillHiddenStems(cgEl, b, dayStem);
    if (nyEl) nyEl.textContent = nayinName(s, b);
    col.hidden = false;
  }

  function applyLuckButton(btn) {
    const raw = (btn.dataset.luck || btn.textContent || '').trim();
    const s = STEMS.indexOf(raw[0] || '');
    const b = BRANCHES.indexOf(raw[1] || '');
    if (s < 0 || b < 0) return false;
    for (const x of allLuckButtons()) x.setAttribute('aria-pressed', String(x === btn));
    const track = btn.dataset.track || 'book';
    const step = Number(btn.dataset.step);
    preferredTrack = track;
    activeLuck = { stem: s, branch: b, text: raw.slice(0, 2), track, step: Number.isFinite(step) ? step : -1 };
    const hasDual = el.querySelectorAll('.luck[data-track-kind="male"], .luck[data-track-kind="female"]').length >= 2;
    fillTransitCol(luckCol, hasDual ? (track === 'female' ? '女运' : '男运') : '运', s, b);
    return true;
  }

  function clearLuck(clearTrackPref) {
    for (const x of allLuckButtons()) x.setAttribute('aria-pressed', 'false');
    activeLuck = null;
    if (clearTrackPref) preferredTrack = null;
    if (luckCol) luckCol.hidden = true;
    if (luckColButtons.includes(focusBtn)) focusBtn = natalButtons[4];
  }

  function clearDay() {
    activeDay = null;
    if (dayCol) dayCol.hidden = true;
    if (dayColButtons.includes(focusBtn)) focusBtn = natalButtons[4];
    if (dailyTrackEl) {
      for (const x of dailyTrackEl.querySelectorAll('button[data-day]')) x.setAttribute('aria-pressed', 'false');
    }
  }

  function clearMonthAndDay() {
    activeMonth = null;
    if (monthCol) monthCol.hidden = true;
    if (monthColButtons.includes(focusBtn)) focusBtn = natalButtons[4];
    if (monthlyTrackEl) {
      for (const x of monthlyTrackEl.querySelectorAll('button[data-month]')) x.setAttribute('aria-pressed', 'false');
    }
    clearDay();
    if (dailyWrap) dailyWrap.hidden = true;
  }

  function renderMonthly(yearStem) {
    if (!monthlyWrap || !monthlyTrackEl) return;
    const months = computeMonthly(yearStem, dayStem);
    if (!months.length) {
      monthlyWrap.hidden = true;
      return;
    }
    monthlyWrap.hidden = false;
    monthlyTrackEl.replaceChildren();
    for (const m of months) {
      const selected = Boolean(activeMonth && activeMonth.index === m.index && activeMonth.text === m.text);
      const btn = makeMonthButton(m, selected);
      btn.addEventListener('click', () => selectMonth(btn));
      monthlyTrackEl.append(btn);
    }
  }

  function renderDailyXun(xunIdx) {
    if (!dailyWrap || !dailyTrackEl) return;
    currentXun = Math.max(0, Math.min(DEFAULT_DAILY_XUNS - 1, xunIdx));
    dailyWrap.dataset.xun = String(currentXun);
    const xun = computeDailyXun(dayStem, currentXun);
    if (!xun) {
      dailyWrap.hidden = true;
      return;
    }
    dailyWrap.hidden = false;
    if (dailyRangeEl) dailyRangeEl.textContent = xun.label;
    for (const stepBtn of dailyStepBtns) {
      const dir = Number(stepBtn.dataset.dir);
      stepBtn.disabled = dir < 0 ? currentXun <= 0 : currentXun >= DEFAULT_DAILY_XUNS - 1;
    }
    dailyTrackEl.replaceChildren();
    for (const d of xun.days) {
      const selected = Boolean(activeDay && activeDay.jiazi === d.jiazi);
      const btn = makeDayButton(d, selected);
      btn.addEventListener('click', () => selectDay(btn));
      dailyTrackEl.append(btn);
    }
  }

  function transitMovers(exclude) {
    const list = natalWrap ? [natalWrap] : [...natalPillarsEl];
    for (const col of [luckCol, annualCol, monthCol, dayCol]) {
      if (col && col !== exclude && !col.hidden) list.push(col);
    }
    return list;
  }

  function selectLuck(btn) {
    const opening = btn.getAttribute('aria-pressed') !== 'true';
    const movers = transitMovers(luckCol);
    const before = snapPositions(movers);
    const srcPos = opening ? snapPositions([btn])[0] : null;

    if (opening) {
      if (!applyLuckButton(btn)) return;
      const step = activeLuck.step;
      // 选第 k 步大运时自动把流年视图切到对应十年，若原已选的流年不属于该步大运则一并收起避免错配
      if (Number.isInteger(step) && step >= 0 && step < DEFAULT_ANNUAL_DECADES) {
        if (activeAnnual && Math.floor((activeAnnual.age - 1) / 10) !== step) {
          activeAnnual = null;
          if (annualCol) annualCol.hidden = true;
          if (annualColButtons.includes(focusBtn)) focusBtn = natalButtons[4];
          clearMonthAndDay();
          if (monthlyWrap) monthlyWrap.hidden = true;
        }
        renderAnnualDecade(step);
      }
    } else {
      clearLuck(true);
    }

    syncTransitClasses();
    render();
    glide(movers, before, 260);
    if (opening) flyIn(luckCol, srcPos);
  }

  function selectAnnual(btn) {
    const opening = btn.getAttribute('aria-pressed') !== 'true';
    const raw = (btn.dataset.annual || btn.textContent || '').trim();
    const age = Number(btn.dataset.age);
    const s = STEMS.indexOf(raw[0] || '');
    const b = BRANCHES.indexOf(raw[1] || '');
    if (opening && (s < 0 || b < 0)) return;

    const movers = transitMovers(annualCol);
    const before = snapPositions(movers);
    const srcPos = opening ? snapPositions([btn])[0] : null;

    if (annualTrackEl) {
      for (const x of annualTrackEl.querySelectorAll('button[data-annual]')) {
        x.setAttribute('aria-pressed', String(x === btn && opening));
      }
    }

    if (opening) {
      activeAnnual = { stem: s, branch: b, text: raw.slice(0, 2), age: Number.isFinite(age) ? age : 0 };
      fillTransitCol(annualCol, activeAnnual.age > 0 ? `岁 · ${activeAnnual.age}岁` : '岁', s, b);
      // 跨十年选流年时，若已选定大运（或记忆了轨道），大运自动修正为该流年所属步序；超出原书步数则撤去错配大运。
      const targetDecade = activeAnnual.age > 0 ? Math.floor((activeAnnual.age - 1) / 10) : currentDecade;
      const trackKind = activeLuck?.track || preferredTrack;
      if (trackKind) {
        const trackBtns = [...el.querySelectorAll(`.luck[data-track-kind="${trackKind}"] button[data-luck]`)];
        if (targetDecade >= 0 && targetDecade < trackBtns.length) {
          if (!activeLuck || activeLuck.step !== targetDecade || activeLuck.track !== trackKind) {
            applyLuckButton(trackBtns[targetDecade]);
          }
        } else {
          clearLuck(false);
        }
      }
      clearMonthAndDay();
      renderMonthly(s);
    } else {
      activeAnnual = null;
      if (annualCol) annualCol.hidden = true;
      if (annualColButtons.includes(focusBtn)) focusBtn = natalButtons[4];
      clearMonthAndDay();
      if (monthlyWrap) monthlyWrap.hidden = true;
    }

    syncTransitClasses();
    render();
    glide(movers, before, 260);
    if (opening) flyIn(annualCol, srcPos);
  }

  function selectMonth(btn) {
    const opening = btn.getAttribute('aria-pressed') !== 'true';
    const raw = (btn.dataset.month || btn.textContent || '').trim();
    const index = Number(btn.dataset.monthIdx);
    const label = btn.dataset.monthLabel || '';
    const s = STEMS.indexOf(raw[0] || '');
    const b = BRANCHES.indexOf(raw[1] || '');
    if (opening && (s < 0 || b < 0)) return;

    const movers = transitMovers(monthCol);
    const before = snapPositions(movers);
    const srcPos = opening ? snapPositions([btn])[0] : null;

    if (monthlyTrackEl) {
      for (const x of monthlyTrackEl.querySelectorAll('button[data-month]')) {
        x.setAttribute('aria-pressed', String(x === btn && opening));
      }
    }

    if (opening) {
      activeMonth = { stem: s, branch: b, text: raw.slice(0, 2), index: Number.isFinite(index) ? index : 0, label };
      fillTransitCol(monthCol, label ? `月 · ${label}` : '流月', s, b);
      clearDay();
      renderDailyXun(0);
    } else {
      clearMonthAndDay();
    }

    syncTransitClasses();
    render();
    glide(movers, before, 260);
    if (opening) flyIn(monthCol, srcPos);
  }

  function selectDay(btn) {
    const opening = btn.getAttribute('aria-pressed') !== 'true';
    const raw = (btn.dataset.day || btn.textContent || '').trim();
    const jiazi = Number(btn.dataset.jiazi);
    const s = STEMS.indexOf(raw[0] || '');
    const b = BRANCHES.indexOf(raw[1] || '');
    if (opening && (s < 0 || b < 0)) return;

    const movers = transitMovers(dayCol);
    const before = snapPositions(movers);
    const srcPos = opening ? snapPositions([btn])[0] : null;

    if (dailyTrackEl) {
      for (const x of dailyTrackEl.querySelectorAll('button[data-day]')) {
        x.setAttribute('aria-pressed', String(x === btn && opening));
      }
    }

    if (opening) {
      activeDay = { stem: s, branch: b, text: raw.slice(0, 2), jiazi: Number.isFinite(jiazi) ? jiazi : 0 };
      fillTransitCol(dayCol, '流日', s, b);
    } else {
      clearDay();
    }

    syncTransitClasses();
    render();
    glide(movers, before, 260);
    if (opening) flyIn(dayCol, srcPos);
  }

  function rebuildComputedLuck(gender) {
    if (!luckGroup) return;
    luckGroup.replaceChildren();
    const yStem = natalPillars[0].stem;
    const mStem = natalPillars[1].stem;
    const mBranch = natalPillars[1].branch;
    const yearYang = (yStem & 1) === 0;
    const specs = [];
    if (gender !== 2) specs.push({ title: '男命大运', dir: yearYang ? '顺行' : '逆行', kind: 'male', female: false });
    if (gender !== 1) specs.push({ title: '女命大运', dir: yearYang ? '逆行' : '顺行', kind: 'female', female: true });
    for (const sp of specs) {
      const steps = computeLuck(yStem, mStem, mBranch, dayStem, sp.female);
      if (!steps.length) continue;
      const row = document.createElement('div');
      row.className = 'luck';
      row.setAttribute('role', 'group');
      row.setAttribute('aria-label', sp.title);
      row.dataset.trackKind = sp.kind;
      const head = document.createElement('div');
      head.className = 'luck-head';
      const when = document.createElement('span');
      when.className = 'when';
      when.textContent = sp.title;
      const badge = document.createElement('span');
      badge.className = 'case-badge';
      badge.textContent = `推算 · ${sp.dir}`;
      head.append(when, badge);
      const track = document.createElement('div');
      track.className = 'luck-track';
      steps.forEach((step, idx) => {
        const b = makeLuckButton(step, sp.kind, idx);
        b.addEventListener('click', () => selectLuck(b));
        track.append(b);
      });
      row.append(head, track);
      luckGroup.append(row);
    }
  }

  function switchEntry(idx) {
    if (!entries || idx < 0 || idx >= entries.length) return;
    activeEntryIdx = idx;
    const entry = entries[idx];
    const pillars = entry.p;
    if (!Array.isArray(pillars) || pillars.length < 4) return;

    const nextNatal = [];
    for (let i = 0; i < 4; i++) {
      const s = STEMS.indexOf(pillars[i][0] || '');
      const b = BRANCHES.indexOf(pillars[i][1] || '');
      if (s < 0 || b < 0) return;
      nextNatal.push({ stem: s, branch: b, role: 'natal', name: NATAL_NAMES[i] });
    }

    natalPillars = nextNatal;
    dayStem = natalPillars[2].stem;
    activeLuck = null;
    preferredTrack = null;
    activeAnnual = null;
    activeMonth = null;
    activeDay = null;
    currentXun = 0;
    activeTieLabel = null;
    focusBtn = natalButtons[4];
    if (luckCol) luckCol.hidden = true;
    if (annualCol) annualCol.hidden = true;
    if (monthCol) monthCol.hidden = true;
    if (dayCol) dayCol.hidden = true;
    if (monthlyWrap) monthlyWrap.hidden = true;
    if (dailyWrap) dailyWrap.hidden = true;
    syncTransitClasses();

    for (let i = 0; i < 4; i++) {
      const col = natalPillarsEl[i];
      const p = natalPillars[i];
      const sBtn = natalButtons[i * 2];
      const bBtn = natalButtons[i * 2 + 1];
      const sGod = i === 2 ? '日主' : TEN_GODS[tenGodIndex(dayStem, p.stem)];
      const bGod = TEN_GODS[tenGodIndex(dayStem, hiddenStemsOf(p.branch)[0])];
      setGlyphVisual(sBtn, STEMS[p.stem], stemPhase(p.stem), sGod);
      setGlyphVisual(bBtn, BRANCHES[p.branch], branchPhase(p.branch), bGod);
      fillHiddenStems(col?.querySelector('.canggan'), p.branch, dayStem);
      const nyEl = col?.querySelector('.nayin');
      if (nyEl) nyEl.textContent = nayinName(p.stem, p.branch);
    }

    el.setAttribute('aria-label', `命例 ${pillars.join(' ')}`);
    el.dataset.gender = String(entry.g || 0);
    rebuildComputedLuck(entry.g || 0);
    renderAnnualDecade(0);

    if (furtherLink && entry.h) {
      furtherLink.href = entry.h;
      if (entry.ht) furtherLink.textContent = entry.ht;
    }

    for (const sw of switcherBtns) {
      const on = Number(sw.dataset.entryIdx) === idx;
      sw.setAttribute('aria-pressed', String(on));
      if (on && typeof sw.scrollIntoView === 'function') {
        sw.scrollIntoView({ behavior: reducedMotion() ? 'auto' : 'smooth', block: 'nearest', inline: 'nearest' });
      }
    }

    render();
  }

  function togglePure() {
    const pure = el.classList.toggle('is-pure');
    if (pureBtn) pureBtn.setAttribute('aria-pressed', String(pure));
  }

  for (const btn of allPillarButtons) {
    btn.disabled = false;
    btn.addEventListener('click', () => {
      activeTieLabel = null;
      focusBtn = btn;
      render();
    });
    btn.addEventListener('keydown', (e) => {
      const btns = visibleButtons();
      const i = btns.indexOf(btn);
      if (i < 0) return;
      const cols = Math.floor(btns.length / 2);
      const col = Math.floor(i / 2);
      const row = i % 2;
      let next = -1;
      if (e.key === 'ArrowRight') next = ((col + 1) % cols) * 2 + row;
      else if (e.key === 'ArrowLeft') next = ((col + cols - 1) % cols) * 2 + row;
      else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') next = col * 2 + (1 - row);
      else if (e.key === 'Escape') {
        activeTieLabel = null;
        focusBtn = natalButtons[4];
        render();
        natalButtons[4].focus({ preventScroll: true });
        return;
      }
      if (next >= 0 && next < btns.length) {
        e.preventDefault();
        activeTieLabel = null;
        focusBtn = btns[next];
        render();
        btns[next].focus({ preventScroll: true });
      }
    });
  }

  for (const btn of allLuckButtons()) {
    btn.disabled = false;
    btn.addEventListener('click', () => selectLuck(btn));
  }

  for (const stepBtn of annualStepBtns) {
    stepBtn.disabled = Number(stepBtn.dataset.dir) < 0;
    stepBtn.addEventListener('click', () => {
      const dir = Number(stepBtn.dataset.dir);
      renderAnnualDecade(currentDecade + dir);
    });
  }

  for (const stepBtn of dailyStepBtns) {
    stepBtn.disabled = Number(stepBtn.dataset.dir) < 0;
    stepBtn.addEventListener('click', () => {
      const dir = Number(stepBtn.dataset.dir);
      renderDailyXun(currentXun + dir);
    });
  }

  if (annualTrackEl) {
    for (const btn of annualTrackEl.querySelectorAll('button[data-annual]')) {
      btn.disabled = false;
      btn.addEventListener('click', () => selectAnnual(btn));
    }
  }

  for (const sw of switcherBtns) {
    sw.addEventListener('click', () => {
      const idx = Number(sw.dataset.entryIdx);
      if (Number.isInteger(idx) && idx !== activeEntryIdx) switchEntry(idx);
    });
  }

  if (pureBtn) {
    pureBtn.hidden = false;
    pureBtn.addEventListener('click', togglePure);
  }

  el.addEventListener('dblclick', (e) => {
    if (e.target.closest('button, a')) return;
    togglePure();
  });

  el.__switchCaseEntry = switchEntry;
  el.__activeCaseEntry = () => activeEntryIdx;
  render();
}

function bindCaseRefLinks() {
  if (typeof document === 'undefined' || document.__subanCaseRefBound) return;
  document.__subanCaseRefBound = true;
  document.addEventListener('click', (e) => {
    const link = e.target.closest?.('a.case-ref[data-case-target]');
    if (!link) return;
    if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    const targetId = link.dataset.caseTarget;
    const target = targetId ? document.getElementById(targetId) : null;
    if (!target) return;
    e.preventDefault();
    if (link.closest('.ann-pop')) window.__dengxiaAnnotations?.closePop?.();
    const idx = Number(link.dataset.caseIdx);
    if (Number.isInteger(idx) && typeof target.__switchCaseEntry === 'function') {
      target.__switchCaseEntry(idx);
    }
    if (window.__dengxiaPager?.on?.()) {
      window.__dengxiaPager.show(target, { instant: reducedMotion() });
    } else {
      const rect = target.getBoundingClientRect();
      const inView = rect.top >= 48 && rect.bottom <= window.innerHeight - 24;
      if (!inView) {
        target.scrollIntoView({ behavior: reducedMotion() ? 'auto' : 'smooth', block: 'nearest' });
      }
    }
    target.classList.remove('insert-flash');
    void target.offsetWidth;
    target.classList.add('insert-flash');
    setTimeout(() => target.classList.remove('insert-flash'), 1200);
  });
}

export function mountAllCases(root = document) {
  for (const el of root.querySelectorAll('.case')) bindCase(el);
}

if (typeof document !== 'undefined') {
  bindCaseRefLinks();
  mountAllCases(document);
  document.addEventListener('dengxia:mount', ({ target }) => {
    if (target instanceof Element && target.matches('.case')) bindCase(target);
  });
}
