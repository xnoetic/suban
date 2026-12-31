// 对照阅读排版引擎核心纯函数（零 DOM 依赖，供 parallel.js 与单元测试共用）。

export const PARALLEL_MOBILE_MODES = Object.freeze(['para', 'peek', 'sentence']);

const PROFILES = new Set(['classical-modern', 'en-zh', 'equal']);
const MOBILE_SET = new Set(PARALLEL_MOBILE_MODES);

// 英文常见缩写，句末点号不视作断句
const EN_ABBREVS = new Set([
  'mr', 'mrs', 'ms', 'dr', 'prof', 'sr', 'jr', 'st', 'vs', 'etc', 'fig', 'no', 'vol', 'ch', 'pp', 'ed', 'trans',
  'jan', 'feb', 'mar', 'apr', 'jun', 'jul', 'aug', 'sep', 'sept', 'oct', 'nov', 'dec',
  'e.g', 'i.e', 'a.m', 'p.m', 'u.s', 'u.k',
]);

export function normalizeMobileMode(mode) {
  return MOBILE_SET.has(mode) ? mode : 'para';
}

/** 决定首次进页时是否默认开启对照阅读：外文书（defaultOn）遵循 parallelForeign（默认开），其余书遵循 parallel（默认关）。 */
export function shouldDefaultParallel(parallelMeta, prefs, urlView) {
  if (prefs?.pure) return false;
  if (urlView === 'parallel') return true;
  if (urlView === 'single') return false;
  if (parallelMeta?.defaultOn) return prefs?.parallelForeign !== false;
  return Boolean(prefs?.parallel);
}

/** 按卷题中点「・」拆分部名与章名，供双语篇题排布使用。 */
export function splitParallelTitle(title) {
  if (typeof title !== 'string') return { parent: null, name: '' };
  const clean = title.trim();
  const sep = clean.indexOf('・');
  if (sep <= 0 || sep >= clean.length - 1) return { parent: null, name: clean };
  return { parent: clean.slice(0, sep).trim(), name: clean.slice(sep + 1).trim() };
}

export function normalizeProfile(profile, sourceKind, targetLang) {
  if (PROFILES.has(profile)) return profile;
  const targetIsZh = typeof targetLang === 'string' && targetLang.toLowerCase().startsWith('zh');
  if (sourceKind === 'en' || !targetIsZh) return 'en-zh';
  return sourceKind === 'classical' ? 'classical-modern' : 'equal';
}

/** 根据语对与是否左右互换返回桌面双栏光学列宽比（单位 fr）。 */
export function columnRatios(profile, swapped = false) {
  const base = profile === 'classical-modern'
    ? { left: 44, right: 56 }
    : profile === 'en-zh'
      ? { left: 53, right: 47 }
      : { left: 50, right: 50 };
  return swapped ? { left: base.right, right: base.left } : base;
}

/** 移除译文里用于手工显式分句的「||」分隔符，供整段展示与复制使用。 */
export function stripExplicitBreaks(text) {
  if (typeof text !== 'string') return '';
  return text.replace(/\s*\|\|\s*/g, (m, offset, str) => {
    const before = str[offset - 1] || '';
    const after = str[offset + m.length] || '';
    // 两侧均为拉丁/数字字符时补单个空格，避免粘连英文单词
    return /[A-Za-z0-9.,!?;:'"”’)\]]/.test(before) && /[A-Za-z0-9("'“‘]/.test(after) ? ' ' : '';
  });
}

function isLatinLang(lang, text) {
  if (typeof lang === 'string' && lang.length > 0) {
    if (lang.toLowerCase().startsWith('zh')) return false;
    if (/^(en|fr|de|es|la|it|pt)\b/i.test(lang)) return true;
  }
  let latin = 0;
  let cjk = 0;
  for (const ch of text) {
    const cp = ch.codePointAt(0);
    if ((cp >= 65 && cp <= 90) || (cp >= 97 && cp <= 122)) latin++;
    else if (cp >= 0x4E00 && cp <= 0x9FFF) cjk++;
  }
  return latin > cjk;
}

