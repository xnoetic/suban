// 选中文字后的工具条，和读者自己的划线、笔记。存在这台设备的浏览器里，读者开启了同步才另存一份到账户（sync.js）。
//
// 位置按「这一卷第几个字」记，不按页面结构记：节选版和完整版、简体和繁体，划在同一个地方。
import { draw, sign } from './icon.js';
import { marksKey } from './bench-marks.js';
import { get, set } from './store.js';
// 跳过所有 [data-ui] 注入微标，并在跨过收起的夹注时精确切分前后偏移，保证 0 字符漂移。
import { countRunes as count, mergeParts as union, touchesParts as touches, visiblePartsFromSegments, recoverMark } from './marks-offset.js';
import { autoScrollSpeed, hitTestChar, initialWordBounds, mergeLineRects, updateSelectionSpan } from './touch-select-core.js';

import { canShare, defaultPublic, loadMyLikes, shareRow, usual } from './share.js';
import { draftNote, editNote, isDraft, strictest } from './share-core.js';
import { bring, clearReveal, closeOnOtherPanel, focusPassage, hasBox, headerBottom, openPanel, pager, revealPassage } from './reader-ui.js';
import { flatPoint, flatRect, metrics, paged, rawTextNodes, realRect, rectOf, view } from './flow.js';

const text = document.querySelector('.text');
const page = document.querySelector('.page');
const { book, name, volume, title } = text.dataset;
const key = marksKey(book);
const touch = matchMedia('(pointer: coarse), (hover: none)');

/** 这一段原文的纯文本（与后端 Library.PlainText 一字不差）。 */
function rawTextOf(el) {
  return rawTextNodes(el).map((n) => n.data).join('');
}

// display:none 的注家、收起的夹注与折叠的教材注释仍占用原书字位，只把看得到的字写入新划线。
function isHiddenRaw(node) {
  const layer = node.parentElement.closest('.inote-raw, .fnref-raw, .quote-raw, .fn-def-block, .fn-section-body, [data-author]');
  return layer && !hasBox(layer);
}

/** 将 UTF-16 code unit 偏移换算为 Unicode 标量值（Rune）下标。 */
const utf16ToRune = (str, offset) => count(str.slice(0, offset));

const blocks = [...text.querySelectorAll('[data-at]')].map((el) => {
  const at = Number(el.dataset.at);
  return { el, at, end: at + count(rawTextOf(el)) };
});

/* ---- 存取 ---- */

let marks = load();
let unsaved = false;
const lost = '浏览器没有让存下来，关掉页面就没了';
/** 本机存不下。开启了同步的，等账户收下了再说；没收下就照实说会丢。 */
async function warn() {
  const kept = await window.__dengxiaSync?.hold();
  say(kept ? '这台设备存不下，已存到账户里' : lost);
}

function load() {
  try {
    const all = JSON.parse(get(key));
    if (!Array.isArray(all)) return [];
    if (!location.pathname.includes('/full/')) return all;
    return all.map(m => recoverMark(m, volume, text.lang, quote));
  } catch { return []; }
}
/** 动手改之前重新读一遍，免得盖掉别处刚改的。本机存不下的时候读到的是旧的，就用手上这一份。 */
const fresh = () => (unsaved ? marks : load());
function save() {
  unsaved = !set(key, JSON.stringify(marks));
}
addEventListener('storage', (e) => {
  if (e.key !== key && e.key !== null) return;
  marks = fresh();
  paint();
});

/* ---- 选中的文字和字数位置互相换算 ---- */

/** 选区落在哪几段的第几个字。图、命例、目录和收起的夹注都不算，且后续偏移保持绝对精确。 */
function partsOf(range) {
  let effective = range;
  const startMath = (range.startContainer instanceof Element ? range.startContainer : range.startContainer?.parentElement)?.closest?.('.math-render')?.closest?.('.math');
  const endMath = (range.endContainer instanceof Element ? range.endContainer : range.endContainer?.parentElement)?.closest?.('.math-render')?.closest?.('.math');
  if (startMath || endMath) {
    effective = range.cloneRange();
    if (startMath) effective.setStartBefore(startMath);
    if (endMath) effective.setEndAfter(endMath);
  }
  const parts = [];
  for (const b of blocks) {
    if (!effective.intersectsNode(b.el)) continue;
    const nodes = rawTextNodes(b.el);
    const segments = [];
    for (const node of nodes) {
      const len = count(node.data);
      let selFrom = 0;
      let selTo = 0;
      if (effective.intersectsNode(node)) {
        const nodeRange = document.createRange();
        nodeRange.selectNodeContents(node);
        const startCmp = effective.compareBoundaryPoints(Range.START_TO_START, nodeRange);
        const endCmp = effective.compareBoundaryPoints(Range.END_TO_END, nodeRange);
        selFrom = startCmp > 0 && effective.startContainer === node ? utf16ToRune(node.data, effective.startOffset) : 0;
        selTo = endCmp < 0 && effective.endContainer === node ? utf16ToRune(node.data, effective.endOffset) : len;
      }
      segments.push({ text: node.data, hidden: isHiddenRaw(node), selFrom, selTo });
    }
    parts.push(...visiblePartsFromSegments(b.at, segments));
  }
  return parts;
}

/** 同段中间略过收起的字，只有换段才换行。 */
function quote(parts) {
  const lines = [];
  for (const b of blocks) {
    const runs = parts.filter(([from, to]) => b.at < to && b.end > from);
    if (!runs.length) continue;
    const raw = [...rawTextOf(b.el)];
    lines.push(runs.map(([from, to]) => raw.slice(Math.max(0, from - b.at), to - b.at).join('')).join(''));
  }
  return lines.join('\n');
}

/* ---- 画在原文上 ---- */

/** 临时标出来的：正在问的那句、回答里点到的那句。不存。 */
let asked = null;
let cited = null;

function wrap(parts, make) {
  for (const [from, to] of parts) {
    for (const b of blocks) {
      if (b.at >= to || b.end <= from) continue;
      const nodes = rawTextNodes(b.el);
      let at = b.at;
      for (const node of nodes) {
        const chars = [...node.data];
        const [s, e] = [Math.max(0, from - at), Math.min(chars.length, to - at)];
        at += chars.length;
        if (s >= e) continue;
        const part = node.splitText(chars.slice(0, s).join('').length);
        part.splitText(chars.slice(s, e).join('').length);
        const el = make();
        part.replaceWith(el);
        el.append(part);
      }
    }
  }
}

const here = () => marks.filter((m) => m.volume === volume);
const elementsOf = (id) => [...text.querySelectorAll(`mark[data-id="${CSS.escape(id)}"]`)];

function paint(fresh) {
  blockCharsCache = new WeakMap();
  text.querySelectorAll('.dot').forEach((d) => d.remove());
  for (const el of text.querySelectorAll('mark')) {
    const parent = el.parentNode;
    el.replaceWith(...el.childNodes);
    parent.normalize();
  }
  for (const m of here()) {
    wrap(m.parts, () => {
      const el = document.createElement('mark');
      el.dataset.id = m.id;
      if (m.id === fresh) el.className = 'fresh';
      return el;
    });
    const last = elementsOf(m.id).at(-1);
    if (!last || (!m.note && !isDraft(m))) continue;
    const dot = document.createElement('button');
    dot.type = 'button';
    dot.className = 'dot';
    dot.dataset.id = m.id;
    dot.dataset.ui = '1';
    dot.setAttribute('aria-label', '看这里的笔记');
    // 放在夹注、弹出注释或公式外面，藏在注里的旧笔记也能从手机上找到。
    const end = last.closest('sb-punct') ?? last;
    (end.closest('.inote, .fnref, .math, ruby') ?? end).after(dot);
  }
  for (const [parts, kind] of [[asked, 'asked'], [cited, 'cited']]) {
    if (parts) wrap(parts, () => Object.assign(document.createElement('mark'), { className: kind }));
  }
  for (const mathEl of text.querySelectorAll('.math')) {
    mathEl.classList.toggle('has-mark', Boolean(mathEl.querySelector('.math-raw mark[data-id]')));
    mathEl.classList.toggle('has-asked', Boolean(mathEl.querySelector('.math-raw mark.asked')));
    mathEl.classList.toggle('has-cited', Boolean(mathEl.querySelector('.math-raw mark.cited')));
  }
  slips();
  document.dispatchEvent(new CustomEvent('dengxia:marks-painted'));
}

