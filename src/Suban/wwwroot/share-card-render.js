// 「灯下六韵」高清书摘卡片 Canvas 2D 渲染引擎（逻辑宽 540pt × 2x DPR = 1080px）。
// 全程纯本地绘制，零外部图片与第三方库依赖，兼容所有桌面与移动端浏览器。
import { canvasScale, clip, pickReadableAccent, resolveColor, resolveRgb, rgbToAlpha, rgbToHex, wrapParagraphs } from './share-card-core.js';
import { encodeQr } from './share-qr.js';

const MAX_QUOTE_RUNES = 1200;
export const MAX_NOTE_RUNES = 600;
const coverCache = new Map();
const KAI_FACE = '"Dengxia WenKai"';
export const KaiFontError = class extends Error {};
let kaiSheet = null;
let kaiFailed = false;

// 阅读页已给注疏引入分片索引。其余页面只在选择楷体时引入，多次重绘复用同一请求。
function addKaiSheet() {
  const used = document.querySelector('link[data-wenkai]');
  if (used?.sheet && used.media !== 'print' && !kaiFailed) return Promise.resolve();
  return new Promise((resolve, reject) => {
    const link = Object.assign(document.createElement('link'), { rel: 'stylesheet', href: '/fonts/wenkai.css' });
    link.dataset.wenkai = '';
    link.onload = () => { used?.remove(); resolve(); };
    link.onerror = () => { link.remove(); reject(new Error('楷体样式未载入')); };
    document.head.append(link);
  });
}

async function loadKai(text, size) {
  try {
    await (kaiSheet ??= addKaiSheet());
    // Canvas 不会在字体到齐后自动重画。用本次实际要印的字匹配 unicode-range。
    const faces = await document.fonts.load('400 ' + size + 'px ' + KAI_FACE, text);
    if (!faces.length) throw new Error('这段文字没有可用的楷体字形');
  } catch (cause) {
    // 浏览器不会再取失败过的分片。下次换一份新索引，读者不用刷新就能重试。
    kaiSheet = null;
    kaiFailed = true;
    throw new KaiFontError('楷体未能载入', { cause });
  }
}

/** 字体直接取 site.css 里这种文字的那一套，生僻字的后备字体也跟着走。 */
function fontStacks(lang) {
  const probe = Object.assign(document.createElement('span'), { lang, hidden: true });
  document.body.append(probe);
  const style = getComputedStyle(probe);
  const stack = (name, fallback) => style.getPropertyValue(name).trim() || fallback;
  const fonts = { serif: stack('--serif', 'serif'), kaiti: stack('--kaiti', 'serif'), sans: stack('--sans', 'sans-serif') };
  probe.remove();
  return fonts;
}

