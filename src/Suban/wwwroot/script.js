// 书用简体还是繁体。选择记在 cookie 里，由服务器换好整页再送来，所以选了就重新载入；浏览器会停在原来的位置。
const choice = document.querySelector('.script');
const shown = choice?.querySelector(':checked')?.value;

if (choice) {
  choice.addEventListener('change', (e) => {
    document.cookie = `script=${e.target.value}; path=/; max-age=31536000; samesite=lax`;
    location.reload();
  });

  // 按「后退」回到换字体之前的页面时，浏览器给的是旧页面，要重新取。
  addEventListener('pageshow', (e) => {
    const now = /(?:^|; )script=(hans|hant)/.exec(document.cookie)?.[1];
    if (e.persisted && now && now !== shown) location.reload();
  });
}

// 保留原有的阅读定位和工作台会话地址。回顶后从页头继续用键盘导航。
const backTop = document.querySelector('.back-top');
if (backTop) {
  // 工作台输入框、选段栏和后台批量操作栏的高度会随内容变化。
  const docks = document.querySelectorAll('.bench-dock, .desk-sheet .put, .admin .batch');
  if (docks.length) {
    const observer = new ResizeObserver(() => {
      const height = Math.max(...Array.from(docks, dock => dock.offsetHeight));
      backTop.style.setProperty('--dock-height', height + 'px');
    });
    for (const dock of docks) observer.observe(dock);
  }

  let lastY = scrollY;
  function showBackTop() {
    const hide = scrollY < Math.min(360, innerHeight / 2);
    if (backTop.hidden !== hide) backTop.hidden = hide;
    // 往下翻时让开内容，往回翻一点或到了页尾就出来；这个样式只在窄屏生效。
    const atEnd = scrollY + innerHeight >= document.documentElement.scrollHeight - 96;
    const by = scrollY - lastY;
    if (!atEnd && Math.abs(by) < 12) return;
    lastY = scrollY;
    backTop.classList.toggle('away', by > 0 && !atEnd);
  }
  backTop.addEventListener('click', () => {
    const target = document.documentElement.dataset.readerChrome === 'hidden'
      ? document.querySelector('.chrome-toggle')
      : document.querySelector('.brand');
    (target ?? document.querySelector('.brand'))?.focus({ preventScroll: true });
    const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
    window.scrollTo({ top: 0, behavior: reduce ? 'instant' : 'smooth' });
  });
  addEventListener('scroll', showBackTop, { passive: true });
  addEventListener('resize', showBackTop);
  addEventListener('pageshow', showBackTop);
  showBackTop();
}
