import test from 'node:test';
import assert from 'node:assert/strict';
import { answerOf, request } from '../../../src/Suban/wwwroot/request.js';
import { tell } from '../../../src/Suban/wwwroot/share.js';

const reply = (status, body, type = 'application/json') => new Response(body, { status, headers: { 'Content-Type': type } });
/** 换掉 fetch 跑一段，记下发出去的。 */
async function through(fake, run) {
  const [was, sent] = [globalThis.fetch, []];
  globalThis.fetch = async (url, init) => { sent.push({ url, ...init }); return fake(init); };
  try { return [await run(), sent]; } finally { globalThis.fetch = was; }
}
const never = ({ signal }) => new Promise((_, fail) => {
  const alive = setTimeout(() => fail(new Error('没有按时停下')), 2000);
  signal.addEventListener('abort', () => { clearTimeout(alive); fail(signal.reason); });
});

test('带的头和正文都一样；没有正文就不写类型', async () => {
  const [, [get, put, text]] = await through(() => reply(200, '{}'), async () => {
    await request('GET', '/a');
    await request('PUT', '/b', { x: 1 });
    await request('POST', '/c', '{"y":2}');
  });
  assert.deepEqual([get.headers, get.body], [{ 'X-Dengxia-Sync': '1' }, undefined]);
  assert.deepEqual([put.headers, put.body], [{ 'X-Dengxia-Sync': '1', 'Content-Type': 'application/json' }, '{"x":1}']);
  assert.equal(text.body, '{"y":2}');
  for (const r of [get, put, text]) assert.deepEqual([r.cache, r.redirect, r.keepalive, r.signal instanceof AbortSignal], ['no-store', 'error', false, true]);
});

test('到时候没回就停下，抛的是超时', async () => {
  await assert.rejects(through(never, () => request('GET', '/a', undefined, { wait: 20 })), { name: 'TimeoutError' });
});

test('页面要走时发的不设时限', async () => {
  const [, [r]] = await through(() => reply(204, null), () => request('PUT', '/a', {}, { keepalive: true }));
  assert.deepEqual([r.keepalive, r.signal], [true, undefined]);
});

test('回的不是 JSON 或读不完整，是 null', async () => {
  assert.deepEqual(await answerOf(reply(200, '{"a":1}')), { a: 1 });
  assert.equal(await answerOf(reply(200, '{"a":')), null);
  assert.equal(await answerOf(reply(502, '<html>', 'text/html')), null);
});

test('共读：错误各有一句能直接给读者看的话', async () => {
  const says = async (fake) => { try { await through(fake, () => tell('PUT', '/a', {})); return null; } catch (e) { return [e.message, e.status]; } };
  assert.deepEqual(await says(() => { throw new TypeError('断了'); }), ['没有连上，请稍后再试。', undefined]);
  assert.deepEqual(await says(() => reply(401, null)), ['登录以后才能这样做。', 401]);
  assert.deepEqual(await says(() => reply(429, '{}')), ['做得太勤了，过一会儿再试。', 429]);
  assert.deepEqual(await says(() => reply(400, '{"error":"笔名太长"}')), ['笔名太长。', 400]);
  assert.deepEqual(await says(() => reply(502, '<html>', 'text/html')), ['没有做成，请稍后再试。', 502]);
  assert.deepEqual((await through(() => reply(200, '{"likes":3}'), () => tell('PUT', '/a')))[0], { likes: 3 });
});