/* ---- 改动 ---- */

/** 划一处。和已有的划线重叠时并成一处，笔记也并在一起。 */
function add(parts) {
  marks = fresh();
  const old = here().filter((m) => touches(m.parts, parts));
  const hadDraft = old.some((m) => isDraft(m));
  const combined = old.map((m) => draftNote(m)).filter(Boolean).join('\n\n');
  const mark = {
    id: old[0]?.id ?? crypto.randomUUID(),
    volume,
    parts: union([...old.flatMap((m) => m.parts), ...parts]),
    note: combined,
    title: old[0]?.title ?? title,
    url: old[0]?.url ?? text.dataset.url ?? location.pathname,
    lang: text.lang,
    made: old[0]?.made ?? Date.now(),
  };
  // 并在一起按最严的那一条，私密的不会被旁边公开的带出去；公开的改了区间或与别条相并，退回私密重选。
  const same = old.length === 1 && String(old[0].parts) === String(mark.parts);
  const seen = old.length ? strictest(old.map((m) => m.visibility)) : usual();
  // 草稿和私密的并在一起，字都留着，但不再等着发表。
  const staged = old.every((m) => isDraft(m) || strictest([m.visibility]) !== 'private');
  if (hadDraft) {
    if (same && old[0].visibility === 'public') {
      mark.note = old[0].note;
      mark.visibility = 'public';
      if (old[0].moderation) mark.moderation = old[0].moderation;
      mark.draft = old[0].draft;
    } else if (combined && staged) {
      mark.draft = true;
    }
  } else if (seen === 'anonymous') mark.visibility = 'anonymous';
  else if (seen === 'public' && same) Object.assign(mark, { visibility: 'public', ...(old[0].moderation && { moderation: old[0].moderation }) });
  mark.text = quote(mark.parts);
  marks = [...marks.filter((m) => !old.includes(m)), mark];
  save();
  return mark;
}

function remove(id) {
  marks = fresh();
  const gone = marks.find((m) => m.id === id);
  marks = marks.filter((m) => m.id !== id);
  save();
  paint();
  return gone;
}

function write(id, note) {
  marks = fresh();
  const i = marks.findIndex((x) => x.id === id);
  if (i < 0) return;
  marks[i] = { ...editNote(marks[i], note, { defaultPublic: defaultPublic(), sharing: canShare() }), edited: Date.now() };
  save();
}

/** 换谁能看到，或点击对勾正式发表。 */
function share(next) {
  marks = fresh();
  const i = marks.findIndex((x) => x.id === next.id);
  // 别的标签页刚改过字，就不照这里旧的几句改，免得盖掉。
  if (i < 0 || draftNote(marks[i]).trim() !== draftNote(next).trim()) {
    paint();
    say('这条刚在别处改过，请看过再选');
    return false;
  }
  const { visibility, moderation, draft, ...rest } = marks[i];
  marks[i] = {
    ...rest,
    note: next.note ?? '',
    ...(next.visibility && { visibility: next.visibility }),
    ...(next.moderation && { moderation: next.moderation }),
    ...(next.draft !== undefined && { draft: next.draft }),
    edited: Date.now(),
  };
  if (blank === next.id) blank = null; // 选过给谁看或发表过，就不是空签条了
  save();
  slips();
  if (unsaved) warn();
  return true;
}

/* ---- 笔记：宽屏贴在纸右边，窄屏点开才出现在那句下面 ---- */

const board = document.createElement('div');
board.className = 'slips';
page.append(board);
let opened = null; // 窄屏上打开的那一条
let blank = null; // 刚从「笔记」划出来、还没写字的那一条；不写就一起收掉
let externalRailLayout = null; // 宽屏统一旁批避让排版器注册入口
let myLikes = {};
if (canShare() && !book.startsWith('w:')) {
  loadMyLikes(book).then((got) => {
    myLikes = got;
    if (Object.keys(myLikes).length) slips();
  });
}

function slips() {
  const keep = new Set();
  for (const m of here()) {
    const shown = draftNote(m);
    if (!shown && !isDraft(m) && m.id !== opened) continue;
    keep.add(m.id);
    let el = board.querySelector(`[data-id="${CSS.escape(m.id)}"]`);
    if (!el) {
      el = document.createElement('div');
      el.className = 'slip';
      el.dataset.id = m.id;
      el.innerHTML = '<textarea rows="1" placeholder="写在这里"></textarea>';
      if (canShare()) el.append(shareRow(share));
      el.append(sign('shut', '收起', b => closeSlip(b), 'plain sign slip-shut'));
      board.append(el);
    }
    const shareEl = el.querySelector('.share');
    shareEl?.update(m);
    shareEl?.setLikes(myLikes[m.id]);
    const area = el.firstChild;
    area.setAttribute('aria-label', `笔记：${[...m.text].slice(0, 30).join('')}`);
    if (document.activeElement !== area) area.value = shown;
    else if (area.value.trim() !== shown) {
      // 别的设备也改了这一条，并好的换进来，光标留在原来那几个字后面。
      const back = area.value.length - area.selectionEnd;
      area.value = shown;
      area.selectionStart = area.selectionEnd = Math.max(0, shown.length - back);
    }
  }
  for (const el of [...board.children]) if (!keep.has(el.dataset.id)) el.remove();
  place();
}

function visualAnchorOf(markEl) {
  const renderedMath = markEl?.closest?.('.math[data-rendered="1"]');
  return renderedMath ?? markEl;
}

function collectSlipRows(sheet, wide) {
  const rows = [...board.children].map((el) => {
    const on = elementsOf(el.dataset.id).map(visualAnchorOf);
    const visible = on.filter(hasBox);
    const anchor = on[0]?.closest('.inote, .math');
    const first = visible[0] ?? anchor;
    const last = visible.at(-1) ?? anchor;
    el.hidden = !first?.getClientRects().length || (!wide && el.dataset.id !== opened);
    if (el.hidden) return { el, y: 0 };
    const [head, tail] = [first.getClientRects()[0], [...last.getClientRects()].at(-1)];
    return { el, y: (wide ? head.top - 10 : tail.bottom + 10) - sheet.top, head, tail };
  }).filter((r) => !r.el.hidden);
  for (const { el } of rows) {
    const area = el.firstChild;
    area.style.height = 'auto';
    area.style.height = `${area.scrollHeight}px`;
    el.classList.toggle('more', area.scrollHeight > area.clientHeight + 2);
  }
  return rows;
}

function place() {
  const [sheet, column] = [page.getBoundingClientRect(), text.getBoundingClientRect()];
  const hasSlips = board.children.length > 0;
  page.classList.toggle('has-slips', hasSlips);
  if (paged()) { placeOnPage(sheet); return; }
  if (externalRailLayout) {
    externalRailLayout({ sheet, column, board, opened, collectSlipRows });
    return;
  }
  const room = document.documentElement.clientWidth - column.right - 36;
  const wide = room >= 168;
  board.classList.toggle('beside', wide);
  board.style.setProperty('--w', `${wide ? Math.min(room, 272) : column.width}px`);
  board.style.setProperty('--x', `${(wide ? column.right + 24 : column.left) - sheet.left}px`);
  const rows = collectSlipRows(sheet, wide).sort((a, b) => a.y - b.y);
  // 挨得近的往下让。
  let free = 0;
  for (const { el, y } of rows) {
    const top = Math.max(y, free);
    el.style.translate = `0 ${top}px`;
    free = top + el.offsetHeight + 12;
  }
}

/** 翻页阅读没有纸边可贴，点开的那一条放在那一句下面；下面放不下就放上面，总归留在这一页里。 */
function placeOnPage(sheet) {
  const m = metrics();
  page.classList.remove('has-rail');
  board.classList.remove('beside');
  board.style.setProperty('--w', `${m.width}px`);
  board.style.setProperty('--x', `${m.left - sheet.left}px`);
  for (const { el, head, tail } of collectSlipRows(sheet, false)) {
    const high = el.offsetHeight;
    const [at, end] = [flatRect(tail, m), m.top + m.height];
    let top = tail.bottom + 10;
    if (top + high > end) top = head.top - 10 - high >= m.top ? head.top - 10 - high : Math.max(m.top, end - high);
    el.style.translate = `${tail.left - at.left}px ${top - sheet.top}px`;
  }
}

