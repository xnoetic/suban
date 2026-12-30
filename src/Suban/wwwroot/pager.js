// 翻页阅读：分几页、怎么翻、停在哪里，还有页码、下栏和右上角的切换钮。
// 版面在 pager.css，坐标在 flow.js，算法在 pager-core.js。
//
// 正文没有拆开重排，只是排成一栏一栏横着放。左右滑用的是浏览器自己的横向滚动，一屏一个停靠点；
// 点按、键盘和滚轮也只是滚到下一屏。换字号、转屏、公式后到，都按停着的那个字找回那一页。
import { draw, icon, sign } from './icon.js';
import { get, set } from './store.js';
import { flatRect, metrics, paged, rawTextNodes, rectOf } from './flow.js';
import { createWheelTurner, firstIndex, flowOf, pageKeyAction, pageNumbers, pullOf, screenAt, tapZone } from './pager-core.js';
import { hasBox, headerBottom } from './reader-ui.js';
import { leaveMark, takeMark } from './progress.js';

const root = document.documentElement;
const reader = document.querySelector('.reader');
const page = reader.querySelector(':scope > .page');
const text = page.querySelector('.text');
const touch = matchMedia('(pointer: coarse), (hover: none)');
const still = matchMedia('(prefers-reduced-motion: reduce)');
const beside = matchMedia('(min-width: 900px)'); // 对照在这个宽度以上才左右并排
const [prev, next] = ['prev', 'next'].map((rel) => page.querySelector(`.turn a[rel="${rel}"]`));
const unitOf = (link) => link?.querySelector('small')?.textContent ?? ''; // 上一卷、下一回
const make = (tag, className, props = {}) => Object.assign(document.createElement(tag), { className, ...props });

/* ---- 版面 ---- */

const stops = make('div', 'pg-stops');
stops.setAttribute('aria-hidden', 'true');
page.append(stops);

const blocks = [...text.querySelectorAll('[data-at]')];
const ats = blocks.map((el) => Number(el.dataset.at)); // 各段从第几个字起
const total = blocks.length ? rawTextNodes(blocks.at(-1)).reduce((n, node) => n + [...node.data].length, ats.at(-1)) : 0;
const heads = [...text.querySelectorAll('h2[id], h3[id]')];

let m = null; // 量好的分栏版面，翻了页要重新量；滚动阅读时是 null，下面几个函数照视口量
let width = 1; // 一屏多宽
let pages = 1;
let screens = 1;
let size = ''; // 量的时候纸有多大
let started = false;

const yOf = (r) => (m ? flatRect(r, m).top - m.top : r.top);
const topOf = (el) => rectOf(el, m).top - (m?.top ?? 0);
const bottomOf = (el) => rectOf(el, m).bottom - (m?.top ?? 0);
const band = () => m.cols * m.height; // 一屏在长纸上多高
const screenOf = (y) => Math.min(screens - 1, screenAt(y + m.top, m));
const sizeNow = () => `${reader.clientWidth} ${reader.clientHeight}`;

/** 数一数有几页。分了栏，浏览器报的正文高度就不随内容变了，只能看最后一样东西排到哪里。 */
function count() {
  let end = 0;
  for (let el = page.lastElementChild; el && end <= 0; el = el.previousElementSibling) {
    if (hasBox(el) && !/absolute|fixed/.test(getComputedStyle(el).position)) end = bottomOf(el);
  }
  return Math.max(1, Math.ceil((end - 1) / m.height));
}

const TABLES = '.af-scroll, table:not(.pair, .af-table)';
/** 比纸宽的表留在原地滑，别的按行断到下一页。能滑的格子浏览器不会断开，高过一页就看不全了。 */
function tables() {
  const wide = [...text.querySelectorAll(TABLES)].map((el) => {
    const [box, row] = [el, el.querySelector('tr')].map((x) => x?.getClientRects()[0]?.width ?? 0);
    return [el, row > box + 1];
  });
  for (const [el, is] of wide) if (el.classList.contains('pg-wide') !== is) el.classList.toggle('pg-wide', is);
}
/** Firefox 的表在分栏里断不开，高过一页的也留在原地滑。 */
function whole() {
  const tall = [...text.querySelectorAll(TABLES)].filter((el) => [...el.getClientRects()].some((r) => r.height > m.height + 1));
  for (const el of tall) el.classList.add('pg-tall');
  return tall.length > 0;
}

/** 重新量一遍，摆好停靠点。 */
function measure() {
  tables();
  m = metrics();
  if (whole()) m = metrics();
  size = sizeNow();
  width = m.period * m.cols;
  root.dataset.pgCols = String(m.cols);
  pages = Math.min(9999, count()) || 1;
  screens = Math.ceil(pages / m.cols);
  while (stops.childElementCount < screens) stops.append(document.createElement('i'));
  while (stops.childElementCount > screens) stops.lastElementChild.remove();
  [...stops.children].forEach((el, i) => { el.style.cssText = `left:${i * width}px;width:${width}px`; });
  m = metrics(); // 页数少了，浏览器会把滚动位置往回收
}

