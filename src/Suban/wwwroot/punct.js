// 相邻标点收半字：「》，」「）：「」这样连着的全角标点，系统宋体、楷体不会自己收紧，每对多空出半个字。
// 每一对的前一个字包一层 <sb-punct>，量过当前字体确实没收、又确实空着半边的，才收回半字。
// 只加元素不动文字，复制、字位和字数照旧；包好以后不再拆，换字体时只改收不收。
import { inkSides, pairsIn, isPair, shouldTighten } from './punct-core.js';

const TAG = 'sb-punct';
const SCOPE = '.page-head h1, .text, .variants, .turn, .toc nav';
const SKIP = '[data-ui], .math, ruby, svg, code, pre, button, textarea, canvas, iframe, .artifact, .fig, .case, br, img, hr, script, style';
const FONT_PROPS = ['fontFamily', 'fontWeight', 'fontStyle', 'fontStretch', 'fontKerning', 'fontFeatureSettings', 'fontVariantEastAsian', 'textSpacingTrim'];

let items = []; // { el, pair, raw }：el 包着前一个字；后一个字在夹注里时 raw 是那段注文，收成小标时它不显示
const verdicts = new Map(); // 字体 → 标点对 → 收不收

const RAW = '.inote-raw, .fnref-raw';
const PIN = '.inote-pin, .fnref-pin'; // 注文显示在行里时小标是藏着的，不算隔开
const isInline = (el) => el.matches(RAW) || getComputedStyle(el).display === 'inline'; // 注文收着时是 none，展开就在行里

/** 两个文本节点之间没有隔着块，才算同一行里挨着。 */
function adjoining(a, b) {
  const range = document.createRange();
  range.setStart(a, a.length);
  range.setEnd(b, 0);
  const common = range.commonAncestorContainer;
  for (const node of [a, b]) {
    for (let el = node.parentElement; el && el !== common; el = el.parentElement) if (!isInline(el)) return false;
  }
  return true;
}

/** 找出 root 里每一处相邻标点的前一个字。先找齐再动手，免得边走边改。 */
function find(root) {
  const walk = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT, (node) => {
    if (node.nodeType === Node.TEXT_NODE) return NodeFilter.FILTER_ACCEPT;
    return node.matches(SKIP) || node.localName === TAG ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_SKIP;
  });
  // 被跳过的元素不会经过这里，所以前后两个文本节点之间另查一遍有没有隔着它
  const spots = [];
  let last = null;
  while (walk.nextNode()) {
    const node = walk.currentNode;
    if (!node.length) continue;
    if (last && isPair(last.data.at(-1), node.data[0]) && !skippedBetween(last, node, root) && adjoining(last, node)) {
      const raw = node.parentElement.closest(RAW);
      spots.push({ node: last, at: last.length - 1, pair: last.data.at(-1) + node.data[0], raw: raw?.contains(last) ? null : raw });
    }
    for (const at of pairsIn(node.data)) spots.push({ node, at, pair: node.data.slice(at, at + 2) });
    last = node;
  }
  return spots;
}

function skippedBetween(a, b, root) {
  const walk = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT);
  walk.currentNode = a;
  while (walk.nextNode()) {
    const el = walk.currentNode;
    if (b.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING) return false;
    if (el.matches(SKIP) && !el.closest(PIN)) return true;
  }
  return false;
}

function wrap({ node, at, pair, raw }) {
  const el = document.createElement(TAG);
  const char = at ? node.splitText(at) : node;
  if (char.length > 1) char.splitText(1);
  char.replaceWith(el);
  el.append(char);
  return { el, pair, raw };
}

/* ---- 量字 ---- */

const CANVAS = 200;
const ORIGIN = 50; // 画在中间，伸出字框的墨也在画布里
const canvas = document.createElement('canvas');
canvas.width = canvas.height = CANVAS;
const context = canvas.getContext('2d', { willReadFrequently: true });

/** 100px 的一个字，墨迹到字框两边的空白。 */
function sidesOf(char) {
  const ink = context.measureText(char);
  const sides = { left: -ink.actualBoundingBoxLeft, right: ink.width - ink.actualBoundingBoxRight };
  // Safari 只报伸出字框的墨，没伸出去的一律报成占满整格，这时画出来再量
  if (Math.abs(sides.left) > 0.01 || Math.abs(sides.right) > 0.01) return sides;
  context.clearRect(0, 0, CANVAS, CANVAS);
  context.fillText(char, ORIGIN, 130);
  return inkSides(context.getImageData(0, 0, CANVAS, CANVAS).data, CANVAS, ORIGIN, ink.width) ?? sides;
}

