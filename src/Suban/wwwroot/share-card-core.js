// 分享卡片核心纯函数：六版主题定义、OKLCH 色值转换、中文避头尾折行、公开链接构造与偏好规范。
// 零 DOM 依赖，便于 Node 单元测试与浏览器打包共用。

export const THEMES = [
  { id: 'sujian', name: '素笺', note: '朱批宣纸', swatch: '#FAF7F0', accent: '#B53827', dark: false },
  { id: 'tongjing', name: '铜镜', note: '夜案暗金', swatch: '#172322', accent: '#D8BE78', dark: true },
  { id: 'benjuan', name: '本卷', note: '随书设色', swatch: '#355C6D', accent: '#FCFBF7', dark: false, dynamic: true },
  { id: 'wusi', name: '乌丝', note: '浅格书笺', swatch: '#F5EFE3', accent: '#9A5430', dark: false },
  { id: 'songyan', name: '松烟', note: '窗影淡墨', swatch: '#EAF0ED', accent: '#2D6B5F', dark: false },
  { id: 'subai', name: '素白', note: '极简画廊', swatch: '#FFFFFF', accent: '#222428', dark: false },
];

const THEME_IDS = new Set(THEMES.map((t) => t.id));
const NO_START = new Set([...'，。、；：！？）》」』】〉〕％‰…—·.,;:!?)]}\u201d\u2019']);
const NO_END = new Set([...'（《「『【〈〔([{\u201c\u2018']);

/** 解析 CSS Color 4 oklch(...) 字符串。 */
export function parseOklch(str) {
  const m = /oklch\(\s*([\d.]+)(%?)\s+([\d.]+)\s+([\d.]+)(?:\s*\/\s*([\d.]+)(%?))?\s*\)/i.exec(str || '');
  if (!m) return null;
  let L = parseFloat(m[1]);
  if (m[2] === '%') L /= 100;
  const C = parseFloat(m[3]);
  const h = parseFloat(m[4]);
  let a = m[5] !== undefined ? parseFloat(m[5]) : 1;
  if (m[6] === '%') a /= 100;
  return { L, C, h, a };
}

/** 精确将 OKLCH 转为 sRGB [r, g, b]（0–255），兼容所有版本 Safari Canvas 2D。 */
export function oklchToRgb(L, C, h) {
  const rad = (h * Math.PI) / 180;
  const a = C * Math.cos(rad);
  const b = C * Math.sin(rad);
  const l_ = L + 0.3963377774 * a + 0.2158037573 * b;
  const m_ = L - 0.1055613458 * a - 0.0638541728 * b;
  const s_ = L - 0.0894841775 * a - 1.2914855480 * b;
  const l = l_ * l_ * l_;
  const m = m_ * m_ * m_;
  const s = s_ * s_ * s_;
  const linR = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
  const linG = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
  const linB = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
  const enc = (v) => {
    const c = Math.max(0, Math.min(1, v));
    return Math.round((c <= 0.0031308 ? 12.92 * c : 1.055 * Math.pow(c, 1 / 2.4) - 0.055) * 255);
  };
  return [enc(linR), enc(linG), enc(linB)];
}

export function rgbToHex([r, g, b]) {
  return '#' + [r, g, b].map((x) => Math.max(0, Math.min(255, Math.round(x))).toString(16).padStart(2, '0')).join('');
}

