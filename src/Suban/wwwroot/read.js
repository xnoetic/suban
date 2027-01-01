// 阅读页：记住读到哪里，目录跟着走。
import { icon } from './icon.js';
import { openPanel, closeOnOtherPanel, pager, setPanelOpen } from './reader-ui.js';
import { paged } from './flow.js';
import { incense } from './incense.js';
import { remember } from './progress.js';
import { get, set } from './store.js';

const text = document.querySelector('.text');
const toc = document.querySelector('.toc');
const nav = toc.querySelector('nav');
const heads = [...text.querySelectorAll('h2[id], h3[id]')];
const links = new Map([...nav.querySelectorAll('a[href^="#"]')].map((a) => [a.hash.slice(1), a]));
const here = () => nav.querySelector('[aria-current="location"]') ?? nav.querySelector('[aria-current="page"]');

/** 目录里的当前项露出来，只滚目录自己，不动正文。 */
function reveal(a) {
  if (!a || toc.scrollHeight <= toc.clientHeight) return;
  const [r, box] = [a.getBoundingClientRect(), toc.getBoundingClientRect()];
  const wide = matchMedia('(min-width: 1000px)').matches;
  const top = box.top + (wide ? 16 : 84);
  const bottom = box.bottom - 48;
  if (r.top < top || r.bottom > bottom) toc.scrollTop += r.top - top - (bottom - top - r.height) / 3;
}

// 键盘走到下面的章节时，让标题始终露出来。
nav.addEventListener('focusin', e => {
  if (e.target.matches(':focus-visible')) reveal(e.target);
});
addEventListener('pageshow', () => reveal(here()));

/** 读到的那一行上面最近的一段，从这一卷第几个字起。换了字号、换了设备也对得上。 */
const blocks = [...text.querySelectorAll('[data-at]')];
function rune() {
  if (pager()) return pager().rune();
  let [lo, hi] = [0, blocks.length];
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (blocks[mid].getBoundingClientRect().top <= innerHeight / 3) lo = mid + 1; else hi = mid;
  }
  return lo ? Number(blocks[lo - 1].dataset.at) : 0;
}

let current;
let kept;
let still = 0;
function keep() {
  clearTimeout(still);
  kept = rune();
  remember(text.dataset.book, {
    url: location.pathname + (current ? `#${current.id}` : ''),
    title: text.dataset.title + (current ? ` ${current.textContent}` : ''),
    lang: text.lang,
    at: text.dataset.place,
    volume: text.dataset.volume,
    heading: current?.id ?? '',
    rune: kept,
  });
}
function follow() {
  // 停下来三秒，这一节里读到哪一段也记上。翻页阅读每翻一页就记。
  clearTimeout(still);
  if (!pager()) still = setTimeout(() => { if (rune() !== kept) keep(); }, 3000);
  // 读到的那一行，算在视口上方三分之一。
  const line = innerHeight / 3;
  const at = pager() ? pager().heading() : heads.findLast((h) => h.getBoundingClientRect().top <= line) ?? null;
  if (at === current) {
    if (pager() && rune() !== kept) keep();
    return;
  }
  if (current) links.get(current.id)?.removeAttribute('aria-current');
  current = at;
  const link = at && links.get(at.id);
  link?.setAttribute('aria-current', 'location');
  reveal(link);
  place();
  keep();
}

let queued = false;
addEventListener('scroll', () => {
  if (queued) return;
  queued = true;
  requestAnimationFrame(() => { queued = false; follow(); });
}, { passive: true });
document.addEventListener('dengxia:page', follow);

// 朱线停在正在读的那一篇。
const glide = document.createElement('i');
glide.className = 'glide';
nav.append(glide);
function place() {
  const a = here();
  // 收起来的那组里没有位置，线停在最外层可见的章节标题或组名旁边
  let box = a;
  if (box?.checkVisibility?.({ contentVisibilityAuto: true }) === false) {
    let d = box.closest('details');
    while (d) {
      const candidate = d.classList.contains('within') ? d.previousElementSibling : d.querySelector(':scope > summary');
      if (candidate?.checkVisibility?.({ contentVisibilityAuto: true }) !== false) { box = candidate; break; }
      d = d.parentElement?.closest('details');
    }
  }
  if (!box) return;
  const [r, n] = [box.getBoundingClientRect(), nav.getBoundingClientRect()];
  if (!r.height) return;
  glide.style.height = `${r.height - 12}px`;
  glide.style.translate = `0 ${r.top - n.top + 6}px`;
}