addEventListener('dengxia:share-resize', () => place());

/** 第 from 到第 to 个字现在看得见的那几截，收起的夹注和关掉的注家不算。 */
function rangesOf(from, to) {
  const out = [];
  for (const b of blocks) {
    if (b.at >= to || b.end <= from) continue;
    let at = b.at;
    for (const node of rawTextNodes(b.el)) {
      const chars = [...node.data];
      const [s, e] = [Math.max(0, from - at), Math.min(chars.length, to - at)];
      at += chars.length;
      if (s >= e || isHiddenRaw(node)) continue;
      const range = document.createRange();
      range.setStart(node, chars.slice(0, s).join('').length);
      range.setEnd(node, chars.slice(0, e).join('').length);
      out.push(range);
    }
  }
  return out;
}

/** 在第 to 个字后面放一个小标。落在夹注、校记、互引和正文链接里的放到它们外面，不拆开别人的词。 */
function pinAt(to, pin) {
  const last = rangesOf(to - 1, to)[0];
  const block = last && blocks.find((b) => b.at < to && b.end >= to)?.el;
  if (!block) return false;
  const { endContainer: node, endOffset } = last;
  let outer = null;
  for (let el = node.parentElement; el && el !== block; el = el.parentElement) if (el.matches('sb-punct, .inote, .vref, .xref, .text-link, ruby')) outer = el;
  const mark = node.parentElement.closest('mark');
  if (outer) outer.after(pin);
  else if (mark && node === mark.lastChild && endOffset === node.length) mark.after(pin);
  else {
    if (endOffset < node.length) node.splitText(endOffset);
    node.after(pin);
  }
  blockCharsCache = new WeakMap();
  return true;
}
function unpin(pin) {
  const parent = pin.parentNode;
  pin.remove();
  parent?.normalize();
  blockCharsCache = new WeakMap();
}

window.__dengxiaMarks = {
  place,
  rangesOf,
  pinAt,
  unpin,
  hasSlips: () => board.children.length > 0,
  setRailLayout(fn) {
    externalRailLayout = typeof fn === 'function' ? fn : null;
    place();
  },
};

function edit(id) {
  openPanel('slip');
  opened = id;
  slips();
  const area = board.querySelector(`[data-id="${CSS.escape(id)}"] textarea`);
  area?.focus({ preventScroll: true });
  const rect = area?.getBoundingClientRect();
  if (rect && !paged() && (rect.top < headerBottom() || rect.bottom > innerHeight))
    area.scrollIntoView({ block: 'nearest' });
  area?.setSelectionRange(area.value.length, area.value.length);
}

board.addEventListener('input', (e) => {
  const { id } = e.target.parentNode.dataset;
  if (!e.target.matches('.slip > textarea')) return; // 起笔名的那一格不是笔记
  write(id, e.target.value.trim());
  const m = marks.find((x) => x.id === id);
  if (m) e.target.parentNode.querySelector('.share')?.update(m);
  place();
});
board.addEventListener('focusin', (e) => { light(e.target.closest('.slip').dataset.id); place(); });
/** 写完了：窄屏收起来；从「笔记」开始却一个字没写的，连划线一起收掉。 */
function done(id) {
  light(null);
  if (opened === id) opened = null;
  const m = marks.find((x) => x.id === id);
  if (m && !draftNote(m) && blank === id) remove(id);
  else paint();
  if (blank === id) blank = null;
  if (unsaved) warn();
}
board.addEventListener('focusout', (e) => {
  const slip = e.target.closest('.slip');
  // 等这次点击先落到别处再收，免得脚下的东西挪动。
  if (!slip.contains(e.relatedTarget)) setTimeout(() => {
    if (slip.isConnected && !slip.contains(document.activeElement)) done(slip.dataset.id);
  });
});
function closeSlip(target) {
  const id = target.closest('.slip').dataset.id;
  done(id);
  text.querySelector(`.dot[data-id="${CSS.escape(id)}"]`)?.focus({ preventScroll: true });
}
board.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { e.stopPropagation(); closeSlip(e.target); }
  else if (e.key === 'Enter' && (e.metaKey || e.ctrlKey) && e.target.matches('.slip > textarea')) {
    const shareEl = e.target.parentNode.querySelector('.share');
    if (shareEl?.dataset.draft === '1') {
      e.preventDefault();
      shareEl.publish?.();
    }
  }
});
closeOnOtherPanel('slip', () => { if (opened && !board.classList.contains('beside')) done(opened); });
let slipTap = null;
const reading = document.body.classList.contains('reading');
const mac = /Mac|iPhone|iPad/i.test(navigator.userAgent);
const secondary = (e) => e.pointerType === 'mouse' && (e.button !== 0 || (mac && e.ctrlKey));
document.addEventListener('pointerdown', (e) => {
  if (secondary(e)) return;
  slipTap = opened && !board.contains(e.target) && !e.target.closest?.('.dot') ? [e.clientX, e.clientY] : null;
});
document.addEventListener('pointerup', (e) => {
  if (!slipTap || secondary(e)) return;
  const moved = Math.hypot(e.clientX - slipTap[0], e.clientY - slipTap[1]);
  slipTap = null;
  if (moved < 10 && opened && !board.contains(e.target) && !e.target.closest?.('.dot')) done(opened);
});
board.addEventListener('pointerover', (e) => light(e.target.closest('.slip')?.dataset.id));
board.addEventListener('pointerleave', () => light(document.activeElement.closest?.('.slip')?.dataset.id));
text.addEventListener('pointerover', (e) => light(e.target.closest('mark')?.dataset.id));

/** 鼠标在笔记上，原文那一句跟着亮；反过来也一样。 */
function light(id) {
  for (const el of page.querySelectorAll('mark[data-id], .slip')) el.classList.toggle('lit', el.dataset.id === id);
}

/* ---- 工具条 ---- */

const tools = document.createElement('div');
tools.className = 'tools';
tools.setAttribute('role', 'toolbar');
tools.setAttribute('aria-label', '选中的文字');
tools.hidden = true;
page.append(tools);

/* ---- 触屏自绘选字与拖拽手柄（屏蔽移动端系统长按菜单后仍可顺畅选字划线） ---- */

const touchLayer = document.createElement('div');
touchLayer.className = 'touch-sel';
touchLayer.setAttribute('aria-hidden', 'true');
touchLayer.hidden = true;
const touchBoxes = document.createElement('div');
touchBoxes.className = 'touch-sel-boxes';
const startHandle = document.createElement('div');
startHandle.className = 'touch-handle is-start';
const endHandle = document.createElement('div');
endHandle.className = 'touch-handle is-end';
touchLayer.append(touchBoxes, startHandle, endHandle);
page.append(touchLayer);

let blockCharsCache = new WeakMap();
const measureRange = document.createRange();
let touchMode = touch.matches;
let touchSel = null; // { first: number, last: number, rects: Rect[], parts: [number, number][] }
let touchDrag = null; // { mode: 'longpress'|'start'|'end', id: number, initFirst, initLast, fixed, offX, offY, startX, startY, moved, clientX, clientY, raf }
let longPress = null; // { id: number, x: number, y: number, block: object, timer: number }
let dismissTap = null; // { x: number, y: number, interactive: boolean }
let suppressClick = null; // { until: number, x: number, y: number }
let lastTouchAt = 0;

function syncTouchMode(on) {
  touchMode = Boolean(on);
  // 写明 0 才能盖过 read.css 里按 (pointer: coarse) 起的首帧规则：平板接了鼠标时仍用原生选字。
  document.documentElement.dataset.touchSelect = touchMode ? '1' : '0';
}
syncTouchMode(touch.matches);
touch.addEventListener('change', (e) => {
  if (!e.matches) clearTouchSel();
  syncTouchMode(e.matches);
});

