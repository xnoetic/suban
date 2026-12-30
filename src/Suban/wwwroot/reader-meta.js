// 阅读页元数据读取与大卷校记按需/空闲加载（供 annotations / inserts / sidenotes 共用）。
let parsed;
let variantsPromise;
let variantsList;
let variantsMap;

export function getReaderMeta() {
  if (parsed) return parsed;
  const el = document.getElementById('reader-meta');
  try { parsed = el ? JSON.parse(el.textContent || '{}') : {}; } catch { parsed = {}; }
  if (Array.isArray(parsed.variants) && (parsed.variants.length > 0 || !parsed.variantsUrl)) {
    variantsList = parsed.variants;
    variantsMap = new Map(variantsList.map((v) => [v.id, v]));
  }
  return parsed;
}

export function variantCount() {
  const m = getReaderMeta();
  return Number.isFinite(m.variantsCount) ? m.variantsCount : (Array.isArray(m.variants) ? m.variants.length : 0);
}

export function getVariantsSync() {
  getReaderMeta();
  return variantsMap ? { list: variantsList, byId: variantsMap } : null;
}

export function loadVariants() {
  const ready = getVariantsSync();
  if (ready) return Promise.resolve(ready);
  if (variantsPromise) return variantsPromise;
  const m = getReaderMeta();
  if (!m.variantsUrl) {
    variantsList = [];
    variantsMap = new Map();
    return Promise.resolve({ list: variantsList, byId: variantsMap });
  }
  variantsPromise = fetch(m.variantsUrl, { credentials: 'same-origin' })
    .then((r) => (r.ok ? r.json() : []))
    .catch(() => [])
    .then((list) => {
      variantsList = Array.isArray(list) ? list : [];
      variantsMap = new Map(variantsList.map((v) => [v.id, v]));
      m.variants = variantsList;
      return { list: variantsList, byId: variantsMap };
    });
  return variantsPromise;
}

const initial = getReaderMeta();
if (initial.variantsUrl) {
  const warm = () => { loadVariants(); };
  if (typeof requestIdleCallback === 'function') requestIdleCallback(warm, { timeout: 2000 });
  else setTimeout(warm, 600);
}
