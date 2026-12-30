import test from 'node:test';
import assert from 'node:assert/strict';
import {
  BAR_LEAVE_MS,
  EDGE_ENTER_MS,
  MOBILE_CLOSE_SCROLL_PX,
  PAGE_TAP_MOVE_PX,
  PAGE_TAP_SCROLL_PX,
  QUIET_DOWN_PX,
  QUIET_UP_PX,
  TOGGLE_HOVER_MS,
  createChromeController,
  isPageTapGesture,
  isSameSpot,
} from '../../../src/Suban/wwwroot/reader-chrome-core.js';

function fakeClock() {
  let now = 0;
  let nextId = 1;
  const timers = new Map();
  return {
    schedule(fn, ms) {
      const id = nextId++;
      timers.set(id, { at: now + ms, fn });
      return id;
    },
    cancel(id) {
      timers.delete(id);
    },
    advance(ms) {
      const target = now + ms;
      while (true) {
        let earliest = null;
        for (const [id, entry] of timers) {
          if (entry.at <= target && (!earliest || entry.at < earliest.entry.at)) {
            earliest = { id, entry };
          }
        }
        if (!earliest) break;
        now = earliest.entry.at;
        timers.delete(earliest.id);
        earliest.entry.fn();
      }
      now = target;
    },
  };
}

test('edge hover requires dwell delay and cancels quick pass-through to browser tabs', () => {
  const clock = fakeClock();
  const states = [];
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: (s) => states.push(s),
  });

  // 快速划过顶边（未满 EDGE_ENTER_MS）不误触发
  ctrl.edgeEnter();
  clock.advance(EDGE_ENTER_MS - 20);
  ctrl.edgeLeave();
  clock.advance(500);
  assert.equal(ctrl.state().open, false);
  assert.equal(states.length, 0);

  // 停留满 EDGE_ENTER_MS 展开
  ctrl.edgeEnter();
  clock.advance(EDGE_ENTER_MS - 1);
  assert.equal(ctrl.state().open, false);
  clock.advance(1);
  assert.equal(ctrl.state().open, true);
  assert.equal(ctrl.state().reason, 'hover');
});

test('toggle button hover opens after TOGGLE_HOVER_MS while click opens immediately', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.toggleEnter();
  clock.advance(TOGGLE_HOVER_MS - 10);
  ctrl.toggleLeave();
  clock.advance(500);
  assert.equal(ctrl.state().open, false);

  ctrl.toggleEnter();
  clock.advance(TOGGLE_HOVER_MS);
  assert.equal(ctrl.state().open, true);
  assert.equal(ctrl.state().reason, 'hover');

  // 再次点按关闭，随后点击立即打开
  ctrl.toggleClick(100);
  assert.equal(ctrl.state().open, false);
  ctrl.toggleClick(100);
  assert.equal(ctrl.state().open, true);
  assert.equal(ctrl.state().reason, 'click');
});

test('leaving header retracts after BAR_LEAVE_MS and cancels if pointer re-enters', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.edgeEnter();
  clock.advance(EDGE_ENTER_MS);
  ctrl.barEnter();
  ctrl.barLeave();
  clock.advance(BAR_LEAVE_MS - 50);
  assert.equal(ctrl.state().open, true);

  // 回到顶栏取消收回
  ctrl.barEnter();
  clock.advance(BAR_LEAVE_MS * 2);
  assert.equal(ctrl.state().open, true);

  // 真正离开后经缓冲收回
  ctrl.barLeave();
  clock.advance(BAR_LEAVE_MS);
  assert.equal(ctrl.state().open, false);
});

test('open header panels lock header against leave, outside click, Escape, and other panels', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.edgeEnter();
  clock.advance(EDGE_ENTER_MS);
  ctrl.setHeaderPanel('prefs', true);
  assert.equal(ctrl.state().locked, true);

  ctrl.barLeave();
  clock.advance(BAR_LEAVE_MS * 2);
  assert.equal(ctrl.state().open, true);

  ctrl.outsideClick();
  assert.equal(ctrl.state().open, true);

  assert.equal(ctrl.escape(), false);
  assert.equal(ctrl.state().open, true);

  ctrl.otherPanelOpened('annotation');
  assert.equal(ctrl.state().open, true);

  // 关闭面板后（悬停唤出且未在顶栏内）经缓冲收回
  ctrl.setHeaderPanel('prefs', false);
  assert.equal(ctrl.state().locked, false);
  assert.equal(ctrl.state().open, true);
  clock.advance(BAR_LEAVE_MS);
  assert.equal(ctrl.state().open, false);
});

