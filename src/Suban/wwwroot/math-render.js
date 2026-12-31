// 按需加载本地自托管 KaTeX（含 mhchem 化学方程式），零外部 CDN 依赖。
// 渲染 .math[data-tex] 时只写入 [data-ui="1"] 子节点，不改动 .math-raw 原文，确保划线字位零偏移。
// 针对数百公式长章节：复用 <head> 并行 defer 脚本 + 相同公式 HTML 缓存 + html-only 输出 + 首屏优先渐进水合。

let katexPromise = null;
const htmlCache = new Map();
const CACHE_LIMIT = 2000;

function readKatexConfig() {
  const el = document.getElementById('katex-assets');
  if (!el) return null;
  try {
    return JSON.parse(el.textContent || '{}');
  } catch {
    return null;
  }
}

export function hasKatexAssets() {
  return Boolean(window.katex || document.querySelector('script[data-katex-script]') || readKatexConfig()?.js);
}

export function loadKatex() {
  if (window.katex) return Promise.resolve(window.katex);
  if (katexPromise) return katexPromise;

  const existing = document.querySelector('script[data-katex-script]');
  if (existing) {
    katexPromise = new Promise((resolve) => {
      if (window.katex) return resolve(window.katex);
      if (existing.dataset.katexDone === '1') return resolve(window.katex || null);
      const finish = () => {
        existing.dataset.katexDone = '1';
        resolve(window.katex || null);
      };
      existing.addEventListener('load', finish, { once: true });
      existing.addEventListener('error', finish, { once: true });
      // 极端竞态兜底：若页面已完成加载但脚本仍未触发 load（例如已失败）
      if (document.readyState === 'complete') queueMicrotask(() => { if (!window.katex) finish(); });
    });
    return katexPromise;
  }

  const cfg = readKatexConfig();
  if (!cfg?.js) return Promise.resolve(null);

  katexPromise = new Promise((resolve) => {
    const script = document.createElement('script');
    script.src = cfg.js;
    script.async = true;
    script.dataset.katexScript = '1';
    script.onload = () => resolve(window.katex || null);
    script.onerror = () => resolve(null);
    document.head.append(script);
  });
  return katexPromise;
}

function renderHtmlCached(tex, displayMode, katex, htmlOnly) {
  const key = `${htmlOnly ? 'H' : 'M'}:${displayMode ? 'D' : 'I'}:${tex}`;
  const hit = htmlCache.get(key);
  if (hit !== undefined) return hit;
  const html = katex.renderToString(tex, {
    displayMode,
    output: htmlOnly ? 'html' : 'htmlAndMathml',
    throwOnError: false,
    strict: false,
    trust: false,
  });
  if (htmlCache.size >= CACHE_LIMIT) htmlCache.clear();
  htmlCache.set(key, html);
  return html;
}

export function renderTexToElement(target, tex, displayMode = false, katex = window.katex, { htmlOnly = false } = {}) {
  if (!target) return false;
  if (!katex) {
    target.textContent = tex;
    return false;
  }
  try {
    if (typeof katex.renderToString === 'function') {
      target.innerHTML = renderHtmlCached(tex, displayMode, katex, htmlOnly);
    } else {
      katex.render(tex, target, {
        displayMode,
        output: htmlOnly ? 'html' : 'htmlAndMathml',
        throwOnError: false,
        strict: false,
        trust: false,
      });
    }
    return true;
  } catch {
    target.textContent = tex;
    return false;
  }
}

const CURRENCY_PREFIXES = new Set(['US', 'CA', 'AU', 'HK', 'NT', 'NZ', 'SG', 'TW', 'MX']);
const MATH_FUNCS = new Set([
  'sin', 'cos', 'tan', 'cot', 'sec', 'csc', 'log', 'ln', 'lg', 'lim',
  'max', 'min', 'mod', 'exp', 'det', 'dim', 'gcd', 'lcm', 'arg', 'sgn',
  'arcsin', 'arccos', 'arctan', 'sinh', 'cosh', 'tanh',
]);

function isCurrencyDollar(text, index) {
  if (index < 2 || index + 1 >= text.length || text[index] !== '$') return false;
  const next = text[index + 1];
  if (!((next >= '0' && next <= '9') || next === '_')) return false;
  if (index >= 3 && /[A-Za-z]/.test(text[index - 3])) return false;
  return CURRENCY_PREFIXES.has(text.slice(index - 2, index));
}

/** 与 MathSyntax.cs 的 FindSpans / LooksLikeMath 同一套判断，改一边要一起改。 */
export function looksLikeInlineMath(tex, fullText = '', startIdx = -1, endIdx = -1) {
  if (!tex || tex.length > 320) return false;
  if (startIdx >= 0 && isCurrencyDollar(fullText, startIdx)) return false;
  if (endIdx >= 0) {
    if (isCurrencyDollar(fullText, endIdx)) return false;
    // 「$5-$10」：闭合 $ 后面的数字是下一个金额。「$\frac{1}{a}$7」「$39^\circ$54′」仍是公式。
    if (/^[0-9]/.test(tex) && !tex.includes('\\') && /[0-9]/.test(fullText[endIdx + 1] ?? '')) return false;
  }
  if (tex.includes('\\')) return true;
  if ((/^[0-9_]/.test(tex)) && /[\u4E00-\u9FFF]/.test(tex)) return false;
  if (tex.includes('__')) return false;
  if (tex.endsWith('(') || tex.endsWith('（')) return false;
  if (/(?:\.\s+[A-Za-z]|[?!]\s+[A-Z])/.test(tex)) return false;
  const wordPairs = /\b([A-Za-z']{2,})\s+([A-Za-z']{2,})\b/g;
  let pair;
  while ((pair = wordPairs.exec(tex)) !== null) {
    if (MATH_FUNCS.has(pair[1])) continue;
    if (/[a-z]/.test(pair[1]) || /[a-z]/.test(pair[2])) return false;
  }
  if (/^[0-9]/.test(tex) && !/[=+\-*/^_<>|~±×÷≤≥≠≈→⇌°()[\]{}]/.test(tex) && /\b[A-Za-z][a-z]{3,}\b/.test(tex)) {
    return false;
  }
  return true;
}

