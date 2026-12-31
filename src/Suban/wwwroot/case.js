// 八字命例交互排盘（素版公共组件）。
// 原局四柱框内定盘，选大运后 FLIP 平滑并入右侧同排；支持任选干支切换视角、
// 点击刑冲合会关系签聚焦参与字、素盘切换与键盘四向漫游。
import {
  STEMS,
  BRANCHES,
  TIES_REL,
  TEN_GODS,
  TEN_GOD_SHORT,
  parseGlyph,
  stemPhase,
  branchPhase,
  tenGodIndex,
  hiddenStemsOf,
  nayinName,
  relatePair,
  computeTies,
  describeFocus,
  describeTie,
} from './case-core.js';

const EASE = 'cubic-bezier(0.2, 0.8, 0.2, 1)';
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

export function bindCase(el) {
  if (!el || el.dataset.caseBound === '1') return;
  el.dataset.caseBound = '1';

  const natalWrap = el.querySelector('.case-natal');
  const added = el.querySelector('.pillar.added');
  const natalPillarsEl = [...el.querySelectorAll('.case-natal .pillar')];
  const allButtons = [...el.querySelectorAll('.pillar button[data-kind]')];
  const luckButtons = [...el.querySelectorAll('.luck button')];
  const tiesWrap = el.querySelector('.case-ties');
  const statusEl = el.querySelector('.status');
  const pureBtn = el.querySelector('.case-pure-btn');

  if (allButtons.length < 8) return;

  const glyphOfBtn = (btn) => {
    const gEl = btn.querySelector('.glyph');
    const raw = (gEl ? gEl.textContent : btn.firstChild?.data || '').trim();
    return parseGlyph(raw[0] || '', btn.dataset.kind);
  };

  // 底本刻错不成干支的，保留原样说明，不强排关系
  const odd = allButtons.slice(0, 8).findIndex((b) => glyphOfBtn(b).i < 0);
  if (odd >= 0) {
    const base = odd - (odd % 2);
    const pair = [allButtons[base], allButtons[base + 1]]
      .map((b) => (b.querySelector('.glyph')?.textContent || b.firstChild?.data || '').trim())
      .join('');
    if (statusEl) statusEl.textContent = `底本这里印作「${pair}」，不成干支，所以不排关系。`;
    return;
  }

  const natalPillars = [];
  for (let i = 0; i < 4; i++) {
    natalPillars.push({
      stem: glyphOfBtn(allButtons[i * 2]).i,
      branch: glyphOfBtn(allButtons[i * 2 + 1]).i,
    });
  }
  const dayStem = natalPillars[2].stem;

  let activeLuck = null; // { stem, branch, text } | null
  let focusIdx = 4;      // 默认聚焦日干
  let activeTieLabel = null;

  const activePillars = () => (activeLuck ? [...natalPillars, activeLuck] : natalPillars);
  const visibleButtons = () => (activeLuck ? allButtons.slice(0, 10) : allButtons.slice(0, 8));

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
      btn.className = `tie-chip tie-${tie.kind}${tie.fromLuck ? ' is-luck' : ''}`;
      btn.setAttribute('aria-pressed', String(activeTieLabel === tie.label));
      btn.textContent = tie.label;
      if (tie.fromLuck) {
        const tag = document.createElement('span');
        tag.className = 'tie-luck-mark';
        tag.textContent = '运';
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
    const focalPillar = pillars[Math.floor(focusIdx / 2)];
    const focalGlyph = focusIdx % 2 === 0
      ? { kind: 'stem', i: focalPillar.stem }
      : { kind: 'branch', i: focalPillar.branch };
    const isDayFocus = focusIdx === 4;

    // 决定是否进入「高亮聚焦态」（选中刑冲合会关系签，或点击了非日干字）
    const focusMask = activeTie ? activeTie.mask : (!isDayFocus ? (1 << focusIdx) : 0);
    let litMask = activeTie ? activeTie.mask : 0;
    if (!activeTie && !isDayFocus) {
      litMask = 1 << focusIdx;
      for (const t of ties) {
        if (t.mask & (1 << focusIdx)) litMask |= t.mask;
      }
      // 若无直接合冲刑害，不压暗其余字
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

    // 避免未使用警告
    void focusMask;
  }

  function selectLuck(btn) {
    const opening = btn.getAttribute('aria-pressed') !== 'true';
    const raw = (btn.dataset.luck || btn.textContent || '').trim();
    const s = STEMS.indexOf(raw[0] || '');
    const b = BRANCHES.indexOf(raw[1] || '');
    if (opening && (s < 0 || b < 0)) return;

    const movers = natalWrap ? [natalWrap] : natalPillarsEl;
    const before = snapPositions(movers);
    const srcPos = opening ? snapPositions([btn])[0] : null;

    for (const x of luckButtons) x.setAttribute('aria-pressed', String(x === btn && opening));

    if (opening) {
      activeLuck = { stem: s, branch: b, text: raw.slice(0, 2) };
      if (added) {
        const sBtn = added.querySelector('button[data-kind="stem"]');
        const bBtn = added.querySelector('button[data-kind="branch"]');
        const cgEl = added.querySelector('.canggan');
        const nyEl = added.querySelector('.nayin');
        if (sBtn) setGlyphVisual(sBtn, STEMS[s], stemPhase(s), TEN_GODS[tenGodIndex(dayStem, s)]);
        if (bBtn) setGlyphVisual(bBtn, BRANCHES[b], branchPhase(b), TEN_GODS[tenGodIndex(dayStem, hiddenStemsOf(b)[0])]);
        fillHiddenStems(cgEl, b, dayStem);
        if (nyEl) nyEl.textContent = nayinName(s, b);
        added.hidden = false;
      }
      el.classList.add('has-luck-col');
    } else {
      activeLuck = null;
      if (added) added.hidden = true;
      el.classList.remove('has-luck-col');
      if (focusIdx >= 8) focusIdx = 4;
    }

    render();
    glide(movers, before, 260);
    if (opening && added && srcPos && !reducedMotion() && typeof added.animate === 'function') {
      const r = added.getBoundingClientRect();
      const dx = srcPos.x - (r.left + r.width / 2);
      const dy = srcPos.y - (r.top + r.height / 2);
      added.animate(
        [{ opacity: 0.25, transform: `translate(${dx}px, ${dy}px) scale(0.86)` }, { opacity: 1, transform: 'none' }],
        { duration: 300, easing: EASE },
      );
    }
  }

  function togglePure() {
    const pure = el.classList.toggle('is-pure');
    if (pureBtn) pureBtn.setAttribute('aria-pressed', String(pure));
  }

  for (let i = 0; i < allButtons.length; i++) {
    const btn = allButtons[i];
    btn.disabled = false;
    btn.addEventListener('click', () => {
      activeTieLabel = null;
      focusIdx = i;
      render();
    });
    btn.addEventListener('keydown', (e) => {
      const cols = activeLuck ? 5 : 4;
      const col = Math.floor(i / 2);
      const row = i % 2;
      let next = -1;
      if (e.key === 'ArrowRight') next = ((col + 1) % cols) * 2 + row;
      else if (e.key === 'ArrowLeft') next = ((col + cols - 1) % cols) * 2 + row;
      else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') next = col * 2 + (1 - row);
      else if (e.key === 'Escape') {
        activeTieLabel = null;
        focusIdx = 4;
        render();
        allButtons[4].focus({ preventScroll: true });
        return;
      }
      if (next >= 0 && next < cols * 2) {
        e.preventDefault();
        activeTieLabel = null;
        focusIdx = next;
        render();
        allButtons[next].focus({ preventScroll: true });
      }
    });
  }

  for (const btn of luckButtons) {
    btn.disabled = false;
    btn.addEventListener('click', () => selectLuck(btn));
  }

  if (pureBtn) {
    pureBtn.hidden = false;
    pureBtn.addEventListener('click', togglePure);
  }

  el.addEventListener('dblclick', (e) => {
    if (e.target.closest('button, a')) return;
    togglePure();
  });

  render();
}

export function mountAllCases(root = document) {
  for (const el of root.querySelectorAll('.case')) bindCase(el);
}

if (typeof document !== 'undefined') {
  mountAllCases(document);
  document.addEventListener('dengxia:mount', ({ target }) => {
    if (target instanceof Element && target.matches('.case')) bindCase(target);
  });
}