/** 有的旧浏览器分不出栏，或把尺寸算飞了。头一次量出来不像话就只用滚动，不让人对着白纸。 */
function fits() {
  if (!reader.clientWidth) return true; // 还没露面，露面时会再量
  const cut = (text.getClientRects()[0]?.height ?? 0) < m.height * 1.5; // 分了栏，正文就一截一截的，每截不过一页高
  if (cut && m.height > 60 && Math.abs(width - reader.clientWidth) < 8) return true;
  root.dataset.flowOff = '';
  sync();
  return false;
}

/** 从第 k 段往后，头一段看得见的。收起的段没有位置。 */
function shown(k) {
  while (k < blocks.length && !hasBox(blocks[k])) k += 1;
  return k;
}
/** 看得见的各段里，头一段合条件的。 */
const seek = (test) => shown(firstIndex(blocks.length, (i) => {
  const k = shown(i);
  return k === blocks.length || test(blocks[k]);
}));

/** 一段原文按文本节点拆开，问得到第几个字有多高。收起的字没有位置，算到它后面看得见的字上。 */
function lettersOf(el) {
  const range = document.createRange();
  let start = 0;
  return rawTextNodes(el).map((node) => {
    const offs = [0];
    for (const c of node.data) offs.push(offs.at(-1) + c.length);
    const part = {
      start,
      count: offs.length - 1,
      topAt(i) {
        for (let k = i; k < part.count; k++) {
          range.setStart(node, offs[k]);
          range.setEnd(node, offs[k + 1]);
          const r = range.getClientRects()[0];
          if (r?.height) return yOf(r);
        }
        return Infinity;
      },
    };
    start += part.count;
    return part;
  });
}

/** 从 from 到 to 这一截，最上面一行头一个字是这一卷第几个字。没有字就是 undefined。 */
function letterIn(from, to) {
  for (let k = seek((el) => bottomOf(el) > from + 1); k < blocks.length; k = shown(k + 1)) {
    const top = topOf(blocks[k]);
    if (top >= to - 1) return undefined;
    if (top >= from - 1) return ats[k];
    for (const part of lettersOf(blocks[k])) {
      const i = firstIndex(part.count, (j) => part.topAt(j) >= from - 1);
      if (i < part.count && part.topAt(i) < to) return ats[k] + part.start + i;
    }
  }
  return undefined;
}

/** 正文里的每一块，再加文末的校勘记、前后卷和页脚。 */
const parts = () => [...text.children, ...page.children].filter((el) => el !== text && el !== stops);

/**
 * 停在哪里：{ rune } 第几个字，{ el, part } 哪一块的几分之几，{ edge } 开头或结尾。
 * 第一屏有篇名，就认开头；整屏都是图或译文，没有原文的字可认，记住那一块。
 */
const spotOf = (i) => (i ? spotIn(i * band(), (i + 1) * band()) : { edge: 'first' });
function spotIn(from, to) {
  const rune = letterIn(from, to);
  if (rune !== undefined) return { rune };
  const el = parts().find((x) => hasBox(x) && bottomOf(x) > from + 1);
  return el ? { el, part: Math.max(0, (from - topOf(el)) / rectOf(el, m).height) } : { edge: 'last' };
}
/** 停在这一处。引文的标记过一会儿就撤掉，另记一份字位。 */
const spotAt = (el) => ({ el, part: 0, rune: letterIn(topOf(el), Infinity) });

/** 停着的那个字现在在哪里。 */
function placeOf(s) {
  if (s.edge === 'first') return 0;
  if (s.edge === 'last') return m ? screens * band() - 1 : document.documentElement.scrollHeight;
  if (s.el?.isConnected && hasBox(s.el)) return topOf(s.el) + s.part * rectOf(s.el, m).height;
  if (s.rune === undefined || !blocks.length) return 0;
  const k = Math.max(0, firstIndex(ats.length, (i) => ats[i] > s.rune) - 1);
  // 对照的逐句交错把原段藏了起来，认它所在的那一行
  const line = !hasBox(blocks[k]) && blocks[k].closest('.par-row');
  if (line && hasBox(line)) return topOf(line);
  const inside = s.rune > ats[k] && hasBox(blocks[k]);
  if (inside) {
    let left = s.rune - ats[k];
    for (const part of lettersOf(blocks[k])) {
      const y = left < part.count ? part.topAt(Math.max(0, left)) : Infinity;
      if (y < Infinity) return y;
      left -= part.count;
    }
  }
  // 那个字收起来了，认它后面还看得到的
  const next = shown(inside ? k + 1 : k);
  if (next < blocks.length) return topOf(blocks[next]);
  const last = blocks.findLast(hasBox);
  return last ? bottomOf(last) - 1 : 0;
}

