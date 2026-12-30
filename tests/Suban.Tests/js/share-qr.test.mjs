import { test } from 'node:test';
import assert from 'node:assert/strict';
import { encodeQr } from '../../../src/Suban/wwwroot/share-qr.js';

function assertFinderAt(grid, r0, c0) {
  for (let dr = 0; dr < 7; dr++) {
    for (let dc = 0; dc < 7; dc++) {
      const border = dr === 0 || dr === 6 || dc === 0 || dc === 6;
      const core = dr >= 2 && dr <= 4 && dc >= 2 && dc <= 4;
      const expected = border || core ? 1 : 0;
      assert.equal(grid[r0 + dr][c0 + dc], expected, `定位图形 (${r0 + dr},${c0 + dc}) 不符`);
    }
  }
}

test('encodeQr 生成标准版本 1 与多版本 QR 矩阵（含定位图案、时序线与暗模块）', () => {
  const short = encodeQr('https://dengxia.ai');
  assert.equal(short.version, 2); // 18 bytes > Ver 1 Level M 14-byte payload cap
  assert.equal(short.size, 25);
  assert.equal(short.grid.length, 25);

  assertFinderAt(short.grid, 0, 0);
  assertFinderAt(short.grid, 0, short.size - 7);
  assertFinderAt(short.grid, short.size - 7, 0);

  // 时序图案（第 6 行与第 6 列交替黑白）
  for (let i = 8; i < short.size - 8; i++) {
    assert.equal(short.grid[6][i], i % 2 === 0 ? 1 : 0);
    assert.equal(short.grid[i][6], i % 2 === 0 ? 1 : 0);
  }
  // 固定暗模块 (4*ver + 9, 8)
  assert.equal(short.grid[short.size - 8][8], 1);
  assert.ok(short.mask >= 0 && short.mask <= 7);
});

test('encodeQr 支持长原文锚点链接与含 UTF-8 路径，自动升版本且输出确定', () => {
  const url = 'https://dengxia.ai/huangdi-neijing-suwen/full/01#w12345-12890';
  const a = encodeQr(url);
  const b = encodeQr(url);
  assert.ok(a.version >= 4 && a.version <= 10, `unexpected version ${a.version}`);
  assert.equal(a.size, a.version * 4 + 17);
  assert.deepEqual(a.grid.map((row) => [...row]), b.grid.map((row) => [...row]));

  // 较长含中文编码的链接（支持到 Ver 10 Level M 213 字节）
  const longUrl = 'https://dengxia.ai/book/' + encodeURIComponent('五行大义论相生篇') + '#w100-500';
  const c = encodeQr(longUrl);
  assert.ok(c.version >= 5 && c.version <= 10);
  assertFinderAt(c.grid, 0, 0);
  assertFinderAt(c.grid, 0, c.size - 7);
  assertFinderAt(c.grid, c.size - 7, 0);

  // V7+ 中间对齐图案与第 6 行/列时序线相交处必须正确绘制（回归测试）
  const v8 = encodeQr('https://dengxia.ai/book/' + 'x'.repeat(110));
  assert.equal(v8.version, 8);
  assert.equal(v8.grid[6][24], 1);
  assert.equal(v8.grid[4][24], 1);
  assert.equal(v8.grid[5][24], 0);
  assert.equal(v8.grid[24][6], 1);
  assert.equal(v8.grid[24][4], 1);
  assert.equal(v8.grid[24][5], 0);
});

test('encodeQr 拒绝空文本并在超长文本时抛出明确错误', () => {
  assert.throws(() => encodeQr(''), /空/);
  assert.throws(() => encodeQr('a'.repeat(300)), /过长/);
});
