// 多版本历代古注：一键展开／收起偏好与版本标签页键盘切换。
import { get, set } from './store.js';

const text = document.querySelector('.text');
if (text) {
  const groups = [...text.querySelectorAll('details[data-commentary-group]')];
  const toggleBtn = document.querySelector('.commentary-toggle');

  if (groups.length > 0 && toggleBtn) {
    toggleBtn.hidden = false;
    const key = 'commentary:open';
    const name = toggleBtn.dataset.name || '古注'; // 宿主可以给这一层改名
    const sync = () => {
      const anyOpen = groups.some((d) => d.open);
      toggleBtn.setAttribute('aria-pressed', String(anyOpen));
      toggleBtn.textContent = (anyOpen ? '收起' : '展开') + name;
    };
    if (get(key) === '1') groups.forEach((d) => { d.open = true; });
    sync();
    toggleBtn.addEventListener('click', () => {
      const next = !groups.some((d) => d.open);
      groups.forEach((d) => { d.open = next; });
      set(key, next ? '1' : '0');
      sync();
    });
    groups.forEach((d) => d.addEventListener('toggle', sync));
  }

  for (const group of groups) {
    const tabs = [...group.querySelectorAll('.cm-tab')];
    if (tabs.length < 2) continue;
    // 无脚本时保留所有注本，只有切换功能就绪才收起未选版本。
    for (const tab of tabs) {
      const panel = document.getElementById(tab.getAttribute('aria-controls'));
      panel.setAttribute('role', 'tabpanel');
      panel.setAttribute('aria-labelledby', tab.id);
      panel.tabIndex = 0;
    }

    const activate = (nextTab, focusTab = false) => {
      for (const tab of tabs) {
        const active = tab === nextTab;
        tab.setAttribute('aria-selected', String(active));
        tab.tabIndex = active ? 0 : -1;
        const panel = document.getElementById(tab.getAttribute('aria-controls'));
        if (panel) panel.hidden = !active;
      }
      if (focusTab) nextTab.focus();
    };

    activate(tabs[0]);
    group.querySelector('.cm-tabs').hidden = false;
    for (let i = 0; i < tabs.length; i++) {
      const tab = tabs[i];
      tab.addEventListener('click', () => activate(tab));
      tab.addEventListener('keydown', (e) => {
        let target = -1;
        if (e.key === 'ArrowRight') target = (i + 1) % tabs.length;
        else if (e.key === 'ArrowLeft') target = (i - 1 + tabs.length) % tabs.length;
        else if (e.key === 'Home') target = 0;
        else if (e.key === 'End') target = tabs.length - 1;
        if (target < 0) return;
        e.preventDefault();
        activate(tabs[target], true);
      });
    }
  }
}
