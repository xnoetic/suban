import { test } from 'node:test';
import assert from 'node:assert/strict';
import { File } from 'node:buffer';
import { mobilePreview, openWechat, prepareShare, pressGuard, saveRoute, shareHint } from '../../../src/Suban/wwwroot/share-card-mobile.js';

const png = new Blob([new Uint8Array([137, 80, 78, 71])], { type: 'image/png' });
const filename = '灯下-庄子.png';

test('系统只收到探测过的那张 PNG，不额外分享书名、原文链接或笔记', async () => {
  let probed;
  const browser = {
    canShare(data) { probed = data; return true; },
    share() { assert.fail('预览时不能打开系统分享'); },
  };
  const data = prepareShare(png, filename, browser, File);
  assert.equal(data, probed);
  assert.deepEqual(Object.keys(data), ['files']);
  assert.equal(data.files.length, 1);
  const [file] = data.files;
  assert.equal(file.name, filename);
  assert.equal(file.type, 'image/png');
  assert.deepEqual(await file.arrayBuffer(), await png.arrayBuffer());
});

test('长按用的图放得进安卓菜单认得的 2 MiB 地址，小图保留 PNG，放不下才逐档改用 JPEG', async () => {
  globalThis.FileReader = class {
    async readAsDataURL(blob) {
      this.result = `data:${blob.type};base64,${Buffer.from(await blob.arrayBuffer()).toString('base64')}`;
      this.onloadend();
    }
  };
  const image = (size, type) => new Blob([new Uint8Array(size)], { type });
  const MB = 1_000_000;
  try {
    const small = await mobilePreview(image(1.5 * MB, 'image/png'), () => assert.fail('放得下就不必转'));
    assert.match(small, /^data:image\/png;/);
    const asked = [];
    const big = await mobilePreview(image(5 * MB, 'image/png'), async (quality) => {
      asked.push(quality);
      return image(quality > 0.9 ? 2 * MB : MB, 'image/jpeg');
    });
    assert.match(big, /^data:image\/jpeg;/);
    assert.ok(big.length <= 2 * 1024 * 1024);
    assert.equal(asked.length, 2);
    assert.equal(await mobilePreview(image(5 * MB, 'image/png'), async () => { throw new Error('导不出 JPEG'); }), null);
  } finally {
    delete globalThis.FileReader;
  }
  assert.equal(await mobilePreview(png, null), null, '没有 FileReader 时退回 blob 地址');
});

test('只支持文字、缺少 File、探测失败的浏览器均可退回长按原图', () => {
  const supported = { share() {}, canShare: () => true };
  assert.equal(prepareShare(png, filename, supported, null), null);
  assert.equal(prepareShare(png, filename, { share() {} }, File), null);
  assert.equal(prepareShare(png, filename, { canShare: () => true }, File), null);
  assert.equal(prepareShare(png, filename, { ...supported, canShare: () => false }, File), null);
  assert.equal(prepareShare(png, filename, { ...supported, canShare() { throw new Error(); } }, File), null);
});

test('微信内置浏览器与系统浏览器分别提示发送和存图途径，不声称已经保存', () => {
  const wechat = 'iPhone MicroMessenger/8.0';
  assert.match(shareHint('edit', true, 'Android'), /系统.*微信/);
  assert.match(shareHint('share', false, wechat), /长按.*发送给朋友/);
  assert.match(shareHint('edit', true, wechat), /长按.*发送给朋友/);
  assert.match(shareHint('save', false, wechat), /长按.*保存图片/);
  assert.match(shareHint('save', true, 'iPhone'), /照片.*系统分享/);
  assert.doesNotMatch(shareHint('save', false, 'iPad'), /系统分享/);
  assert.match(shareHint('share', false, 'Android'), /长按.*微信/);
  assert.match(shareHint('save', false, 'Android'), /长按.*保存图片/);
});

test('安卓直接下载，苹果走系统菜单，微信与不支持时长按', () => {
  assert.equal(saveRoute(true, 'Android Chrome'), 'download');
  assert.equal(saveRoute(false, 'Android Quark'), 'download');
  assert.equal(saveRoute(true, 'iPhone'), 'share');
  assert.equal(saveRoute(true, 'Macintosh'), 'share');
  assert.equal(saveRoute(false, 'iPhone'), 'hold');
  assert.equal(saveRoute(true, 'Android MicroMessenger/8.0'), 'hold');
});

test('一次点按只算一下：连发的 click 不会又切回来，只有 pointerup 也算数', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  let clock = 0;
  let view = 'edit';
  const log = [];
  const button = () => { const on = {}; return { addEventListener: (k, f) => { on[k] = f; }, send: (k) => on[k]({ pointerType: 'touch', clientX: 0, clientY: 0 }) }; };
  const save = button();
  const back = button();
  const guard = pressGuard(() => view, () => clock);
  guard.bind(save, () => { log.push('save'); view = 'save'; });
  guard.bind(back, () => { log.push('back'); view = 'edit'; });
  save.send('click'); clock = 30; back.send('click');
  assert.deepEqual(log, ['save']);
  clock = 1000; back.send('click');
  assert.deepEqual(log, ['save', 'back']);
  clock = 2000; save.send('pointerdown'); save.send('pointerup');
  t.mock.timers.tick(350);
  assert.deepEqual(log, ['save', 'back', 'save']);
  clock = 2400; save.send('click');
  assert.equal(log.length, 3);
  clock = 4000; view = 'edit'; save.send('pointerdown'); save.send('pointercancel'); save.send('pointerup');
  t.mock.timers.tick(350);
  assert.equal(log.length, 3, '滑动不算点按');
});

test('叫起微信；没叫起来、页面还在前台时才说明', () => {
  for (const [hidden, told] of [[true, 0], [false, 1]]) {
    let later;
    let stuck = 0;
    const page = { location: {}, document: { hidden, hasFocus: () => !hidden }, setTimeout: (f) => { later = f; } };
    openWechat(() => { stuck++; }, page);
    assert.equal(page.location.href, 'weixin://');
    later();
    assert.equal(stuck, told);
  }
});