/** 把含行内 $...$ 或块级 $$...$$ 的纯文本安全渲染到容器（纯文本走 textNode，公式走 KaTeX）。 */
export function renderRichText(container, text, katex = window.katex) {
  const s = String(text ?? '');
  container.replaceChildren();
  if (!s.includes('$') || !katex) {
    container.textContent = s;
    return;
  }

  // 行内公式首尾都不能是空白。不用后行断言：iOS 16.4 以前的 Safari 读不了，会让整包脚本作废。
  const re = /(\$\$[\s\S]+?\$\$|\$(?!\s)(?:\\.|[^$\\\n])*?(?:\\\S|[^$\\\s])\$)/g;
  let last = 0;
  let m;
  while ((m = re.exec(s)) !== null) {
    const token = m[0];
    const display = token.startsWith('$$') && token.endsWith('$$');
    const tex = display ? token.slice(2, -2).trim() : token.slice(1, -1);
    if (!display && !looksLikeInlineMath(tex, s, m.index, m.index + token.length - 1)) {
      re.lastIndex = m.index + 1;
      continue;
    }
    if (m.index > last) container.append(document.createTextNode(s.slice(last, m.index)));
    const holder = document.createElement('span');
    holder.className = display ? 'af-tex-display' : 'af-tex-inline';
    renderTexToElement(holder, tex, display, katex, { htmlOnly: false });
    container.append(holder);
    last = m.index + token.length;
  }
  if (last < s.length) container.append(document.createTextNode(s.slice(last)));
}

function hydrateOne(el, katex) {
  if (el.dataset.rendered === '1') return false;
  const tex = el.dataset.tex ?? '';
  const renderBox = el.querySelector('.math-render');
  if (!renderBox) return false;
  const display = el.classList.contains('math-display');
  // .math-render 标有 aria-hidden="true"，屏幕阅读器直读 .math-raw，故仅生成 html 节点减半 DOM 与耗时
  if (renderTexToElement(renderBox, tex, display, katex, { htmlOnly: true })) {
    el.dataset.rendered = '1';
    return true;
  }
  return false;
}

/** 首屏优先、分片非阻塞渲染全部服务端预标记的 .math[data-tex] 元素。 */
export async function hydrateMath(root = document) {
  const nodes = [...root.querySelectorAll('.math[data-tex]')].filter((el) => el.dataset.rendered !== '1');
  if (!nodes.length) return null;
  const katex = await loadKatex();
  if (!katex) return null;

  // 公式较少时一次性完成，不引入调度开销
  if (nodes.length <= 48 || root !== document) {
    for (const el of nodes) hydrateOne(el, katex);
    window.__dengxiaMarks?.place?.();
    return katex;
  }

  // 1. 首屏及近视口公式立即同步渲染（通常 < 15ms）
  const viewH = window.innerHeight || 900;
  const immediate = [];
  const deferred = [];
  for (const el of nodes) {
    const r = el.getBoundingClientRect();
    if (r.height === 0 && r.width === 0) {
      deferred.push(el);
    } else if (r.bottom >= -200 && r.top <= viewH * 1.8 && r.left <= innerWidth * 2) { // 翻页阅读往右排，后面几十页的不算近
      immediate.push(el);
    } else {
      deferred.push(el);
    }
  }
  for (const el of immediate) hydrateOne(el, katex);
  window.__dengxiaMarks?.place?.();

  if (!deferred.length) return katex;

  // 2. 快速滚屏时优先渲染进入视口附近的公式，其余在空闲分片中静默补齐（每片 <= 10ms）
  const pending = new Set(deferred);
  let io = null;
  if (typeof IntersectionObserver === 'function') {
    io = new IntersectionObserver((entries) => {
      let touched = false;
      for (const entry of entries) {
        if (!entry.isIntersecting) continue;
        const el = entry.target;
        io.unobserve(el);
        if (pending.delete(el) && hydrateOne(el, katex)) touched = true;
      }
      if (touched) window.__dengxiaMarks?.place?.();
      if (pending.size === 0) io.disconnect();
    }, { rootMargin: '700px 0px' });
    for (const el of deferred) io.observe(el);
  }

  const schedule = typeof requestIdleCallback === 'function'
    ? (fn) => requestIdleCallback(fn, { timeout: 120 })
    : (fn) => setTimeout(() => fn({ timeRemaining: () => 8 }), 16);

  const pump = (deadline) => {
    const start = performance.now();
    let count = 0;
    for (const el of pending) {
      pending.delete(el);
      io?.unobserve(el);
      hydrateOne(el, katex);
      count++;
      const elapsed = performance.now() - start;
      if (elapsed >= 10 || (deadline?.timeRemaining && deadline.timeRemaining() < 2 && count >= 8)) break;
    }
    if (pending.size > 0) {
      schedule(pump);
    } else {
      io?.disconnect();
      window.__dengxiaMarks?.place?.();
    }
  };
  schedule(pump);

  return katex;
}

// 阅读页与书页自动启动公式渲染
if (typeof document !== 'undefined' && document.querySelector('.math[data-tex]')) {
  hydrateMath();
}