let now = null;
let timer = 0;

function show(parts, rects, mark) {
  openPanel('tools');
  now = { parts, mark, firstTab: true };
  tools.classList.remove('notice');
  buttons([
    mark ? ['去掉', drop, 'gone'] : ['划线', line, 'line'],
    ['笔记', note, 'note'],
    ['复制', copy, 'copy'],
    ['分享', sharePicture, 'share'],
    ...(text.dataset.ask === 'True' ? [['问 AI', ask, 'ask']] : []), // 没有配置密钥时是 False
  ]);
  stand(rects);
}

function buttons(list) {
  clearTimeout(timer);
  tools.replaceChildren(...list.map(([label, run, name]) => {
    if (!run) return Object.assign(document.createElement('span'), { textContent: label });
    return sign(name, label, run, 'sign');
  }));
}

/** 鼠标：在选中的第一行上面。手指：在最后一行下面，避开手柄与视口底边，贴近底边时自动翻到上方或视口内。 */
function stand(rects) {
  const sheet = page.getBoundingClientRect();
  let boxes = [...rects].filter((r) => r.width > 1);
  if (!boxes.length) return;
  // 选了不止一页的，工具条跟着露在眼前的那几行
  if (paged()) {
    const inView = boxes.filter((r) => r.right > 0 && r.left < innerWidth);
    if (inView.length) boxes = inView;
  }
  tools.hidden = false;
  const head = headerBottom();
  const h = tools.offsetHeight;
  const isTouch = Boolean(touchSel) || touch.matches;
  const belowGap = touchSel ? 34 : (touch.matches ? 28 : 10);
  const aboveGap = touchSel ? 30 : (touch.matches ? 14 : 10);
  const first = boxes.find((r) => r.top > head + h + aboveGap + 4);
  const last = boxes.at(-1);
  const viewH = window.visualViewport?.height ?? innerHeight;
  const belowTop = last.bottom + belowGap;
  let y;
  if (isTouch) {
    y = belowTop + h <= viewH - 16 ? belowTop
      : first ? first.top - h - aboveGap
      : Math.max(head + 8, viewH - h - 16);
  } else {
    y = first ? first.top - h - 10 : Math.min(belowTop, viewH - h - 12);
  }
  const box = y >= last.bottom ? last : (first ?? last);
  const wide = tools.offsetWidth;
  const x = Math.max(12, Math.min(document.documentElement.clientWidth - wide - 12, box.left + box.width / 2 - wide / 2));
  tools.style.left = `${x - sheet.left - page.clientLeft}px`;
  tools.style.top = `${y - sheet.top - page.clientTop}px`;
}

function hide() {
  clearTimeout(timer);
  if (tools.hidden) return;
  if (tools.contains(document.activeElement)) document.activeElement.blur();
  tools.hidden = true;
  tools.classList.remove('notice');
  now = null;
}

function say(message, action) {
  tools.hidden = false;
  tools.classList.add('notice');
  tools.style.left = '';
  tools.style.top = '';
  buttons([[message], ...(action ? [action] : [])]);
  timer = setTimeout(hide, 6000);
}

const clear = () => {
  clearTouchSel();
  const s = getSelection();
  if (s && !s.isCollapsed && !document.activeElement?.closest?.('input, textarea, [contenteditable]')) {
    s.removeAllRanges();
  }
};

function line() {
  const m = add(now.parts);
  clear();
  paint(m.id);
  if (unsaved) warn();
  else hide();
}
function drop() {
  const gone = remove(now.mark.id);
  if (!gone) return hide();
  say(draftNote(gone) ? '划线和笔记去掉了' : '去掉了', ['撤销', () => {
    marks = [...load(), gone];
    save();
    paint();
    hide();
  }, 'undo']);
}
function note() {
  const had = now.mark;
  const m = had ?? add(now.parts);
  if (!had && !m.note) blank = m.id;
  clear();
  hide();
  opened = m.id;
  paint(had ? undefined : m.id);
  edit(m.id);
}
async function copyText(str) {
  if (navigator.clipboard?.writeText) {
    try {
      await navigator.clipboard.writeText(str);
      return true;
    } catch {}
  }
  const box = document.createElement('textarea');
  box.value = str;
  box.setAttribute('readonly', '');
  box.style.cssText = 'position:fixed;top:-9999px;left:-9999px;opacity:0;';
  document.body.append(box);
  box.focus({ preventScroll: true });
  box.select();
  let ok = false;
  try { ok = document.execCommand('copy'); } catch {}
  box.remove();
  return ok;
}
async function copy(button) {
  const from = `《${name}》${title}`;
  if (await copyText(`${quote(now.parts)}\n——${from}`)) {
    draw(button, 'done', '已复制');
    timer = setTimeout(() => { clear(); hide(); }, 900);
  } else {
    say('没有复制成功，请稍后再试');
  }
}
async function sharePicture() {
  if (!now) return;
  const { parts, mark } = now;
  const textQuote = quote(parts);
  if (!textQuote.trim()) return;
  const source = blocks.findLast((b) => b.at < parts.at(-1)[1])?.el;
  clear();
  hide();
  const current = openPanel('share-card');
  try {
    const { openShareCard } = await import('./share-card.js');
    if (!current()) return;
    openShareCard({
      quote: textQuote,
      note: draftNote(mark),
      bookTitle: name,
      chapterTitle: title,
      author: text.dataset.by ?? '',
      lang: text.lang,
      paper: text.dataset.paper ?? '',
      ink: text.dataset.ink ?? '',
      coverUrl: text.dataset.coverUrl ?? '',
      isPublic: Boolean(text.dataset.shareUrl),
      sharePath: text.dataset.shareUrl ?? '',
      parts,
    }, () => { if (source) focusPassage(source); });
  } catch {
    if (current()) say('分享功能暂时无法载入，请稍后再试');
  }
}
/** 交给问 AI 的几样：原文在哪里、怎样标出来、怎样存进笔记。 */
const reader = {
  quote,
  find,
  seen,
  touches,
  show: (p) => { asked = p; paint(); },
  cite: (p) => {
    cited = p;
    paint();
    if (p) bring(revealPassage([...text.querySelectorAll('mark.cited')]), {
      behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth',
    });
    else clearReveal();
  },
  keep: (parts, answer) => {
    const m = add(parts);
    write(m.id, [draftNote(m), `AI 答：${answer}`].filter(Boolean).join('\n\n'));
    paint();
  },
};
const asking = text.dataset.ask === 'True' ? import('./ask.js').then(({ start }) => start(reader)) : null;
async function ask() {
  const { parts } = now;
  clear();
  hide();
  const current = openPanel('ask');
  const panel = await asking;
  if (current()) panel?.open(parts);
}

/** 正读到的地方：露在屏幕上的那几段，两头收在断句处，不超过 1200 字。 */
function seen() {
  const m = metrics();
  const { top, bottom } = view(m);
  const parts = [];
  let room = 1200;
  let near = null;
  for (const b of blocks) {
    const r = rectOf(b.el, m);
    if (!r.height || !hasBox(b.el)) continue;
    const off = Math.max(top - r.bottom, r.top - bottom, 0);
    if (!near || off < near.off) near = { b, off };
    if (r.top >= bottom) break;
    if (r.bottom <= top) continue;
    // 沿用划线的字位。收起的夹注与界面按钮都不进入读者所见的句子。
    const segments = rawTextNodes(b.el).map(n => ({ text: n.data, hidden: isHiddenRaw(n) }));
    const chars = [...segments.filter(s => !s.hidden).map(s => s.text).join('')];
    const stops = (i) => /[。！？；\n]/.test(chars[i]);
    let from = Math.floor(chars.length * Math.max(0, top - r.top) / r.height);
    let to = Math.ceil(chars.length * Math.min(1, (bottom - r.top) / r.height));
    const limit = Math.max(0, from - 120);
    while (from > limit && !stops(from - 1)) from -= 1;
    while (to < chars.length && to < from + room && !stops(to - 1)) to += 1;
    to = Math.min(to, from + room);
    let cursor = 0;
    for (const seg of segments) {
      if (seg.hidden) continue;
      seg.selFrom = from - cursor;
      seg.selTo = to - cursor;
      cursor += count(seg.text);
    }
    for (const [start, end] of visiblePartsFromSegments(b.at, segments)) {
      parts.push([start, end]);
      room -= end - start;
      if (!room || parts.length === 60) return parts;
    }
  }
  if (parts.length || !near) return parts;
  // 图解、命例独占一屏时，从最近的原段取第一处可见文字。
  const segments = rawTextNodes(near.b.el).map(n => ({ text: n.data, hidden: isHiddenRaw(n) }));
  const first = visiblePartsFromSegments(near.b.at, segments)[0];
  return first ? [[first[0], Math.min(first[1], first[0] + 600)]] : [];
}

