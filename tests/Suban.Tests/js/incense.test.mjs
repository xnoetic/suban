import test from 'node:test';
import assert from 'node:assert/strict';
import { STICK, footAt, keepIn, readIncense, spotOf } from '../../../src/Suban/wwwroot/incense-core.js';

test('没挪过的线香立在左侧栏右下角', () => {
  assert.deepEqual(footAt(null, 317, 900), { x: 259, y: 900 });
});

test('怎么拖都出不了左侧栏，香头上面留得出烟', () => {
  for (const [x, y] of [[-500, -500], [9999, 9999], [9999, -500], [-500, 9999]]) {
    const at = keepIn(x, y, 317, 900);
    assert.ok(at.x > 0 && at.x < 317, `x ${at.x}`);
    assert.ok(at.y - STICK > 0 && at.y <= 900, `y ${at.y}`);
  }
});

test('记下的位置能原样读回，换了窗口大小仍在栏内', () => {
  const at = keepIn(100, 500, 317, 900);
  const spot = spotOf(at, 317, 900);
  const back = footAt(readIncense(JSON.stringify({ spot, out: true })).spot, 317, 900);
  assert.ok(Math.abs(back.x - 100) < 1e-6 && Math.abs(back.y - 500) < 1e-6);
  const small = footAt(spot, 264, 600);
  assert.ok(small.x > 0 && small.x < 264 && small.y - STICK > 0 && small.y <= 600);
});

test('坏的记录当没有', () => {
  for (const raw of [null, '', '{', '3', '{"spot":{"x":"1","y":2}}', '{"spot":{"x":-1,"y":0}}', '{"spot":{"x":1.1,"y":0.5}}', '{"spot":{"x":null,"y":0.5}}']) {
    assert.deepEqual(readIncense(raw), { spot: null, out: false });
  }
  assert.deepEqual(readIncense('{"spot":null,"out":true}'), { spot: null, out: true });
});

test('极窄或极矮窗口也收在栏内、不出负值或 NaN', () => {
  const narrow = keepIn(50, 500, 20, 900);
  assert.equal(narrow.x, 10);
  assert.ok(narrow.y > 0 && narrow.y <= 900);
  const flat = keepIn(100, -50, 317, 100);
  assert.equal(flat.y, 100);
  const spot = spotOf(flat, 317, 100);
  assert.ok(Number.isFinite(spot.x) && spot.x >= 0 && spot.x <= 1);
  assert.ok(Number.isFinite(spot.y) && spot.y >= 0 && spot.y <= 1);
});