function fontOf(el) {
  const style = getComputedStyle(el);
  const lang = el.closest('[lang]')?.lang ?? '';
  const props = FONT_PROPS.map((p) => [p, style[p]]).filter(([, value]) => value);
  return { key: JSON.stringify([lang, ...props]), lang, props, canvas: `${style.fontStyle} ${style.fontWeight} 100px ${style.fontFamily}` };
}

/** 一种字体里的几对标点一起量，只触发一次排版。 */
function measure(font, pairs) {
  const box = document.createElement('div');
  box.dataset.ui = '1';
  box.setAttribute('aria-hidden', 'true');
  box.lang = font.lang;
  box.style.cssText = 'position:absolute;top:0;left:0;visibility:hidden;pointer-events:none;white-space:nowrap;font-size:100px;letter-spacing:0;text-indent:0';
  for (const [prop, value] of font.props) box.style[prop] = value;
  const line = (...parts) => {
    const span = document.createElement('span');
    span.append('中', ...parts, '中');
    box.append(span, document.createElement('br'));
    return () => span.getBoundingClientRect().width / 100;
  };
  const wrapped = (char) => {
    const el = document.createElement(TAG);
    el.textContent = char;
    return el;
  };
  const bare = line();
  const chars = new Map([...new Set(pairs.join(''))].map((c) => [c, line(c)]));
  const couples = pairs.map((p) => line(wrapped(p[0]), p[1]));
  document.body.append(box);
  const none = bare();
  context.font = font.canvas;
  if ('lang' in context) context.lang = font.lang || 'inherit';
  const size = (char) => {
    const { left, right } = sidesOf(char);
    return { advance: chars.get(char)() - none, left: left / 100, right: right / 100 };
  };
  const result = pairs.map((p, i) => [p, shouldTighten({
    first: p[0], second: p[1], a: size(p[0]), b: size(p[1]), together: couples[i]() - none,
  })]);
  box.remove();
  return result;
}

/** 按每一处现在用的字体决定收不收。 */
function decide(list) {
  const fonts = new Map(); // 父元素 → 字体
  const missing = new Map(); // 字体 key → { font, pairs }
  for (const { el, pair } of list) {
    const parent = el.parentElement;
    if (!parent) continue;
    let font = fonts.get(parent);
    if (!font) fonts.set(parent, font = fontOf(parent));
    if (verdicts.get(font.key)?.has(pair)) continue;
    if (!missing.has(font.key)) missing.set(font.key, { font, pairs: new Set() });
    missing.get(font.key).pairs.add(pair);
  }
  for (const [key, { font, pairs }] of missing) {
    if (!verdicts.has(key)) verdicts.set(key, new Map());
    for (const [pair, tight] of measure(font, [...pairs])) verdicts.get(key).set(pair, tight);
  }
  const states = list.map(({ el, pair, raw }) => {
    const font = fonts.get(el.parentElement);
    return Boolean(font) && verdicts.get(font.key).get(pair) && !(raw && getComputedStyle(raw).display === 'none');
  });
  list.forEach(({ el }, i) => el.classList.toggle('tight', states[i]));
}

/** 收紧 root 里的相邻标点。后来才拼出来的内容（如对照的译文）放进页面以后再调一次。 */
export function tighten(...roots) {
  const added = roots.flatMap(find).reverse().map(wrap); // 从后往前包，前面的位置不会跟着变
  if (!added.length) return;
  items = [...items.filter((i) => i.el.isConnected), ...added];
  decide(added);
}

tighten(...document.querySelectorAll(SCOPE));

let queued = false;
function again() {
  if (queued) return;
  queued = true;
  requestAnimationFrame(() => {
    queued = false;
    items = items.filter((i) => i.el.isConnected);
    decide(items);
  });
}
// 当场改一次，版式面板保持阅读位置时才量得到最后的样子；夹注的显隐要等批校面板跟着变完，下一帧再看一次
document.addEventListener('dengxia:prefs-change', () => { decide(items); again(); });
// 网络字体到了，同一个字体名量出来会不一样
document.fonts?.addEventListener('loadingdone', () => { verdicts.clear(); again(); });
