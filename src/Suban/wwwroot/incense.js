// 阅读页的线香：案边点着一炷香，烟往上走，鼠标带起的风会把它吹歪。
// 只画在纸外面，鼠标在纸上时不理会；窄屏没有案面，不画；「减少动态效果」时只画一张不动的。
// 香可以拖到左侧栏里别的地方，双击停烟，再双击点上；位置和停没停只记在本机。
import { STICK, footAt, keepIn, readIncense, spotOf } from './incense-core.js';
import { get, set } from './store.js';
import { paged } from './flow.js';

const KEY = 'incense';
const still = matchMedia('(prefers-reduced-motion: reduce)');
const wide = matchMedia('(min-width: 1000px)');
const root = document.documentElement;

export function incense(paper) {
  const canvas = document.createElement('canvas');
  canvas.className = 'incense';
  canvas.setAttribute('aria-hidden', 'true');
  document.body.prepend(canvas);
  const g = canvas.getContext('2d');
  const toc = document.querySelector('.toc');
  const mouse = { x: -999, y: -999, vx: 0, vy: 0, on: false };
  const scene = burn();
  let { spot, out } = readIncense(get(KEY));
  let foot = { x: 0, y: 0 };
  let air = out ? 0 : 1; // 烟的浓淡，停了慢慢散
  let [w, h, dprNow, ink, live, begun, before] = [0, 0, 0, ['', ''], false, performance.now(), 0];
  let hovering = false;
  let focused = false;
  let drag = null;
  let moveRaf = 0;

  const handle = document.createElement('button');
  handle.type = 'button';
  handle.className = 'incense-handle';
  handle.setAttribute('aria-label', '线香');
  document.body.append(handle); // 放在最后，按 Tab 先到「跳到正文」和正文

  const syncInert = () => {
    const off = Boolean(toc?.inert);
    handle.inert = off;
    if (off && hovering) { hovering = false; if (!live) redraw(); }
  };
  if (toc) {
    syncInert();
    new MutationObserver(syncInert).observe(toc, { attributeFilter: ['inert'] });
  }

  const active = () => hovering || focused || Boolean(drag?.moved);
  const readInk = () => {
    const s = getComputedStyle(canvas);
    ink = [s.color, s.outlineColor];
  };

  function layout(force = false) {
    if (!wide.matches) return;
    const dpr = Math.min(2, devicePixelRatio || 1);
    const nw = Math.max(0, paper.getBoundingClientRect().left);
    const nh = innerHeight;
    if (nw <= 0 || nh <= 0) return;
    if (!force && nw === w && nh === h && dpr === dprNow) return;
    [w, h, dprNow] = [nw, nh, dpr];
    canvas.style.width = `${w}px`;
    canvas.width = w * dpr;
    canvas.height = h * dpr;
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    readInk();
    foot = footAt(spot, w, h);
    fresh();
  }
  /** 换明暗主题只换颜色，不重置正在飘的烟。 */
  function recolor() {
    if (!wide.matches || w <= 0 || h <= 0) return;
    readInk();
    if (!live) redraw();
  }
  /** 静态重绘当前画面，不推进时间。 */
  function redraw() {
    if (!wide.matches || w <= 0 || h <= 0) return;
    g.clearRect(0, 0, w, h);
    scene.draw(g, w, h, Math.max(0, (before - begun) / 1000), 0, mouse, ink, foot, out, air, active());
  }
  /** 从头画一张：烟已经升起来了的，或者停着的。 */
  function fresh() {
    if (moveRaf) { cancelAnimationFrame(moveRaf); moveRaf = 0; }
    handle.style.translate = `${foot.x}px ${foot.y - STICK}px`;
    begun = performance.now();
    before = begun;
    air = out ? 0 : 1;
    scene.layout(w, h, foot, !out);
    redraw();
  }
  function paint(t) {
    const dt = Math.min(0.05, Math.max(0.001, (t - before) / 1000 || 0.016));
    before = t;
    mouse.vx *= 0.9;
    mouse.vy *= 0.9;
    air = Math.max(0, Math.min(1, air + (out ? -dt / 1.2 : dt / 0.4)));
    g.clearRect(0, 0, w, h);
    scene.draw(g, w, h, (t - begun) / 1000, dt, mouse, ink, foot, out, air, active());
    if (out && !air) live = false; // 散尽了就不再一帧一帧地画
  }
  function step(t) {
    if (!live) return;
    paint(t);
    requestAnimationFrame(step);
  }
  const wake = () => {
    const go = wide.matches && !still.matches && !document.hidden && !paged() && !(out && !air); // 翻页阅读不摆香
    if (go && !live) { live = true; before = performance.now(); requestAnimationFrame(step); }
    if (!go) live = false;
  };

  function tell() {
    handle.setAttribute('aria-pressed', String(!out));
    handle.title = out ? '拖动挪位置，双击点上' : '拖动挪位置，双击停烟';
  }
  const save = () => set(KEY, JSON.stringify({ spot, out }));
  function moveTo(x, y) {
    foot = keepIn(x, y, w, h);
    spot = spotOf(foot, w, h);
    handle.style.translate = `${foot.x}px ${foot.y - STICK}px`;
    if (live) return;
    if (out && !air) redraw();
    else if (!moveRaf) {
      // 减少动态效果时把同帧里的多次拖动合批重绘，不反复重算整缕静态烟
      moveRaf = requestAnimationFrame(() => { moveRaf = 0; fresh(); });
    }
  }
  function toggle() {
    out = !out;
    tell();
    save();
    if (still.matches) fresh();
    else { wake(); if (!live) fresh(); }
  }

  let tapped = -1000;
  handle.addEventListener('pointerdown', (e) => {
    if (e.button || !e.isPrimary) return;
    // 鼠标和触屏按下不抢占键盘焦点，避免挪香或停烟后按方向键、空格翻不了页
    e.preventDefault();
    if (document.activeElement === handle) handle.blur();
    drag = { id: e.pointerId, x: e.clientX, y: e.clientY, dx: foot.x - e.clientX, dy: foot.y - e.clientY, moved: false };
    handle.setPointerCapture(e.pointerId);
  });
  handle.addEventListener('pointermove', (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    if (!drag.moved && Math.hypot(e.clientX - drag.x, e.clientY - drag.y) < 4) return;
    drag.moved = true;
    handle.classList.add('dragging');
    moveTo(e.clientX + drag.dx, e.clientY + drag.dy);
  });
  const drop = (e) => {
    if (!drag || (e && e.pointerId !== drag.id)) return;
    if (drag.moved) save();
    drag = null;
    handle.classList.remove('dragging');
    if (!live) redraw();
  };
  handle.addEventListener('pointerup', (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    // 双击自己数：有的触屏浏览器不发 dblclick。
    if (drag.moved) tapped = -1000;
    else if (e.timeStamp - tapped < 400) { tapped = -1000; toggle(); }
    else tapped = e.timeStamp;
    drop(e);
  });
  handle.addEventListener('pointercancel', drop);
  handle.addEventListener('pointerenter', () => { hovering = true; if (!live) redraw(); });
  handle.addEventListener('pointerleave', () => { hovering = false; if (!live) redraw(); });
  handle.addEventListener('focus', () => { focused = true; if (!live) redraw(); });
  handle.addEventListener('blur', () => { focused = false; if (!live) redraw(); });
  // 键盘和读屏：回车或空格停烟或点上，方向键挪。
  handle.addEventListener('click', (e) => { if (!e.detail) toggle(); });
  handle.addEventListener('keydown', (e) => {
    const [x, y] = { ArrowLeft: [-16, 0], ArrowRight: [16, 0], ArrowUp: [0, -16], ArrowDown: [0, 16] }[e.key] ?? [];
    if (x === undefined || e.altKey || e.ctrlKey || e.metaKey) return;
    e.preventDefault();
    moveTo(foot.x + x, foot.y + y);
    save();
  });
  tell();

  addEventListener('pointermove', (e) => {
    if (e.pointerType !== 'mouse') return;
    const on = e.clientX < w;
    if (on && mouse.on) { mouse.vx += (e.clientX - mouse.x) * 0.25; mouse.vy += (e.clientY - mouse.y) * 0.25; }
    Object.assign(mouse, { x: e.clientX, y: e.clientY, on });
  }, { passive: true });
  root.addEventListener('pointerleave', () => { mouse.on = false; });
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden && wide.matches && !still.matches && !out && performance.now() - before > 3000) fresh();
    wake();
  });
  still.addEventListener('change', () => { if (wide.matches && still.matches) fresh(); wake(); });
  wide.addEventListener('change', () => { layout(true); wake(); });
  addEventListener('resize', () => layout(false));
  document.addEventListener('dengxia:flow-change', () => { layout(true); wake(); });
  addEventListener('storage', (e) => {
    if (e.key !== KEY && e.key !== null) return;
    ({ spot, out } = readIncense(get(KEY)));
    tell();
    if (wide.matches && w > 0 && h > 0) { foot = footAt(spot, w, h); fresh(); wake(); }
  });
  new MutationObserver(recolor).observe(root, { attributeFilter: ['data-theme'] });
  matchMedia('(prefers-color-scheme: dark)').addEventListener('change', recolor);
  layout(true);
  wake();
}

