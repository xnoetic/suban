// 向自己的网站发同步和共读的请求，只经这一处：带什么头、等多久、怎样算没连上都一样。
// 回了什么、对读者说什么，由用它的模块定。

export const USUAL = 15000; // 读者点了在等的
export const LONG = 30000; // 一轮同步里的，一次可以有几百 KB

/**
 * 发一次。没连上、超时、被重定向都照 fetch 原样抛出；回了错误状态不抛。
 * value 有就转成 JSON，已经是字符串的原样发。页面要走时用 keepalive，这时没有人等，不设时限。
 */
export function request(method, url, value, { wait = USUAL, keepalive = false } = {}) {
  const has = value !== undefined;
  return fetch(url, {
    method, cache: 'no-store', redirect: 'error', keepalive,
    headers: { 'X-Dengxia-Sync': '1', ...(has && { 'Content-Type': 'application/json' }) },
    ...(has && { body: typeof value === 'string' ? value : JSON.stringify(value) }),
    ...(!keepalive && { signal: AbortSignal.timeout?.(wait) }),
  });
}

/** 回的 JSON。不是 JSON（多半是出错的网页）或读不完整，是 null。 */
export async function answerOf(response) {
  if (!response.headers.get('Content-Type')?.includes('json')) return null;
  return response.json().catch(() => null);
}
