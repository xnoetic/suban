import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';

// 写错变量名时浏览器不报错，只是整条声明悄悄失效。
test('every custom property used without a fallback is defined somewhere', () => {
  const root = new URL('../../../src/Suban/wwwroot/', import.meta.url);
  const files = readdirSync(root).filter((f) => /\.(css|js)$/.test(f));
  const source = Object.fromEntries(files.map((f) => [f, readFileSync(new URL(f, root), 'utf8')]));
  const defined = new Set(['--side']); // 页头两侧留白由宿主的站点壳子给
  for (const text of Object.values(source)) {
    for (const m of text.matchAll(/(--[a-z][a-z0-9-]*)\s*:/g)) defined.add(m[1]);
    for (const m of text.matchAll(/setProperty\('(--[a-z0-9-]+)'/g)) defined.add(m[1]);
  }
  const missing = files.filter((f) => f.endsWith('.css')).flatMap((f) =>
    [...source[f].matchAll(/var\((--[a-z0-9-]+)\)/g)].filter((m) => !defined.has(m[1])).map((m) => `${f} ${m[1]}`));
  assert.deepEqual([...new Set(missing)], []);
});
