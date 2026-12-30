import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  THEMES,
  buildShareUrl,
  canvasScale,
  clip,
  formatCardDate,
  normalizeSharePrefs,
  oklchToRgb,
  parseOklch,
  pickReadableAccent,
  resolveColor,
  sanitizeFilename,
  wrapParagraphs,
} from '../../../src/Suban/wwwroot/share-card-core.js';

test('THEMES 定义灯下六韵全部 6 版主题且名称唯一', () => {
  assert.equal(THEMES.length, 6);
  const ids = THEMES.map((t) => t.id);
  assert.deepEqual(ids, ['sujian', 'tongjing', 'benjuan', 'wusi', 'songyan', 'subai']);
  assert.equal(new Set(THEMES.map((t) => t.name)).size, 6);
});

test('parseOklch 与 oklchToRgb 精确转换纯黑白与书籍封面色', () => {
  assert.deepEqual(parseOklch('oklch(0.48 0.074 215)'), { L: 0.48, C: 0.074, h: 215, a: 1 });
  assert.deepEqual(parseOklch('oklch(50% 0.1 30 / 50%)'), { L: 0.5, C: 0.1, h: 30, a: 0.5 });
  assert.equal(parseOklch('not-a-color'), null);

  assert.deepEqual(oklchToRgb(0, 0, 0), [0, 0, 0]);
  assert.deepEqual(oklchToRgb(1, 0, 0), [255, 255, 255]);
  // 庄子青碧封面：蓝绿通道应高于红通道
  const [r, g, b] = oklchToRgb(0.48, 0.074, 215);
  assert.ok(b > r && g > r, `expected teal-blue, got [${r}, ${g}, ${b}]`);
  assert.match(resolveColor('oklch(0.48 0.074 215)'), /^#[0-9a-f]{6}$/);
  assert.equal(resolveColor('#123456'), '#123456');
});

test('pickReadableAccent 在深浅封面上都输出白纸高对比深色', () => {
  const luminance = ([r, g, b]) => {
    const f = (x) => {
      const c = x / 255;
      return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
    };
    return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
  };
  const contrastOnWhite = (rgb) => 1.05 / (luminance(rgb) + 0.05);

  // 浅色封面（伤寒论）与深色封面（庄子）都必须在白纸上 >= 4.5:1
  const shanghan = pickReadableAccent('oklch(0.87 0.028 228)', 'oklch(0.27 0.065 250)');
  const zhuangzi = pickReadableAccent('oklch(0.48 0.074 215)', 'oklch(0.97 0.02 90)');
  const veryLightBoth = pickReadableAccent('oklch(0.95 0.02 90)', 'oklch(0.90 0.02 90)');

  assert.ok(contrastOnWhite(shanghan) >= 4.5, `伤寒论对比度不足: ${contrastOnWhite(shanghan)}`);
  assert.ok(contrastOnWhite(zhuangzi) >= 4.5, `庄子对比度不足: ${contrastOnWhite(zhuangzi)}`);
  assert.ok(contrastOnWhite(veryLightBoth) >= 4.5, `极浅兜底对比度不足: ${contrastOnWhite(veryLightBoth)}`);
});

test('wrapParagraphs 严格遵守中文避头尾标点且不拆坏 CJK 扩展字代理对', () => {
  // 每个全角字宽 20，行宽 80（正好放 4 个字）
  const measure = (s) => [...s].length * 20;

  // 行首禁则：第 5 个字符是逗号，应留在第一行末尾而不掉到第二行首
  const p1 = wrapParagraphs('天地大美，万物成理。', 80, measure);
  assert.deepEqual(p1, [['天地大美，', '万物成理。']]);

  // 行尾禁则：第 4 个字符是左书名号《，应带到下一行开头
  const p2 = wrapParagraphs('读经见《庄子》篇。', 80, measure);
  assert.equal(p2[0][0].endsWith('《'), false, `行尾不应悬《：${JSON.stringify(p2)}`);
  assert.ok(p2[0][1].startsWith('《'), `下一行应以《起头：${JSON.stringify(p2)}`);

  // CJK Ext-B 扩展字（如《难经集注》「𥙷」U+25677）占 2 个 UTF-16 码元，按码点折行绝不裂开
  const ext = '反𥙷其心肺肝脾肾';
  const p3 = wrapParagraphs(ext, 80, measure);
  assert.deepEqual(p3, [['反𥙷其心', '肺肝脾肾']]);
  assert.equal(p3[0].join(''), ext);

  // 多段落保留段落边界，忽略空行
  const p4 = wrapParagraphs('第一段。\n\n  第二段。  \r\n', 200, measure);
  assert.deepEqual(p4, [['第一段。'], ['第二段。']]);
});

test('buildShareUrl 严守公开与私密边界，公开古籍精准拼出原文锚点', () => {
  // 公开古籍带区间 -> 拼出 #w{from}-{to}
  assert.equal(
    buildShareUrl({
      isPublic: true,
      origin: 'https://dengxia.ai',
      sharePath: '/zhuangzi/full/02',
      parts: [[120, 145], [150, 180]],
    }),
    'https://dengxia.ai/zhuangzi/full/02#w120-180',
  );

  // 无 parts 时仅返规范页地址
  assert.equal(
    buildShareUrl({ isPublic: true, origin: 'https://dengxia.ai', sharePath: '/zhuangzi/1', parts: [] }),
    'https://dengxia.ai/zhuangzi/1',
  );

  // 非公开（仅分组、暂停展示、读者书稿）无论传什么路径都返回空串
  assert.equal(
    buildShareUrl({ isPublic: false, origin: 'https://dengxia.ai', sharePath: '/secret/full/01', parts: [[1, 10]] }),
    '',
  );
  assert.equal(
    buildShareUrl({ isPublic: true, origin: 'https://dengxia.ai', sharePath: '/w/abc123456789/01', parts: [[1, 10]] }),
    '',
  );
  assert.equal(
    buildShareUrl({ isPublic: true, origin: 'https://dengxia.ai', sharePath: '', parts: [[1, 10]] }),
    '',
  );
});

test('formatCardDate、sanitizeFilename 与 normalizeSharePrefs 行为稳定', () => {
  assert.equal(formatCardDate(new Date(2026, 11, 28)), '2026·12·28');
  assert.equal(formatCardDate(new Date(2026, 0, 5)), '2026·01·05');

  assert.equal(sanitizeFilename('庄子 / 外篇:知北游', '2026·12·28'), '灯下-庄子-外篇-知北游-2026-12-28.png');
  assert.equal(sanitizeFilename('', '2026·12·28'), '灯下-书摘-2026-12-28.png');

  assert.deepEqual(normalizeSharePrefs(null), {
    theme: 'sujian',
    font: 'serif',
    size: 'md',
    showDate: true,
    showQr: true,
  });
  assert.deepEqual(normalizeSharePrefs({ theme: 'tongjing', font: 'kaiti', size: 'lg', showDate: false, showQr: false }), {
    theme: 'tongjing',
    font: 'kaiti',
    size: 'lg',
    showDate: false,
    showQr: false,
  });
  assert.equal(normalizeSharePrefs({ theme: 'invalid', font: 'comic', size: 'xl' }).theme, 'sujian');
});

const wide = (s) => [...s.replace(/\p{M}/gu, '')].length;

test('连着几个标点时一起带到下一行，最多悬出一个', () => {
  const lines = wrapParagraphs('一二三四五六。』」七八', 6, wide)[0];
  assert.deepEqual(lines, ['一二三四五', '六。』」七八']);
  assert.deepEqual(wrapParagraphs('一二三四五六。七八', 6, wide)[0], ['一二三四五六。', '七八']);
  // 全是标点也要能走完。
  assert.equal(wrapParagraphs('。'.repeat(20), 6, wide)[0].join(''), '。'.repeat(20));
});

test('折行不拆西文单词，也不把异体选择符与字分开', () => {
  assert.deepEqual(wrapParagraphs('读 classic text', 8, wide)[0], ['读', 'classic', 'text']);
  assert.equal(wrapParagraphs('abcdefghijkl', 5, wide)[0].join(''), 'abcdefghijkl');
  const vs = '葛\u{E0100}';
  assert.deepEqual(wrapParagraphs(vs.repeat(3), 1, wide)[0], [vs, vs, vs]);
});

test('clip 按字数截断并报告，canvasScale 不超过画布上限', () => {
  assert.deepEqual(clip(' 𥙷𥙷 ', 2), { text: '𥙷𥙷', cut: false });
  assert.deepEqual(clip('𥙷𥙷𥙷', 2), { text: '𥙷𥙷……', cut: true });
  assert.equal(canvasScale(540, 720), 2);
  for (const h of [8000, 20000, 60000]) {
    const k = canvasScale(540, h);
    assert.ok(k > 0 && k < 2 && h * k <= 16384 && 540 * k * h * k <= 16777216);
  }
});
