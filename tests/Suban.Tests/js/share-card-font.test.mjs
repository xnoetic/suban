import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { createHash } from 'node:crypto';

const fonts = new URL('../../../src/Suban/wwwroot/fonts/', import.meta.url);
const css = readFileSync(new URL('wenkai.css', fonts), 'utf8');

/** 每个码位在哪个分片，每个分片多大。 */
function read() {
  const glyphs = new Map();
  const sizes = new Map();
  for (const [, face] of css.matchAll(/@font-face\s*\{([^}]+)\}/g)) {
    assert.match(face, /font-family:\s*"Dengxia WenKai"/);
    const [, file, version] = face.match(/url\("\/fonts\/wenkai\/([\w-]+\.woff2)\?v=([a-f0-9]+)"\)/);
    const bytes = readFileSync(new URL('wenkai/' + file, fonts));
    assert.equal(bytes.toString('ascii', 0, 4), 'wOF2');
    assert.equal(createHash('sha256').update(bytes).digest('hex').slice(0, 12), version);
    sizes.set(file, bytes.length);
    for (const [, start, end] of face.matchAll(/U\+([\dA-F]+)(?:-([\dA-F]+))?/g)) {
      for (let cp = parseInt(start, 16); cp <= parseInt(end ?? start, 16); cp++) {
        assert.ok(!glyphs.has(cp), '重复的码位 ' + cp.toString(16));
        glyphs.set(cp, file);
      }
    }
  }
  return { glyphs, sizes };
}
const { glyphs, sizes } = read();

test('楷体索引里的字形分片互不重叠，简繁引文都能找到有版本号的本地字体', () => {
  for (const char of '五行大义，五行大義。阴阳陰陽，禀稟，图圖。') {
    assert.ok(glyphs.has(char.codePointAt(0)), '楷体缺字 ' + char);
  }
  assert.deepEqual(readdirSync(new URL('wenkai/', fonts)).filter((f) => f.endsWith('.woff2')).sort(), [...sizes.keys()].sort(), '目录里不留索引用不到的旧分片');
});

test('手机按字下载楷体，一段书摘不到 1 MB，偶见的生僻字和符号也不拖来大文件', () => {
  const quotes = {
    简体: '夫五行者，盖造化之根源，人伦之资始。万品禀其变易，百灵因其感通。本乎阴阳，散乎精像，周竟天地，布极幽明。',
    繁体: '夫五行者，蓋造化之根源，人倫之資始。萬品稟其變易，百靈因其感通。本乎陰陽，散乎精像，周竟天地，布極幽明。',
  };
  for (const [name, quote] of Object.entries(quotes)) {
    const files = new Set([...quote].map((c) => glyphs.get(c.codePointAt(0))));
    const total = [...files].reduce((sum, file) => sum + sizes.get(file), 0);
    assert.ok(total < 1_000_000, `${name}书摘要下 ${total} 字节`);
  }
  for (const char of '○□龘𠀃') assert.ok(sizes.get(glyphs.get(char.codePointAt(0))) < 100_000, char);
});

test('阅读页的楷体索引不挡首屏，载入后才对屏幕生效', () => {
  const head = readFileSync(new URL('../../Views/Shared/Suban/_ReadingAssets.cshtml', fonts), 'utf8');
  assert.match(head, /<link rel="stylesheet" [^>]*media="print" onload="[^"]*this\.media='all'" data-wenkai>/);
});
