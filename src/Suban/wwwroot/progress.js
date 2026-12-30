// 每部书读到哪里，记在这台设备的浏览器里，开启了同步也存到账户（sync.js）：
// { 书: { url, title, lang, at, when, off, volume, heading, rune } }。rune 是读到的那一段从这一卷第几个字起。
// off 是读者从书架页的「最近翻阅过」里移走了，进度还在；再读那部书就重新出现。
import { get, remove, set } from './store.js';

const KEY = 'reading';

export function all() {
  try {
    const kept = JSON.parse(get(KEY)) ?? {};
    // 以前只记最近一部，放在 last-read 里。
    const old = JSON.parse(get('last-read'));
    const book = bookOf(old?.url);
    if (book && !kept[book]) kept[book] = { ...old, when: 1 };
    // 只认站内的地址。
    return Object.fromEntries(Object.entries(kept).filter(([id, p]) => bookOf(p?.url) === id));
  } catch { return {}; }
}
const bookOf = (url) => {
  const work = /^\/w\/([a-z2-7]{12})\//.exec(url);
  if (work) return `w:${work[1]}`;
  return /^\/([a-z0-9-]+)\//.exec(url)?.[1];
};

function save(progress) {
  // 没存下就算了，旧的那一份也留着。
  if (set(KEY, JSON.stringify(progress))) remove('last-read');
}

/** 正在读，记下位置。 */
export const remember = (book, place) => save({ ...all(), [book]: { ...place, when: Date.now() } });

/** 从「最近翻阅过」里移走或放回，不动进度。 */
export function shelve(book, off) {
  const progress = all();
  if (!progress[book]) return;
  progress[book].off = off;
  save(progress);
}

/** 读过的书，最近的在前。 */
export const recent = () => Object.entries(all()).map(([book, p]) => ({ book, ...p })).sort((a, b) => b.when - a.when);

/** 进度指向的章节地址是否还存在于书页当前的目录里。 */
export function hasPlace(url, hrefs) {
  const path = url?.split('#')[0];
  return Boolean(path) && hrefs.some((href) => href?.split('#')[0] === path);
}

// 点「接着读」时另记下读到第几个字，翻页阅读打开后翻到那一页；滚动阅读照旧到那一节的开头。
const MARK = 'dengxia:page-mark';
/** 「接着读」的链接。 */
export function pickUp(a, last) {
  a.href = last.url;
  if (last.rune > 0) a.dataset.rune = last.rune;
  else delete a.dataset.rune; // 早先存的进度没有字位，照链接到那一节
}
export function leaveMark(url, mark) {
  try { sessionStorage.setItem(MARK, JSON.stringify({ path: new URL(url, location.href).pathname, ...mark })); } catch { /* 没存下就到那一节的开头 */ }
}
/** 取出来就作废。不是给这一页的，不认。滚动阅读用不上也要取，免得留到以后，把别的链接带偏。 */
export function takeMark() {
  try {
    const { path, rune, edge } = JSON.parse(sessionStorage.getItem(MARK)) ?? {};
    sessionStorage.removeItem(MARK);
    if (path !== location.pathname) return null;
    return edge === 'last' ? { edge } : Number.isInteger(rune) && rune > 0 ? { rune } : null;
  } catch { return null; }
}
