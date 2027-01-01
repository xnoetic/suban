import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (f) => readFileSync(new URL(`../../../src/Suban/wwwroot/${f}`, import.meta.url), 'utf8');

// 名字写在按钮的 data-name 上；脚本里若又写死一整句，宿主改的名字一点就会变回去。
test('the two head toggles take their names from the button, not from the script', () => {
  for (const [file, fallback] of [['read.js', '白话'], ['enrichment.js', '古注']]) {
    const js = read(file);
    assert.match(js, new RegExp(`dataset\\.name \\|\\| '${fallback}'`));
    assert.doesNotMatch(js, new RegExp(`'(收起|展开)${fallback}'`));
  }
});

test('only the book line is pulled left, so slot content keeps its own margins', () => {
  assert.doesNotMatch(read('read.css'), /\.page-head p span/);
});
