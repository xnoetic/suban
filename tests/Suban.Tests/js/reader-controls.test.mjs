import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (f) => readFileSync(new URL(`../../../src/Suban/wwwroot/${f}`, import.meta.url), 'utf8');
const tokens = read('tokens.css');
const css = read('read.css');
const parallelCss = read('parallel.css');
const parallelJs = read('parallel.js');

/** OKLCH → sRGB 分量（0–1）。 */
function rgb([l, c, h]) {
  const a = c * Math.cos(h * Math.PI / 180), b = c * Math.sin(h * Math.PI / 180);
  const L = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3;
  const M = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3;
  const S = (l - 0.0894841775 * a - 1.291485548 * b) ** 3;
  return [
    4.0767416621 * L - 3.3077115913 * M + 0.2309699292 * S,
    -1.2684380046 * L + 2.6097574011 * M - 0.3413193965 * S,
    -0.0041960863 * L - 0.7034186147 * M + 1.707614701 * S,
  ].map((x) => Math.min(1, Math.max(0, x))).map((x) => (x <= 0.0031308 ? 12.92 * x : 1.055 * x ** (1 / 2.4) - 0.055));
}
const luminance = (c) => {
  const [r, g, b] = c.map((x) => (x <= 0.04045 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
/** 前景按 alpha 叠在底色上之后的对比度。 */
function contrast(fore, back, alpha = 1) {
  const f = rgb(fore), b = rgb(back);
  const [hi, lo] = [luminance(f.map((x, i) => x * alpha + b[i] * (1 - alpha))), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}
/** 令牌在明、暗两套主题里的值（第一处是明色，末一处是暗色）。 */
function themes(name) {
  const all = [...tokens.matchAll(new RegExp(`--${name}:\\s*oklch\\(([\\d.]+) ([\\d.]+) ([\\d.]+)\\)`, 'g'))]
    .map((m) => m.slice(1, 4).map(Number));
  assert.ok(all.length >= 2, name);
  return [all[0], all.at(-1)];
}

test('the corner button keeps 3:1 at rest in both themes', () => {
  const alphas = [...css.matchAll(/^\s*\.chrome-toggle \{([^}]*)\}/gm)]
    .flatMap((m) => [...m[1].matchAll(/opacity: ([\d.]+)/g)]).map((m) => Number(m[1]));
  assert.equal(alphas.length, 2); // 桌面一档、触屏一档
  const ink = themes('ink-2');
  for (const back of ['paper', 'ground']) {
    themes(back).forEach((b, i) => {
      for (const alpha of alphas) assert.ok(contrast(ink[i], b, alpha) >= 3, `${back} ${i ? 'dark' : 'light'} ${alpha}`);
    });
  }
});

test('reading down on touch puts the corner button fully away, keyboard focus brings it back', () => {
  const rule = css.match(/\.chrome-toggle\.is-quiet:not\(:focus-visible\)[^{]*\{([^}]*)\}/)?.[1];
  assert.match(rule, /opacity: 0;/);
  assert.match(rule, /pointer-events: none;/);
});

test('leaving parallel reading has one button, in the page head', () => {
  assert.doesNotMatch(parallelJs, /data-par-act="exit"/);
  assert.match(parallelJs, /退出对照/);
});

test('parallel tool buttons are drawn with the control line', () => {
  assert.match(parallelCss.match(/\n\.par-tool-btn \{([^}]*)\}/)[1], /border: 1px solid var\(--control-line\)/);
  const line = themes('control-line');
  themes('paper').forEach((paper, i) => assert.ok(contrast(line[i], paper) >= 3));
});

test('novel couplet titles break between the two half-lines', () => {
  const rule = css.match(/\.reader:has\(\.text\.novel\) :is\(\.toc nav a, \.turn a > span\) \{([^}]*)\}/)?.[1];
  assert.match(rule, /word-break: keep-all;/);
  assert.match(rule, /overflow-wrap: anywhere;/);
});
