// 零依赖、防 XSS、无后行断言（兼容旧版 Safari）且支持流式输出的 Markdown 渲染与纯文本转换模块。
// 全部使用 DOM API 构树，绝不使用 innerHTML；支持在普通文本节点上挂载 inlineTransform（如灯下的原文引文跳转）。

const ESCAPABLE = '\\*_`[]()~#>+-|!';
const MAX_DEPTH = 12;

const isSpace = (ch) => ch === ' ' || ch === '\t' || ch === '\u3000';
const isAsciiWord = (ch) => Boolean(ch) && ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch === '_');

function isSafeHref(raw) {
  const href = String(raw || '').trim();
  if (!href || href.startsWith('//')) return false;
  return href[0] === '/' || href[0] === '#' || /^https?:\/\//i.test(href);
}

function sanitizeLang(raw) {
  const lang = String(raw || '').trim().split(/\s+/)[0] || '';
  return /^[A-Za-z0-9_+#.-]{1,24}$/.test(lang) ? lang.toLowerCase() : '';
}

function countRun(s, start, ch) {
  let n = 0;
  while (start + n < s.length && s[start + n] === ch) n++;
  return n;
}

function findClosingTicks(s, start, ticks) {
  for (let i = start; i < s.length;) {
    if (s[i] === '`') {
      const run = countRun(s, i, '`');
      if (run === ticks) return i;
      i += run;
    } else {
      i++;
    }
  }
  return -1;
}

function findDelim(s, start, delim, wordGuarded = false) {
  if (start >= s.length || isSpace(s[start]) || s[start] === '\n') return -1;
  const len = delim.length;
  for (let i = start; i + len <= s.length; i++) {
    if (s[i] === '\\') { i++; continue; }
    if (s[i] === '`') {
      const ticks = countRun(s, i, '`');
      const close = findClosingTicks(s, i + ticks, ticks);
      if (close >= 0) { i = close + ticks - 1; continue; }
    }
    if (s.slice(i, i + len) === delim && !isSpace(s[i - 1]) && s[i - 1] !== '\n') {
      if (wordGuarded && i + len < s.length && isAsciiWord(s[i + len])) continue;
      return i;
    }
  }
  return -1;
}

function findSingleStar(s, start) {
  if (start >= s.length || isSpace(s[start]) || s[start] === '\n') return -1;
  for (let i = start; i < s.length; i++) {
    if (s[i] === '\\') { i++; continue; }
    if (s[i] === '`') {
      const ticks = countRun(s, i, '`');
      const close = findClosingTicks(s, i + ticks, ticks);
      if (close >= 0) { i = close + ticks - 1; continue; }
    }
    if (s[i] === '*') {
      if (s[i + 1] === '*') { i++; continue; }
      if (!isSpace(s[i - 1]) && s[i - 1] !== '\n') return i;
    }
  }
  return -1;
}

function parseLinkAt(s, openBracket) {
  let depth = 0;
  let closeBracket = -1;
  for (let i = openBracket; i < s.length; i++) {
    if (s[i] === '\\') { i++; continue; }
    if (s[i] === '[') depth++;
    else if (s[i] === ']') {
      depth--;
      if (depth === 0) { closeBracket = i; break; }
    }
  }
  if (closeBracket < 0 || s[closeBracket + 1] !== '(') return null;

  let parenDepth = 0;
  let closeParen = -1;
  for (let i = closeBracket + 2; i < s.length; i++) {
    if (s[i] === '\\') { i++; continue; }
    if (s[i] === '(') parenDepth++;
    else if (s[i] === ')') {
      if (parenDepth === 0) { closeParen = i; break; }
      parenDepth--;
    }
  }
  if (closeParen < 0) return { label: s.slice(openBracket + 1, closeBracket), href: null, after: s.length, unclosed: true };

  // 支持可选 title，如 [text](https://example.com "标题")
  let rawHref = s.slice(closeBracket + 2, closeParen).trim();
  const titleMatch = rawHref.match(/^(\S+)\s+["'][^"']*["']$/);
  if (titleMatch) rawHref = titleMatch[1];
  if (rawHref.startsWith('<') && rawHref.endsWith('>')) rawHref = rawHref.slice(1, -1);

  return { label: s.slice(openBracket + 1, closeBracket), href: rawHref, after: closeParen + 1, unclosed: false };
}

function parseInline(src, { streaming = false, allowLinks = true, depth = 0 } = {}) {
  if (!src) return [];
  if (depth >= MAX_DEPTH) return [{ type: 'text', value: src }];
  const out = [];
  let plain = '';

  const flush = () => {
    if (plain) {
      out.push({ type: 'text', value: plain });
      plain = '';
    }
  };

  for (let i = 0; i < src.length;) {
    const c = src[i];

    // 1. 反斜杠转义
    if (c === '\\' && i + 1 < src.length && ESCAPABLE.includes(src[i + 1])) {
      plain += src[i + 1];
      i += 2;
      continue;
    }

    // 2. 行内代码
    if (c === '`') {
      const ticks = countRun(src, i, '`');
      const close = findClosingTicks(src, i + ticks, ticks);
      if (close >= 0) {
        flush();
        let code = src.slice(i + ticks, close);
        if (code.length >= 2 && code[0] === ' ' && code[code.length - 1] === ' ' && /\S/.test(code)) {
          code = code.slice(1, -1);
        }
        out.push({ type: 'code', value: code });
        i = close + ticks;
        continue;
      }
      if (streaming && src.indexOf('\n', i + ticks) < 0) {
        flush();
        const rest = src.slice(i + ticks);
        if (rest) out.push({ type: 'code', value: rest });
        i = src.length;
        continue;
      }
    }

    // 3. 尖括号自动链接 <https://...>
    if (allowLinks && c === '<') {
      const m = src.slice(i).match(/^<(https?:\/\/[^\s<>]+)>/i);
      if (m) {
        flush();
        out.push({ type: 'link', href: m[1], children: [{ type: 'text', value: m[1] }] });
        i += m[0].length;
        continue;
      }
    }

    // 4. 图片 ![alt](url) -> 渲染替代文字，避免 AI 虚构地址破图或露出原语法
    if (c === '!' && src[i + 1] === '[') {
      const parsed = parseLinkAt(src, i + 1);
      if (parsed && (!parsed.unclosed || streaming)) {
        flush();
        const altNodes = parseInline(parsed.label, { streaming: false, allowLinks: false, depth: depth + 1 });
        if (altNodes.length) out.push(...altNodes);
        else if (!parsed.unclosed && isSafeHref(parsed.href)) {
          out.push({ type: 'link', href: parsed.href, children: [{ type: 'text', value: parsed.href }] });
        }
        i = parsed.after;
        continue;
      }
    }

    // 5. 链接 [label](url)
    if (allowLinks && c === '[') {
      const parsed = parseLinkAt(src, i);
      if (parsed) {
        if (!parsed.unclosed) {
          flush();
          const children = parseInline(parsed.label, { streaming: false, allowLinks: false, depth: depth + 1 });
          if (isSafeHref(parsed.href)) {
            out.push({ type: 'link', href: parsed.href, children: children.length ? children : [{ type: 'text', value: parsed.href }] });
          } else {
            out.push(...children);
          }
          i = parsed.after;
          continue;
        }
        if (streaming) {
          flush();
          out.push(...parseInline(parsed.label, { streaming: false, allowLinks: false, depth: depth + 1 }));
          i = src.length;
          continue;
        }
      }
    }

    // 6. 粗斜体 ***...***
    if (c === '*' && src[i + 1] === '*' && src[i + 2] === '*') {
      const close = findDelim(src, i + 3, '***');
      if (close > i + 3) {
        flush();
        out.push({
          type: 'strong',
          children: [{ type: 'em', children: parseInline(src.slice(i + 3, close), { streaming: false, allowLinks, depth: depth + 1 }) }],
        });
        i = close + 3;
        continue;
      }
      if (streaming && src.indexOf('\n', i + 3) < 0) {
        flush();
        const rest = src.slice(i + 3).replace(/\*+$/, '');
        if (rest && !isSpace(rest[0])) {
          out.push({
            type: 'strong',
            children: [{ type: 'em', children: parseInline(rest, { streaming: false, allowLinks, depth: depth + 1 }) }],
          });
        }
        i = src.length;
        continue;
      }
    }

    // 7. 加粗 **...**
    if (c === '*' && src[i + 1] === '*') {
      const close = findDelim(src, i + 2, '**');
      if (close > i + 2) {
        flush();
        out.push({ type: 'strong', children: parseInline(src.slice(i + 2, close), { streaming: false, allowLinks, depth: depth + 1 }) });
        i = close + 2;
        continue;
      }
      if (streaming && src.indexOf('\n', i + 2) < 0) {
        flush();
        const rest = src.slice(i + 2).replace(/\*+$/, '');
        if (rest && !isSpace(rest[0])) {
          out.push({ type: 'strong', children: parseInline(rest, { streaming: false, allowLinks, depth: depth + 1 }) });
        }
        i = src.length;
        continue;
      }
    }

    // 8. 加粗 __...__
    if (c === '_' && src[i + 1] === '_' && (i === 0 || !isAsciiWord(src[i - 1]))) {
      const close = findDelim(src, i + 2, '__', true);
      if (close > i + 2) {
        flush();
        out.push({ type: 'strong', children: parseInline(src.slice(i + 2, close), { streaming: false, allowLinks, depth: depth + 1 }) });
        i = close + 2;
        continue;
      }
    }

    // 9. 删除线 ~~...~~
    if (c === '~' && src[i + 1] === '~') {
      const close = findDelim(src, i + 2, '~~');
      if (close > i + 2) {
        flush();
        out.push({ type: 'del', children: parseInline(src.slice(i + 2, close), { streaming: false, allowLinks, depth: depth + 1 }) });
        i = close + 2;
        continue;
      }
      if (streaming && src.indexOf('\n', i + 2) < 0) {
        flush();
        const rest = src.slice(i + 2).replace(/~+$/, '');
        if (rest && !isSpace(rest[0])) {
          out.push({ type: 'del', children: parseInline(rest, { streaming: false, allowLinks, depth: depth + 1 }) });
        }
        i = src.length;
        continue;
      }
    }

    // 10. 斜体 *...*
    if (c === '*' && src[i + 1] !== '*') {
      const close = findSingleStar(src, i + 1);
      if (close > i + 1) {
        flush();
        out.push({ type: 'em', children: parseInline(src.slice(i + 1, close), { streaming: false, allowLinks, depth: depth + 1 }) });
        i = close + 1;
        continue;
      }
    }

    // 11. 斜体 _..._
    if (c === '_' && src[i + 1] !== '_' && (i === 0 || !isAsciiWord(src[i - 1]))) {
      const close = findDelim(src, i + 1, '_', true);
      if (close > i + 1) {
        flush();
        out.push({ type: 'em', children: parseInline(src.slice(i + 1, close), { streaming: false, allowLinks, depth: depth + 1 }) });
        i = close + 1;
        continue;
      }
    }

    plain += c;
    i++;
  }

  flush();
  return out;
}

const FENCE_OPEN = /^[ ]{0,3}(`{3,}|~{3,})(.*)$/;
const HEADING_RE = /^[ ]{0,3}(#{1,6})(?:[ \t]+(.*)|[ \t]*)$/;
const HR_RE = /^[ ]{0,3}(?:(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})$/;
const QUOTE_RE = /^[ ]{0,3}>[ \t]?(.*)$/;
const UL_RE = /^([ ]*)([-*+])[ \t]+(.*)$/;
const OL_RE = /^([ ]*)(\d{1,9})([.)])[ \t]+(.*)$/;
const TASK_RE = /^\[([ xX])\][ \t]+(.*)$/;
const TABLE_SEP_RE = /^[ ]{0,3}\|?[ \t]*:?-{2,}:?[ \t]*(?:\|[ \t]*:?-{2,}:?[ \t]*)*\|?[ \t]*$/;

function matchList(line) {
  const ul = line.match(UL_RE);
  if (ul) return { ordered: false, indent: ul[1].length, markerLen: ul[0].length - ul[3].length, start: 1, rest: ul[3] };
  const ol = line.match(OL_RE);
  if (ol) return { ordered: true, indent: ol[1].length, markerLen: ol[0].length - ol[4].length, start: Number(ol[2]), rest: ol[4] };
  return null;
}

function isTableStart(lines, i) {
  if (i + 1 >= lines.length) return false;
  const header = lines[i];
  const sep = lines[i + 1];
  if (!header.includes('|') || !sep.includes('|')) return false;
  return TABLE_SEP_RE.test(sep);
}

function splitTableRow(row) {
  let s = row.trim();
  if (s.startsWith('|')) s = s.slice(1);
  if (s.endsWith('|') && !s.endsWith('\\|')) s = s.slice(0, -1);
  const cells = [];
  let cur = '';
  for (let i = 0; i < s.length; i++) {
    if (s[i] === '\\' && s[i + 1] === '|') { cur += '|'; i++; continue; }
    if (s[i] === '`') {
      const ticks = countRun(s, i, '`');
      const close = findClosingTicks(s, i + ticks, ticks);
      if (close >= 0) {
        cur += s.slice(i, close + ticks);
        i = close + ticks - 1;
        continue;
      }
    }
    if (s[i] === '|') { cells.push(cur.trim()); cur = ''; continue; }
    cur += s[i];
  }
  cells.push(cur.trim());
  return cells;
}

