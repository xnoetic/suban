// 案头「版式」控件与本机阅读偏好管理。先存在浏览器里；开了同步的由 sync.js 把不随设备变的几项存到账户，字号版心不同步。
import { icon } from './icon.js';
import { getReaderMeta } from './reader-meta.js';
import { get, set } from './store.js';
import { bindPanel, clearReveal, keepPlace } from './reader-ui.js';
import { DEFAULT_PREFS, PREFS_KEY, applyPrefsToRoot, normalizePrefs } from './reader-prefs-core.js';

const root = document.documentElement;
const trigger = document.querySelector('.open-prefs');
const text = document.querySelector('.text');
if (trigger && text) {
  const bookId = text.dataset.book || '';

  function readPrefs() {
    try {
      const raw = get(PREFS_KEY);
      return normalizePrefs(raw ? JSON.parse(raw) : null);
    } catch {
      return normalizePrefs(null);
    }
  }

  function writePrefs(next) {
    set(PREFS_KEY, JSON.stringify(next));
  }

  let prefs = readPrefs();
  applyPrefsToRoot(root, prefs);

  const hostNoteName = getReaderMeta()?.inlineNoteName;
  const noteLabel = hostNoteName && [...hostNoteName].length <= 2
    ? hostNoteName
    : (text.classList.contains('modern') || (text.querySelector('.fnref') && !text.querySelector('.inote')) ? '注释' : '夹注');

  // 构建版式面板（兼容原生 [popover] 与旧版 Safari 的 .open 双轨）
  const panel = document.createElement('section');
  panel.id = 'prefs-panel';
  panel.className = 'prefs-panel';
  panel.setAttribute('role', 'dialog');
  panel.setAttribute('aria-label', '版式设置');
  panel.setAttribute('popover', '');
  panel.innerHTML = `
    <div class="prefs-head">
      <strong>版式</strong>
      <button type="button" class="plain sign shut prefs-close" title="关上" aria-label="关上"></button>
    </div>
    <div class="prefs-body">
      <div class="prefs-row">
        <span>翻页</span>
        <div class="prefs-seg" role="group" aria-label="翻页方式">
          <button type="button" data-pref="flow" data-val="page">左右翻页</button>
          <button type="button" data-pref="flow" data-val="scroll">上下滚动</button>
        </div>
      </div>
      <div class="prefs-row">
        <span>字号</span>
        <div class="prefs-seg" role="group" aria-label="字号">
          ${[1, 2, 3, 4, 5].map((n, i) => `<button type="button" data-pref="size" data-val="${n}">${['小', '稍小', '标准', '大', '特大'][i]}</button>`).join('')}
        </div>
      </div>
      <div class="prefs-row">
        <span>行距</span>
        <div class="prefs-seg" role="group" aria-label="行距">
          <button type="button" data-pref="leading" data-val="tight">紧凑</button>
          <button type="button" data-pref="leading" data-val="normal">舒展</button>
          <button type="button" data-pref="leading" data-val="loose">宽松</button>
        </div>
      </div>
      <div class="prefs-row prefs-desktop-only">
        <span>栏宽</span>
        <div class="prefs-seg" role="group" aria-label="栏宽">
          <button type="button" data-pref="measure" data-val="narrow">24字</button>
          <button type="button" data-pref="measure" data-val="normal">28字</button>
          <button type="button" data-pref="measure" data-val="wide">34字</button>
        </div>
      </div>
      <div class="prefs-row">
        <span>段落</span>
        <div class="prefs-seg" role="group" aria-label="段落">
          <button type="button" data-pref="indent" data-val="gap">空行</button>
          <button type="button" data-pref="indent" data-val="indent">缩进二字</button>
        </div>
      </div>
      <div class="prefs-row">
        <span>${noteLabel}</span>
        <div class="prefs-seg" role="group" aria-label="${noteLabel}呈现">
          <button type="button" data-pref="noteMode" data-val="popup">弹窗</button>
          <button type="button" data-pref="noteMode" data-val="long" title="超过八字的夹注弹出">仅长注</button>
          <button type="button" data-pref="noteMode" data-val="inline">行内</button>
          <button type="button" data-pref="noteMode" data-val="margin" title="1280px 以上宽屏展开到纸侧">旁批</button>
        </div>
      </div>
      <div class="prefs-row">
        <span>注体</span>
        <div class="prefs-seg" role="group" aria-label="注疏字体">
          <button type="button" data-pref="noteFont" data-val="kaiti">楷体</button>
          <button type="button" data-pref="noteFont" data-val="serif">全宋</button>
        </div>
      </div>
      <div class="prefs-row">
        <span>色墨</span>
        <div class="prefs-seg" role="group" aria-label="色墨风格">
          <button type="button" data-pref="palette" data-val="five">五色套印</button>
          <button type="button" data-pref="palette" data-val="mono">单朱</button>
        </div>
      </div>
      <div class="prefs-row">
        <span>纸面</span>
        <div class="prefs-seg" role="group" aria-label="纸面质感">
          <button type="button" data-pref="paper" data-val="plain">素纸</button>
          <button type="button" data-pref="paper" data-val="grain">微纹</button>
        </div>
      </div>
      ${text.dataset.hasParallel === '1' ? `
      <div class="prefs-row">
        <span>对照</span>
        <div class="prefs-seg" role="group" aria-label="对照阅读">
          <button type="button" data-pref="parallel" data-val="false">单栏</button>
          <button type="button" data-pref="parallel" data-val="true">双栏对卷</button>
        </div>
      </div>` : ''}
    </div>
    <div class="prefs-foot">
      <button type="button" class="prefs-pure" aria-pressed="false">净读原文</button>
      <button type="button" class="plain prefs-reset">恢复默认</button>
    </div>
  `;
  panel.querySelector('.prefs-close').append(icon('shut'));
  document.querySelector('.site')?.append(panel);
  const margin = panel.querySelector('[data-val="margin"]');
  const wide = matchMedia('(min-width: 1280px)');
  function describeMargin() {
    margin.setAttribute('aria-label', wide.matches ? '旁批' : '旁批，窄屏时弹出');
    marginHint.hidden = wide.matches || prefs.noteMode !== 'margin';
  }
  const marginHint = document.createElement('small');
  marginHint.className = 'margin-hint';
  marginHint.textContent = '旁批在宽屏排到纸侧，当前以弹窗显示。';
  margin.closest('.prefs-row').append(marginHint);
  wide.addEventListener('change', describeMargin);

  const { setOpen } = bindPanel({ name: 'prefs', panel, trigger });

  function syncUi() {
    describeMargin();
    for (const btn of panel.querySelectorAll('[data-pref]')) {
      const k = btn.dataset.pref;
      const v = k === 'size' ? Number(btn.dataset.val)
        : k === 'parallel' ? btn.dataset.val === 'true'
        : btn.dataset.val;
      const current = k === 'parallel' && window.__dengxiaParallel
        ? window.__dengxiaParallel.isActive()
        : k === 'flow' ? root.dataset.flow
        : prefs[k];
      btn.setAttribute('aria-pressed', String(current === v));
    }
    const pureBtn = panel.querySelector('.prefs-pure');
    pureBtn.setAttribute('aria-pressed', String(prefs.pure));
    pureBtn.textContent = prefs.pure ? '退出净读' : '净读原文';
    trigger.classList.toggle('is-pure', prefs.pure);
    // 宽屏对照只能滚动，这时不列出来
    panel.querySelector('[data-pref="flow"]').closest('.prefs-row').hidden = 'flowOff' in root.dataset || (root.dataset.parallel === 'on' && matchMedia('(min-width: 900px)').matches);
  }

  function emit({ save = true } = {}) {
    if (save) writePrefs(prefs);
    keepPlace(() => {
      clearReveal();
      applyPrefsToRoot(root, prefs);
      syncUi();
      document.dispatchEvent(new CustomEvent('dengxia:prefs-change', { detail: { prefs, bookId } }));
    });
    window.__dengxiaPager?.sync();
  }

  panel.addEventListener('click', (e) => {
    const btn = e.target.closest('[data-pref]');
    if (btn) {
      const k = btn.dataset.pref;
      const val = k === 'size' ? Number(btn.dataset.val)
        : k === 'parallel' ? btn.dataset.val === 'true'
        : btn.dataset.val;
      if (k === 'parallel' && window.__dengxiaParallel) {
        window.__dengxiaParallel.setActive(val);
        syncUi();
        return;
      }
      prefs = { ...prefs, [k]: val };
      emit();
      return;
    }
    if (e.target.closest('.prefs-pure')) {
      prefs = { ...prefs, pure: !prefs.pure };
      emit();
      return;
    }
    if (e.target.closest('.prefs-reset')) {
      prefs = normalizePrefs(DEFAULT_PREFS);
      emit();
    }
  });

  trigger.hidden = false;
  // 跨标签页同步
  addEventListener('storage', (e) => {
    if (e.key !== PREFS_KEY && e.key !== null) return;
    prefs = readPrefs();
    emit({ save: false });
  });

  // 暴露给图层模块（PR #4）与夹片模块（PR #5）读写当前偏好
  window.__dengxiaPrefs = {
    get: () => prefs,
    update(patch) {
      prefs = normalizePrefs({ ...prefs, ...patch });
      emit();
    },
    close: () => setOpen(false),
  };

  document.addEventListener('dengxia:parallel-change', () => syncUi());
  document.addEventListener('dengxia:flow-change', () => syncUi());

  syncUi();
}
