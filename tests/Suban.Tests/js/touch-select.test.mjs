import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  autoScrollSpeed,
  hitTestChar,
  initialWordBounds,
  mergeLineRects,
  updateSelectionSpan,
} from '../../../src/Suban/wwwroot/touch-select-core.js';

/** 构造横排多行汉字矩形网格（每行 cols 字，字宽 20，字高 24，行距 44）。 */
function makeGrid(total, cols = 10) {
  const rects = [];
  for (let i = 0; i < total; i++) {
    const row = Math.floor(i / cols);
    const col = i % cols;
    const left = 20 + col * 20;
    const top = 100 + row * 44;
    rects.push({ left, top, right: left + 20, bottom: top + 24, width: 20, height: 24 });
  }
  return rects;
}

test('hitTestChar locates exact character across multiple wrapped lines', () => {
  const rects = makeGrid(25, 10);
  const rectAt = (i) => rects[i] ?? null;

  assert.equal(hitTestChar(25, rectAt, 25, 112), 0);
  assert.equal(hitTestChar(25, rectAt, 130, 112), 5);
  assert.equal(hitTestChar(25, rectAt, 45, 156), 11);
  assert.equal(hitTestChar(25, rectAt, 105, 200), 24);
});

test('hitTestChar snaps smoothly in line-height gaps and horizontal margins', () => {
  const rects = makeGrid(20, 10);
  const rectAt = (i) => rects[i] ?? null;

  // 行 0: top 100..124 (mid 112); 行 1: top 144..168 (mid 156); 中点 134
  assert.equal(hitTestChar(20, rectAt, 65, 129), 2);  // 靠上一行
  assert.equal(hitTestChar(20, rectAt, 65, 139), 12); // 靠下一行

  // 落在左侧页边与右侧页边空白时吸附至行首与行尾
  assert.equal(hitTestChar(20, rectAt, 2, 156), 10);
  assert.equal(hitTestChar(20, rectAt, 350, 156), 19);

  // 高于第一行与低于最后一行
  assert.equal(hitTestChar(20, rectAt, 65, 40), 2);
  assert.equal(hitTestChar(20, rectAt, 65, 320), 12);
});

test('hitTestChar skips zero-sized newline or invisible boxes safely', () => {
  const rects = [
    { left: 20, top: 100, right: 40, bottom: 124, width: 20, height: 24 },
    { left: 40, top: 100, right: 40, bottom: 100, width: 0, height: 0 },
    { left: 20, top: 144, right: 40, bottom: 168, width: 20, height: 24 },
  ];
  assert.equal(hitTestChar(3, (i) => rects[i], 30, 110), 0);
  assert.equal(hitTestChar(3, (i) => rects[i], 30, 155), 2);
});

test('initialWordBounds picks natural words, avoids crossing punctuation, and handles surrogate pairs', () => {
  const chars = [...'天地玄黃，五行相生。'];
  // 按在「相」(7) 或「生」(8)，落在小句「五行相生」内，不跨逗号和句号
  const [s1, e1] = initialWordBounds(chars, 7);
  assert.ok(s1 >= 5 && e1 <= 8 && e1 - s1 + 1 >= 2);

  // 按在逗号「，」(4) 上，吸附到左侧非标点小句内
  const [s2, e2] = initialWordBounds(chars, 4);
  assert.ok(s2 >= 0 && e2 <= 3);

  // 含扩展 B 区代理对汉字（𥙷 U+25677），下标精确不漂移
  const ext = [...'甲，𥙷乙。'];
  const [s3, e3] = initialWordBounds(ext, 2);
  assert.deepEqual([s3, e3], [2, 3]);

  // 单字独立小句只选该单字
  const solo = [...'曰，可。'];
  assert.deepEqual(initialWordBounds(solo, 0), [0, 0]);
});

test('updateSelectionSpan supports shrinking to one char and crossing handles cleanly', () => {
  // 长按未抬手继续拖：向左扩、向右扩、回到初始词内
  const lp = { initFirst: 10, initLast: 12, fixed: 10 };
  assert.deepEqual(updateSelectionSpan('longpress', 15, lp), [10, 15]);
  assert.deepEqual(updateSelectionSpan('longpress', 6, lp), [6, 12]);
  assert.deepEqual(updateSelectionSpan('longpress', 11, lp), [10, 12]);

  // 拖起始手柄（固定终点 15）：缩成单字 15、反向跨过到 20
  assert.deepEqual(updateSelectionSpan('start', 15, { initFirst: 10, initLast: 15, fixed: 15 }), [15, 15]);
  assert.deepEqual(updateSelectionSpan('start', 20, { initFirst: 10, initLast: 15, fixed: 15 }), [15, 20]);

  // 拖结束手柄（固定起点 10）：向左跨过到 4
  assert.deepEqual(updateSelectionSpan('end', 4, { initFirst: 10, initLast: 15, fixed: 10 }), [4, 10]);
});

