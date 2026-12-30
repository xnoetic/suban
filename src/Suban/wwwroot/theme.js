// 明暗主题。放在 <head> 里同步执行，页面画出来之前就定好，不会先亮后暗地闪一下。
(() => {
  const root = document.documentElement;
  const system = matchMedia('(prefers-color-scheme: dark)');
  const narrow = matchMedia('(max-width: 999px)');
  const valid = (v) => (v === 'light' || v === 'dark' ? v : 'auto');
  // 浏览器禁用本地存储时照样能切换，只是下次不记得。
  const load = () => { try { return valid(localStorage.getItem('theme')); } catch { return 'auto'; } };
  const save = (v) => { try { localStorage.setItem('theme', v); } catch { /* 不记得就算了 */ } };
  const tone = { light: ['#edeff1', '#fefdfd'], dark: ['#08120f', '#111f1c'] };

  let choice = load();

  function paintBar(mode) {
    const meta = document.querySelector('meta[name="theme-color"]');
    if (!meta) return;
    const paper = Boolean(document.body?.classList.contains('reading')) && narrow.matches;
    meta.content = tone[mode][paper ? 1 : 0];
  }

  function apply() {
    root.classList.add('switching');
    const mode = choice === 'auto' ? (system.matches ? 'dark' : 'light') : choice;
    root.dataset.theme = mode;
    paintBar(mode);
    const input = document.querySelector(`.theme input[value="${choice}"]`);
    if (input) input.checked = true;
    root.getBoundingClientRect();
    root.classList.remove('switching');
  }

  apply();
  system.addEventListener('change', apply);
  narrow.addEventListener('change', () => paintBar(root.dataset.theme === 'dark' ? 'dark' : 'light'));
  addEventListener('storage', (e) => { if (e.key === 'theme' || e.key === null) { choice = load(); apply(); } });
  addEventListener('DOMContentLoaded', () => {
    apply();
    document.querySelector('.theme')?.addEventListener('change', (e) => {
      choice = valid(e.target.value);
      save(choice);
      apply();
    });
  });
})();
