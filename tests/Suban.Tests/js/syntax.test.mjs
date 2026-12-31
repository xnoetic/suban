import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { looksLikeInlineMath } from '../../../src/Suban/wwwroot/math-render.js';

const root = new URL('../../../src/Suban/wwwroot/', import.meta.url);
const scripts = readdirSync(root).filter((n) => n.endsWith('.js'));
for (const name of scripts)
  test(`${name} 没有语法错误`, () => {
    const source = readFileSync(new URL(name, root));
    const type = /^\s*(import|export)\b|\bawait import\(/m.test(source) ? 'module' : 'commonjs';
    const { status, stderr } = spawnSync(process.execPath, [`--input-type=${type}`, '--check'], { input: source });
    assert.equal(status, 0, String(stderr));
  });

const lookbehind = /\(\?<[=!]/;
for (const name of [...scripts, 'katex/katex.min.js', 'katex/mhchem.min.js'])
  test(`${name} 不用后行断言（iOS 16.4 以前的 Safari 读不了）`, () => {
    const at = readFileSync(new URL(name, root), 'utf8').split('\n').findIndex((line) => lookbehind.test(line));
    assert.equal(at, -1, `第 ${at + 1} 行`);
  });

test('行内公式的切法和后行断言的写法一致', () => {
  const [, source] = readFileSync(new URL('math-render.js', root), 'utf8').match(/const re = \/(.+)\/g;/);
  const before = String.raw`(\$\$[\s\S]+?\$\$|\$(?!\s)(?:\\.|[^$\\\n])+?(?<!\s)\$)`;
  const cut = (re, s) => [...s.matchAll(new RegExp(re, 'g'))].map((m) => [m.index, m[0]]);
  assert.deepEqual(cut(source, '设 $x$、$a+b$ 与 $$c$$').map(([, t]) => t), ['$x$', '$a+b$', '$$c$$']);
  assert.deepEqual(cut(source, '花了 $5 和 $ 6'), []);
  const chars = ['$', '\\', ' ', '\n', 'a', '。'];
  let strings = [''];
  for (let n = 0; n < 7; n++) {
    strings = strings.flatMap((s) => chars.map((c) => s + c));
    for (const s of strings) assert.deepEqual(cut(source, s), cut(before, s), JSON.stringify(s));
  }
});

test('looksLikeInlineMath 放过英文美元区间与填空线，保留真实公式', () => {
  const prose = 'cost of US$6 billion is too low. NASA estimates US$100 billion.';
  const start = prose.indexOf('$');
  const end = prose.lastIndexOf('$');
  assert.equal(looksLikeInlineMath(prose.slice(start + 1, end), prose, start, end), false);
  assert.equal(looksLikeInlineMath('____, Students US'), false);
  assert.equal(looksLikeInlineMath('5-', 'Price $5-$10', 6, 9), false);
  assert.equal(looksLikeInlineMath('E = mc^2'), true);
  assert.equal(looksLikeInlineMath('50 mol'), true);
  assert.equal(looksLikeInlineMath('\\text{cost} = \\$6'), true);
  // 公式后面紧跟数字的不是金额，阶乘的叹号不是断句
  for (const [tex, text] of [['\\frac{1}{a}', '$\\frac{1}{a}$7'], ['39^\\circ', '$39^\\circ$54'], ['x', '$x$2'], ['0! = 1', '$0! = 1$']]) {
    assert.equal(looksLikeInlineMath(tex, text, 0, tex.length + 1), true, text);
  }
});