// 窄屏上目录占满一屏，选了一项就收起；打开时先看到正在读的那一篇；同时兼容不支持原生 [popover] 的旧版 iOS。
const tocNative = 'popover' in HTMLElement.prototype && typeof toc.showPopover === 'function' && CSS.supports?.('selector(:popover-open)');
const tocTriggers = [...document.querySelectorAll('.open-toc, .toc-dock')];
const tocDock = document.querySelector('.toc-dock');
const shutToc = toc.querySelector('.shut');
let lastTocTrigger = null;
closeOnOtherPanel('toc', () => setToc(false));
function syncTocExpanded(open) {
  for (const btn of tocTriggers) btn.setAttribute('aria-expanded', String(open));
}
function setToc(open, trigger = null) {
  if (open && trigger) lastTocTrigger = trigger;
  if (tocNative) {
    if (open) { if (!toc.matches(':popover-open')) toc.showPopover(); }
    else if (toc.matches(':popover-open')) toc.hidePopover();
    return;
  }
  if (open) openPanel('toc');
  toc.classList.toggle('open', open);
  document.body.classList.toggle('toc-open', open);
  syncTocExpanded(open);
  setPanelOpen('toc', open);
  if (open) { reveal(here()); place(); shutToc.focus({ preventScroll: true }); }
}
syncTocExpanded(false);
toc.addEventListener('click', (e) => { if (e.target.closest('a')) setToc(false); });
// 原生 popover 不会拦住 Tab。焦点离开全屏或对照抽屉目录时，先让出它要去的位置。
toc.addEventListener('focusout', (e) => {
  if (e.relatedTarget && !toc.contains(e.relatedTarget) && (matchMedia('(max-width: 999px)').matches || paged() || document.documentElement.dataset.parallel === 'on'))
    setToc(false);
});
// 鼠标点过固定目录钮不留焦点，关上目录后接着按空格是翻页，不是又打开目录；键盘走上去的照旧。
let dockPressed = false;
tocDock?.addEventListener('pointerdown', () => { dockPressed = true; });
for (const type of ['pointerup', 'pointercancel', 'keydown']) addEventListener(type, () => { dockPressed = false; }, true); // Safari 点按钮不给焦点，记号要自己清
tocDock?.addEventListener('focus', () => { if (dockPressed || !tocDock.matches(':focus-visible')) tocDock.blur(); });
if (tocNative) {
  toc.addEventListener('beforetoggle', (e) => { if (e.newState === 'open') openPanel('toc'); });
  toc.addEventListener('toggle', (e) => {
    const open = e.newState === 'open';
    syncTocExpanded(open);
    setPanelOpen('toc', open);
    if (open) { reveal(here()); place(); shutToc.focus({ preventScroll: true }); }
  });
} else {
  let tocByPointer = false;
  for (const btn of tocTriggers) {
    btn.addEventListener('click', (e) => { tocByPointer = e.detail > 0; setToc(!toc.classList.contains('open'), btn); });
  }
  shutToc?.addEventListener('click', () => setToc(false));
  // 冒泡时再关：reader-chrome.js 要先看到目录还开着，这一下才只关目录，不顺带展开顶栏。
  document.addEventListener('pointerdown', (e) => {
    if (!toc.classList.contains('open')) return;
    if (toc.contains(e.target) || tocTriggers.some((b) => b.contains(e.target))) return;
    setToc(false);
  });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && toc.classList.contains('open')) {
      setToc(false);
      const back = lastTocTrigger ?? tocTriggers[0];
      if (!tocByPointer || back !== tocDock) back?.focus();
    }
  });
}
matchMedia('(min-width: 1000px)').addEventListener('change', () => setToc(false));
document.addEventListener('dengxia:flow-change', () => { setToc(false); follow(); });
addEventListener('pageshow', () => setToc(false));

incense(document.querySelector('.page'));
new ResizeObserver(place).observe(nav);

reveal(here());
if (!paged()) follow(); // 翻页阅读等 pager.js 翻到上次那一页再算
place();
requestAnimationFrame(() => nav.classList.add('ready'));

// 白话释义一键展开／收起，默认展开并记住读者偏好，同时与「批校」里的白话开关保持双向同步。
const glossToggle = document.querySelector('.gloss-toggle');
if (glossToggle) {
  glossToggle.hidden = false;
  const boxes = [...text.querySelectorAll('details.gloss')];
  const key = 'gloss:open';
  const name = glossToggle.dataset.name || '白话'; // 宿主可以给这一层改名
  const sync = () => {
    const anyOpen = boxes.some((d) => d.open && !d.classList.contains('layer-hidden'));
    glossToggle.setAttribute('aria-pressed', String(anyOpen));
    const label = (anyOpen ? '收起' : '展开') + name;
    if (glossToggle.textContent !== label) glossToggle.replaceChildren(icon(anyOpen ? 'fold' : 'unfold'), label);
    document.dispatchEvent(new CustomEvent('dengxia:gloss-state', { detail: { open: anyOpen } }));
  };
  if (get(key) === '0') boxes.forEach((d) => { d.open = false; });
  sync();
  glossToggle.addEventListener('click', () => {
    const next = !boxes.some((d) => d.open && !d.classList.contains('layer-hidden'));
    boxes.forEach((d) => { d.open = next; });
    set(key, next ? '1' : '0');
    document.dispatchEvent(new CustomEvent('dengxia:gloss-toggle', { detail: { open: next } }));
    sync();
  });
  document.addEventListener('dengxia:gloss-layer', (e) => {
    const show = Boolean(e.detail?.show);
    if (show) {
      boxes.forEach((d) => { d.open = true; });
      set(key, '1');
    }
    sync();
  });
  boxes.forEach((d) => d.addEventListener('toggle', sync));
}