/** 回答里引的话在本页找得到，就给出位置。只比字，不管空白，跳过注入按钮。 */
function indexText(visibleOnly) {
  const index = { s: '', at: [] };
  for (const b of blocks) {
    let i = b.at;
    for (const node of rawTextNodes(b.el)) {
      if (visibleOnly && isHiddenRaw(node)) { i += count(node.data); continue; }
      for (const c of node.data) {
        if (c.trim()) {
          index.s += c;
          for (let k = 0; k < c.length; k++) index.at.push(i);
        }
        i++;
      }
    }
  }
  return index;
}

let flat;
function find(words) {
  const q = words.replace(/\s/g, '');
  if (!q) return null;
  flat ??= indexText(false);
  const i = flat.s.indexOf(q);
  if (i >= 0) return [[flat.at[i], flat.at[i + q.length - 1] + 1]];
  // AI 也可能原样引了读者跨过收起夹注选中的一句，仍按原书位置分段标出。
  const visible = indexText(true);
  const j = visible.s.indexOf(q);
  return j < 0 ? null : union(visible.at.slice(j, j + q.length).map(at => [at, at + 1]));
}

function visibleCharsOf(b) {
  let cached = blockCharsCache.get(b.el);
  if (cached) return cached;
  const entries = [];
  let runeAt = b.at;
  for (const node of rawTextNodes(b.el)) {
    const runes = [...node.data];
    if (isHiddenRaw(node)) {
      runeAt += runes.length;
      continue;
    }
    let u16 = 0;
    for (const ch of runes) {
      const nextU16 = u16 + ch.length;
      if (ch !== '\n' && ch !== '\r') {
        entries.push({ node, u16Start: u16, u16End: nextU16, runeAt, ch });
      }
      u16 = nextU16;
      runeAt += 1;
    }
  }
  blockCharsCache.set(b.el, entries);
  return entries;
}

/** 注在字上的读音不单独给手指命中，也不画选区：它比正文高出半行，算进来会把这一行截成两截。 */
const isRubyReading = (node) => Boolean(node.parentElement?.closest('rt, rp'));

function charRectOf(entry) {
  if (isRubyReading(entry.node)) return null;
  const renderedMath = entry.node.parentElement?.closest?.('.math[data-rendered="1"]');
  if (renderedMath) {
    const mr = renderedMath.getBoundingClientRect();
    return mr.width > 0 && mr.height > 0 ? mr : null;
  }
  measureRange.setStart(entry.node, entry.u16Start);
  measureRange.setEnd(entry.node, entry.u16End);
  const r = measureRange.getBoundingClientRect();
  return r.width > 0 && r.height > 0 ? r : null;
}

function hitTestBlock(b, x, y) {
  const entries = visibleCharsOf(b);
  if (!entries.length) return null;
  const m = metrics();
  const p = flatPoint(x, y, m);
  const idx = hitTestChar(entries.length, (i) => {
    const r = charRectOf(entries[i]);
    return r && flatRect(r, m);
  }, p.x, p.y);
  if (idx < 0) return null;
  return { b, entries, idx, runeAt: entries[idx].runeAt };
}

function blockAtPoint(x, y, pad = 4) {
  const m = metrics();
  const p = flatPoint(x, y, m);
  for (const b of blocks) {
    if (!hasBox(b.el)) continue;
    const r = rectOf(b.el, m);
    if (!r.width || !r.height) continue;
    if (p.y >= r.top - pad && p.y <= r.bottom + pad && p.x >= r.left - pad && p.x <= r.right + pad) return b;
  }
  return null;
}

function charEntryAtPoint(x, y, pad = 8) {
  const b = blockAtPoint(x, y, pad);
  if (!b) return null;
  const hit = hitTestBlock(b, x, y);
  if (!hit) return null;
  const entry = hit.entries[hit.idx];
  const rect = charRectOf(entry);
  if (!rect || x < rect.left - pad || x > rect.right + pad || y < rect.top - pad || y > rect.bottom + pad) return null;
  return entry;
}

function nearestBlockForPoint(x, y) {
  // 手指落在原段里时免扫全卷，段间空白才退到最近的一段。
  const target = document.elementFromPoint(x, y)?.closest('[data-at]');
  if (target) {
    const direct = blocks.find(b => b.el === target);
    if (direct) return direct;
  }
  let best = null;
  let bestV = Infinity;
  let bestH = Infinity;
  const m = metrics();
  const p = flatPoint(x, y, m);
  for (const b of blocks) {
    if (!hasBox(b.el)) continue;
    const r = rectOf(b.el, m);
    if (!r.width || !r.height) continue;
    const dv = p.y < r.top ? r.top - p.y : p.y > r.bottom ? p.y - r.bottom : 0;
    const dh = p.x < r.left ? r.left - p.x : p.x > r.right ? p.x - r.right : 0;
    if (dv < bestV || (dv === bestV && dh < bestH)) {
      bestV = dv;
      bestH = dh;
      best = b;
      if (dv === 0 && dh === 0) break;
    }
  }
  return best;
}

function partsOfSpan(firstRune, lastRune) {
  const selStart = firstRune;
  const selEnd = lastRune + 1;
  const parts = [];
  for (const b of blocks) {
    if (b.end <= selStart || b.at >= selEnd || !hasBox(b.el)) continue;
    const segments = [];
    let cursor = b.at;
    for (const node of rawTextNodes(b.el)) {
      const len = count(node.data);
      const selFrom = Math.max(0, Math.min(len, selStart - cursor));
      const selTo = Math.max(selFrom, Math.min(len, selEnd - cursor));
      segments.push({ text: node.data, hidden: isHiddenRaw(node), selFrom, selTo });
      cursor += len;
    }
    parts.push(...visiblePartsFromSegments(b.at, segments));
  }
  return parts;
}

function rectsOfSpan(firstRune, lastRune) {
  const selStart = firstRune;
  const selEnd = lastRune + 1;
  const raw = [];
  for (const b of blocks) {
    if (b.end <= selStart || b.at >= selEnd || !hasBox(b.el)) continue;
    let cursor = b.at;
    for (const node of rawTextNodes(b.el)) {
      const runes = [...node.data];
      const len = runes.length;
      if (!isHiddenRaw(node) && !isRubyReading(node) && cursor + len > selStart && cursor < selEnd) {
        const fromRune = Math.max(0, selStart - cursor);
        const toRune = Math.min(len, selEnd - cursor);
        if (toRune > fromRune) {
          const renderedMath = node.parentElement?.closest?.('.math[data-rendered="1"]');
          if (renderedMath) {
            const mr = renderedMath.getBoundingClientRect();
            if (mr.width > 0 && mr.height > 0) raw.push(mr);
          } else {
            const u16From = runes.slice(0, fromRune).join('').length;
            const u16To = u16From + runes.slice(fromRune, toRune).join('').length;
            measureRange.setStart(node, u16From);
            measureRange.setEnd(node, u16To);
            for (const r of measureRange.getClientRects()) {
              if (r.width > 0 && r.height > 0) raw.push(r);
            }
          }
        }
      }
      cursor += len;
    }
  }
  // 同一行的并成一块。翻页阅读左右两栏的行一样高，接成长纸再并，并完放回原处。
  const m = metrics();
  return m ? mergeLineRects(raw.map((r) => flatRect(r, m))).map((r) => realRect(r, m)) : mergeLineRects(raw);
}

