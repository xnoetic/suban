// 宽屏纸侧旁批流与读者签条统一避让算法（纯函数模块，供 sidenotes.js 与单元测试共用）。

/**
 * 将同一段落内连续出现 >= minGroup 条的短旁批紧凑收束为一张「本段批注组」，
 * 防止《伤寒论》/《五行精纪》等密集夹注段落把整条右侧边栏挤爆。
 *
 * 一组贴在自己第一处原文旁。长段可以有几十行，所以条目带纵向位置 y 时，
 * 一组只收首条往下 maxSpan 以内的条目，超出的另起，旁批才始终在原文近旁。
 * 不带 y（或不给 maxSpan）时只按段落收束。
 * @param {Array<{id:string, blockAt:number, text:string, kind:string, y?:number}>} items
 * @param {number} minGroup
 * @param {number} maxSpan
 */
export function groupDenseNotes(items, minGroup = 3, maxSpan = Infinity) {
  const result = [];
  const short = (item) => [...(item.text || '')].length <= 36;
  const near = (first, item) =>
    !Number.isFinite(first.y) || !Number.isFinite(item.y) || item.y - first.y <= maxSpan;
  for (let i = 0; i < items.length;) {
    const first = items[i];
    const blockAt = first.blockAt;
    let j = i + 1;
    if (short(first))
      while (j < items.length && items[j].blockAt === blockAt && short(items[j]) && near(first, items[j])) j++;
    const grouped = j - i >= minGroup;
    if (grouped) {
      // 《五行精纪》一段可有近两百条郡望。每组用完二十个圈号就近另起，
      // 平分尾数，让最后一两条也留在组里，各组跟随自己的第一处原文。
      const parts = Math.ceil((j - i) / 20);
      for (let k = 0; k < parts; k++) {
        const start = i + Math.floor(k * (j - i) / parts);
        const end = i + Math.floor((k + 1) * (j - i) / parts);
        result.push({ grouped, blockAt, items: items.slice(start, end) });
      }
    } else for (const item of items.slice(i, j)) result.push({ grouped, blockAt, items: [item] });
    i = j;
  }
  return result;
}

/**
 * 将原书旁批卡片与读者笔记签条放入同一纵向避让队列，保证 0 重叠。
 * @param {Array<{id:string, y:number, height:number}>} entries
 * @param {number} gap
 */
export function solveVerticalCollisions(entries, gap = 12) {
  const sorted = [...entries].sort((a, b) => a.y - b.y);
  let free = 0;
  return sorted.map((entry) => {
    const top = Math.max(entry.y, free);
    free = top + entry.height + gap;
    return { ...entry, top };
  });
}
