import test from 'node:test';
import assert from 'node:assert/strict';
import {
  columnsIn, createWheelTurner, firstIndex, flattenPoint, flattenRect, flowOf, pageKeyAction, pageNumbers, pullOf, screenAt, tapZone, unflattenRect,
} from '../../../src/Suban/wwwroot/pager-core.js';
import { DEFAULT_PREFS, normalizePrefs } from '../../../src/Suban/wwwroot/reader-prefs-core.js';

test('没有选过的，触屏翻页，电脑滚动；选过的照选的来', () => {
  assert.equal(DEFAULT_PREFS.flow, 'auto');
  assert.equal(flowOf('auto', true), 'page');
  assert.equal(flowOf('auto', false), 'scroll');
  assert.equal(flowOf(undefined, true), 'page');
  assert.equal(flowOf('scroll', true), 'scroll');
  assert.equal(flowOf('page', false), 'page');
  assert.equal(normalizePrefs({ flow: 'page' }).flow, 'page');
  assert.equal(normalizePrefs({ flow: 'sideways' }).flow, 'auto');
});

test('一屏排几栏和 CSS 分栏的算法一致', () => {
  assert.equal(columnsIn(340, 50, NaN, 1), 1); // columns: 1，没写栏宽
  assert.equal(columnsIn(774.5, 69.5, 250, 2), 2);
  assert.equal(columnsIn(560, 60, 250, 2), 2); // 刚好放得下
  assert.equal(columnsIn(560, 60, 251, 2), 1); // 差一个像素就排一栏
  assert.equal(columnsIn(200, 60, 290, 2), 1); // 一栏也不够宽，照样排一栏
  assert.equal(columnsIn(2000, 40, 300, 2), 2); // 再宽也不超过两栏
});

// 一屏两栏：栏宽 300，栏距 40，栏高 600，从 (20, 50) 起
const m = { left: 20, top: 50, gap: 40, period: 340, height: 600, cols: 2 };

test('各栏接成一条长纸，第三栏的字在第二栏下面', () => {
  assert.deepEqual(flattenPoint(25, 60, m), { x: 25, y: 60 });
  assert.deepEqual(flattenPoint(20 + 680 + 5, 60, m), { x: 25, y: 60 + 1200 });
  const r = { left: 370, top: 100, right: 470, bottom: 130 };
  assert.deepEqual(flattenRect(r, m), { left: 30, top: 700, right: 130, bottom: 730, width: 100, height: 30 });
  assert.deepEqual(unflattenRect(flattenRect(r, m), m), { ...r, width: 100, height: 30 });
});

test('翻到后面再量，前面几栏在左边，照样接得上', () => {
  const later = { ...m, left: 20 - 680 }; // 往后翻了一屏
  assert.equal(flattenPoint(25, 60, later).y, 60 + 1200);
  assert.equal(flattenPoint(25 - 680, 60, later).y, 60);
});

test('栏顶伸出去一点的行，放回原处时不会跑到上一栏', () => {
  const r = { left: 360, top: 49.8, right: 400, bottom: 80 };
  const back = unflattenRect(flattenRect(r, m), m);
  assert.ok(Math.abs(back.top - r.top) < 1e-9 && back.left === r.left);
});

test('长纸上的一处在第几屏', () => {
  assert.equal(screenAt(50, m), 0);
  assert.equal(screenAt(50 + 1199, m), 0);
  assert.equal(screenAt(50 + 1200, m), 1);
  assert.equal(screenAt(50 + 1199.7, m), 1); // 差不到半个像素，算下一屏
  assert.equal(screenAt(0, m), 0);
});

test('二分找头一个合条件的，没有就是总数', () => {
  const xs = [1, 3, 5, 7];
  assert.equal(firstIndex(4, (i) => xs[i] >= 5), 2);
  assert.equal(firstIndex(4, (i) => xs[i] >= 0), 0);
  assert.equal(firstIndex(4, (i) => xs[i] > 9), 4);
  assert.equal(firstIndex(0, () => true), 0);
});

test('点左边往回翻，点右边往后翻，点中间出菜单', () => {
  assert.equal(tapZone(20, 390), -1);
  assert.equal(tapZone(195, 390), 0);
  assert.equal(tapZone(370, 390), 1);
});

test('页码：一页一个，两页左右各一个，总数写在最后', () => {
  assert.deepEqual(pageNumbers(0, 1, 98), ['1 / 98']);
  assert.deepEqual(pageNumbers(1, 2, 98), ['3', '4 / 98']);
  assert.deepEqual(pageNumbers(1, 2, 3), ['3 / 3']); // 末一屏只有左页
});