function stopAutoScroll() {
  clearTimeout(edge?.timer);
  edge = null;
  if (touchDrag?.raf) {
    cancelAnimationFrame(touchDrag.raf);
    touchDrag.raf = 0;
  }
}

function cancelLongPress() {
  if (!longPress) return;
  clearTimeout(longPress.timer);
  longPress = null;
}

function clearTouchSel() {
  cancelLongPress();
  stopAutoScroll();
  dismissTap = null;
  if (touchDrag) {
    startHandle.classList.remove('is-dragging');
    endHandle.classList.remove('is-dragging');
    touchDrag = null;
  }
  touchSel = null;
  touchLayer.hidden = true;
  touchBoxes.replaceChildren();
}

function renderTouchSel({ showTools = false } = {}) {
  if (!touchSel) return;
  const rects = rectsOfSpan(touchSel.first, touchSel.last);
  if (!rects.length) {
    clearTouchSel();
    hide();
    return;
  }
  touchLayer.hidden = false;
  const origin = touchLayer.getBoundingClientRect();
  const ox = origin.left;
  const oy = origin.top;
  const frag = document.createDocumentFragment();
  for (const r of rects) {
    const box = document.createElement('i');
    box.className = 'touch-sel-box';
    box.style.left = `${r.left - ox}px`;
    box.style.top = `${r.top - oy}px`;
    box.style.width = `${r.width}px`;
    box.style.height = `${r.height}px`;
    frag.append(box);
  }
  touchBoxes.replaceChildren(frag);
  const firstRect = rects[0];
  const lastRect = rects.at(-1);
  startHandle.style.left = `${firstRect.left - ox}px`;
  startHandle.style.top = `${firstRect.top - oy}px`;
  startHandle.style.height = `${firstRect.height}px`;
  endHandle.style.left = `${lastRect.right - ox}px`;
  endHandle.style.top = `${lastRect.top - oy}px`;
  endHandle.style.height = `${lastRect.height}px`;
  touchSel.rects = rects;
  touchSel.parts = partsOfSpan(touchSel.first, touchSel.last);
  if (showTools) {
    if (touchSel.parts.length) {
      anchor(touchSel.parts);
      show(touchSel.parts, rects);
    } else {
      hide();
    }
  }
}

function applyDragPoint(x, y) {
  if (!touchDrag || !touchSel) return;
  const b = nearestBlockForPoint(x, y);
  if (!b) return;
  const hit = hitTestBlock(b, x, y);
  if (!hit) return;
  const [nextFirst, nextLast] = updateSelectionSpan(touchDrag.mode, hit.runeAt, touchDrag);
  if (nextFirst === touchSel.first && nextLast === touchSel.last) return;
  touchSel.first = nextFirst;
  touchSel.last = nextLast;
  renderTouchSel({ showTools: false });
}

function pumpAutoScroll() {
  if (!touchDrag) return;
  const head = headerBottom();
  const viewH = window.visualViewport?.height ?? innerHeight;
  const speed = autoScrollSpeed(touchDrag.clientY, head, viewH);
  if (!speed) {
    touchDrag.raf = 0;
    return;
  }
  const before = scrollY;
  scrollBy({ top: speed, behavior: 'instant' });
  if (before === scrollY) { touchDrag.raf = 0; return; }
  applyDragPoint(touchDrag.clientX + touchDrag.offX, touchDrag.clientY + touchDrag.offY);
  if (touchDrag) touchDrag.raf = requestAnimationFrame(pumpAutoScroll);
}

/** 翻页阅读：把手柄拖出这一栏的右边或底下，停一会儿就翻到下一页接着选；左边和顶上是往回翻。 */
let edge = null;
function flipAtEdge() {
  const m = touchDrag?.moved && pager() ? metrics() : null;
  const [x, y] = m ? [touchDrag.clientX + touchDrag.offX, touchDrag.clientY + touchDrag.offY] : [0, 0];
  const right = m && m.port + m.cols * m.period - m.gap;
  const way = !m ? 0 : x > right + 4 || y > m.top + m.height + 4 ? 1 : x < m.port - 4 || y < m.top - 4 ? -1 : 0;
  if (way === (edge?.way ?? 0)) return;
  clearTimeout(edge?.timer);
  edge = way ? { way, timer: setTimeout(() => {
    edge = null;
    pager()?.turn(way, { cross: false });
  }, 600) } : null;
}
document.addEventListener('dengxia:page', () => {
  if (!touchDrag) return;
  applyDragPoint(touchDrag.clientX + touchDrag.offX, touchDrag.clientY + touchDrag.offY);
  flipAtEdge();
});

function finishTouchDrag(endX, endY) {
  if (!touchDrag) return;
  stopAutoScroll();
  const x = endX ?? touchDrag.clientX;
  const y = endY ?? touchDrag.clientY;
  startHandle.classList.remove('is-dragging');
  endHandle.classList.remove('is-dragging');
  touchDrag = null;
  suppressClick = { until: performance.now() + 400, x, y };
  if (touchSel) renderTouchSel({ showTools: true });
}

function startHandleDrag(mode, e) {
  if (!touchSel || e.touches.length !== 1 || !e.changedTouches.length) return;
  e.preventDefault();
  e.stopPropagation();
  cancelLongPress();
  dismissTap = null;
  const t = e.changedTouches[0];
  const rect = mode === 'start' ? touchSel.rects?.[0] : touchSel.rects?.at(-1);
  const anchorX = rect ? (mode === 'start' ? rect.left + 4 : rect.right - 4) : t.clientX;
  const anchorY = rect ? (rect.top + rect.bottom) / 2 : t.clientY;
  touchDrag = {
    mode,
    id: t.identifier,
    initFirst: touchSel.first,
    initLast: touchSel.last,
    fixed: mode === 'start' ? touchSel.last : touchSel.first,
    offX: anchorX - t.clientX,
    offY: anchorY - t.clientY,
    startX: t.clientX,
    startY: t.clientY,
    moved: false,
    clientX: t.clientX,
    clientY: t.clientY,
    raf: 0,
  };
  (mode === 'start' ? startHandle : endHandle).classList.add('is-dragging');
  hide();
}
startHandle.addEventListener('touchstart', (e) => startHandleDrag('start', e), { passive: false });
endHandle.addEventListener('touchstart', (e) => startHandleDrag('end', e), { passive: false });

const LONG_PRESS_MS = 320;
const MOVE_CANCEL_PX = 8;

function activateLongPress() {
  if (!longPress) return false;
  const { id, x, y, block } = longPress;
  cancelLongPress();
  blockCharsCache = new WeakMap();
  const hit = hitTestBlock(block, x, y);
  if (!hit) return false;
  const [sIdx, eIdx] = initialWordBounds(hit.entries.map((item) => item.ch), hit.idx);
  if (sIdx < 0 || eIdx < 0) return false;
  const initFirst = hit.entries[sIdx].runeAt;
  const initLast = hit.entries[eIdx].runeAt;
  dismissTap = null;
  openPanel('tools');
  clear(); // 鼠标先前选中的一句也收掉，不留两处选区
  hide();
  touchSel = { first: initFirst, last: initLast, rects: [], parts: [] };
  touchDrag = {
    mode: 'longpress',
    id,
    initFirst,
    initLast,
    fixed: initFirst,
    offX: 0,
    offY: 0,
    startX: x,
    startY: y,
    moved: false,
    clientX: x,
    clientY: y,
    raf: 0,
  };
  navigator.vibrate?.(10);
  renderTouchSel({ showTools: false });
  return true;
}

text.addEventListener('touchstart', (e) => {
  lastTouchAt = performance.now();
  if (e.touches.length !== 1) { cancelLongPress(); return; }
  if (!touchMode) syncTouchMode(true);
  const t = e.touches[0];
  const target = e.target instanceof Element ? e.target : e.target?.parentElement;
  if (!target || target.closest('button, a:not(.text-link), summary, input, textarea, [contenteditable], [data-ui], .fig, .case, .artifact, .gloss, .commentaries, .tools, .touch-handle')) return;
  const blockEl = target.closest('[data-at]');
  const block = (blockEl && blocks.find((b) => b.el === blockEl)) || blockAtPoint(t.clientX, t.clientY);
  if (!block) return;
  cancelLongPress();
  const id = t.identifier;
  const x = t.clientX;
  const y = t.clientY;
  longPress = {
    id,
    x,
    y,
    scrollY,
    block,
    timer: setTimeout(activateLongPress, LONG_PRESS_MS),
  };
}, { passive: true });

