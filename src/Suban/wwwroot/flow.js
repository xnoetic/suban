// 阅读页的坐标。翻页阅读时正文一栏一栏横着排，这里把各栏上下接成一条长纸再量，
// 原来按上下先后写的算法照用；滚动阅读时 metrics() 是 null，照视口原样量。
// 这里不存状态：问 AI 在另一个脚本包里，和阅读页各有一份。
import { columnsIn, flattenPoint, flattenRect, unflattenRect } from './pager-core.js';
import { headerBottom } from './reader-ui.js';

export const paged = () => document.documentElement.dataset.flow === 'page';

/** 这一刻的分栏版面。一轮里量一次就够，翻了页要重新量。 */
export function metrics() {
  const page = paged() && document.querySelector('.reader > .page');
  if (!page) return null;
  const s = getComputedStyle(page);
  const [left, right, top, bottom, gap] = [s.paddingLeft, s.paddingRight, s.paddingTop, s.paddingBottom, s.columnGap].map((v) => parseFloat(v) || 0);
  const box = page.getBoundingClientRect();
  const inner = box.width - left - right;
  const cols = columnsIn(inner, gap, parseFloat(s.columnWidth), Number(s.columnCount) || 0);
  let period = (inner + gap) / cols;
  // 浏览器排栏时逐项取整到 1/64 像素，几百页攒下来会偏出好几个像素，照末尾的页脚落在哪里校准
  const run = (page.querySelector(':scope > .foot')?.getClientRects()[0]?.left ?? 0) - box.left - left;
  const n = Math.round(run / period);
  if (n > 0) period = run / n;
  return {
    left: box.left + left, top: box.top + top, gap, period, cols,
    width: period - gap, height: box.height - top - bottom,
    port: page.parentElement.getBoundingClientRect().left + left,
  };
}

/** 看得见的那一段，在长纸上从哪里到哪里。 */
export function view(m) {
  if (!m) return { top: headerBottom(), bottom: innerHeight };
  const top = m.top + Math.round((m.port - m.left) / m.period) * m.height;
  return { top, bottom: top + m.cols * m.height };
}

/** 一段正文在长纸上占的地方。跨栏的，从头一截量到末一截。 */
export function rectOf(el, m) {
  const parts = m ? el.getClientRects() : [];
  if (!parts.length) return el.getBoundingClientRect();
  const [first, last] = [flattenRect(parts[0], m), flattenRect(parts[parts.length - 1], m)];
  const [left, right] = [Math.min(first.left, last.left), Math.max(first.right, last.right)];
  return { left, top: first.top, right, bottom: last.bottom, width: right - left, height: last.bottom - first.top };
}

export const flatPoint = (x, y, m) => (m ? flattenPoint(x, y, m) : { x, y });
export const flatRect = (r, m) => (m ? flattenRect(r, m) : r);
export const realRect = (r, m) => (m ? unflattenRect(r, m) : r);

/** 只遍历原文文本节点，跳过所有带 [data-ui] 的注入微标按钮。 */
export function rawTextNodes(root) {
  const walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  const nodes = [];
  while (walk.nextNode()) {
    const n = walk.currentNode;
    if (n.parentElement?.closest('[data-ui]')) continue;
    nodes.push(n);
  }
  return nodes;
}
