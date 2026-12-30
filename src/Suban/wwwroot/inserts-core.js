// 《S.》式书页夹片纯函数：签耳筛选与本卷校记簿分类（供 inserts.js 与单元测试共用）。

export const VARIANT_FILTERS = ['全部', '底本是', '对校本是', '存疑', '两通', '录文误', '疑误', '其余'];

/** 只为本卷真实有数据的夹片类型生成纸边签耳。 */
export function availableInsertTabs({ figureCount = 0, caseCount = 0, xrefCount = 0, variantCount = 0 }) {
  const tabs = [];
  if (figureCount > 0) tabs.push({ kind: 'figure', label: '图解', tone: 'zhu', count: figureCount });
  if (caseCount > 0) tabs.push({ kind: 'case', label: '命例', tone: 'zi', count: caseCount });
  if (xrefCount > 0) tabs.push({ kind: 'xref', label: '互引', tone: 'dai', count: xrefCount });
  if (variantCount > 0) tabs.push({ kind: 'variant', label: '校记', tone: 'qing', count: variantCount });
  return tabs;
}

/** 将校记归类到规范筛选标签。 */
export function classifyVariantFilter(v) {
  const tag = `${v?.verdict || ''} ${v?.kind || ''}`;
  if (tag.includes('底本是')) return '底本是';
  if (tag.includes('对校本是') || tag.includes('對校本是')) return '对校本是';
  if (tag.includes('存疑')) return '存疑';
  if (tag.includes('两通') || tag.includes('兩通')) return '两通';
  if (tag.includes('录文误') || tag.includes('錄文誤')) return '录文误';
  if (tag.includes('疑误') || tag.includes('疑誤')) return '疑误';
  return '其余';
}

/** 仅当存在两个及以上非空分类时才返回筛选栏选项，避免全部未分类时出现冗余「全部 / 其余」。 */
export function visibleVariantFilters(variants) {
  const counts = new Map();
  for (const v of variants) {
    const f = classifyVariantFilter(v);
    counts.set(f, (counts.get(f) || 0) + 1);
  }
  const active = VARIANT_FILTERS.filter((f) => f !== '全部' && (counts.get(f) || 0) > 0);
  if (active.length <= 1) return [];
  return [
    { label: '全部', count: variants.length },
    ...active.map((label) => ({ label, count: counts.get(label) })),
  ];
}

/** 按筛选项过滤并拆分为可直跳正文的 anchored 组与保底的 unanchored 组。 */
export function filterVariants(variants, filter = '全部') {
  const list = filter === '全部'
    ? variants
    : variants.filter((v) => classifyVariantFilter(v) === filter);
  return {
    anchored: list.filter((v) => v.anchored),
    unanchored: list.filter((v) => !v.anchored),
  };
}
