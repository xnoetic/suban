import { test } from 'node:test';
import assert from 'node:assert/strict';
import { markdownToPlain, renderInlineMarkdown, renderMarkdown } from '../../../src/Suban/wwwroot/markdown.js';

function createFakeDom() {
  function escAttr(s) {
    return String(s).replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  }
  function escText(s) {
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  }
  class Node {
    constructor(nodeType) {
      this.nodeType = nodeType;
      this.childNodes = [];
    }
    append(...items) {
      for (const item of items) {
        if (item == null) continue;
        if (typeof item === 'string') {
          this.childNodes.push(new TextNode(item));
        } else if (item.nodeType === 11) {
          this.childNodes.push(...item.childNodes);
          item.childNodes = [];
        } else {
          this.childNodes.push(item);
        }
      }
    }
    replaceChildren(...items) {
      this.childNodes = [];
      this.append(...items);
    }
  }
  class TextNode extends Node {
    constructor(data) {
      super(3);
      this.data = String(data);
    }
    innerHtml() { return this.childNodes.map((c) => c.toHtml()).join(''); }
    toHtml() { return escText(this.data); }
    get textContent() { return this.data; }
  }
  class Fragment extends Node {
    constructor() { super(11); }
    innerHtml() { return this.childNodes.map((c) => c.toHtml()).join(''); }
    toHtml() { return this.childNodes.map((c) => c.toHtml()).join(''); }
  }
  class Element extends Node {
    constructor(tag, doc) {
      super(1);
      this.tagName = tag.toLowerCase();
      this.ownerDocument = doc;
      this.attrs = new Map();
      this.style = {};
    }
    set className(v) { if (v) this.attrs.set('class', v); else this.attrs.delete('class'); }
    get className() { return this.attrs.get('class') || ''; }
    set textContent(v) { this.childNodes = [new TextNode(v ?? '')]; }
    get textContent() { return this.childNodes.map((c) => c.textContent).join(''); }
    setAttribute(k, v) { this.attrs.set(k, String(v)); }
    getAttribute(k) { return this.attrs.get(k) ?? null; }
    innerHtml() { return this.childNodes.map((c) => c.toHtml()).join(''); }
    toHtml() {
      const attrs = [];
      for (const [k, v] of this.attrs) attrs.push(`${k}="${escAttr(v)}"`);
      if (this.style.textAlign) attrs.push(`style="text-align:${escAttr(this.style.textAlign)}"`);
      const open = attrs.length ? `<${this.tagName} ${attrs.join(' ')}>` : `<${this.tagName}>`;
      if (this.tagName === 'br' || this.tagName === 'hr') return open;
      return `${open}${this.childNodes.map((c) => c.toHtml()).join('')}</${this.tagName}>`;
    }
  }
  const doc = {
    createElement: (tag) => new Element(tag, doc),
    createTextNode: (t) => new TextNode(t),
    createDocumentFragment: () => new Fragment(),
  };
  return { doc, root: () => doc.createElement('div') };
}

