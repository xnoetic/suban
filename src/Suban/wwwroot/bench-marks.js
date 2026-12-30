import { get, set } from './store.js';

const MARKS = 'marks:';
/** 一部书的划线和笔记存在本机哪个键下。 */
export const marksKey = (book) => MARKS + book;
/** 这个键是哪部书的划线，不是划线就是 null。 */
export const marksBook = (key) => (key?.startsWith(MARKS) && key.length > MARKS.length ? key.slice(MARKS.length) : null);

// 工作台只显示能跳回原文的划线。其他版本的记录不展示，也不在删除别条时清掉。
export function displayable(m) {
  return typeof m?.id === 'string' && m.id.length > 0 && typeof m.text === 'string' &&
    typeof m.url === 'string' && /^\/[a-z]/.test(m.url) &&
    Array.isArray(m.parts) && m.parts.length > 0 && m.parts.every((p) =>
      Array.isArray(p) && p.length === 2 && p.every(Number.isSafeInteger) && p[0] >= 0 && p[1] > p[0]);
}

// 每次点去掉或撤销都重新读盘。遇到别处已经改过的同一条，保留较新的内容。
export function updateMark(key, mark, restore) {
  try {
    const old = JSON.parse(get(key) ?? '[]');
    if (!Array.isArray(old)) return false;
    const index = old.findIndex((x) => x?.id === mark.id);
    if (restore) {
      if (index !== -1) return true;
      old.push(mark);
    } else {
      if (index === -1 || JSON.stringify(old[index]) !== JSON.stringify(mark)) return false;
      old.splice(index, 1);
    }
    return set(key, JSON.stringify(old));
  } catch {
    return false;
  }
}