/* ---- 翻 ---- */

let at = 0; // 停在第几屏
let goal = 0; // 正要去第几屏；连着点几下时走在 at 前面
let spot = { edge: 'first' }; // 停在哪个字上，重排以后还翻到有它的那一页
let target = null; // 从目录、引文或笔记跳过来的那一处，下次翻页之前都算读到那里
let held = false; // 这一趟是跳转或重排，到了以后 spot 照旧
let moving = false;
let stale = false; // 正滑着的时候版面变了，停下来再重排
let fingers = 0;
let tries = 0;
let idle = 0;
let anim = 0;

function go(i, { instant = false, hold = false } = {}) {
  goal = Math.max(0, Math.min(screens - 1, i));
  held = hold;
  instant ||= still.matches || Math.abs(goal - at) > 2; // 隔得远的直接翻到，不一页页滑过去
  const x = goal * width;
  stopGlide();
  if (Math.abs(reader.scrollLeft - x) < 1) { land(); return; }
  if (instant) {
    reader.scrollTo({ left: x, behavior: 'instant' });
    land();
  } else if (touch.matches) {
    moving = true;
    reader.scrollTo({ left: x, behavior: 'smooth' });
  } else glide(x);
}

/** 电脑上自己走这一程：浏览器自带的随距离变慢，宽屏翻一次要大半秒。 */
function glide(x) {
  const from = reader.scrollLeft;
  const began = performance.now();
  moving = true;
  reader.style.scrollSnapType = 'none';
  const step = (now) => {
    const p = Math.min(1, Math.max(0, (now - began) / 260));
    reader.scrollLeft = from + (x - from) * (1 - (1 - p) ** 3);
    if (p < 1) { anim = requestAnimationFrame(step); return; }
    stopGlide();
    land();
  };
  anim = requestAnimationFrame(step);
}
function stopGlide() {
  if (!anim) return;
  cancelAnimationFrame(anim);
  anim = 0;
  reader.style.scrollSnapType = '';
}

reader.addEventListener('scroll', () => {
  if (!paged()) return;
  if (reader.scrollTop) reader.scrollTop = 0; // 焦点和页内查找会把它往下带
  if (anim || (!moving && Math.abs(reader.scrollLeft - goal * width) < 1)) return; // 直接跳过去的，已经停好了
  moving = true;
  clearTimeout(idle);
  idle = setTimeout(rest, 120);
}, { passive: true });
reader.addEventListener('scrollend', rest);

/** 滚动停了。手指还按着、停靠还没走完，就再等一等。 */
function rest() {
  if (!paged() || !started || !moving || anim) return;
  clearTimeout(idle);
  const i = Math.round(reader.scrollLeft / width);
  if (Math.abs(reader.scrollLeft - i * width) > 2) {
    tries = fingers ? 0 : tries + 1;
    if (tries > 5) go(i, { instant: true });
    else idle = setTimeout(rest, 120);
    return;
  }
  if (i !== goal) held = false;
  goal = i;
  land();
}

/** 停在 goal 这一屏。 */
function land() {
  clearTimeout(idle);
  tries = 0;
  moving = false;
  if (stale) {
    stale = false;
    measure();
    goal = Math.min(goal, screens - 1);
    reader.scrollTo({ left: goal * width, behavior: 'instant' });
  }
  m = metrics();
  const turned = goal !== at;
  at = goal;
  if (turned && !held) { spot = spotOf(at); target = null; }
  held = false;
  render();
  clearTimeout(saving);
  if (performance.now() - saved > 400) keepState();
  else saving = setTimeout(keepState, 400);
  document.dispatchEvent(new CustomEvent('dengxia:page'));
}

/** 翻 d 页。翻过头就是前后一卷；cross 为假时停在头尾。 */
function turn(d, { cross = true } = {}) {
  const i = goal + d;
  if (i >= 0 && i < screens) { quiet(); go(i); return; }
  if (!cross) return;
  const link = d > 0 ? next : prev;
  if (link) visit(link, d);
  else say(d > 0 ? '已经是最后一页' : '已经是第一页');
}
/** 往前翻到上一卷，落在它的最后一页。 */
function visit(link, d) {
  if (d < 0) leaveMark(link.href, { edge: 'last' });
  location.href = link.href;
}

/** 翻到有这一处的那一页。 */
function show(el, { instant = false } = {}) {
  if (!paged() || !el || !hasBox(el)) return;
  if (!started) begin();
  measure();
  spot = spotAt(el);
  target = el;
  go(screenOf(topOf(el)), { instant, hold: true });
  delete root.dataset.flowWait;
}