test('renderMarkdown 渲染标题、加粗、斜体、删除线、行内代码、代码块、引用、列表与表格', () => {
  const { root } = createFakeDom();
  const el = root();
  const md = [
    '## 核心释义',
    '',
    '这一句讲**「木生火」**，也称 *相生* 与 ~~旧说~~，代码 `a_b*c` 不应被二次解析。',
    '',
    '- 第一点：先看原文',
    '  - 嵌套子项：包含 _西文斜体_ 与 snake_case_name',
    '- [x] 已核对出处',
    '',
    '1. 步一',
    '2. 步二',
    '',
    '> 凡五行之理，皆本阴阳。',
    '',
    '| 项 | 说明 |',
    '| :--- | ---: |',
    '| 木 | 生火 |',
    '',
    '```txt',
    '甲 → 乙',
    '```',
    '',
    '---',
  ].join('\n');

  renderMarkdown(el, md);
  const html = el.toHtml();

  assert.match(html, /<h4 class="md-h md-h2">核心释义<\/h4>/);
  assert.match(html, /<strong>「木生火」<\/strong>/);
  assert.match(html, /<em>相生<\/em>/);
  assert.match(html, /<del>旧说<\/del>/);
  assert.match(html, /<code>a_b\*c<\/code>/);
  assert.match(html, /<ul><li><p>第一点：先看原文<\/p><ul><li>嵌套子项：包含 <em>西文斜体<\/em> 与 snake_case_name<\/li><\/ul><\/li><li class="md-task is-done"><span class="md-check" aria-hidden="true">☑<\/span> 已核对出处<\/li><\/ul>/);
  assert.match(html, /<ol><li>步一<\/li><li>步二<\/li><\/ol>/);
  assert.match(html, /<blockquote><p>凡五行之理，皆本阴阳。<\/p><\/blockquote>/);
  assert.match(html, /<div class="md-table"><table><thead><tr><th style="text-align:left">项<\/th><th style="text-align:right">说明<\/th><\/tr><\/thead><tbody><tr><td style="text-align:left">木<\/td><td style="text-align:right">生火<\/td><\/tr><\/tbody><\/table><\/div>/);
  assert.match(html, /<pre><code class="language-txt">甲 → 乙<\/code><\/pre>/);
  assert.match(html, /<hr>/);
  assert.doesNotMatch(html, /\*\*|~~|```|##/);
});

test('renderMarkdown 彻底阻断 XSS 并安全降级危险链接与图片', () => {
  const { root } = createFakeDom();
  const el = root();
  const md = [
    '<script>alert(1)</script><img src=x onerror=alert(1)>',
    '[点我](javascript:alert(1)) 与 [安全](/books) 与 [外链](https://example.org/a_(b))',
    '![示意图](https://example.org/pic.png)',
  ].join('\n\n');

  renderMarkdown(el, md);
  const html = el.innerHtml();

  assert.doesNotMatch(html, /<script|<img|javascript:/i);
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;&lt;img src=x onerror=alert\(1\)&gt;/);
  assert.match(html, /<a href="\/books">安全<\/a>/);
  assert.match(html, /<a href="https:\/\/example\.org\/a_\(b\)" target="_blank" rel="noopener noreferrer">外链<\/a>/);
  assert.match(html, /<p>示意图<\/p>/);
});

test('renderMarkdown 支持 inlineTransform（引文链接）且不侵入代码块与链接', () => {
  const { doc, root } = createFakeDom();
  const el = root();
  const md = '原文**「木生火也」**见此，但 `「木生火也」` 与 [「木生火也」](/books) 不再二次嵌套。';

  renderMarkdown(el, md, {
    inlineTransform: (text) => text.split(/(「[^「」]{4,}」)/).map((piece) => {
      if (piece[0] !== '「') return piece;
      const a = doc.createElement('a');
      a.className = 'cite';
      a.setAttribute('href', '#found');
      a.textContent = piece;
      return a;
    }),
  });
  const html = el.toHtml();

  assert.match(html, /<strong><a class="cite" href="#found">「木生火也」<\/a><\/strong>/);
  assert.match(html, /<code>「木生火也」<\/code>/);
  assert.match(html, /<a href="\/books">「木生火也」<\/a>/);
});

test('renderMarkdown 流式输出半截时不露出未闭合 Markdown 记号', () => {
  const { root } = createFakeDom();
  const el = root();

  renderMarkdown(el, '这一句说的是**正在输入', { streaming: true });
  assert.equal(el.innerHtml(), '<p>这一句说的是<strong>正在输入</strong></p>');

  renderMarkdown(el, '这一句说的是**', { streaming: true });
  assert.equal(el.innerHtml(), '<p>这一句说的是</p>');

  renderMarkdown(el, '参考 [出处](https://example', { streaming: true });
  assert.equal(el.innerHtml(), '<p>参考 出处</p>');

  renderMarkdown(el, '```js\nconst a = 1;', { streaming: true });
  assert.equal(el.innerHtml(), '<pre><code class="language-js">const a = 1;</code></pre>');

  renderMarkdown(el, '### ', { streaming: true });
  assert.equal(el.innerHtml(), '');
});

test('markdownToPlain 去除全部 Markdown 记号并保留清晰可读结构', () => {
  const md = [
    '### 依据',
    '',
    '参见**「木生火」**与 *五行*、~~旧解~~、`术语` 及 [全文](/books)。',
    '',
    '- 要点一',
    '  - 子项甲',
    '- [x] 已核对',
    '',
    '| 列一 | 列二 |',
    '| --- | --- |',
    '| 甲 | 乙 |',
  ].join('\n');

  const plain = markdownToPlain(md);
  assert.doesNotMatch(plain, /###|\*\*|\*|~~|`|\]\(|---/);
  assert.match(plain, /依据/);
  assert.match(plain, /参见「木生火」与 五行、旧解、术语 及 全文。/);
  assert.match(plain, /· 要点一/);
  assert.match(plain, /  · 子项甲/);
  assert.match(plain, /☑ 已核对/);
  assert.match(plain, /列一｜列二\n甲｜乙/);
});

test('renderInlineMarkdown 在白话对照段落内渲染行内 Markdown 与列表圆点', () => {
  const { root } = createFakeDom();
  const p = root();
  renderInlineMarkdown(p, '1. **有所间隔，合而不敢合**：如甲己之间。\n- 甲为阳木，见 *庚金*。');
  assert.equal(p.innerHtml(), '1. <strong>有所间隔，合而不敢合</strong>：如甲己之间。\n• 甲为阳木，见 <em>庚金</em>。');
});