document.addEventListener('touchstart', (e) => {
  lastTouchAt = performance.now();
  if (!touchMode && reading) syncTouchMode(true);
  if (e.touches.length > 1) {
    cancelLongPress();
    if (touchDrag) { clearTouchSel(); hide(); }
  }
  if (touchSel && !touchDrag && e.touches.length === 1) {
    const target = e.target instanceof Element ? e.target : e.target?.parentElement;
    dismissTap = !tools.contains(target) && !touchLayer.contains(target)
      ? {
          x: e.touches[0].clientX,
          y: e.touches[0].clientY,
          interactive: Boolean(target?.closest('a:not(.text-link), button, summary, input, textarea, select, label, [contenteditable], [data-ui]')),
        }
      : null;
  } else {
    dismissTap = null;
  }
}, { passive: true });

document.addEventListener('touchmove', (e) => {
  if (longPress) {
    const t = [...e.touches].find((x) => x.identifier === longPress.id);
    if (!t || Math.hypot(t.clientX - longPress.x, t.clientY - longPress.y) > MOVE_CANCEL_PX) {
      cancelLongPress();
    }
  }
  if (dismissTap && e.touches.length === 1) {
    if (Math.hypot(e.touches[0].clientX - dismissTap.x, e.touches[0].clientY - dismissTap.y) > 10) {
      dismissTap = null;
    }
  }
  if (!touchDrag || e.touches.length !== 1) return;
  const t = [...e.touches].find((x) => x.identifier === touchDrag.id);
  if (!t) return;
  if (e.cancelable) e.preventDefault();
  touchDrag.clientX = t.clientX;
  touchDrag.clientY = t.clientY;
  applyDragPoint(t.clientX + touchDrag.offX, t.clientY + touchDrag.offY);
  if (!touchDrag) return;
  const head = headerBottom();
  const viewH = window.visualViewport?.height ?? innerHeight;
  // 按在屏幕边缘的字上，手指微颤不算拖动，真挪开了才滚屏。
  touchDrag.moved ||= Math.hypot(t.clientX - touchDrag.startX, t.clientY - touchDrag.startY) > MOVE_CANCEL_PX;
  if (paged()) { flipAtEdge(); return; }
  if (touchDrag.moved && autoScrollSpeed(t.clientY, head, viewH)) {
    if (!touchDrag.raf) touchDrag.raf = requestAnimationFrame(pumpAutoScroll);
  } else {
    stopAutoScroll();
  }
}, { passive: false });

function abortTouch() {
  cancelLongPress();
  dismissTap = null;
  if (touchDrag) { clearTouchSel(); hide(); }
}
function cancelTouch() {
  cancelLongPress();
  dismissTap = null;
  // 部分安卓浏览器（如 Firefox、夸克/UC）长按触发 contextmenu 后会发 touchcancel 代替 touchend；
  // 若自绘选字已经起选，应保留选区并弹出本应用工具条，而不是把刚选好的字清掉。
  if (touchDrag && touchSel) finishTouchDrag();
  else if (touchDrag) { clearTouchSel(); hide(); }
}
window.addEventListener('pagehide', abortTouch);
const onTouchFinish = (e) => {
  lastTouchAt = performance.now();
  if (longPress && [...e.changedTouches].some((x) => x.identifier === longPress.id)) {
    cancelLongPress();
  }
  if (touchDrag) {
    const t = [...e.changedTouches].find((x) => x.identifier === touchDrag.id);
    if (t) finishTouchDrag(t.clientX, t.clientY);
    return;
  }
  if (dismissTap && e.type === 'touchend') {
    const tap = dismissTap;
    const t = e.changedTouches[0];
    const moved = t ? Math.hypot(t.clientX - tap.x, t.clientY - tap.y) : 99;
    dismissTap = null;
    if (moved < 10 && touchSel) {
      clearTouchSel();
      hide();
      if (!tap.interactive && t) {
        suppressClick = { until: performance.now() + 400, x: t.clientX, y: t.clientY };
      }
    }
  }
};
document.addEventListener('touchend', onTouchFinish, { passive: true });
document.addEventListener('touchcancel', cancelTouch, { passive: true });
addEventListener('scroll', () => {
  if (longPress && Math.abs(scrollY - longPress.scrollY) > 4) cancelLongPress();
}, { passive: true });

document.addEventListener('click', (e) => {
  if (!suppressClick) return;
  const active = suppressClick;
  suppressClick = null;
  if (tools.contains(e.target)) return;
  if (performance.now() <= active.until && Math.hypot(e.clientX - active.x, e.clientY - active.y) < 36) {
    e.preventDefault();
    e.stopPropagation();
  }
}, true);

function isEditableNode(node) {
  const el = node instanceof Element ? node : node?.parentElement;
  return Boolean(el?.closest?.('input, textarea, [contenteditable], .sc-overlay'));
}

function clearStrayNativeSelection() {
  if (!touchMode) return false;
  if (isEditableNode(document.activeElement)) return false;
  const s = getSelection();
  if (!s || !s.rangeCount || s.isCollapsed) return false;
  if (isEditableNode(s.anchorNode) || isEditableNode(s.focusNode)) return false;
  const range = s.getRangeAt(0);
  if (!reading && !range.intersectsNode(text)) return false;
  s.removeAllRanges();
  return true;
}

window.addEventListener('selectstart', (e) => {
  if (!touchMode) return;
  const target = e.target instanceof Element ? e.target : e.target?.parentElement;
  if (target?.closest('input, textarea, [contenteditable], .sc-overlay')) return;
  if (!reading && !text.contains(target) && !tools.contains(target)) return;
  e.preventDefault();
}, true);

window.addEventListener('dragstart', (e) => {
  if (!touchMode) return;
  const target = e.target instanceof Element ? e.target : e.target?.parentElement;
  if (target?.closest('input, textarea, [contenteditable], .sc-overlay')) return;
  if (!reading && !text.contains(target) && !tools.contains(target)) return;
  e.preventDefault();
}, true);