/** 重新分页，还翻到停着的那个字。 */
function relayout() {
  if (!started || !paged()) return;
  if (moving || fingers) { stale = true; return; }
  measure();
  go(screenOf(placeOf(spot)), { instant: true, hold: true });
}
/** 改版式。改之前停在哪个字，改完还在那一页。 */
function keep(change) {
  change();
  relayout();
}

// 展开白话、公式画好、图和字体后到，都会动版面。停着的那个字还在这一屏，页数也没变，就不用管
let queued = 0;
const recheck = () => {
  queued ||= requestAnimationFrame(() => {
    queued = 0;
    if (!started || !paged()) return;
    if (moving || fingers) { stale = true; return; }
    m = metrics();
    if (size !== sizeNow() || count() !== pages || screenOf(placeOf(spot)) !== at) relayout();
  });
};
const resize = new ResizeObserver(recheck);
const changes = new MutationObserver(recheck);
function begin() {
  if (started) return;
  started = true;
  resize.observe(reader);
  for (const el of page.children) {
    if (!/absolute|fixed/.test(getComputedStyle(el).position)) changes.observe(el, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ['class', 'hidden', 'open', 'style'] });
  }
}
page.addEventListener('load', recheck, true);
document.fonts?.addEventListener?.('loadingdone', recheck);
document.fonts?.ready.then(recheck);

/* ---- 读到哪里 ---- */

/** 从第几个字读起。停在图或译文上，算读到它前面那个字。 */
function rune() {
  if (spot.rune !== undefined) return spot.rune;
  m = metrics();
  const y = Math.max(target?.isConnected ? topOf(target) : 0, at * band());
  return Math.max(0, (ats[seek((el) => topOf(el) > y + 1)] ?? total) - 1);
}
/** 读到哪一节：这一屏开头所在的那一节；刚跳过来的，算到跳到的那一处。 */
function heading() {
  m = metrics();
  const y = Math.max(target?.isConnected ? topOf(target) : 0, at * band());
  return heads.findLast((h) => hasBox(h) && topOf(h) <= y + 1) ?? null;
}

// 刷新、前进后退、标签页被系统收走再打开，都回到这一页。跟着这条历史记录走，新点开的链接不受影响
let saving = 0;
let saved = -Infinity;
function keepState() {
  clearTimeout(saving);
  if (!started || !paged()) return;
  saved = performance.now();
  const block = spot.el ? parts().indexOf(spot.el) : -1;
  const place = spot.edge ? { edge: spot.edge } : block < 0 ? { rune: rune() } : { block, part: spot.part, rune: rune() };
  try { history.replaceState({ ...history.state, page: place }, ''); } catch { /* 写得太勤会被拦，下次再写 */ }
}
addEventListener('pagehide', keepState);
document.addEventListener('visibilitychange', () => { if (document.hidden) keepState(); });
function recall({ edge, block, part, rune }) {
  m = metrics(); // 前进后退时，浏览器自己可能已经照锚点滚过一下
  spot = edge ? { edge } : { el: parts()[block], part, rune };
  target = null;
  go(screenOf(placeOf(spot)), { instant: true, hold: true });
}