function parseAligns(sepRow) {
  return splitTableRow(sepRow).map((cell) => {
    const t = cell.trim();
    const left = t.startsWith(':');
    const right = t.endsWith(':');
    if (left && right) return 'center';
    if (right) return 'right';
    if (left) return 'left';
    return '';
  });
}

function startsBlock(lines, i) {
  const line = lines[i];
  if (!line.trim()) return true;
  if (FENCE_OPEN.test(line)) return true;
  if (HR_RE.test(line)) return true;
  if (HEADING_RE.test(line)) return true;
  if (QUOTE_RE.test(line)) return true;
  if (isTableStart(lines, i)) return true;
  if (matchList(line)) return true;
  return false;
}

function parseBlocks(source, streaming = false, depth = 0) {
  if (!source) return [];
  const lines = String(source).replace(/\r\n?/g, '\n').split('\n');
  const blocks = [];

  for (let i = 0; i < lines.length;) {
    const line = lines[i];
    const trimmed = line.trim();
    if (!trimmed) { i++; continue; }

    // 1. 围栏代码块
    const fence = line.match(FENCE_OPEN);
    if (fence) {
      const marker = fence[1];
      const ch = marker[0];
      const minLen = marker.length;
      const lang = sanitizeLang(fence[2]);
      const codeLines = [];
      i++;
      while (i < lines.length) {
        const closeLine = lines[i].trim();
        if (closeLine.length >= minLen && countRun(closeLine, 0, ch) === closeLine.length) {
          i++;
          break;
        }
        codeLines.push(lines[i++]);
      }
      blocks.push({ type: 'code', lang, value: codeLines.join('\n') });
      continue;
    }

    // 2. 分隔线（需在列表前判定，避免 `* * *` 或 `- - -` 误作列表）
    if (HR_RE.test(line)) {
      blocks.push({ type: 'hr' });
      i++;
      continue;
    }

    // 3. 标题
    const head = line.match(HEADING_RE);
    if (head) {
      const level = head[1].length;
      const rawText = (head[2] || '').replace(/[ \t]+#+[ \t]*$/, '').trim();
      i++;
      const isTail = streaming && i === lines.length;
      if (rawText) {
        blocks.push({ type: 'heading', level, children: parseInline(rawText, { streaming: isTail }) });
      } else if (!isTail) {
        blocks.push({ type: 'heading', level, children: [] });
      }
      continue;
    }

    // 4. 引用块
    if (QUOTE_RE.test(line)) {
      const qLines = [];
      while (i < lines.length) {
        const qm = lines[i].match(QUOTE_RE);
        if (qm) { qLines.push(qm[1]); i++; continue; }
        if (!lines[i].trim() || startsBlock(lines, i)) break;
        qLines.push(lines[i++]);
      }
      const isTail = streaming && i === lines.length;
      const inner = depth < MAX_DEPTH
        ? parseBlocks(qLines.join('\n'), isTail, depth + 1)
        : [{ type: 'paragraph', children: parseInline(qLines.join('\n'), { streaming: isTail }) }];
      blocks.push({ type: 'blockquote', blocks: inner });
      continue;
    }

    // 5. 表格
    if (isTableStart(lines, i)) {
      const headers = splitTableRow(lines[i]);
      const aligns = parseAligns(lines[i + 1]);
      i += 2;
      const rows = [];
      while (i < lines.length) {
        const cur = lines[i];
        if (!cur.trim() || !cur.includes('|')) break;
        if (FENCE_OPEN.test(cur) || HEADING_RE.test(cur) || HR_RE.test(cur) || QUOTE_RE.test(cur)) break;
        const cells = splitTableRow(cur);
        const isTail = streaming && i === lines.length - 1;
        rows.push(cells.map((c, ci) => parseInline(c, { streaming: isTail && ci === cells.length - 1 })));
        i++;
      }
      blocks.push({
        type: 'table',
        aligns,
        headers: headers.map((h) => parseInline(h)),
        rows,
      });
      continue;
    }

    // 6. 列表（支持嵌套子列表、任务列表与缩进块）
    const firstList = matchList(line);
    if (firstList) {
      const ordered = firstList.ordered;
      const start = firstList.start;
      const baseIndent = firstList.indent;
      const items = [];

      while (i < lines.length) {
        const m = matchList(lines[i]);
        if (!m || m.ordered !== ordered || m.indent !== baseIndent) break;

        let firstText = m.rest;
        let task = false;
        let checked = false;
        const tm = firstText.match(TASK_RE);
        if (tm) {
          task = true;
          checked = tm[1] !== ' ';
          firstText = tm[2];
        }

        const itemLines = [firstText];
        const minSubIndent = Math.max(baseIndent + 2, m.markerLen);
        i++;

        while (i < lines.length) {
          const next = lines[i];
          if (!next.trim()) {
            // 空行后若是缩进续段/子列表则归入本条目，否则结束本条目或列表
            let j = i + 1;
            while (j < lines.length && !lines[j].trim()) j++;
            if (j < lines.length) {
              const nextIndent = nextIndentOf(lines[j]);
              const nextList = matchList(lines[j]);
              if (nextIndent > baseIndent) {
                itemLines.push('');
                i++;
                continue;
              }
              if (nextList && nextList.ordered === ordered && nextList.indent === baseIndent) {
                i = j;
                break;
              }
            }
            break;
          }
          const nextIndent = nextIndentOf(next);
          if (nextIndent > baseIndent) {
            const strip = Math.min(nextIndent, minSubIndent);
            itemLines.push(next.slice(strip));
            i++;
            continue;
          }
          const nextList = matchList(next);
          if (nextList || startsBlock(lines, i)) break;
          itemLines.push(next.trim());
          i++;
        }

        const isTail = streaming && i === lines.length;
        const itemBlocks = depth < MAX_DEPTH
          ? parseBlocks(itemLines.join('\n'), isTail, depth + 1)
          : [{ type: 'paragraph', children: parseInline(itemLines.join('\n'), { streaming: isTail }) }];
        items.push({ task, checked, blocks: itemBlocks });
      }

      blocks.push({ type: 'list', ordered, start, items });
      continue;
    }

    // 7. 普通段落（保留段内单换行为软换行）
    const pLines = [trimmed];
    i++;
    while (i < lines.length && !startsBlock(lines, i)) {
      pLines.push(lines[i++].trim());
    }
    const isTail = streaming && i === lines.length;
    const children = [];
    for (let k = 0; k < pLines.length; k++) {
      if (k > 0) children.push({ type: 'break' });
      const lineText = pLines[k].replace(/[ \t]+$/, '');
      children.push(...parseInline(lineText, { streaming: isTail && k === pLines.length - 1 }));
    }
    blocks.push({ type: 'paragraph', children });
  }

  return blocks;
}

function nextIndentOf(line) {
  let n = 0;
  while (n < line.length && line[n] === ' ') n++;
  return n;
}

function appendInline(parent, nodes, doc, inlineTransform, inLink) {
  for (const node of nodes) {
    if (node.type === 'text') {
      if (!inLink && inlineTransform) {
        const pieces = inlineTransform(node.value);
        if (Array.isArray(pieces)) {
          for (const piece of pieces) {
            if (piece == null) continue;
            parent.append(typeof piece === 'string' ? doc.createTextNode(piece) : piece);
          }
          continue;
        }
      }
      parent.append(doc.createTextNode(node.value));
    } else if (node.type === 'break') {
      parent.append(doc.createElement('br'));
    } else if (node.type === 'code') {
      const el = doc.createElement('code');
      el.textContent = node.value;
      parent.append(el);
    } else if (node.type === 'strong' || node.type === 'em' || node.type === 'del') {
      const el = doc.createElement(node.type);
      appendInline(el, node.children, doc, inlineTransform, inLink);
      parent.append(el);
    } else if (node.type === 'link') {
      const a = doc.createElement('a');
      a.setAttribute('href', node.href);
      if (/^https?:\/\//i.test(node.href)) {
        a.setAttribute('target', '_blank');
        a.setAttribute('rel', 'noopener noreferrer');
      }
      appendInline(a, node.children, doc, inlineTransform, true);
      parent.append(a);
    }
  }
}

function appendBlocks(parent, blocks, doc, opts) {
  const { inlineTransform = null, headingOffset = 2 } = opts;
  for (const block of blocks) {
    if (block.type === 'paragraph') {
      const p = doc.createElement('p');
      appendInline(p, block.children, doc, inlineTransform, false);
      parent.append(p);
    } else if (block.type === 'heading') {
      const lv = Math.min(6, Math.max(1, block.level + headingOffset));
      const h = doc.createElement(`h${lv}`);
      h.className = `md-h md-h${block.level}`;
      appendInline(h, block.children, doc, inlineTransform, false);
      parent.append(h);
    } else if (block.type === 'hr') {
      parent.append(doc.createElement('hr'));
    } else if (block.type === 'code') {
      const pre = doc.createElement('pre');
      const code = doc.createElement('code');
      if (block.lang) code.className = `language-${block.lang}`;
      code.textContent = block.value;
      pre.append(code);
      parent.append(pre);
    } else if (block.type === 'blockquote') {
      const bq = doc.createElement('blockquote');
      appendBlocks(bq, block.blocks, doc, opts);
      parent.append(bq);
    } else if (block.type === 'list') {
      const list = doc.createElement(block.ordered ? 'ol' : 'ul');
      if (block.ordered && block.start !== 1) list.setAttribute('start', String(block.start));
      for (const item of block.items) {
        const li = doc.createElement('li');
        if (item.task) {
          li.className = item.checked ? 'md-task is-done' : 'md-task';
          const mark = doc.createElement('span');
          mark.className = 'md-check';
          mark.setAttribute('aria-hidden', 'true');
          mark.textContent = item.checked ? '☑' : '☐';
          li.append(mark, doc.createTextNode(' '));
        }
        // 单段落条目直接展平，保持紧凑；含子列表或多项块则保留块结构
        if (item.blocks.length === 1 && item.blocks[0].type === 'paragraph') {
          appendInline(li, item.blocks[0].children, doc, inlineTransform, false);
        } else {
          appendBlocks(li, item.blocks, doc, opts);
        }
        list.append(li);
      }
      parent.append(list);
    } else if (block.type === 'table') {
      const wrap = doc.createElement('div');
      wrap.className = 'md-table';
      const table = doc.createElement('table');
      const thead = doc.createElement('thead');
      const headTr = doc.createElement('tr');
      const colCount = Math.max(block.headers.length, ...block.rows.map((r) => r.length));
      for (let c = 0; c < colCount; c++) {
        const th = doc.createElement('th');
        if (block.aligns[c]) th.style.textAlign = block.aligns[c];
        appendInline(th, block.headers[c] || [], doc, inlineTransform, false);
        headTr.append(th);
      }
      thead.append(headTr);
      table.append(thead);
      if (block.rows.length) {
        const tbody = doc.createElement('tbody');
        for (const row of block.rows) {
          const tr = doc.createElement('tr');
          for (let c = 0; c < colCount; c++) {
            const td = doc.createElement('td');
            if (block.aligns[c]) td.style.textAlign = block.aligns[c];
            appendInline(td, row[c] || [], doc, inlineTransform, false);
            tr.append(td);
          }
          tbody.append(tr);
        }
        table.append(tbody);
      }
      wrap.append(table);
      parent.append(wrap);
    }
  }
}

/** 将 Markdown 安全渲染进目标容器，替换其全部子节点。 */
export function renderMarkdown(target, markdown, options = {}) {
  const doc = target.ownerDocument || document;
  const frag = doc.createDocumentFragment();
  const blocks = parseBlocks(markdown, Boolean(options.streaming));
  appendBlocks(frag, blocks, doc, options);
  target.replaceChildren(frag);
}

/** 在单个段落容器内安全渲染行内 Markdown（保留换行，用于白话对照等已有段落结构）。 */
export function renderInlineMarkdown(target, text, options = {}) {
  const doc = target.ownerDocument || document;
  const frag = doc.createDocumentFragment();
  const lines = String(text ?? '').replace(/\r\n?/g, '\n').split('\n');
  const bullets = options.bullets !== false;
  const inlineTransform = options.inlineTransform ?? null;
  for (let i = 0; i < lines.length; i++) {
    if (i > 0) frag.append(options.breaks ? doc.createElement('br') : doc.createTextNode('\n'));
    let line = lines[i];
    if (bullets) {
      const m = line.match(/^[ ]*([-*+])[ \t]+(.+)$/);
      if (m && !HR_RE.test(line)) line = `• ${m[2]}`;
    }
    appendInline(frag, parseInline(line, { streaming: Boolean(options.streaming) && i === lines.length - 1 }), doc, inlineTransform, false);
  }
  target.replaceChildren(frag);
}

function inlineToPlain(nodes) {
  let out = '';
  for (const node of nodes) {
    if (node.type === 'text' || node.type === 'code') out += node.value;
    else if (node.type === 'break') out += '\n';
    else if (node.children) out += inlineToPlain(node.children);
  }
  return out;
}

function blocksToPlain(blocks, indent = '') {
  const parts = [];
  for (const block of blocks) {
    if (block.type === 'paragraph' || block.type === 'heading') {
      const text = inlineToPlain(block.children).trim();
      if (text) parts.push(indent ? text.split('\n').map((l) => indent + l).join('\n') : text);
    } else if (block.type === 'code') {
      if (block.value) parts.push(block.value);
    } else if (block.type === 'blockquote') {
      const inner = blocksToPlain(block.blocks, indent);
      if (inner) parts.push(inner);
    } else if (block.type === 'list') {
      const lines = [];
      let num = block.start;
      for (const item of block.items) {
        const prefix = item.task ? (item.checked ? '☑ ' : '☐ ') : (block.ordered ? `${num++}. ` : '· ');
        const first = item.blocks[0];
        if (first && first.type === 'paragraph') {
          lines.push(indent + prefix + inlineToPlain(first.children).trim());
          if (item.blocks.length > 1) {
            const rest = blocksToPlain(item.blocks.slice(1), `${indent}  `);
            if (rest) lines.push(rest);
          }
        } else {
          const text = blocksToPlain(item.blocks, `${indent}  `);
          if (text) lines.push(indent + prefix + text.trimStart());
        }
      }
      if (lines.length) parts.push(lines.join('\n'));
    } else if (block.type === 'table') {
      const rows = [block.headers, ...block.rows]
        .map((r) => r.map((c) => inlineToPlain(c).trim()).filter(Boolean).join('｜'))
        .filter(Boolean);
      if (rows.length) parts.push(rows.join('\n'));
    }
  }
  return parts.join('\n\n');
}

/** 将 Markdown 转换为不含任何 Markdown 记号的干净纯文本，用于存入笔记、列表摘要与复制。 */
export function markdownToPlain(markdown) {
  if (!markdown) return '';
  return blocksToPlain(parseBlocks(markdown, false)).trim();
}