let down = false;
let tappingTools = false;
let wait = 0;
closeOnOtherPanel('tools', () => {
  clearTimeout(wait);
  cancelLongPress();
  if (touchSel || !tools.hidden) { clear(); hide(); }
});
function anchor(parts) {
  // 放在选中的最后一段后面，键盘按 Tab 就能走到。
  const block = blocks.findLast((b) => b.at < parts.at(-1)[1])?.el;
  if (block && block.nextElementSibling !== tools) block.after(tools);
}
function showMark(m) {
  clearTouchSel();
  anchor(m.parts);
  show(m.parts, elementsOf(m.id).flatMap((x) => [...visualAnchorOf(x).getClientRects()]), m);
}
function selected() {
  clearTimeout(wait);
  cancelLongPress();
  if (touchSel || touchMode) return false;
  const s = getSelection();
  if (!s.rangeCount || s.isCollapsed) return false;
  const range = s.getRangeAt(0);
  if (!range.intersectsNode(text)) return false;
  const parts = partsOf(range);
  if (!parts.length) return false;
  anchor(parts);
  show(parts, range.getClientRects());
  return true;
}
document.addEventListener('selectionchange', () => {
  if (touchMode) {
    if (clearStrayNativeSelection()) {
      // 兜底：部分安卓内核绕过 user-select:none 强建原生选区时立即清空，使系统操作栏随之收起。
      queueMicrotask(clearStrayNativeSelection);
    }
    return;
  }
  if (touchSel) return;
  clearTimeout(wait);
  if (getSelection().isCollapsed) { if (now && !now.mark && !tappingTools && !tools.contains(document.activeElement)) hide(); return; }
  if (!down) wait = setTimeout(selected, 250);
});
document.addEventListener('pointerdown', (e) => {
  if (e.pointerType === 'mouse' && touchMode && performance.now() - lastTouchAt > 1000) {
    clearTouchSel();
    syncTouchMode(false);
  }
  if (secondary(e)) {
    if (tools.contains(e.target)) e.preventDefault();
    return;
  }
  if (tools.contains(e.target)) {
    tappingTools = true;
    if (e.pointerType === 'mouse') e.preventDefault(); // 鼠标点工具条时不丢选区；触屏交给 click
    return;
  }
  if (touchLayer.contains(e.target)) return;
  if (e.pointerType !== 'mouse' && touchSel) return;
  down = e.pointerType === 'mouse';
  hide();
});
document.addEventListener('pointerup', (e) => {
  if (secondary(e)) return;
  down = false;
  if (tappingTools) { setTimeout(() => { tappingTools = false; }, 100); return; }
  if (touchSel || touchMode) return;
  if (text.contains(e.target) && !tools.contains(e.target)) wait = setTimeout(selected);
});
document.addEventListener('pointercancel', () => { down = false; tappingTools = false; });
window.addEventListener('contextmenu', (e) => {
  const target = e.target instanceof Element ? e.target : e.target?.parentElement;
  // 笔记、问 AI 输入框与分享图片弹窗保留系统菜单（方便粘贴或长按保存图片）。
  if (target?.closest('input, textarea, [contenteditable], .sc-overlay')) return;
  if (!reading && !text.contains(target) && !tools.contains(target) && !touchLayer.contains(target)) return;
  e.preventDefault();
  e.stopPropagation();
  if (tools.contains(target)) return;
  // 移动端长按由自绘选字或静默拦截接管，不让浏览器再弹出系统菜单，也不打断现有选区。
  if (e.pointerType === 'touch' || e.pointerType === 'pen' || touchMode) {
    if (longPress) activateLongPress();
    clearStrayNativeSelection();
    return;
  }
  if (selected()) return;
  const el = target?.closest('mark[data-id]') ?? target?.closest('.math.has-mark')?.querySelector('.math-raw mark[data-id]');
  if (el && text.contains(el)) {
    const m = marks.find((x) => x.id === el.dataset.id);
    if (m) { showMark(m); return; }
  }
  hide();
}, { capture: true, passive: false });
document.addEventListener('keydown', (e) => {
  if ((tools.hidden && !touchSel) || e.defaultPrevented) return;
  // 同一段可能还有几十个注标。只接住选字后的第一次 Tab，后续按正常顺序走。
  if (e.key === 'Tab' && !tools.hidden && now?.firstTab) {
    now.firstTab = false;
    if (!e.shiftKey && !e.altKey && !e.ctrlKey && !e.metaKey && !tools.contains(document.activeElement)) {
      e.preventDefault();
      tools.querySelector('button')?.focus();
    }
    return;
  }
  if (e.key !== 'Escape') return;
  const source = now && tools.contains(document.activeElement)
    && blocks.findLast(b => b.at < now.parts.at(-1)[1])?.el;
  clear();
  hide();
  if (source) focusPassage(source);
});
// 浏览器不让从链接上起头选字，一拖就当成拖链接。正文里的链接（text-link）按下时先当平常的字，松手再变回链接。
let pressed = null;
function release() {
  if (pressed) pressed.a.href = pressed.href;
  pressed = null;
}
text.addEventListener('pointerdown', (e) => {
  release();
  const a = e.pointerType === 'mouse' && !e.button && !e.ctrlKey && !e.metaKey && !e.shiftKey && e.target.closest('a.text-link[href]');
  if (!a) return;
  pressed = { a, href: a.getAttribute('href') };
  a.removeAttribute('href');
});
for (const type of ['pointerup', 'pointercancel', 'blur']) addEventListener(type, release, true);
text.addEventListener('dragstart', (e) => { if (e.target.closest?.('.text-link')) e.preventDefault(); });
text.addEventListener('click', (e) => {
  if (e.detail && !getSelection().isCollapsed && e.target.closest('.text-link')) { e.preventDefault(); return; } // 刚在这几个字上选完，不跳走
  const dot = e.target.closest('.dot');
  if (dot) return edit(dot.dataset.id);
  const mathMark = e.target.closest('.math.has-mark')?.querySelector('.math-raw mark[data-id]');
  if (!mathMark && e.target.closest('[data-ui]')) return;
  let el = mathMark ?? e.target.closest('mark[data-id]');
  let tappedEntry = null;
  if (!el && touchMode && !e.target.closest('button, a, summary, input, textarea, [contenteditable], .fig, .case, .artifact, .gloss, .commentaries')) {
    tappedEntry = charEntryAtPoint(e.clientX, e.clientY);
    el = tappedEntry?.node.parentElement?.closest('mark[data-id]') ?? null;
  }
  if (el && getSelection().isCollapsed) {
    const m = marks.find((x) => x.id === el.dataset.id);
    if (m) {
      if (el.closest('.text-link')) e.preventDefault(); // 划过线的链接，点了先看划线，不跳走
      e.stopPropagation();
      showMark(m);
      return;
    }
  }
  // 触屏端 [data-at] 带 pointer-events:none 时，轻点带校记/互引下划线的词组仍照常打开注笺。
  if (tappedEntry && document.documentElement.dataset.pure !== '1') {
    const host = tappedEntry.node.parentElement?.closest('.vref, .xref');
    if (host) {
      const kind = host.classList.contains('vref') ? 'vref' : 'xref';
      let pin = host.querySelector(`:scope > .${kind}-pin`);
      if (!pin) {
        const attr = kind === 'vref' ? 'data-vid' : 'data-xid';
        const id = CSS.escape(host.getAttribute(attr));
        const block = host.closest('table') ?? host.closest('[data-at]');
        pin = block?.querySelector(`[${attr}="${id}"] > .${kind}-pin`);
      }
      if (pin?.getClientRects().length) {
        e.stopPropagation();
        pin.click();
      }
    }
  }
});

new ResizeObserver(() => {
  place();
  if (touchSel && !touchDrag) renderTouchSel({ showTools: !tools.hidden });
}).observe(text);
document.addEventListener('dengxia:prefs-change', () => {
  blockCharsCache = new WeakMap();
  if (touchSel && !touchDrag) renderTouchSel({ showTools: !tools.hidden });
});
function fontsReady() {
  blockCharsCache = new WeakMap();
  place();
  if (touchSel && !touchDrag) renderTouchSel({ showTools: !tools.hidden });
}
document.fonts?.ready.then(fontsReady);
document.fonts?.addEventListener('loadingdone', fontsReady);
document.addEventListener('dengxia:flow-change', () => { clear(); hide(); place(); });
paint();

// 等版式和图层就绪后再落到原句。还要接住同页换锚点、前进和后退。
function followLink() {
  const target = /^#mark-(.+)$/.exec(location.hash)?.[1];
  const [, start, end] = /^#w(\d+)-(\d+)$/.exec(location.hash) ?? [];
  if (cited || start) {
    cited = start && Number(end) > Number(start) ? [[Number(start), Number(end)]] : null;
    paint();
  }
  light(target);
  if (!target && !cited) { clearReveal(); return; }
  const marks = target ? elementsOf(target) : [...text.querySelectorAll('mark.cited')];
  // 标题、图解和命例没有可划的正文，退回到最近一段。
  const hit = revealPassage(marks) ?? (start && blocks.find(b => b.end > Number(start) && hasBox(b.el))?.el);
  if (hit) {
    place();
    bring(hit);
  }
}
addEventListener('hashchange', followLink);
// 初次打开先落到原句，不等楷体下完。手机弱网时那要好几秒，扫码来的读者会一直停在卷首。
// 浏览器稍后会恢复旧的滚动位置，字体和分栏也可能改变折行。读者还没动就再对准，动过就不抢。
if (location.hash) {
  const hash = location.hash;
  let moved = false;
  for (const type of ['wheel', 'touchstart', 'pointerdown', 'keydown'])
    addEventListener(type, () => { moved = true; }, { once: true, capture: true, passive: true });
  const land = () => requestAnimationFrame(() => {
    if (!moved && location.hash === hash) followLink();
  });
  const settle = () => {
    land();
    document.fonts?.ready.then(land);
  };
  land();
  if (document.readyState === 'complete') settle();
  else addEventListener('pageshow', settle, { once: true });
}