export function rgbToAlpha([r, g, b], alpha) {
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

export function resolveRgb(str, fallback = [47, 69, 80]) {
  const p = parseOklch(str);
  if (!p) return fallback;
  return oklchToRgb(p.L, p.C, p.h);
}

export function resolveColor(str, fallback = '#2f4550') {
  const p = parseOklch(str);
  if (!p) return str || fallback;
  return rgbToHex(oklchToRgb(p.L, p.C, p.h));
}

/** 从书籍封面配色里挑出一个在白纸上对比度 >= 4.5:1 的高可读强调色与二维码前景色。 */
export function pickReadableAccent(paperStr, inkStr) {
  const p = parseOklch(paperStr);
  const k = parseOklch(inkStr);
  if (p && p.L <= 0.52) return oklchToRgb(Math.min(p.L, 0.44), Math.min(p.C, 0.14), p.h);
  if (k && k.L <= 0.52) return oklchToRgb(Math.min(k.L, 0.40), Math.min(k.C, 0.14), k.h);
  if (p) return oklchToRgb(0.40, Math.max(0.05, Math.min(p.C, 0.12)), p.h);
  return [46, 72, 82];
}

/** 切成折行时不能拆开的单位：异体选择符与组合符跟着前一个字，西文单词和数字整个走。 */
function unitsOf(text) {
  return text.match(/[A-Za-z0-9\u00c0-\u024f]+(?:['\u2019-][A-Za-z0-9\u00c0-\u024f]+)*|.[\p{M}\u200d]*/gsu) ?? [];
}

/**
 * 中文段落折行：不拆扩展区汉字，遵守行首与行尾禁则。
 * 行末只让一个标点悬出去；连着几个（如「。』」）时把前面的字一起带到下一行，不让标点越过版框。
 */
export function wrapParagraphs(text, maxWidth, measureText) {
  const out = [];
  for (const para of String(text ?? '').split(/\r\n?|\n/)) {
    if (!para.trim()) continue;
    // 比一行还宽的单词只好拆开。
    const units = unitsOf(para.trim()).flatMap((u) => (u.length > 1 && measureText(u) > maxWidth ? [...u] : [u]));
    const lines = [];
    let start = 0;
    while (start < units.length) {
      let end = start;
      let line = '';
      while (end < units.length && (end === start || measureText(line + units[end]) <= maxWidth)) line += units[end++];
      if (end < units.length && NO_START.has(units[end]) && !NO_START.has(units[end + 1])) {
        end++;
      } else if (end < units.length) {
        let cut = end;
        while (cut > start && (NO_START.has(units[cut]) || NO_END.has(units[cut - 1]))) cut--;
        if (cut > start) end = cut;
      }
      lines.push(units.slice(start, end).join('').trimEnd());
      start = end;
      while (start < units.length && !units[start].trim()) start++;
    }
    out.push(lines);
  }
  return out;
}

/** 超过上限就截断并补省略号。按码点数，不拆扩展区汉字。 */
export function clip(text, max) {
  const runes = [...String(text ?? '').trim()];
  return runes.length > max
    ? { text: `${runes.slice(0, max).join('').trimEnd()}……`, cut: true }
    : { text: runes.join(''), cut: false };
}

/** 平常 2 倍出图。段落极多时降低倍率，不超过 iOS Safari 的画布上限（面积 16777216、单边 16384），免得出白图。 */
export function canvasScale(width, height) {
  return Math.min(2, Math.sqrt(16_777_216 / (width * height)) * 0.999, 16_384 / height);
}

/** 构造公开古籍的二维码直达地址；非公开书（仅分组、暂停中）与读者书稿（/w/）一律返回空串。 */
export function buildShareUrl({ isPublic, origin, sharePath, parts }) {
  if (!isPublic || !sharePath || !origin) return '';
  const path = String(sharePath).split('#')[0].trim();
  if (!path.startsWith('/') || path.startsWith('/w/')) return '';
  const base = `${String(origin).replace(/\/$/, '')}${path}`;
  if (!Array.isArray(parts) || parts.length === 0) return base;
  const starts = parts.map((p) => p?.[0]).filter(Number.isSafeInteger);
  const ends = parts.map((p) => p?.[1]).filter(Number.isSafeInteger);
  if (!starts.length || !ends.length) return base;
  const from = Math.min(...starts);
  const to = Math.max(...ends);
  return from >= 0 && to > from ? `${base}#w${from}-${to}` : base;
}

export function formatCardDate(date = new Date()) {
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}·${m}·${d}`;
}

export function sanitizeFilename(bookTitle, dateStr) {
  const cleanBook = String(bookTitle || '')
    .replace(/[\\/:*?"<>|\s]+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^-|-$/g, '') || '书摘';
  const cleanDate = String(dateStr || '').replace(/[^\d]+/g, '-').replace(/^-|-$/g, '');
  return cleanDate ? `灯下-${cleanBook}-${cleanDate}.png` : `灯下-${cleanBook}.png`;
}

export function normalizeSharePrefs(raw) {
  const p = raw && typeof raw === 'object' ? raw : {};
  return {
    theme: THEME_IDS.has(p.theme) ? p.theme : 'sujian',
    font: p.font === 'kaiti' ? 'kaiti' : 'serif',
    size: p.size === 'lg' ? 'lg' : 'md',
    showDate: p.showDate !== false,
    showQr: p.showQr !== false,
  };
}
