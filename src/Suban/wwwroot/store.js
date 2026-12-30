// 本机存取只经这一层，对外是同步的：浏览器里就是 localStorage，App 以后在同一个接口后面多存一份。
// 键名和 JSON 结构由用它的模块定，这里只管字符串。

/** 没有，或者浏览器不让读，都是 null。 */
export function get(key) {
  try { return localStorage.getItem(key); } catch { return null; }
}

/** 存下了没有。空间满了或浏览器不让存，返回 false，原来的那一份不动。 */
export function set(key, value) {
  let ok = true;
  try { localStorage.setItem(key, value); } catch { ok = false; }
  tell(key, value, ok);
  return ok;
}

export function remove(key) {
  try { localStorage.removeItem(key); } catch { return false; }
  tell(key, null, true);
  return true;
}

// 浏览器的 storage 事件只告诉别的标签页，本页的改动从这里听（sync.js）。
function tell(key, value, ok) {
  globalThis.document?.dispatchEvent(new CustomEvent('dengxia:stored', { detail: { key, value, ok } }));
}

export function keys() {
  try { return Array.from({ length: localStorage.length }, (_, i) => localStorage.key(i)); } catch { return []; }
}