test('鼠标滚轮一格翻一屏，往回滚翻回来', () => {
  const turn = createWheelTurner();
  assert.equal(turn(100, 0), 1);
  assert.equal(turn(100, 400), 1);
  assert.equal(turn(-100, 800), -1);
  assert.equal(turn(0, 1200), 0);
});

test('触控板推一下带着惯性，只翻一屏；停一停再推，或中途又使劲，再翻一屏', () => {
  const turn = createWheelTurner();
  const push = [4, 12, 30, 46, 40, 34, 28, 22, 17, 13, 10, 7, 5, 4, 3, 2, 1, 1];
  const run = (from, list = push) => list.map((d, i) => turn(d, from + i * 16)).filter(Boolean);
  assert.deepEqual(run(0), [1]);
  assert.deepEqual(run(1000), [1]);
  // 惯性还没停，又推了一把
  assert.deepEqual(run(2000, [...push.slice(0, 14), ...Array(10).fill(3), 20, 45, 60, 50, 40]), [1, 1]);
});

test('推得很轻，攒够了才翻；换了方向重新攒', () => {
  const turn = createWheelTurner();
  assert.deepEqual([10, 10, 10].map((d, i) => turn(d, i * 16)), [0, 0, 0]);
  assert.equal(turn(10, 48), 1);
  const other = createWheelTurner();
  assert.deepEqual([[30, 0], [-30, 16], [-15, 32]].map(([d, t]) => other(d, t)), [0, 0, -1]);
});

test('在头尾两页往外拖，横着拖够了才换卷', () => {
  assert.equal(pullOf(-80, 10), 1);
  assert.equal(pullOf(-36, 5), 0.5);
  assert.equal(pullOf(-80, 70), 0); // 斜着划的不算
});

test('翻页键盘快捷键：左右/上下箭头、PageUp/PageDown、空格、Home/End', () => {
  assert.deepEqual(pageKeyAction({ key: 'ArrowRight' }), { type: 'turn', way: 1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'ArrowLeft' }), { type: 'turn', way: -1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'ArrowDown' }), { type: 'turn', way: 1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'ArrowUp' }), { type: 'turn', way: -1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'PageDown' }), { type: 'turn', way: 1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'PageUp' }), { type: 'turn', way: -1, cross: true });
  assert.deepEqual(pageKeyAction({ key: ' ' }), { type: 'turn', way: 1, cross: true });
  assert.deepEqual(pageKeyAction({ key: ' ', shiftKey: true }), { type: 'turn', way: -1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'Home' }), { type: 'edge', edge: 'first' });
  assert.deepEqual(pageKeyAction({ key: 'End' }), { type: 'edge', edge: 'last' });

  // 按住不放不跨卷
  assert.deepEqual(pageKeyAction({ key: 'ArrowRight', repeat: true }), { type: 'turn', way: 1, cross: false });
  assert.deepEqual(pageKeyAction({ key: ' ', repeat: true }), { type: 'turn', way: 1, cross: false });

  // 焦点在普通按钮/链接上时：左右箭头照样翻页，空格留给控件自身触发
  assert.deepEqual(pageKeyAction({ key: 'ArrowRight' }, { onControl: true }), { type: 'turn', way: 1, cross: true });
  assert.deepEqual(pageKeyAction({ key: 'ArrowLeft' }, { onControl: true }), { type: 'turn', way: -1, cross: true });
  assert.equal(pageKeyAction({ key: ' ' }, { onControl: true }), null);

  // 内部可竖滚的容器让出上下箭头，不拦左右箭头
  assert.equal(pageKeyAction({ key: 'ArrowDown' }, { scrollsY: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowUp' }, { scrollsY: true }), null);
  assert.deepEqual(pageKeyAction({ key: 'ArrowRight' }, { scrollsY: true }), { type: 'turn', way: 1, cross: true });

  // PageUp/PageDown 同上下箭头；能横滚的宽表宽图让出左右箭头，不拦上下箭头
  assert.equal(pageKeyAction({ key: 'PageDown' }, { scrollsY: true }), null);
  assert.equal(pageKeyAction({ key: 'PageUp' }, { scrollsY: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowRight' }, { scrollsX: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowLeft' }, { scrollsX: true }), null);
  assert.deepEqual(pageKeyAction({ key: 'ArrowDown' }, { scrollsX: true }), { type: 'turn', way: 1, cross: true });

  // 修饰键、组合输入、已被拦截事件一律忽略
  assert.equal(pageKeyAction({ key: 'ArrowRight', metaKey: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowLeft', ctrlKey: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowLeft', altKey: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowRight', shiftKey: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowRight', isComposing: true }), null);
  assert.equal(pageKeyAction({ key: 'ArrowRight', defaultPrevented: true }), null);
  assert.equal(pageKeyAction({ key: 'Enter' }), null);
});
