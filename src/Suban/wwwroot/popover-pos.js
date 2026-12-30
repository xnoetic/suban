// 桌面弹出注释浮层智能避边定位纯函数（供 annotations.js 与单元测试共用）。

/**
 * @param {{left:number, right:number, top:number, bottom:number, width:number, height:number}} anchor
 * @param {{width:number, height:number}} pop
 * @param {{width:number, height:number, headerBottom:number}} view
 * @returns {{left:number, top:number, placement:'top'|'bottom', arrowX:number}}
 */
export function computePopoverPosition(anchor, pop, view) {
  const gap = 12;
  const pad = 12;
  const anchorMid = anchor.left + anchor.width / 2;
  const minLeft = pad;
  const maxLeft = Math.max(pad, view.width - pop.width - pad);
  const left = Math.round(Math.max(minLeft, Math.min(maxLeft, anchorMid - pop.width / 2)));

  const roomAbove = anchor.top - view.headerBottom - gap;
  const roomBelow = view.height - anchor.bottom - gap;
  const placeTop = roomAbove >= pop.height + 8 || roomAbove >= roomBelow;

  let top;
  let placement;
  if (placeTop) {
    placement = 'top';
    top = Math.round(Math.max(view.headerBottom + 8, anchor.top - pop.height - gap));
  } else {
    placement = 'bottom';
    top = Math.round(Math.min(Math.max(view.headerBottom + 8, view.height - pop.height - 8), anchor.bottom + gap));
  }

  const arrowX = Math.round(Math.max(18, Math.min(pop.width - 18, anchorMid - left)));
  return { left, top, placement, arrowX };
}
