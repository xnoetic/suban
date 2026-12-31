// 阅读页版式偏好核心（纯函数模块，供 reader-prefs.js 与单元测试共用）。
export const PREFS_KEY = 'dengxia:reader-prefs';

export const DEFAULT_PREFS = Object.freeze({
  flow: 'auto', // 没选过：触屏左右翻页，电脑上下滚动。只记在这台设备上，不同步
  size: 3,
  leading: 'normal',
  measure: 'normal',
  indent: 'gap',
  noteMode: 'popup',
  noteFont: 'kaiti',
  palette: 'five',
  paper: 'plain',
  pure: false,
  others: true,
  parallel: false,
  parallelForeign: true, // 外文原典带显式中文对照轨时默认双语对照，与中文古籍的 parallel 独立记忆
  parallelSwap: false,
  parallelMask: false,
  parallelMobile: 'para',
  hiddenLayers: Object.freeze({}),
});

const FLOWS = new Set(['auto', 'page', 'scroll']);
const LEADINGS = new Set(['tight', 'normal', 'loose']);
const MEASURES = new Set(['narrow', 'normal', 'wide']);
const INDENTS = new Set(['gap', 'indent']);
const NOTE_MODES = new Set(['popup', 'long', 'inline', 'margin']);
const NOTE_FONTS = new Set(['kaiti', 'serif']);
const PALETTES = new Set(['five', 'mono']);
const PAPERS = new Set(['plain', 'grain']);
const PARALLEL_MOBILE = new Set(['para', 'peek', 'sentence']);

export function normalizePrefs(raw) {
  const src = raw && typeof raw === 'object' ? raw : {};
  const size = Number.isInteger(src.size) && src.size >= 1 && src.size <= 5 ? src.size : DEFAULT_PREFS.size;
  const hiddenLayers = {};
  if (src.hiddenLayers && typeof src.hiddenLayers === 'object' && !Array.isArray(src.hiddenLayers)) {
    for (const [k, v] of Object.entries(src.hiddenLayers)) {
      if (typeof k !== 'string' || !Array.isArray(v)) continue;
      const list = [...new Set(v.filter((x) => typeof x === 'string' && x.length > 0))];
      if (list.length) hiddenLayers[k] = list;
    }
  }
  return {
    flow: FLOWS.has(src.flow) ? src.flow : DEFAULT_PREFS.flow,
    size,
    leading: LEADINGS.has(src.leading) ? src.leading : DEFAULT_PREFS.leading,
    measure: MEASURES.has(src.measure) ? src.measure : DEFAULT_PREFS.measure,
    indent: INDENTS.has(src.indent) ? src.indent : DEFAULT_PREFS.indent,
    noteMode: NOTE_MODES.has(src.noteMode) ? src.noteMode : DEFAULT_PREFS.noteMode,
    noteFont: NOTE_FONTS.has(src.noteFont) ? src.noteFont : DEFAULT_PREFS.noteFont,
    palette: PALETTES.has(src.palette) ? src.palette : DEFAULT_PREFS.palette,
    paper: PAPERS.has(src.paper) ? src.paper : DEFAULT_PREFS.paper,
    pure: typeof src.pure === 'boolean' ? src.pure : DEFAULT_PREFS.pure,
    others: typeof src.others === 'boolean' ? src.others : DEFAULT_PREFS.others,
    parallel: typeof src.parallel === 'boolean' ? src.parallel : DEFAULT_PREFS.parallel,
    parallelForeign: typeof src.parallelForeign === 'boolean' ? src.parallelForeign : DEFAULT_PREFS.parallelForeign,
    parallelSwap: typeof src.parallelSwap === 'boolean' ? src.parallelSwap : DEFAULT_PREFS.parallelSwap,
    parallelMask: typeof src.parallelMask === 'boolean' ? src.parallelMask : DEFAULT_PREFS.parallelMask,
    parallelMobile: PARALLEL_MOBILE.has(src.parallelMobile) ? src.parallelMobile : DEFAULT_PREFS.parallelMobile,
    hiddenLayers,
  };
}

export function applyPrefsToRoot(root, prefs) {
  root.dataset.readerPrefs = '1';
  root.dataset.size = String(prefs.size);
  root.dataset.leading = prefs.leading;
  root.dataset.measure = prefs.measure;
  root.dataset.indent = prefs.indent;
  root.dataset.noteMode = prefs.noteMode;
  root.dataset.noteFont = prefs.noteFont;
  root.dataset.palette = prefs.palette;
  root.dataset.paper = prefs.paper;
  if (prefs.pure) root.dataset.pure = '1';
  else delete root.dataset.pure;
}