function isEnAbbrevEnding(chars, dotIndex) {
  let start = dotIndex - 1;
  while (start >= 0 && /[A-Za-z.]/.test(chars[start])) start--;
  const raw = chars.slice(start + 1, dotIndex).join('');
  if (!raw) return false;
  // 单字母缩写须为独立大写字母（如 J. Smith），避免误伤 wish'd. 等带撇号词尾
  if (raw.length === 1) {
    const before = start >= 0 ? chars[start] : '';
    return /[A-Z]/.test(raw) && (!before || /[\s(["“‘]/.test(before));
  }
  return EN_ABBREVS.has(raw.toLowerCase());
}

/**
 * 确定性分句器，返回每句的文本与精确 Unicode 码点区间 [startRune, endRune)。
 * 中文按「。！？（可选；）」加后随闭引号断句；英文按「.!?」加后随闭引号与空白断句并避开缩写和小数。
 */
export function splitSentences(text, lang = 'zh-Hans', { includeSemicolon = true } = {}) {
  if (typeof text !== 'string' || text.length === 0) return [];
  const chars = [...text];
  const n = chars.length;
  const latin = isLatinLang(lang, text);
  const out = [];
  let start = 0;

  const pushSlice = (end) => {
    let s = start;
    let e = end;
    while (s < e && /\s/.test(chars[s])) s++;
    while (e > s && /\s/.test(chars[e - 1])) e--;
    if (e > s) out.push({ text: chars.slice(s, e).join(''), startRune: s, endRune: e });
  };

  const closing = new Set(['”', '’', '」', '』', '）', '"', '\'', ')', ']']);

  if (!latin) {
    const stops = includeSemicolon ? new Set(['。', '！', '？', '；']) : new Set(['。', '！', '？']);
    for (let i = 0; i < n; i++) {
      if (!stops.has(chars[i])) continue;
      let j = i + 1;
      while (j < n && (stops.has(chars[j]) || closing.has(chars[j]))) j++;
      pushSlice(j);
      start = j;
      i = j - 1;
    }
  } else {
    const stops = new Set(['.', '!', '?']);
    for (let i = 0; i < n; i++) {
      const ch = chars[i];
      if (!stops.has(ch)) continue;
      if (ch === '.') {
        // 省略号 ... 或小数 3.14 或英文缩写
        if (i + 1 < n && chars[i + 1] === '.') continue;
        if (i > 0 && i + 1 < n && /\d/.test(chars[i - 1]) && /\d/.test(chars[i + 1])) continue;
        if (isEnAbbrevEnding(chars, i)) continue;
      }
      let j = i + 1;
      while (j < n && (stops.has(chars[j]) || closing.has(chars[j]))) j++;
      // 句末须为空白或文本结尾
      if (j < n && !/\s/.test(chars[j])) continue;
      pushSlice(j);
      start = j;
      i = j - 1;
    }
  }

  if (start < n) pushSlice(n);
  return out;
}

/**
 * 将一段原文与一段译文配成句级对应；
 * 1) 若译文含显式「||」分隔且与原文句数一致（先含分号、再纯句末标点），按显式切分配对；
 * 2) 若双边自动分句数量相同且 ≥ 2（先含分号以利骈句古文，再试纯句末标点以利中英对译），自动 1:1 句级配对；
 * 3) 否则平稳退化为整段单对（不会错位）。
 */
export function alignSentencePairs(sourceText, sourceLang, targetText, targetLang, rowPrefix) {
  const srcClean = typeof sourceText === 'string' ? sourceText : '';
  const dstRaw = typeof targetText === 'string' ? targetText : '';
  const srcWithSemi = splitSentences(srcClean, sourceLang, { includeSemicolon: true });
  const srcNoSemi = splitSentences(srcClean, sourceLang, { includeSemicolon: false });

  if (dstRaw.includes('||')) {
    const explicit = dstRaw.split('||').map((p) => p.trim()).filter(Boolean);
    const matchedSrc = explicit.length >= 2 && explicit.length === srcWithSemi.length
      ? srcWithSemi
      : (explicit.length >= 2 && explicit.length === srcNoSemi.length ? srcNoSemi : null);
    if (matchedSrc) {
      return {
        sentenceAligned: true,
        pairs: matchedSrc.map((s, idx) => ({
          sid: `${rowPrefix}-s${idx + 1}`,
          srcStart: s.startRune,
          srcEnd: s.endRune,
          srcText: s.text,
          dstText: explicit[idx],
        })),
      };
    }
  }

  const dstClean = stripExplicitBreaks(dstRaw);
  const dstWithSemi = splitSentences(dstClean, targetLang, { includeSemicolon: true });
  if (srcWithSemi.length >= 2 && srcWithSemi.length === dstWithSemi.length) {
    return {
      sentenceAligned: true,
      pairs: srcWithSemi.map((s, idx) => ({
        sid: `${rowPrefix}-s${idx + 1}`,
        srcStart: s.startRune,
        srcEnd: s.endRune,
        srcText: s.text,
        dstText: dstWithSemi[idx].text,
      })),
    };
  }

  const dstNoSemi = splitSentences(dstClean, targetLang, { includeSemicolon: false });
  if (srcNoSemi.length >= 2 && srcNoSemi.length === dstNoSemi.length) {
    return {
      sentenceAligned: true,
      pairs: srcNoSemi.map((s, idx) => ({
        sid: `${rowPrefix}-s${idx + 1}`,
        srcStart: s.startRune,
        srcEnd: s.endRune,
        srcText: s.text,
        dstText: dstNoSemi[idx].text,
      })),
    };
  }

  const totalRunes = [...srcClean].length;
  return {
    sentenceAligned: false,
    pairs: [
      {
        sid: `${rowPrefix}-p`,
        srcStart: 0,
        srcEnd: totalRunes,
        srcText: srcClean.trim(),
        dstText: dstClean.trim(),
      },
    ],
  };
}