const anchorOf = (hash) => {
  try { return hash.length > 1 ? document.getElementById(decodeURIComponent(hash.slice(1))) : null; } catch { return null; }
};
function open(mark) {
  begin();
  measure();
  const anchor = anchorOf(location.hash);
  if (!fits()) { anchor?.scrollIntoView(); return; }
  if (history.state?.page) recall(history.state.page);
  else if (mark) recall(mark);
  else if (anchor && page !== anchor && page.contains(anchor)) show(anchor, { instant: true });
  else {
    go(0, { instant: true });
    // 划线和引文的地址由 marks.js 接着翻过去，先别露出第一页
    if (/^#(mark-|w\d)/.test(location.hash)) { setTimeout(() => { delete root.dataset.flowWait; }, 1500); return; }
  }
  delete root.dataset.flowWait;
}

/* ---- 换读法 ---- */

const foot = document.querySelector('.foot');
const edition = document.querySelector('.reading > .edition-link');
const homes = [foot, edition].filter(Boolean).map((el) => {
  const home = document.createComment('');
  el.before(home);
  return [el, home];
});

/** 页脚和版本链接原来在案面上，翻页时收进纸里。滚轮只在翻页时接管，不拖慢滚动阅读。 */
function settle() {
  if (paged()) {
    if (edition) page.prepend(edition);
    if (foot) page.querySelector('.turn').after(foot);
    addEventListener('wheel', onWheel, { passive: false });
    return;
  }
  for (const [el, home] of homes) home.after(el);
  delete root.dataset.pgCols;
  delete root.dataset.flowWait;
  removeEventListener('wheel', onWheel);
}

/** 照读者选的来；宽屏对照要两栏并排滚动，先让一让。 */
function sync(parallel = root.dataset.parallel === 'on') {
  const want = 'flowOff' in root.dataset || (parallel && beside.matches) ? 'scroll' : flowOf(window.__dengxiaPrefs?.get().flow, touch.matches);
  if (want !== root.dataset.flow) cross(want);
}
/** 换完还在原来那个字上。换成滚动以后没动过就换回来的，回原来那一页。 */
let parked = null;
function cross(want) {
  stopGlide();
  clearTimeout(saving);
  moving = false;
  target = null;
  if (want === 'page') {
    m = null;
    const line = headerBottom() + 8;
    if (parked && Math.abs(scrollY - parked.y) < 2) spot = parked.spot;
    else if (page.getBoundingClientRect().top + 160 > line) spot = { edge: 'first' };
    else spot = spotIn(line, innerHeight);
    root.dataset.flow = want;
    settle();
    scrollTo(0, 0);
    begin();
    measure();
    if (!fits()) return;
    go(screenOf(placeOf(spot)), { instant: true, hold: true });
  } else {
    lift(null);
    reader.scrollLeft = 0;
    resize.disconnect();
    changes.disconnect();
    started = false;
    root.dataset.flow = want;
    settle();
    m = null;
    const y = spot.edge === 'first' ? 0 : scrollY + placeOf(spot) - headerBottom() - 24;
    scrollTo({ top: y, behavior: 'instant' });
    parked = { y: scrollY, spot };
    try { history.replaceState({ ...history.state, page: undefined }, ''); } catch { /* 下次再清 */ }
  }
  dress();
  document.dispatchEvent(new CustomEvent('dengxia:flow-change'));
}
beside.addEventListener('change', () => sync());

/** 底下升起来的面板盖住了那一句，把纸往上让；不给就放回去。用 top 不用 transform，纸里还有固定在窗口上的东西。 */
let lifted = 0;
function lift(rect, { top = 0, bottom = innerHeight } = {}) {
  const by = rect ? Math.max(0, Math.min(rect.bottom + lifted - bottom, rect.top + lifted - top)) : 0;
  if (Math.abs(by - lifted) < 1) return;
  lifted = by;
  reader.style.top = by ? `${-by}px` : '';
  reader.classList.toggle('is-lifted', by > 0); // 书眉不跟着动，先收起来
}

/* ---- 点、拖、滚轮、键盘 ---- */

// 手指碰到这些上面，是在用它们，不是翻页
const LIVE = 'a, button, summary, label, input, textarea, select, canvas, [contenteditable], [role="tab"], .slip, .tools, .touch-sel, .par-maskable';
/** 图里的节点、表里的行没有统一的标签，看指针的样子认。图和表空着的地方照样翻页。 */
const picks = (el) => !/^(auto|default|text)$/.test(getComputedStyle(el).cursor);
// 开着这些的时候，点一下纸只是把它们收起来
const LAYERS = ['.ann-pop', '.tools:not(.notice)', '.touch-sel', '.insert-drawer', '.ask', '.slip', '.account.open', '.toc.open', '.sc-overlay'].map((s) => `${s}:not([hidden])`).join(', ');
const open_ = CSS.supports('selector(:popover-open)') ? 'dialog[open], :popover-open' : 'dialog[open]';
const covered = () => Boolean(document.querySelector(open_)) || [...document.querySelectorAll(LAYERS)].some(hasBox);
/** 目录、面板和弹窗盖在纸上，滚轮、按键和手指归它们自己。 */
const aside = (el) => el !== root && el !== document.body && el !== reader && !el.closest?.('.reader > .page, .pg-head, .pg-step, .flow-toggle');
const zoomed = () => (window.visualViewport?.scale ?? 1) > 1.05;

let press = null;
addEventListener('pointerdown', (e) => {
  press = paged() ? { type: e.pointerType, busy: root.dataset.readerChrome === 'open' || covered() } : null;
}, true);
/** 手指点在纸上，往哪边翻；0 是叫出菜单，null 是不归翻页管。 */
function tapped(e) {
  if (!paged() || !press || press.busy || press.type === 'mouse' || e.defaultPrevented || zoomed()) return null;
  if (aside(e.target) || e.target.closest(LIVE) || !getSelection().isCollapsed) return null;
  const box = reader.getBoundingClientRect();
  return tapZone(e.clientX - box.left, box.width);
}
// 图解里的表整行都能点，一页全是行时会翻不动。点在左右两边仍是翻页，点中间才选这一行
reader.addEventListener('click', (e) => {
  const way = e.target.closest('tr') ? tapped(e) : null;
  if (!way) return;
  e.stopPropagation();
  turn(way);
}, true);
reader.addEventListener('click', (e) => {
  const way = tapped(e);
  if (way === null || picks(e.target)) return;
  if (way) turn(way);
  else document.querySelector('.chrome-toggle')?.click();
});

// 在头尾两页再往外拖，换卷
const pull = make('div', 'pg-pull');
pull.setAttribute('aria-hidden', 'true');
let drag = null;
function letGo() {
  drag = null;
  pull.className = 'pg-pull';
  pull.style.opacity = '';
}
reader.addEventListener('touchstart', (e) => {
  fingers = e.touches.length;
  const { target: on, clientX: x, clientY: y } = e.touches[0];
  drag = paged() && fingers === 1 && !moving && !aside(on) && !zoomed() && (at === 0 || at === screens - 1) && !slides(on) ? { x, y, way: 0 } : null;
}, { passive: true });
reader.addEventListener('touchmove', (e) => {
  if (!drag) return;
  if (e.touches.length > 1 || document.querySelector('.touch-sel:not([hidden])')) { letGo(); return; }
  const [dx, dy] = [e.touches[0].clientX - drag.x, e.touches[0].clientY - drag.y];
  const way = dx < 0 ? 1 : -1;
  const link = way > 0 ? at === screens - 1 && next : at === 0 && prev;
  const far = link ? pullOf(dx, dy) : 0;
  drag.way = far === 1 ? way : 0;
  pull.className = `pg-pull ${way > 0 ? 'is-next' : 'is-prev'}${far === 1 ? ' is-ready' : ''}`;
  pull.style.opacity = String(far);
  if (link) pull.replaceChildren(icon(way > 0 ? 'next' : 'prev'), `${far === 1 ? '松手到' : ''}${unitOf(link)}`);
}, { passive: true });
for (const type of ['touchend', 'touchcancel']) {
  reader.addEventListener(type, (e) => {
    fingers = e.touches.length;
    const way = type === 'touchend' ? drag?.way : 0;
    letGo();
    if (way) visit(way > 0 ? next : prev, way);
    else if (stale && !fingers && !moving) land();
  }, { passive: true });
}

const auto = (el, axis) => /auto|scroll/.test(getComputedStyle(el)[axis]);
/** 碰到的是能自己左右滑的宽表、长公式。 */
function slides(el) {
  for (let x = el; x && x !== reader; x = x.parentElement) if (x.scrollWidth > x.clientWidth + 1 && auto(x, 'overflowX')) return true;
  return false;
}
/** 指着的地方自己还能往这边滚：上下，或左右。 */
function scrolls(el, by, side = false) {
  const [pos, size, whole, axis] = side ? ['scrollLeft', 'clientWidth', 'scrollWidth', 'overflowX'] : ['scrollTop', 'clientHeight', 'scrollHeight', 'overflowY'];
  for (let x = el; x && x !== reader && x !== document.body; x = x.parentElement) {
    if (x[whole] <= x[size] + 1 || !auto(x, axis)) continue;
    if (by > 0 ? x[pos] + x[size] < x[whole] - 1 : x[pos] > 0) return true;
  }
  return false;
}

const wheel = createWheelTurner();
function onWheel(e) {
  if (e.ctrlKey || e.defaultPrevented || aside(e.target)) return;
  if (Math.abs(e.deltaX) >= Math.abs(e.deltaY) || scrolls(e.target, e.deltaY)) return;
  e.preventDefault();
  const way = wheel(e.deltaY * [1, 24, 400][e.deltaMode], e.timeStamp);
  if (way) turn(way, { cross: false });
}

const KEY_BLOCK_OVERLAY = [
  '.ann-pop', '.tools:not(.notice)', '.sc-overlay',
  '.account.open', '.toc.open', '.prefs-panel.open', '.layers-panel.open',
].map((s) => `${s}:not([hidden])`).join(', ');
const KEY_BLOCK_FOCUS = 'input, textarea, select, [contenteditable], [role="tablist"], [role="slider"], [role="radiogroup"], .dx-ma-stage, #toc, .ask, .insert-drawer, .slip, .pg-bar, .ann-pop, .tools';
const keyBlocked = (el) => Boolean(
  document.querySelector(open_)
  || [...document.querySelectorAll(KEY_BLOCK_OVERLAY)].some(hasBox)
  || el.closest?.(KEY_BLOCK_FOCUS),
);
addEventListener('keydown', (e) => {
  if (!paged()) return;
  const el = document.activeElement ?? document.body;
  if (keyBlocked(el)) return;
  const down = /Down$/.test(e.key) ? 1 : -1;
  const action = pageKeyAction(e, {
    onControl: Boolean(el.closest?.('a, button, summary, [role="button"], [tabindex="0"]')),
    scrollsX: /^Arrow(Left|Right)$/.test(e.key) && scrolls(el, e.key === 'ArrowRight' ? 1 : -1, true),
    scrollsY: /^(Arrow|Page)(Up|Down)$/.test(e.key) && scrolls(el, down),
  });
  if (!action) return;
  if (action.type === 'turn') turn(action.way, { cross: action.cross });
  else go(action.edge === 'first' ? 0 : screens - 1);
  e.preventDefault();
});

// 用 Tab 走到别的页上，翻过去
reader.addEventListener('focusin', ({ target: el }) => {
  if (!paged() || !started || !page.contains(el) || !el.matches(':focus-visible') || !hasBox(el)) return;
  if (el.closest('.tools, .slip, .insert-tabs')) return;
  requestAnimationFrame(() => {
    if (document.activeElement !== el || !paged()) return;
    m = metrics();
    const i = screenOf(topOf(el));
    if (i === at && Math.abs(reader.scrollLeft - at * width) < 1) return;
    spot = spotAt(el);
    go(i, { instant: true, hold: true });
  });
});

// 本页里的锚点翻过去。浏览器自己会横着滚到半路，再退回它这一条之前的位置
document.addEventListener('click', (e) => {
  if (!paged() || e.defaultPrevented || e.button || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
  const a = e.target.closest?.('a[href^="#"]');
  const to = a && anchorOf(a.hash);
  if (!to || !(to === page || page.contains(to))) return;
  e.preventDefault();
  if (to === page) { // 跳到正文
    page.tabIndex = -1;
    page.focus({ preventScroll: true });
    return;
  }
  keepState();
  if (location.hash !== a.hash) history.pushState(null, '', a.hash);
  dispatchEvent(new HashChangeEvent('hashchange')); // 注释小节收着的，先由 annotations.js 展开
  show(to);
});
addEventListener('popstate', (e) => {
  if (!paged() || !started) return;
  const to = anchorOf(location.hash);
  if (e.state?.page) recall(e.state.page);
  else if (to && page.contains(to) && to !== page) show(to, { instant: true });
});

/* ---- 页码和上下栏 ---- */

/** 鼠标点过的钮不留焦点，接着按空格是翻页，不是再点一次。 */
const release = (run) => (b) => { run(); if (!b.matches(':focus-visible')) b.blur(); };
const headLine = make('div', 'pg-head');
const footLine = make('div', 'pg-foot');
for (const el of [headLine, footLine]) el.setAttribute('aria-hidden', 'true');
const bookName = make('span', 'pg-book', { textContent: `《${text.dataset.name}》`, lang: text.lang });
const tocTrigger = document.querySelector('.toc-dock') ?? document.querySelector('.open-toc');
const placeName = make('button', 'plain pg-name', { type: 'button', tabIndex: -1, title: '目录', lang: text.lang });
if (tocTrigger?.popoverTargetElement) placeName.setAttribute('popovertarget', 'toc');
else placeName.addEventListener('click', () => tocTrigger?.click());
placeName.addEventListener('focus', () => { if (!placeName.matches(':focus-visible')) placeName.blur(); }); // 目录关上后焦点会还到这里，接着按空格要能翻页
const back = sign('prev', '上一页', release(() => turn(-1)), 'pg-step is-prev');
const onward = sign('next', '下一页', release(() => turn(1)), 'pg-step is-next');
back.setAttribute('aria-keyshortcuts', 'ArrowLeft PageUp');
onward.setAttribute('aria-keyshortcuts', 'ArrowRight PageDown');
function labelStep(button, iconName, label, keyHint) {
  draw(button, iconName, `${label}（${keyHint}）`);
  button.setAttribute('aria-label', label);
}

const bar = make('div', 'pg-bar', { innerHTML: '<div class="pg-where"><b></b><span></span><button type="button" class="plain pg-back" hidden></button></div>' });
bar.setAttribute('role', 'group');
bar.setAttribute('aria-label', '翻到');
const [whereAt, whereNo, undo] = bar.firstChild.children;
const track = make('input', 'pg-track', { type: 'range', min: 1, max: 1, value: 1 });
track.setAttribute('aria-label', '翻到第几页');
const unit = unitOf(prev ?? next).slice(2) || '卷';
function volume(link, name) {
  const a = make('a', 'plain pg-vol', { textContent: name });
  if (link) a.href = link.href;
  else a.setAttribute('aria-disabled', 'true');
  return a;
}
bar.append(volume(prev, `上一${unit}`), track, volume(next, `下一${unit}`));
reader.after(headLine, footLine, back, onward, pull, bar);

const first = (i) => i * m.cols + 1; // 第 i 屏的头一页
const title = text.dataset.title.split('・').at(-1); // 「第一至十回・第一回　……」只写后半截
function render() {
  const h = heading();
  const name = (h && (document.querySelector(`.toc a[href="#${CSS.escape(h.id)}"]`) ?? h).textContent.trim()) || title;
  headLine.classList.toggle('is-off', !at); // 第一屏自己有篇名，不再写书眉
  if (headLine.childElementCount !== m.cols) headLine.replaceChildren(...(m.cols > 1 ? [bookName, placeName] : [placeName]));
  placeName.textContent = name;
  footLine.replaceChildren(...pageNumbers(at, m.cols, pages).map((s) => make('span', '', { textContent: s })));
  back.disabled = !at && !prev;
  onward.disabled = at === screens - 1 && !next;
  labelStep(back, 'prev', at || !prev ? '上一页' : unitOf(prev), '←');
  labelStep(onward, 'next', at < screens - 1 || !next ? '下一页' : unitOf(next), '→');
  track.max = String(screens);
  if (track.value !== String(at + 1)) track.value = String(at + 1);
  track.style.setProperty('--at', `${screens > 1 ? (at / (screens - 1)) * 100 : 100}%`);
  track.setAttribute('aria-valuetext', `第 ${first(at)} 页，共 ${pages} 页，${name}`);
  whereAt.textContent = name;
  whereAt.lang = text.lang;
  whereNo.textContent = `${first(at)} / ${pages}`;
}

// 拖到哪里翻到哪里，旁边留一个回去的口子，拖错了不用找。旧的 Safari 松手时不发 change，所以每次按下都重新记
let from = null;
track.addEventListener('pointerdown', () => { from = at; });
track.addEventListener('change', () => { from = null; });
track.addEventListener('input', () => {
  const to = from ??= at;
  go(Number(track.value) - 1, { instant: true });
  undo.hidden = to === at;
  undo.textContent = `回第 ${first(to)} 页`;
  undo.onclick = () => {
    undo.hidden = true;
    go(to, { instant: true });
    track.focus({ preventScroll: true });
  };
});

const HINT = 'dengxia:page-hint';
new MutationObserver(() => {
  if (root.dataset.readerChrome !== 'open') undo.hidden = true;
  else if (paged() && !get(HINT)) { quiet(); set(HINT, '1'); }
}).observe(root, { attributeFilter: ['data-reader-chrome'] });

let note = null;
let noteTimer = 0;
function say(message, ms = 1800) {
  quiet();
  note = make('p', 'pg-note', { textContent: message });
  note.setAttribute('role', 'status');
  document.body.append(note);
  noteTimer = setTimeout(quiet, ms);
}
function quiet() {
  clearTimeout(noteTimer);
  note?.remove();
  note = null;
}

/* ---- 切换钮：电脑在右上角和页头，手机在「版式」里 ---- */

const flip = release(() => window.__dengxiaPrefs?.update({ flow: paged() ? 'scroll' : 'page' }));
const corner = sign('spread', '左右翻页', flip, 'plain sign chrome-toggle flow-toggle');
const inBar = sign('spread', '左右翻页', flip, 'plain sign open-flow');
(document.querySelector('.chrome-toggle') ?? document.querySelector('.site')).after(corner);
document.querySelector('.open-prefs')?.before(inBar);
function dress() {
  for (const b of [corner, inBar]) {
    draw(b, paged() ? 'roll' : 'spread', paged() ? '上下滚动' : '左右翻页');
    b.hidden = 'flowOff' in root.dataset;
  }
}

/* ---- 窗口的高和软键盘 ---- */

// 有些手机浏览器的内核旧，不认 dvh，照窗口露出来的高排
if (!CSS.supports('height: 100dvh')) {
  const fit = () => root.style.setProperty('--pg-h', `${innerHeight}px`);
  fit();
  addEventListener('resize', fit);
}

// 有的安卓浏览器弹出键盘会把窗口压矮，写笔记时不跟着重排全卷
const writing = (el) => el?.matches?.('textarea, input:not([type="range"], [type="radio"], [type="checkbox"])');
document.addEventListener('focusin', (e) => {
  if (paged() && touch.matches && writing(e.target)) document.body.style.setProperty('--pg-h', `${document.body.offsetHeight}px`);
});
document.addEventListener('focusout', () => setTimeout(() => {
  if (!writing(document.activeElement)) document.body.style.removeProperty('--pg-h');
}, 300));

window.__dengxiaPager = { on: paged, turn, show, keep, sync, lift, rune, heading };

// 等同一批脚本都跑完，图层、白话和对照该收的收了，再数页
queueMicrotask(() => {
  const mark = takeMark();
  if (root.dataset.parallel === 'on' && beside.matches) root.dataset.flow = 'scroll';
  settle();
  dress();
  if (!paged()) return;
  open(mark);
  if (touch.matches && !get(HINT)) say('轻点中间，出目录和版式', 5000);
});