test('closing click-opened prefs keeps header open while closing mobile toc closes header', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  // 点击打开顶栏 -> 打开版式 -> 关掉版式，顶栏保持展开方便继续操作
  ctrl.toggleClick(200);
  ctrl.setHeaderPanel('prefs', true);
  ctrl.setHeaderPanel('prefs', false);
  clock.advance(BAR_LEAVE_MS * 2);
  assert.equal(ctrl.state().open, true);

  // 手机全屏目录关闭后直接收起顶栏，让读者回到选中的章节
  ctrl.setHeaderPanel('toc', true);
  ctrl.setHeaderPanel('toc', false);
  assert.equal(ctrl.state().open, false);
});

test('click-opened header retracts after its panel closes when the mouse already left', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.toggleClick(0);
  ctrl.barEnter();
  ctrl.setHeaderPanel('prefs', true);
  ctrl.barLeave();
  clock.advance(BAR_LEAVE_MS * 2);
  assert.equal(ctrl.state().open, true);
  ctrl.setHeaderPanel('prefs', false);
  clock.advance(BAR_LEAVE_MS - 1);
  assert.equal(ctrl.state().open, true);
  clock.advance(1);
  assert.equal(ctrl.state().open, false);

  // 关面板前鼠标又回到顶栏，就不收
  ctrl.toggleClick(0);
  ctrl.barEnter();
  ctrl.setHeaderPanel('prefs', true);
  ctrl.barLeave();
  ctrl.barEnter();
  ctrl.setHeaderPanel('prefs', false);
  clock.advance(BAR_LEAVE_MS * 2);
  assert.equal(ctrl.state().open, true);
});

test('keyboard focus inside header opens and prevents hover-leave, while Escape and outside click still dismiss', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.barFocusIn();
  assert.equal(ctrl.state().open, true);
  assert.equal(ctrl.state().reason, 'focus');

  // 键盘焦点在顶栏内时，鼠标移离不会把顶栏偷偷收走
  ctrl.barLeave();
  clock.advance(BAR_LEAVE_MS * 2);
  assert.equal(ctrl.state().open, true);

  // 点外部正文或按 Esc 仍可立刻收起（包括刚关掉版式弹窗焦点回到按钮的场景）
  ctrl.outsideClick();
  assert.equal(ctrl.state().open, false);

  ctrl.barFocusIn();
  assert.equal(ctrl.escape(), true);
  assert.equal(ctrl.state().open, false);

  // 焦点移出顶栏且鼠标不在顶栏内，立即收起
  ctrl.barFocusIn();
  ctrl.barFocusOut();
  assert.equal(ctrl.state().open, false);
});

test('Escape, outside click, and non-header reader panels retract unlocked header', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.toggleClick(0);
  assert.equal(ctrl.escape(), true);
  assert.equal(ctrl.state().open, false);
  assert.equal(ctrl.escape(), false);

  ctrl.toggleClick(0);
  ctrl.outsideClick();
  assert.equal(ctrl.state().open, false);

  ctrl.toggleClick(0);
  ctrl.otherPanelOpened('ask');
  assert.equal(ctrl.state().open, false);

  // 顶栏自身面板打开不触发“外部面板收回”
  ctrl.toggleClick(0);
  ctrl.otherPanelOpened('account');
  assert.equal(ctrl.state().open, true);
});