test('mergeLineRects joins fragmented inline spans on the same line without merging across lines or gaps', () => {
  const merged = mergeLineRects([
    { left: 20, top: 100, right: 80, bottom: 124, width: 60, height: 24 },
    { left: 80, top: 101, right: 140, bottom: 125, width: 60, height: 24 },
    { left: 20, top: 144, right: 100, bottom: 168, width: 80, height: 24 },
    { left: 200, top: 144, right: 260, bottom: 168, width: 60, height: 24 },
  ]);
  assert.equal(merged.length, 3);
  assert.deepEqual(merged[0], { left: 20, top: 100, right: 140, bottom: 125, width: 120, height: 25 });
  assert.deepEqual(merged[1], { left: 20, top: 144, right: 100, bottom: 168, width: 80, height: 24 });
  assert.deepEqual(merged[2], { left: 200, top: 144, right: 260, bottom: 168, width: 60, height: 24 });
});

test('autoScrollSpeed scrolls up near header, down near bottom edge, and stays still in the middle', () => {
  assert.ok(autoScrollSpeed(70, 60, 800) < 0);
  assert.equal(autoScrollSpeed(400, 60, 800), 0);
  assert.ok(autoScrollSpeed(785, 60, 800) > 0);
});

test('reading page keeps multi-layer touch selection shield for Quark/UC and Android browsers', () => {
  const root = new URL('../../../src/Suban/', import.meta.url);
  const assets = readFileSync(new URL('Views/Shared/Suban/_ReadingAssets.cshtml', root), 'utf8');
  const readCss = readFileSync(new URL('wwwroot/read.css', root), 'utf8');
  const marksJs = readFileSync(new URL('wwwroot/marks.js', root), 'utf8');

  // UC/夸克 U4 内核应用模式声明 + 首帧同步设置 data-touch-select
  assert.match(assets, /<meta\s+name="browsermode"\s+content="application"\s*>/i);
  assert.match(assets, /dataset\.touchSelect\s*=\s*'1'/);

  // 触屏端把纯文字块移出原生命中树，同时保留交互控件可点与输入框可选
  assert.match(readCss, /@media\s*\(pointer:\s*coarse\),\s*\(hover:\s*none\)/);
  assert.match(readCss, /html\[data-touch-select="1"\]\s+\.reading[\s\S]*?\.text\s+\[data-at\][\s\S]*?pointer-events:\s*none/);
  assert.match(readCss, /pointer-events:\s*auto/);
  assert.match(readCss, /:is\(input,\s*textarea,\s*\[contenteditable\]/);

  // 捕获阶段拦截、touchcancel 保留已起选选区、兜底清空偷建原生选区
  assert.match(marksJs, /window\.addEventListener\('contextmenu'[\s\S]*?capture:\s*true/);
  assert.match(marksJs, /window\.addEventListener\('selectstart'[\s\S]*?,\s*true\)/);
  assert.match(marksJs, /function\s+clearStrayNativeSelection/);
  assert.match(marksJs, /if\s*\(touchDrag\s*&&\s*touchSel\)\s*finishTouchDrag\(\)/);
});

test('links inside the text never stand in the way of selecting it', () => {
  const root = new URL('../../../src/Suban/wwwroot/', import.meta.url);
  const marksJs = readFileSync(new URL('marks.js', root), 'utf8');

  // 长按能从正文链接上起选；有选区时轻点它只收选区
  assert.match(marksJs, /target\.closest\('button, a:not\(\.text-link\), summary/);
  assert.match(marksJs, /interactive: Boolean\(target\?\.closest\('a:not\(\.text-link\), button/);
  // 鼠标按下时先不是链接，松手才变回来；刚选完字、划过线的都不跳走
  assert.match(marksJs, /closest\('a\.text-link\[href\]'\)[\s\S]*?removeAttribute\('href'\)/);
  assert.match(marksJs, /'pointerup', 'pointercancel', 'blur'/);
  assert.match(marksJs, /!getSelection\(\)\.isCollapsed && e\.target\.closest\('\.text-link'\)\) \{ e\.preventDefault\(\)/);
});

test('ruby readings and hidden quote marks keep their place in the text but stay out of selection geometry', () => {
  const marksJs = readFileSync(new URL('../../../src/Suban/wwwroot/marks.js', import.meta.url), 'utf8');

  assert.match(marksJs, /function isHiddenRaw[\s\S]{0,200}?\.quote-raw/);
  assert.match(marksJs, /closest\('rt, rp'\)/);
  assert.match(marksJs, /function charRectOf\(entry\) \{\s*if \(isRubyReading\(entry\.node\)\) return null;/);
  assert.match(marksJs, /\.text-link, ruby'\)\) outer/);
});

test('hitTestChar reaches characters on both sides of a reading that has no rectangle of its own', () => {
  // 「登楼踌躇（chóuchú）良久」：读音和括号共 9 字，不给矩形
  const row = makeGrid(6, 6);
  const rectAt = (i) => (i < 4 ? row[i] : i < 13 ? null : row[i - 9]);
  assert.equal(hitTestChar(15, rectAt, 25, 112), 0);
  assert.equal(hitTestChar(15, rectAt, 85, 112), 3);
  assert.equal(hitTestChar(15, rectAt, 105, 112), 13);
  assert.equal(hitTestChar(15, rectAt, 125, 112), 14);
});