function burn() {
  const smoke = [];
  let born = 0;
  let glow = 0;
  const flow = (y, t) => 0.55 * Math.sin(y * 0.0105 + t * 0.55) + 0.32 * Math.sin(y * 0.021 - t * 0.83 + 2) + 0.18 * Math.sin(y * 0.043 + t * 1.27);
  let last = { x: 0, y: 0 };
  function emit(foot, t) {
    const [x, y] = [foot.x, foot.y - STICK];
    // 香挪得快时，新旧两缕烟之间断开，不连成一道
    const cut = Math.hypot(x - last.x, y - last.y) > 5;
    last = { x, y };
    smoke.push({ x, y, x0: x, v: 0, t, cut, twist: Math.sin(t * 0.9) });
  }
  function move(p, t, dt, mouse, h) {
    const age = t - p.t;
    p.y -= (46 + 10 * Math.min(1, age / 3)) * dt;
    const free = Math.min(1, age / 4.5);
    if (mouse.on) {
      const d = Math.hypot(p.x - mouse.x, p.y - mouse.y);
      if (d < 130) p.v += (mouse.vx * 5.5 + (p.x - mouse.x) * 0.1) * (1 - d / 130) * dt * 9;
    }
    p.v *= 1 - 0.9 * dt;
    // 飘远了会慢慢收回来，不飘到纸底下去
    p.x += (flow(h - p.y, t) * 30 * free * free + p.v - (p.x - p.x0 + 16 * free) * 0.42 * free) * dt;
  }
  return {
    layout(w, h, foot, lit) {
      smoke.length = 0;
      born = 0;
      if (!lit) return;
      // 一打开就有烟，不用等它慢慢升起来
      const calm = { on: false };
      for (let t = -16; t < 0; t += 0.05) { emit(foot, t); for (const p of smoke) move(p, t, 0.05, calm, h); }
      while (smoke[0] && smoke[0].y < -30) smoke.shift();
    },
    draw(g, w, h, t, dt, mouse, [ink, fire], foot, out, air, active) {
      const [tx, ty] = [foot.x, foot.y - STICK];
      if (dt > 0) {
        if (out && !air) smoke.length = 0;
        born += dt;
        if (!out && born > 0.045) { born = 0; emit(foot, t); }
        for (const p of smoke) move(p, t, dt, mouse, h);
        while (smoke[0] && smoke[0].y < -30) smoke.shift();
      }
      // 一缕烟由许多根细丝拧成，越高越散
      g.strokeStyle = ink;
      g.lineCap = 'round';
      g.lineWidth = 0.9;
      const N = 15;
      // 越近屏幕顶越淡；香立得高时，淡得也晚些，不然香头上就看不见烟
      const high = Math.max(1, Math.min(h / 3.2, ty * 0.6));
      for (let k = 0; k < N; k += 1) {
        const u = (k / (N - 1)) * 2 - 1;
        let open = false;
        for (let i = smoke.length - 1; i > 0; i -= 1) {
          const [p, q] = [smoke[i], smoke[i - 1]];
          const [ap, aq] = [t - p.t, t - q.t];
          const spread = (a, s) => { const r = Math.min(1, a / 11); return u * (0.6 + 30 * r ** 1.35) * Math.cos(a * 0.55 + s.twist * 1.5 + u * 0.5) + 7 * r * Math.sin(a * 0.9 + u * 2.2); };
          if (p.cut) { if (open) g.stroke(); open = false; continue; }
          if (!open || i % 6 === 0) {
            if (open) g.stroke();
            g.globalAlpha = Math.max(0, Math.min(1, 0.95 - ap / 24) * Math.min(1, p.y / high)) * (0.75 - 0.25 * Math.abs(u)) * air;
            g.beginPath();
            g.moveTo(p.x + spread(ap, p), p.y);
            open = true;
          }
          g.lineTo(q.x + spread(aq, q), q.y);
        }
        if (open) g.stroke();
      }
      // 香和香插（悬停、聚焦或拖动时轻叠一层同色，不另添框线）
      const body = (alpha) => {
        g.globalAlpha = alpha;
        g.lineWidth = 2;
        g.beginPath(); g.moveTo(tx, ty); g.lineTo(tx, foot.y); g.stroke();
        // 立在案当中时，脚下有一只小香插；挨着屏幕底边时看不见
        g.lineWidth = 3;
        g.beginPath(); g.moveTo(tx - 9, foot.y + 1.5); g.lineTo(tx + 9, foot.y + 1.5); g.stroke();
      };
      body(1);
      if (active) body(0.55);
      if (out && !air) { g.globalAlpha = 1; return; }
      glow = 0.75 + 0.25 * Math.sin(t * 1.4);
      g.strokeStyle = fire;
      g.globalAlpha = glow * air;
      g.lineWidth = 2.6;
      g.beginPath(); g.moveTo(tx, ty); g.lineTo(tx, ty + 5); g.stroke();
      g.globalAlpha = 1;
    },
  };
}