test('coarse-pointer scroll closes unlocked header after downward threshold and dims toggle button with hysteresis', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  // 触屏端点击打开顶栏，向下滚超过 MOBILE_CLOSE_SCROLL_PX 自动收回
  ctrl.toggleClick(100);
  ctrl.scroll(100 + MOBILE_CLOSE_SCROLL_PX - 1, { isCoarse: true });
  assert.equal(ctrl.state().open, true);
  ctrl.scroll(100 + MOBILE_CLOSE_SCROLL_PX, { isCoarse: true });
  assert.equal(ctrl.state().open, false);

  // 向下继续滚读超过 QUIET_DOWN_PX 后角钮淡化
  ctrl.scroll(100 + MOBILE_CLOSE_SCROLL_PX + QUIET_DOWN_PX - 5, { isCoarse: true });
  assert.equal(ctrl.state().quiet, false);
  ctrl.scroll(100 + MOBILE_CLOSE_SCROLL_PX + QUIET_DOWN_PX, { isCoarse: true });
  assert.equal(ctrl.state().quiet, true);

  // 微小上滑不复明，超过 QUIET_UP_PX 才复明
  const peak = 100 + MOBILE_CLOSE_SCROLL_PX + QUIET_DOWN_PX;
  ctrl.scroll(peak - (QUIET_UP_PX - 5), { isCoarse: true });
  assert.equal(ctrl.state().quiet, true);
  ctrl.scroll(peak - QUIET_UP_PX, { isCoarse: true });
  assert.equal(ctrl.state().quiet, false);

  // 触屏端即使顶栏内按钮留有焦点（如关掉版式弹窗后），向下滚读 40px 仍应自动收回；但子面板开着时保持锁定
  ctrl.toggleClick(400);
  ctrl.barFocusIn();
  ctrl.setHeaderPanel('prefs', true);
  ctrl.scroll(480, { isCoarse: true });
  assert.equal(ctrl.state().open, true);
  ctrl.setHeaderPanel('prefs', false);
  ctrl.scroll(480, { isCoarse: true });
  ctrl.scroll(480 + MOBILE_CLOSE_SCROLL_PX, { isCoarse: true });
  assert.equal(ctrl.state().open, false);

  // 桌面细指针滚动绝不触发角钮淡化或关闭
  ctrl.toggleClick(300);
  ctrl.scroll(600, { isCoarse: false });
  assert.equal(ctrl.state().open, true);
  assert.equal(ctrl.state().quiet, false);
});

test('reset clears open state, timers, and quiet flag for bfcache pageshow', () => {
  const clock = fakeClock();
  const ctrl = createChromeController({
    schedule: clock.schedule,
    cancel: clock.cancel,
    onChange: () => {},
  });

  ctrl.toggleClick(200);
  ctrl.setHeaderPanel('account', true);
  ctrl.reset(0);
  assert.deepEqual(ctrl.state(), { open: false, reason: 'none', quiet: false, locked: false });
  clock.advance(1000);
  assert.equal(ctrl.state().open, false);
});

test('isSameSpot detects stationary pointer after Escape/close to suppress synthetic pointerenter', () => {
  assert.equal(isSameSpot({ x: 1406, y: 36 }, { x: 1406, y: 36 }), true);
  assert.equal(isSameSpot({ x: 1406, y: 36 }, { x: 1409, y: 39 }), true);
  assert.equal(isSameSpot({ x: 1406, y: 36 }, { x: 1400, y: 36 }), false);
  assert.equal(isSameSpot(null, { x: 1406, y: 36 }), false);
});

test('isPageTapGesture accepts mouse clicks in both modes and touch taps in scroll mode while filtering drags, scrolls, and paged touch', () => {
  // 鼠标单击：滚动与翻页阅读都触发
  assert.equal(
    isPageTapGesture({ x: 400, y: 300, scrollY: 120, type: 'mouse' }, { x: 402, y: 301, scrollY: 120 }, { isPaged: false }),
    true,
  );
  assert.equal(
    isPageTapGesture({ x: 400, y: 300, scrollY: 0, type: 'mouse' }, { x: 400, y: 300, scrollY: 0 }, { isPaged: true }),
    true,
  );

  // 触屏轻点：滚动阅读触发，翻页阅读让给 pager.js 的左中右三区处理
  assert.equal(
    isPageTapGesture({ x: 200, y: 300, scrollY: 50, type: 'touch' }, { x: 201, y: 302, scrollY: 50 }, { isPaged: false }),
    true,
  );
  assert.equal(
    isPageTapGesture({ x: 200, y: 300, scrollY: 0, type: 'touch' }, { x: 200, y: 300, scrollY: 0 }, { isPaged: true }),
    false,
  );

  // 拖选文字或滚屏不误触发
  assert.equal(
    isPageTapGesture({ x: 400, y: 300, scrollY: 120, type: 'mouse' }, { x: 400 + PAGE_TAP_MOVE_PX + 1, y: 300, scrollY: 120 }, { isPaged: false }),
    false,
  );
  assert.equal(
    isPageTapGesture({ x: 400, y: 300, scrollY: 120, type: 'touch' }, { x: 400, y: 300, scrollY: 120 + PAGE_TAP_SCROLL_PX + 1 }, { isPaged: false }),
    false,
  );
  assert.equal(isPageTapGesture(null, { x: 400, y: 300, scrollY: 0 }), false);

  // 连着两下：鼠标是双击选词，不算；手指是收起再展开，照样算
  const twice = (type) => isPageTapGesture({ x: 200, y: 300, scrollY: 0, type }, { x: 200, y: 300, scrollY: 0, clicks: 2 });
  assert.equal(twice('mouse'), false);
  assert.equal(twice('touch'), true);
});