function loadCoverImage(url) {
  if (!url) return Promise.resolve(null);
  if (coverCache.has(url)) return coverCache.get(url);
  const task = fetch(url, { credentials: 'same-origin' })
    .then((r) => (r.ok ? r.text() : null))
    .then((svg) => {
      if (!svg || !svg.trimStart().startsWith('<svg')) return null;
      return new Promise((resolve) => {
        const img = new Image();
        img.onload = () => resolve(img);
        img.onerror = () => resolve(null);
        // 封面只写了 viewBox。补上宽高，Firefox 才肯画进 Canvas。
        const sized = /^\s*<svg[^>]*\swidth=/.test(svg) ? svg : svg.replace('<svg', '<svg width="200" height="280"');
        img.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(sized)}`;
      });
    })
    .catch(() => null)
    .then((img) => {
      if (!img) coverCache.delete(url);
      return img;
    });
  coverCache.set(url, task);
  return task;
}

/** 程序化宣纸颗粒、可选抄纸帘纹与微纤维。 */
function drawPaperTexture(ctx, w, h, { grainAlpha = 0.028, fiberColor = 'rgba(130, 112, 88, 0.045)', laid = false, seed = 42 } = {}) {
  let s = seed >>> 0;
  const rnd = () => {
    s = (s * 1664525 + 1013904223) >>> 0;
    return s / 4294967296;
  };

  const tile = document.createElement('canvas');
  tile.width = 180;
  tile.height = 180;
  const tc = tile.getContext('2d');
  const img = tc.createImageData(180, 180);
  for (let i = 0; i < img.data.length; i += 4) {
    const v = rnd() > 0.5 ? 255 : 40;
    img.data[i] = v;
    img.data[i + 1] = Math.max(0, v - 6);
    img.data[i + 2] = Math.max(0, v - 14);
    img.data[i + 3] = Math.floor(rnd() * 255 * grainAlpha);
  }
  tc.putImageData(img, 0, 0);
  const pat = ctx.createPattern(tile, 'repeat');

  ctx.save();
  if (pat) {
    ctx.fillStyle = pat;
    ctx.fillRect(0, 0, w, h);
  }

  if (laid) {
    ctx.strokeStyle = 'rgba(145, 130, 108, 0.032)';
    ctx.lineWidth = 0.5;
    for (let y = 6; y < h; y += 5) {
      ctx.beginPath();
      ctx.moveTo(0, y);
      ctx.lineTo(w, y);
      ctx.stroke();
    }
  }

  ctx.strokeStyle = fiberColor;
  ctx.lineWidth = 0.65;
  ctx.lineCap = 'round';
  const count = Math.min(260, Math.floor((w * h) / 4800));
  for (let i = 0; i < count; i++) {
    const x = rnd() * w;
    const y = rnd() * h;
    const len = 4 + rnd() * 14;
    const ang = rnd() * Math.PI * 2;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.quadraticCurveTo(
      x + Math.cos(ang + 0.4) * len * 0.5,
      y + Math.sin(ang + 0.4) * len * 0.5,
      x + Math.cos(ang) * len,
      y + Math.sin(ang) * len,
    );
    ctx.stroke();
  }
  ctx.restore();
}

/** 纯渐变软羽化斜窗光影（不依赖 ctx.filter，在 Safari 与微信 WebView 中同样柔和无棱线）。 */
function drawWindowLight(ctx, w, h) {
  ctx.save();
  // 1. 左上大面积柔漫斜日光带（覆盖整画幅防底缘截断）
  const sunA = ctx.createLinearGradient(0, 0, w * 0.78, Math.min(h, 520));
  sunA.addColorStop(0, 'rgba(255, 255, 255, 0.76)');
  sunA.addColorStop(0.45, 'rgba(255, 255, 255, 0.28)');
  sunA.addColorStop(1, 'rgba(255, 255, 255, 0)');
  ctx.fillStyle = sunA;
  ctx.fillRect(0, 0, w, h);

  // 2. 斜向窗棂光影（在离屏小画布内先完成横向+纵向双重无痕羽化再合成，零矩形边界痕迹）
  const overlay = document.createElement('canvas');
  overlay.width = w;
  overlay.height = h;
  const oc = overlay.getContext('2d');

  oc.save();
  oc.translate(160, -140);
  oc.rotate(0.44);
  const beam = oc.createLinearGradient(-220, 0, 320, 0);
  beam.addColorStop(0.0, 'rgba(255, 255, 255, 0)');
  beam.addColorStop(0.18, 'rgba(255, 255, 255, 0.56)');
  beam.addColorStop(0.40, 'rgba(255, 255, 255, 0.44)');
  beam.addColorStop(0.49, 'rgba(46, 74, 68, 0.08)');
  beam.addColorStop(0.56, 'rgba(46, 74, 68, 0.09)');
  beam.addColorStop(0.65, 'rgba(255, 255, 255, 0.44)');
  beam.addColorStop(0.84, 'rgba(255, 255, 255, 0.22)');
  beam.addColorStop(1.0, 'rgba(255, 255, 255, 0)');
  oc.fillStyle = beam;
  oc.fillRect(-220, 0, 540, h + 300);

  // 极轻横向窗棂交叉软影
  const cross = oc.createLinearGradient(0, 260, 0, 360);
  cross.addColorStop(0, 'rgba(46, 74, 68, 0)');
  cross.addColorStop(0.45, 'rgba(46, 74, 68, 0.055)');
  cross.addColorStop(0.55, 'rgba(46, 74, 68, 0.055)');
  cross.addColorStop(1, 'rgba(46, 74, 68, 0)');
  oc.fillStyle = cross;
  oc.fillRect(-220, 260, 540, 100);
  oc.restore();

  // 用 destination-in 按自然径向/纵向平滑渐隐，彻底抹去一切几何边界
  oc.globalCompositeOperation = 'destination-in';
  const vFade = oc.createLinearGradient(0, 0, 0, Math.min(h * 0.72, 520));
  vFade.addColorStop(0, 'rgba(0, 0, 0, 1)');
  vFade.addColorStop(0.58, 'rgba(0, 0, 0, 0.72)');
  vFade.addColorStop(1, 'rgba(0, 0, 0, 0)');
  oc.fillStyle = vFade;
  oc.fillRect(0, 0, w, h);

  ctx.drawImage(overlay, 0, 0);

  // 3. 右下远角极淡松烟青晕
  const mist = ctx.createRadialGradient(w * 0.86, h * 0.88, 12, w * 0.86, h * 0.88, 300);
  mist.addColorStop(0, 'rgba(45, 107, 95, 0.095)');
  mist.addColorStop(1, 'rgba(45, 107, 95, 0)');
  ctx.fillStyle = mist;
  ctx.fillRect(0, 0, w, h);
  ctx.restore();
}

/** 只放一行的字，太长就从末尾收成省略号。 */
function fitLine(ctx, text, maxWidth) {
  if (ctx.measureText(text).width <= maxWidth) return text;
  const runes = [...text];
  while (runes.length > 1 && ctx.measureText(`${runes.join('')}…`).width > maxWidth) runes.pop();
  return `${runes.join('')}…`;
}

function drawRoundedRect(ctx, x, y, w, h, r) {
  ctx.beginPath();
  if (typeof ctx.roundRect === 'function') {
    ctx.roundRect(x, y, w, h, r);
  } else {
    ctx.moveTo(x + r, y);
    ctx.lineTo(x + w - r, y);
    ctx.quadraticCurveTo(x + w, y, x + w, y + r);
    ctx.lineTo(x + w, y + h - r);
    ctx.quadraticCurveTo(x + w, y + h, x + w - r, y + h);
    ctx.lineTo(x + r, y + h);
    ctx.quadraticCurveTo(x, y + h, x, y + h - r);
    ctx.lineTo(x, y + r);
    ctx.quadraticCurveTo(x, y, x + r, y);
    ctx.closePath();
  }
}

function drawOpenQuoteMark(ctx, x, y, color) {
  ctx.save();
  ctx.fillStyle = color;
  for (const dx of [0, 17]) {
    ctx.beginPath();
    ctx.arc(x + dx + 6, y + 15, 5.2, 0, Math.PI * 2);
    ctx.fill();
    ctx.beginPath();
    ctx.moveTo(x + dx + 1.2, y + 14.5);
    ctx.quadraticCurveTo(x + dx + 0.5, y + 4, x + dx + 9.5, y);
    ctx.lineTo(x + dx + 11.4, y + 2.4);
    ctx.quadraticCurveTo(x + dx + 5.8, y + 6.5, x + dx + 6.2, y + 12);
    ctx.closePath();
    ctx.fill();
  }
  ctx.restore();
}

function drawWorkBandPattern(ctx, w, bandH, inkColor) {
  ctx.save();
  ctx.strokeStyle = inkColor;
  ctx.globalAlpha = 0.22;
  ctx.lineWidth = 1;
  ctx.strokeRect(w - 156, 16, 138, bandH - 32);
  ctx.globalAlpha = 0.12;
  ctx.lineWidth = 0.75;
  ctx.strokeRect(w - 150, 22, 126, bandH - 44);
  ctx.globalAlpha = 0.28;
  ctx.beginPath();
  ctx.moveTo(w - 150, 38); ctx.lineTo(w - 134, 38);
  ctx.moveTo(w - 40, 38); ctx.lineTo(w - 24, 38);
  ctx.moveTo(w - 150, bandH - 38); ctx.lineTo(w - 134, bandH - 38);
  ctx.moveTo(w - 40, bandH - 38); ctx.lineTo(w - 24, bandH - 38);
  ctx.stroke();
  ctx.restore();
}

/** 二维码每格占整数个像素（平常 3 像素），四周留足 4 格空白，边缘不发虚，转发压缩后也好扫。 */
function layoutQr(url, scale) {
  try {
    const qr = encodeQr(url);
    const cell = 3 / scale;
    return { grid: qr.grid, count: qr.size, cell, size: (qr.size + 8) * cell };
  } catch {
    return null;
  }
}

function drawQrCode(ctx, { grid, count, cell, size }, right, top, scale, fg, bg, border) {
  const x = Math.round((right - size) * scale) / scale;
  const y = Math.round(top * scale) / scale;
  ctx.save();
  ctx.fillStyle = bg;
  drawRoundedRect(ctx, x, y, size, size, 3);
  ctx.fill();
  ctx.strokeStyle = border;
  ctx.lineWidth = 0.75;
  drawRoundedRect(ctx, x + 0.375, y + 0.375, size - 0.75, size - 0.75, 3);
  ctx.stroke();
  ctx.fillStyle = fg;
  for (let r = 0; r < count; r++) {
    for (let c = 0; c < count; c++) {
      if (grid[r][c]) ctx.fillRect(x + (c + 4) * cell, y + (r + 4) * cell, cell, cell);
    }
  }
  ctx.restore();
}

/** 渲染高清书摘卡片 Canvas（2× DPR，1080px 宽）。返回 { canvas, quoteCut, noteCut }。 */
export async function renderShareCardCanvas(payload, opts) {
  const {
    quote = '',
    bookTitle = '',
    chapterTitle = '',
    author = '',
    lang = 'zh-Hans',
    paper = '',
    ink = '',
    coverUrl = '',
    shareUrl = '',
    dateStr = '',
  } = payload;

  const {
    theme = 'sujian',
    font = 'serif',
    size = 'md',
    note = '',
    showNote = false,
    showDate = true,
    showQr = true,
  } = opts;

  const { text: displayQuote, cut: quoteCut } = clip(quote, MAX_QUOTE_RUNES);
  const { text: activeNote, cut: noteCut } = clip(showNote ? note : '', MAX_NOTE_RUNES);

  const W = 540;
  const fonts = fontStacks(lang);
  const fontSize = size === 'lg' ? 26 : 22.5;
  const mainFace = font === 'kaiti' ? KAI_FACE + ', ' + fonts.kaiti : fonts.serif;
  if (font === 'kaiti') await loadKai(displayQuote, fontSize);
  const lineH = Math.round(fontSize * 1.92);
  const paraGap = Math.round(fontSize * 0.72);
  const noteSize = size === 'lg' ? 16 : 15;
  const noteLineH = Math.round(noteSize * 1.75);

  const padX = theme === 'subai' ? 72 : theme === 'sujian' ? 68 : theme === 'wusi' ? 66 : 60;
  const textW = W - padX * 2;

  const measureCtx = document.createElement('canvas').getContext('2d');
  measureCtx.font = `400 ${fontSize}px ${mainFace}`;
  const quoteParas = wrapParagraphs(displayQuote, textW, (s) => measureCtx.measureText(s).width);

  measureCtx.font = `400 ${noteSize}px ${fonts.sans}`;
  const noteParas = activeNote ? wrapParagraphs(activeNote, textW - 18, (s) => measureCtx.measureText(s).width) : [];

  const quoteLinesCount = quoteParas.reduce((n, p) => n + p.length, 0);
  const quoteBlockH = quoteLinesCount * lineH + Math.max(0, quoteParas.length - 1) * paraGap;
  const noteLinesCount = noteParas.reduce((n, p) => n + p.length, 0);
  const noteBlockH = activeNote ? (noteLinesCount * noteLineH + Math.max(0, noteParas.length - 1) * 10) : 0;

  const headerH =
    theme === 'benjuan' ? 182 :
    theme === 'songyan' ? 136 :
    theme === 'subai' ? 124 :
    theme === 'wusi' ? 104 :
    108;

  // 篇名和作者可能很长，一样要折行。
  const sourceLine = theme === 'benjuan' && chapterTitle ? `—— ${chapterTitle}` : `——《${bookTitle}》${chapterTitle || ''}`;
  measureCtx.font = `400 15px ${fonts.serif}`;
  const sourceLines = wrapParagraphs(sourceLine, textW, (s) => measureCtx.measureText(s).width).flat();
  measureCtx.font = `400 13px ${fonts.sans}`;
  const authorLines = author && theme !== 'benjuan' ? wrapParagraphs(author, textW - 24, (s) => measureCtx.measureText(s).width).flat() : [];

  const wantsQr = Boolean(showQr && shareUrl);
  const gapQuoteToNote = activeNote ? 34 : 0;
  const gapToSource = 38;
  const sourceH = sourceLines.length * 25 + authorLines.length * 21;
  const gapSourceToFoot = 38;
  const footH = wantsQr ? 88 : 52;
  const bottomPad = theme === 'subai' ? 58 : theme === 'sujian' ? 52 : 46;

  const contentH = headerH + quoteBlockH + gapQuoteToNote + noteBlockH + gapToSource + sourceH + gapSourceToFoot + footH + bottomPad;
  const minH = 720;
  const H = Math.max(minH, Math.ceil(contentH));
  const DPR = canvasScale(W, H);
  const qr = wantsQr ? layoutQr(shareUrl, DPR) : null;
  const extraSpace = Math.max(0, H - contentH);
  const bodyTopShift = theme === 'songyan' ? Math.round(extraSpace * 0.56) : Math.round(extraSpace * 0.36);

  const canvas = document.createElement('canvas');
  canvas.width = Math.round(W * DPR);
  canvas.height = Math.floor(H * DPR);
  const ctx = canvas.getContext('2d');
  ctx.scale(DPR, DPR);
  ctx.textBaseline = 'top';

  const coverPaperRgb = resolveRgb(paper, [53, 92, 109]);
  const coverPaperHex = rgbToHex(coverPaperRgb);
  const coverInkHex = resolveColor(ink, '#f8f5ec');
  const coverAccentHex = rgbToHex(pickReadableAccent(paper, ink));

  let palette;
  if (theme === 'sujian') {
    palette = {
      ink: '#24201C', ink2: '#6B6257', ink3: '#756B5F',
      accent: '#B53827', rule: '#DDD5C7', qrFg: '#28221C', qrBg: 'rgba(255,255,255,0.68)', qrBorder: 'rgba(168,152,128,0.28)',
    };
  } else if (theme === 'tongjing') {
    palette = {
      ink: '#EFECE3', ink2: '#A8B7B2', ink3: '#8C9E98',
      accent: '#D8BE78', rule: 'rgba(216, 190, 120, 0.22)', qrFg: '#162322', qrBg: '#EAE2CE', qrBorder: 'rgba(216, 190, 120, 0.55)',
    };
  } else if (theme === 'benjuan') {
    palette = {
      ink: '#21201E', ink2: '#64625D', ink3: '#716E68',
      accent: coverAccentHex, rule: '#E4E0D8', qrFg: coverAccentHex, qrBg: 'rgba(255,255,255,0.85)', qrBorder: 'rgba(0,0,0,0.06)',
    };
  } else if (theme === 'wusi') {
    palette = {
      ink: '#2B241D', ink2: '#6C5E4E', ink3: '#756550',
      accent: '#9A5430', rule: 'rgba(154, 118, 82, 0.28)', qrFg: '#35291E', qrBg: 'rgba(255,252,245,0.72)', qrBorder: 'rgba(154,118,82,0.25)',
    };
  } else if (theme === 'songyan') {
    palette = {
      ink: '#1F2927', ink2: '#566764', ink3: '#5A6A67',
      accent: '#2D6B5F', rule: 'rgba(45, 107, 95, 0.20)', qrFg: '#224740', qrBg: 'rgba(255,255,255,0.68)', qrBorder: 'rgba(45,107,95,0.16)',
    };
  } else {
    palette = {
      ink: '#1C1D1F', ink2: '#66696E', ink3: '#6D7178',
      accent: '#B53827', rule: '#E5E7EB', qrFg: '#222428', qrBg: '#FFFFFF', qrBorder: '#ECEEEF',
    };
  }

  // ---- 各版专属背景绘制 ----
  if (theme === 'sujian') {
    const bgGrad = ctx.createLinearGradient(0, 0, 0, H);
    bgGrad.addColorStop(0, '#FBF8F2');
    bgGrad.addColorStop(1, '#F6F1E7');
    ctx.fillStyle = bgGrad;
    ctx.fillRect(0, 0, W, H);
    drawPaperTexture(ctx, W, H, { grainAlpha: 0.032, fiberColor: 'rgba(135, 118, 92, 0.055)', laid: true, seed: 101 });

    const m = 24;
    ctx.strokeStyle = 'rgba(168, 152, 128, 0.42)';
    ctx.lineWidth = 1;
    ctx.strokeRect(m + 0.5, m + 0.5, W - m * 2 - 1, H - m * 2 - 1);
    ctx.strokeStyle = 'rgba(168, 152, 128, 0.22)';
    ctx.lineWidth = 0.6;
    ctx.strokeRect(m + 4.5, m + 4.5, W - (m + 4) * 2 - 1, H - (m + 4) * 2 - 1);

    ctx.fillStyle = palette.accent;
    ctx.fillRect(padX, 60, 3, 22);
    if (showDate && dateStr) {
      ctx.font = `400 12px ${fonts.serif}`;
      ctx.fillStyle = palette.ink3;
      ctx.textAlign = 'right';
      ctx.fillText(dateStr, W - padX, 65);
      ctx.textAlign = 'left';
    }
  } else if (theme === 'tongjing') {
    const bgGrad = ctx.createLinearGradient(0, 0, W, H);
    bgGrad.addColorStop(0, '#1B2A28');
    bgGrad.addColorStop(0.55, '#162322');
    bgGrad.addColorStop(1, '#121C1B');
    ctx.fillStyle = bgGrad;
    ctx.fillRect(0, 0, W, H);

    const lamp1 = ctx.createRadialGradient(W * 0.86, 68, 10, W * 0.82, 95, 420);
    lamp1.addColorStop(0, 'rgba(228, 198, 124, 0.18)');
    lamp1.addColorStop(0.42, 'rgba(205, 170, 96, 0.07)');
    lamp1.addColorStop(1, 'rgba(205, 170, 96, 0)');
    ctx.fillStyle = lamp1;
    ctx.fillRect(0, 0, W, H);

    const lamp2 = ctx.createRadialGradient(W * 0.14, H * 0.85, 10, W * 0.14, H * 0.85, 340);
    lamp2.addColorStop(0, 'rgba(84, 136, 128, 0.09)');
    lamp2.addColorStop(1, 'rgba(84, 136, 128, 0)');
    ctx.fillStyle = lamp2;
    ctx.fillRect(0, 0, W, H);

    drawPaperTexture(ctx, W, H, { grainAlpha: 0.025, fiberColor: 'rgba(235, 220, 180, 0.024)', laid: false, seed: 202 });

    const m = 24;
    const frameGrad = ctx.createLinearGradient(W - m, m, m, H - m);
    frameGrad.addColorStop(0, 'rgba(222, 196, 130, 0.44)');
    frameGrad.addColorStop(0.5, 'rgba(216, 190, 120, 0.16)');
    frameGrad.addColorStop(1, 'rgba(216, 190, 120, 0.24)');
    ctx.strokeStyle = frameGrad;
    ctx.lineWidth = 0.85;
    ctx.strokeRect(m + 0.5, m + 0.5, W - m * 2 - 1, H - m * 2 - 1);

    ctx.strokeStyle = 'rgba(222, 196, 130, 0.68)';
    ctx.lineWidth = 1.25;
    const cLen = 10;
    for (const [cx, cy, dx, dy] of [[m, m, 1, 1], [W - m, m, -1, 1], [m, H - m, 1, -1], [W - m, H - m, -1, -1]]) {
      ctx.beginPath();
      ctx.moveTo(cx + dx * cLen, cy);
      ctx.lineTo(cx, cy);
      ctx.lineTo(cx, cy + dy * cLen);
      ctx.stroke();
    }

    ctx.fillStyle = palette.accent;
    ctx.beginPath();
    ctx.arc(padX + 3, 68, 2.8, 0, Math.PI * 2);
    ctx.fill();
    ctx.strokeStyle = 'rgba(216, 190, 120, 0.42)';
    ctx.lineWidth = 0.8;
    ctx.beginPath();
    ctx.moveTo(padX + 14, 68);
    ctx.lineTo(padX + 46, 68);
    ctx.stroke();

    if (showDate && dateStr) {
      ctx.font = `400 12px ${fonts.serif}`;
      ctx.fillStyle = palette.ink3;
      ctx.textAlign = 'right';
      ctx.fillText(dateStr, W - padX, 62);
      ctx.textAlign = 'left';
    }
  } else if (theme === 'benjuan') {
    ctx.fillStyle = '#FCFBF7';
    ctx.fillRect(0, 0, W, H);
    drawPaperTexture(ctx, W, H, { grainAlpha: 0.02, fiberColor: 'rgba(120, 110, 95, 0.03)', laid: false, seed: 303 });

    const bandH = 148;
    ctx.fillStyle = coverPaperHex;
    ctx.fillRect(0, 0, W, bandH);

    const spine = ctx.createLinearGradient(0, 0, 26, 0);
    spine.addColorStop(0, 'rgba(0,0,0,0.14)');
    spine.addColorStop(0.55, 'rgba(255,255,255,0.06)');
    spine.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.fillStyle = spine;
    ctx.fillRect(0, 0, 26, bandH);

    const coverImg = await loadCoverImage(coverUrl);
    if (coverImg) {
      ctx.save();
      ctx.beginPath();
      ctx.rect(0, 0, W, bandH);
      ctx.clip();
      ctx.globalAlpha = 0.9;
      const drawW = 192;
      const drawH = 269;
      ctx.drawImage(coverImg, W - drawW, bandH - drawH + 8, drawW, drawH);
      const fadeStart = W - drawW - 24;
      const fade = ctx.createLinearGradient(fadeStart, 0, W - drawW + 108, 0);
      fade.addColorStop(0, coverPaperHex);
      fade.addColorStop(0.28, coverPaperHex);
      fade.addColorStop(1, rgbToAlpha(coverPaperRgb, 0));
      ctx.fillStyle = fade;
      ctx.fillRect(fadeStart, 0, 134, bandH);
      ctx.restore();
    } else {
      drawWorkBandPattern(ctx, W, bandH, coverInkHex);
    }

    ctx.fillStyle = 'rgba(0,0,0,0.08)';
    ctx.fillRect(0, bandH, W, 1);

    ctx.fillStyle = coverInkHex;
    ctx.font = `600 26px ${fonts.serif}`;
    const maxTitleW = W - padX - 180;
    ctx.fillText(fitLine(ctx, bookTitle, maxTitleW), padX, 49);
    ctx.globalAlpha = 0.78;
    ctx.font = `400 13px ${fonts.sans}`;
    const metaTail = showDate && dateStr ? (author ? `  ·  ${dateStr}` : dateStr) : '';
    ctx.fillText(fitLine(ctx, author, maxTitleW - ctx.measureText(metaTail).width) + metaTail, padX, 89);
    ctx.globalAlpha = 1;
  } else if (theme === 'wusi') {
    const bgGrad = ctx.createLinearGradient(0, 0, 0, H);
    bgGrad.addColorStop(0, '#F7F2E7');
    bgGrad.addColorStop(1, '#F2EBDC');
    ctx.fillStyle = bgGrad;
    ctx.fillRect(0, 0, W, H);
    drawPaperTexture(ctx, W, H, { grainAlpha: 0.036, fiberColor: 'rgba(130, 102, 70, 0.055)', laid: true, seed: 404 });

    ctx.strokeStyle = 'rgba(154, 84, 48, 0.50)';
    ctx.lineWidth = 1.4;
    ctx.beginPath();
    ctx.moveTo(padX - 16, 46);
    ctx.lineTo(W - padX + 16, 46);
    ctx.stroke();
    ctx.strokeStyle = 'rgba(154, 84, 48, 0.22)';
    ctx.lineWidth = 0.6;
    ctx.beginPath();
    ctx.moveTo(padX - 16, 49.5);
    ctx.lineTo(W - padX + 16, 49.5);
    ctx.stroke();

    ctx.strokeStyle = 'rgba(154, 110, 72, 0.18)';
    ctx.lineWidth = 0.75;
    ctx.beginPath();
    ctx.moveTo(padX - 16, 46);
    ctx.lineTo(padX - 16, H - 44);
    ctx.moveTo(W - padX + 16, 46);
    ctx.lineTo(W - padX + 16, H - 44);
    ctx.stroke();

    ctx.fillStyle = palette.accent;
    ctx.fillRect(padX - 2, 66, 14, 2);
    if (showDate && dateStr) {
      ctx.font = `400 12px ${fonts.serif}`;
      ctx.fillStyle = palette.ink3;
      ctx.textAlign = 'right';
      ctx.fillText(dateStr, W - padX + 2, 61);
      ctx.textAlign = 'left';
    }
  } else if (theme === 'songyan') {
    const bgGrad = ctx.createLinearGradient(0, 0, W, H);
    bgGrad.addColorStop(0, '#F1F4F2');
    bgGrad.addColorStop(0.55, '#E9EEEC');
    bgGrad.addColorStop(1, '#E1E9E6');
    ctx.fillStyle = bgGrad;
    ctx.fillRect(0, 0, W, H);
    drawWindowLight(ctx, W, H);
    drawPaperTexture(ctx, W, H, { grainAlpha: 0.022, fiberColor: 'rgba(65, 92, 86, 0.032)', laid: false, seed: 505 });

    ctx.fillStyle = palette.accent;
    ctx.fillRect(padX, 56, 18, 2);
    if (showDate && dateStr) {
      ctx.font = `400 12px ${fonts.sans}`;
      ctx.fillStyle = palette.ink3;
      ctx.fillText(dateStr, padX, 68);
    }
  } else {
    ctx.fillStyle = '#E8EAED';
    ctx.fillRect(0, 0, W, H);
    drawPaperTexture(ctx, W, H, { grainAlpha: 0.014, fiberColor: 'rgba(80, 90, 100, 0.018)', laid: false, seed: 606 });

    const m = 26;
    ctx.save();
    ctx.shadowColor = 'rgba(20, 28, 38, 0.09)';
    ctx.shadowBlur = 24;
    ctx.shadowOffsetY = 8;
    ctx.fillStyle = '#FFFFFF';
    ctx.fillRect(m, m, W - m * 2, H - m * 2);
    ctx.restore();
    ctx.strokeStyle = 'rgba(0, 0, 0, 0.045)';
    ctx.lineWidth = 0.75;
    ctx.strokeRect(m + 0.5, m + 0.5, W - m * 2 - 1, H - m * 2 - 1);

    drawOpenQuoteMark(ctx, padX, 74, '#D9DCE0');
    if (showDate && dateStr) {
      ctx.font = `400 12px ${fonts.sans}`;
      ctx.fillStyle = palette.ink3;
      ctx.textAlign = 'right';
      ctx.fillText(dateStr, W - padX, 76);
      ctx.textAlign = 'left';
    }
  }

  // ---- 正文 ----
  let y = headerH + bodyTopShift;
  if (theme === 'wusi') {
    ctx.save();
    ctx.strokeStyle = 'rgba(154, 112, 72, 0.22)';
    ctx.lineWidth = 0.75;
    const cellPad = Math.round((lineH - fontSize) / 2);
    const firstRuleY = y - cellPad;
    ctx.beginPath();
    ctx.moveTo(padX - 6, firstRuleY);
    ctx.lineTo(W - padX + 6, firstRuleY);
    ctx.stroke();
    let gy = y;
    for (let pi = 0; pi < quoteParas.length; pi++) {
      for (let li = 0; li < quoteParas[pi].length; li++) {
        const lineBottom = gy + fontSize + cellPad;
        ctx.beginPath();
        ctx.moveTo(padX - 6, lineBottom);
        ctx.lineTo(W - padX + 6, lineBottom);
        ctx.stroke();
        gy += lineH;
      }
      if (pi < quoteParas.length - 1) gy += paraGap;
    }
    ctx.restore();
  }

  ctx.font = `400 ${fontSize}px ${mainFace}`;
  ctx.fillStyle = palette.ink;
  for (let pi = 0; pi < quoteParas.length; pi++) {
    for (const line of quoteParas[pi]) {
      ctx.fillText(line, padX, y);
      y += lineH;
    }
    if (pi < quoteParas.length - 1) y += paraGap;
  }

  // ---- 想法 / 笔记 ----
  if (activeNote) {
    y += gapQuoteToNote;
    const noteStartY = y;
    ctx.font = `400 ${noteSize}px ${fonts.sans}`;
    ctx.fillStyle = palette.ink2;
    for (let pi = 0; pi < noteParas.length; pi++) {
      for (const line of noteParas[pi]) {
        ctx.fillText(line, padX + 16, y);
        y += noteLineH;
      }
      if (pi < noteParas.length - 1) y += 10;
    }
    const noteEndY = y - (noteLineH - noteSize) + 2;
    ctx.fillStyle = palette.accent;
    ctx.globalAlpha = theme === 'tongjing' ? 0.78 : 0.68;
    ctx.fillRect(padX, noteStartY + 2, 2.5, Math.max(16, noteEndY - noteStartY - 4));
    ctx.globalAlpha = 1;
  }

  // ---- 出处 ----
  y += gapToSource;
  ctx.fillStyle = palette.ink2;
  ctx.font = `400 15px ${fonts.serif}`;
  for (const line of sourceLines) {
    ctx.fillText(line, padX, y);
    y += 25;
  }
  ctx.fillStyle = palette.ink3;
  ctx.font = `400 13px ${fonts.sans}`;
  for (const line of authorLines) {
    ctx.fillText(line, padX + 24, y);
    y += 21;
  }

  // ---- 底部落款与二维码 ----
  const footTop = H - bottomPad - footH;
  ctx.strokeStyle = palette.rule;
  ctx.lineWidth = 0.75;
  ctx.beginPath();
  ctx.moveTo(padX, footTop);
  ctx.lineTo(W - padX, footTop);
  ctx.stroke();

  if (qr) drawQrCode(ctx, qr, W - padX, footTop + 15, DPR, palette.qrFg, palette.qrBg, palette.qrBorder);

  const footMidY = footTop + 18;
  ctx.fillStyle = palette.ink;
  ctx.font = `600 17px ${fonts.serif}`;
  const brandY = footMidY + (qr ? 9 : 2);
  ctx.fillText('灯', padX, brandY);
  const w1 = ctx.measureText('灯').width;
  ctx.fillText('下', padX + w1 + 2.5, brandY);
  const brandTotalW = w1 + 2.5 + ctx.measureText('下').width;

  ctx.fillStyle = palette.accent;
  ctx.beginPath();
  ctx.arc(padX + brandTotalW + 8, brandY + 9.5, 2.5, 0, Math.PI * 2);
  ctx.fill();

  ctx.fillStyle = palette.ink3;
  ctx.font = `400 11.5px ${fonts.sans}`;
  ctx.fillText(qr ? 'dengxia.ai · 扫码读原文' : '灯下读书', padX, brandY + 27);

  return { canvas, quoteCut, noteCut };
}

export function canvasToBlob(canvas, type = 'image/png', quality) {
  return new Promise((resolve, reject) => {
    // 有的手机浏览器 toBlob 不回音，等 4 秒就改走 data URL。
    const timer = setTimeout(() => {
      try {
        const [head, body] = canvas.toDataURL(type, quality).split(',');
        resolve(new Blob([Uint8Array.from(atob(body), (c) => c.charCodeAt(0))], { type: /:(.*?);/.exec(head)[1] }));
      } catch (err) { reject(err); }
    }, 4000);
    canvas.toBlob((blob) => {
      clearTimeout(timer);
      if (blob) resolve(blob);
      else reject(new Error('图片生成失败'));
    }, type, quality);
  });
}
