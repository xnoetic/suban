// 书摘图片分享预览面板（按需懒加载入口）。阅读页、缘起、书页与工作台共用。
import { icon } from './icon.js';
import { get, set } from './store.js';
import { THEMES, buildShareUrl, formatCardDate, normalizeSharePrefs, resolveColor, sanitizeFilename } from './share-card-core.js';
import { KaiFontError, MAX_NOTE_RUNES, canvasToBlob, renderShareCardCanvas } from './share-card-render.js';
import { mobilePreview, prepareShare, shareHint } from './share-card-mobile.js';

const PREFS_KEY = 'dengxia:share-card-prefs';

function loadPrefs() {
  try {
    return normalizeSharePrefs(JSON.parse(get(PREFS_KEY)));
  } catch {
    return normalizeSharePrefs(null);
  }
}

function savePrefs(p) {
  set(PREFS_KEY, JSON.stringify(p));
}

function el(tag, className = '', textContent = '') {
  return Object.assign(document.createElement(tag), { className, textContent });
}

let modal = null;
let state = null;
let renderSeq = 0;
let debounceTimer = 0;
let statusTimer = 0;

function revokePreview() {
  if (state?.previewUrl) {
    if (state.previewUrl.startsWith('blob:')) URL.revokeObjectURL(state.previewUrl);
    state.previewUrl = '';
  }
}

function canCopyImage() {
  return typeof ClipboardItem === 'function' && Boolean(navigator.clipboard?.write);
}

function setStatus(text, isError = false) {
  if (!modal) return;
  clearTimeout(statusTimer);
  modal.status.textContent = text;
  modal.status.classList.toggle('is-error', isError);
  modal.status.hidden = !text;
  if (text && !isError) {
    statusTimer = setTimeout(() => {
      if (modal) {
        modal.status.hidden = true;
        modal.status.textContent = '';
      }
    }, 3200);
  }
}

function focusablesOf(root) {
  return [...root.querySelectorAll('button:not([disabled]):not([hidden]), input:not([disabled]):not([hidden]), textarea:not([disabled]):not([hidden])')]
    .filter((node) => node.offsetParent !== null);
}

function closeModal() {
  if (!modal || modal.root.hidden) return;
  clearTimeout(debounceTimer);
  clearTimeout(statusTimer);
  renderSeq++;
  modal.root.hidden = true;
  for (const node of modal.behind) node.inert = false;
  modal.behind = [];
  document.documentElement.classList.remove('sc-open');
  revokePreview();
  modal.img.removeAttribute('src');
  modal.noteInput.value = '';
  const returnFocus = state?.onClose;
  state = null;
  returnFocus?.();
}

/** 取与眼前选项一致的图。改动后新图还没出来就等它，不把旧图（可能带着刚关掉的想法）交出去。 */
async function freshBlob() {
  const current = state;
  while (state && state === current && !state.blob) {
    if (debounceTimer) schedulePaint(0);
    const painting = state.painting;
    await painting;
    if (state === current && !state.blob && !debounceTimer && painting === state.painting) throw new Error('图片生成失败');
  }
  if (!current || state !== current) throw new DOMException('已关上', 'AbortError');
  return current.blob;
}

async function paintNow() {
  if (!modal || !state) return;
  const seq = renderSeq;
  const waiting = state.prefs.font === 'kaiti' ? setTimeout(() => {
    if (seq !== renderSeq) return;
    modal.hint.hidden = false;
    modal.hint.textContent = '正在载入楷体…';
  }, 250) : 0;
  try {
    const shareUrl = state.canQr ? state.shareUrl : '';
    const { canvas, quoteCut, noteCut } = await renderShareCardCanvas(
      { ...state.payload, shareUrl, dateStr: state.dateStr },
      {
        theme: state.prefs.theme,
        font: state.prefs.font,
        size: state.prefs.size,
        note: state.noteText,
        showNote: state.showNote,
        showDate: state.prefs.showDate,
        showQr: state.canQr && state.prefs.showQr,
      },
    );
    if (seq !== renderSeq) return;
    const blob = await canvasToBlob(canvas);
    if (seq !== renderSeq) return;
    const preview = state.mobile ? await mobilePreview(blob, (quality) => canvasToBlob(canvas, 'image/jpeg', quality)) : null;
    if (seq !== renderSeq) return;

    revokePreview();
    state.previewUrl = preview || URL.createObjectURL(blob);
    modal.img.src = state.previewUrl;
    modal.img.alt = `《${state.payload.bookTitle}》书摘图片预览`;
    // 解码时浏览器可能仍显示旧图。等新像素就绪才重新放行长按。
    if (modal.img.decode) await modal.img.decode();
    if (seq !== renderSeq) return;
    modal.truncNote.textContent = [quoteCut && '原文只印前 1200 字', noteCut && `想法只印前 ${MAX_NOTE_RUNES} 字`].filter(Boolean).join('，');
    modal.truncNote.hidden = !modal.truncNote.textContent;

    state.blob = blob;
    state.share = state.mobile ? prepareShare(blob, state.filename) : null;
    syncActions();
  } catch (error) {
    if (seq !== renderSeq || !state) return;
    // 旧图与现在的选项对不上，收掉，免得长按存走。
    revokePreview();
    modal.img.removeAttribute('src');
    modal.hint.hidden = true;
    setStatus(error instanceof KaiFontError
      ? '楷体未能载入。再点一次「楷体」重试，或换用宋体。'
      : '图片没有生成成功，请换个背景或稍后再试。', true);
  } finally {
    clearTimeout(waiting);
    if (seq === renderSeq && modal) modal.stage.classList.remove('is-rendering');
  }
}

function schedulePaint(delay = 0) {
  clearTimeout(debounceTimer);
  debounceTimer = 0;
  if (!state) return;
  // 防抖等待期也要让上一次绘制失效，尤其是刚去掉想法时。
  renderSeq++;
  state.blob = null;
  state.share = null;
  modal.stage.classList.add('is-rendering');
  if (state.mobile) modal.shareBtn.disabled = modal.saveBtn.disabled = true;
  setStatus('');
  if (delay <= 0) state.painting = paintNow();
  else debounceTimer = setTimeout(() => schedulePaint(0), delay);
}

function syncControls() {
  if (!modal || !state) return;
  const { prefs } = state;
  const coverBg = resolveColor(state.payload.paper, '#355C6D');
  const coverFg = resolveColor(state.payload.ink, '#FCFBF7');

  for (const btn of modal.themeBtns) {
    const on = btn.dataset.theme === prefs.theme;
    btn.setAttribute('aria-pressed', String(on));
    if (btn.dataset.theme === 'benjuan') {
      btn.style.setProperty('--sw', coverBg);
      btn.style.setProperty('--sw-accent', coverFg);
    }
  }
  for (const btn of modal.fontBtns) btn.setAttribute('aria-pressed', String(btn.dataset.font === prefs.font));
  for (const btn of modal.sizeBtns) btn.setAttribute('aria-pressed', String(btn.dataset.size === prefs.size));

  modal.noteToggle.setAttribute('aria-pressed', String(state.showNote));
  modal.noteBox.hidden = !state.showNote;
  if (document.activeElement !== modal.noteInput) modal.noteInput.value = state.noteText;
  modal.dateToggle.setAttribute('aria-pressed', String(prefs.showDate));
  modal.qrToggle.hidden = !state.canQr;
  modal.qrToggle.setAttribute('aria-pressed', String(state.canQr && prefs.showQr));
}

function downloadBlob(blob, filename) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  a.rel = 'noopener';
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

// 原图与编辑页共用同一个 img，来回切换不重画、不丢输入。
function syncActions() {
  const { mobile, view, share, blob } = state;
  const original = view !== 'edit';
  modal.panel.classList.toggle('is-original', original);
  modal.title.textContent = view === 'save' ? '保存到相册' : '分享图片';
  modal.options.hidden = original;
  modal.backBtn.hidden = !original;
  modal.shareBtn.hidden = !mobile || (original && !share);
  modal.shareLabel.textContent = original ? '系统分享' : '分享图片';
  modal.saveBtn.hidden = original;
  modal.saveBtn.textContent = mobile ? '保存到相册' : '保存图片';
  modal.saveBtn.classList.toggle('primary', !mobile);
  modal.shareBtn.disabled = modal.saveBtn.disabled = mobile && !blob;
  modal.copyBtn.hidden = !canCopyImage() || (mobile && (!original || !!share));
  modal.hint.hidden = !mobile;
  if (mobile) modal.hint.textContent = blob ? shareHint(view, !!share, navigator.userAgent) : '正在生成图片…';
}

function switchView(view) {
  const previous = state.view;
  state.view = view;
  if (view === 'edit' && !state.share) state.share = prepareShare(state.blob, state.filename);
  setStatus('');
  syncActions();
  modal.stage.scrollTop = 0;
  const trigger = previous === 'save' ? modal.saveBtn : modal.shareBtn;
  (view === 'edit' ? trigger : modal.backBtn).focus({ preventScroll: true });
}

async function shareImage() {
  const current = state;
  // 连点只认第一下。有的系统分享完一直不回音，过一秒再点仍要有反应，浏览器报错就退回长按。
  if (!current?.blob || performance.now() - current.sharedAt < 1000) return;
  if (!current.share) return switchView('share');
  const data = current.share;
  // 必须在这次点按里直接唤起系统菜单，等异步绘图后再调会丢失手势授权。
  current.sharedAt = performance.now();
  try {
    await navigator.share(data);
  } catch (err) {
    if (err?.name === 'AbortError' || state !== current || current.share !== data) return;
    current.share = null;
    switchView(current.view === 'save' ? 'save' : 'share');
    setStatus('暂时无法打开系统分享。', true);
  }
}

function buildModal() {
  const root = el('div', 'sc-overlay');
  root.hidden = true;
  root.setAttribute('role', 'dialog');
  root.setAttribute('aria-modal', 'true');
  root.setAttribute('aria-labelledby', 'sc-title');

  const panel = el('div', 'sc-panel');

  const head = el('header', 'sc-head');
  const title = Object.assign(el('h2', '', '分享图片'), { id: 'sc-title' });
  const closeBtn = Object.assign(el('button', 'plain sign shut sc-close'), { type: 'button', title: '关上' });
  closeBtn.setAttribute('aria-label', '关上');
  closeBtn.append(icon('shut'));
  closeBtn.addEventListener('click', closeModal);
  head.append(title, closeBtn);

  const body = el('div', 'sc-body');

  // 左侧 / 上方：高清 PNG 预览区
  const stage = el('div', 'sc-stage');
  const frame = el('div', 'sc-frame');
  const img = Object.assign(document.createElement('img'), { className: 'sc-img', decoding: 'async' });
  frame.append(img);
  const hint = el('p', 'sc-hint');
  hint.id = 'sc-hint';
  img.setAttribute('aria-describedby', hint.id);
  const truncNote = el('p', 'sc-trunc');
  truncNote.hidden = true;
  stage.append(frame, truncNote);

  // 右侧 / 下方：控制栏
  const side = el('div', 'sc-side');

  // 1. 六版背景色卡
  const themeSec = el('section', 'sc-group');
  themeSec.append(el('h3', 'sc-label', '背景'));
  const themeGrid = el('div', 'sc-themes');
  themeGrid.setAttribute('role', 'group');
  themeGrid.setAttribute('aria-label', '选择背景风格');
  const themeBtns = THEMES.map((t) => {
    const b = Object.assign(el('button', 'sc-swatch'), { type: 'button' });
    b.dataset.theme = t.id;
    b.setAttribute('aria-pressed', 'false');
    b.style.setProperty('--sw', t.swatch);
    b.style.setProperty('--sw-accent', t.accent);
    b.title = `${t.name} · ${t.note}`;
    const chip = el('span', 'sc-chip');
    chip.setAttribute('aria-hidden', 'true');
    const name = el('span', 'sc-swatch-name', t.name);
    b.append(chip, name);
    b.addEventListener('click', () => {
      if (!state || state.prefs.theme === t.id) return;
      state.prefs = { ...state.prefs, theme: t.id };
      savePrefs(state.prefs);
      syncControls();
      schedulePaint(0);
    });
    themeGrid.append(b);
    return b;
  });
  themeSec.append(themeGrid);

  // 2. 字体与字号分段控件
  const typoRow = el('div', 'sc-row');

  const fontSec = el('div', 'sc-group');
  fontSec.append(el('h3', 'sc-label', '字体'));
  const fontSeg = el('div', 'sc-seg');
  fontSeg.setAttribute('role', 'group');
  fontSeg.setAttribute('aria-label', '字体');
  const fontBtns = [['serif', '宋体'], ['kaiti', '楷体']].map(([val, label]) => {
    const b = Object.assign(el('button', '', label), { type: 'button' });
    b.dataset.font = val;
    b.setAttribute('aria-pressed', 'false');
    b.addEventListener('click', () => {
      // 没画成时再点一次同一种字体就是重试。
      if (!state || (state.prefs.font === val && state.blob)) return;
      state.prefs = { ...state.prefs, font: val };
      savePrefs(state.prefs);
      syncControls();
      schedulePaint(0);
    });
    fontSeg.append(b);
    return b;
  });
  fontSec.append(fontSeg);

  const sizeSec = el('div', 'sc-group');
  sizeSec.append(el('h3', 'sc-label', '字号'));
  const sizeSeg = el('div', 'sc-seg');
  sizeSeg.setAttribute('role', 'group');
  sizeSeg.setAttribute('aria-label', '字号');
  const sizeBtns = [['md', '中'], ['lg', '大']].map(([val, label]) => {
    const b = Object.assign(el('button', '', label), { type: 'button' });
    b.dataset.size = val;
    b.setAttribute('aria-pressed', 'false');
    b.addEventListener('click', () => {
      if (!state || state.prefs.size === val) return;
      state.prefs = { ...state.prefs, size: val };
      savePrefs(state.prefs);
      syncControls();
      schedulePaint(0);
    });
    sizeSeg.append(b);
    return b;
  });
  sizeSec.append(sizeSeg);
  typoRow.append(fontSec, sizeSec);

  // 3. 卡片元素开关（想法/笔记、日期、二维码）
  const optSec = el('section', 'sc-group');
  const toggles = el('div', 'sc-toggles');
  toggles.setAttribute('role', 'group');
  toggles.setAttribute('aria-label', '图片内容');
  const makeToggle = (label, key) => {
    const button = Object.assign(el('button', 'sc-toggle', label), { type: 'button' });
    button.addEventListener('click', () => {
      if (!state) return;
      if (key === 'showNote') {
        state.showNote = !state.showNote;
      } else {
        state.prefs = { ...state.prefs, [key]: !state.prefs[key] };
        savePrefs(state.prefs);
      }
      syncControls();
      if (key === 'showNote' && state.showNote && !state.noteText) noteInput.focus({ preventScroll: true });
      schedulePaint(0);
    });
    toggles.append(button);
    return button;
  };
  const noteToggle = makeToggle('附带想法', 'showNote');
  const dateToggle = makeToggle('日期', 'showDate');
  const qrToggle = makeToggle('原文二维码', 'showQr');

  const noteBox = el('div', 'sc-note-box');
  noteBox.id = 'sc-note-box';
  noteToggle.setAttribute('aria-controls', noteBox.id);
  noteBox.hidden = true;
  const noteInput = Object.assign(document.createElement('textarea'), {
    className: 'sc-note-input',
    rows: 2,
    maxLength: MAX_NOTE_RUNES,
    placeholder: '写一句此时的想法（仅印在本次卡片上）',
  });
  noteInput.setAttribute('aria-label', '附带想法');
  noteInput.addEventListener('input', () => {
    if (!state) return;
    state.noteText = noteInput.value;
    schedulePaint(120);
  });
  noteBox.append(noteInput);
  optSec.append(toggles, noteBox);

  // 4. 状态提示与操作按钮
  const status = el('p', 'sc-status');
  status.setAttribute('role', 'status');
  status.hidden = true;

  const actions = el('div', 'sc-actions');
  const shareBtn = Object.assign(el('button', 'button primary sc-share'), { type: 'button' });
  const shareLabel = el('span');
  shareBtn.append(icon('share'), shareLabel);
  shareBtn.addEventListener('click', shareImage);
  const backBtn = Object.assign(el('button', 'button', '返回编辑'), { type: 'button' });
  backBtn.setAttribute('aria-describedby', hint.id);
  backBtn.addEventListener('click', () => switchView('edit'));

  const saveBtn = Object.assign(el('button', 'button primary', '保存图片'), { type: 'button' });
  saveBtn.addEventListener('click', async () => {
    if (!state) return;
    if (state.mobile) return switchView('save');
    const { filename } = state;
    try {
      downloadBlob(await freshBlob(), filename);
      setStatus('已开始下载图片');
    } catch (err) {
      if (err?.name !== 'AbortError') setStatus('图片没有生成成功，请稍后再试。', true);
    }
  });

  const copyBtn = Object.assign(el('button', 'button', '复制图片'), { type: 'button' });
  copyBtn.hidden = !canCopyImage();
  copyBtn.addEventListener('click', async () => {
    if (!state) return;
    try {
      // Safari 只认点击当下发起的写入，图还没好就把 Promise 交给它。
      await navigator.clipboard.write([new ClipboardItem({ 'image/png': state.blob ?? freshBlob() })]);
      setStatus('图片已复制，可直接粘贴发送');
    } catch {
      if (!state) return;
      setStatus('当前浏览器不允许直接复制图片，请保存或长按图片。', true);
    }
  });

  actions.append(shareBtn, saveBtn, copyBtn, backBtn);
  // 选项多了自己滚，操作按钮始终留在底边。
  const options = el('div', 'sc-options');
  options.append(themeSec, typoRow, optSec);
  const foot = el('div', 'sc-foot');
  foot.append(hint, status, actions);
  side.append(options, foot);
  body.append(stage, side);
  panel.append(head, body);
  root.append(panel);

  root.addEventListener('click', (e) => {
    if (e.target === root) closeModal();
  });

  document.addEventListener('keydown', (e) => {
    // 输入法组词时的 Esc 是取消候选，不关面板。
    if (!modal || modal.root.hidden || e.isComposing) return;
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      if (state.view === 'edit') closeModal();
      else switchView('edit');
      return;
    }
    if (e.key === 'Tab') {
      const items = focusablesOf(modal.panel);
      if (!items.length) return;
      const first = items[0];
      const last = items.at(-1);
      if (!modal.panel.contains(document.activeElement)) {
        e.preventDefault();
        (e.shiftKey ? last : first).focus();
      } else if (e.shiftKey && document.activeElement === first) {
        e.preventDefault();
        last.focus();
      } else if (!e.shiftKey && document.activeElement === last) {
        e.preventDefault();
        first.focus();
      }
    }
  });

  document.addEventListener('dengxia:panel', (e) => {
    if (e.detail !== 'share-card' && modal && !modal.root.hidden) closeModal();
  });

  document.body.append(root);
  return {
    behind: [], root, panel, title, closeBtn, stage, img, truncNote, options, hint,
    themeBtns, fontBtns, sizeBtns,
    noteToggle, noteBox, noteInput, dateToggle, qrToggle,
    status, shareBtn, shareLabel, saveBtn, copyBtn, backBtn,
  };
}

/**
 * 打开书摘图片分享预览面板。
 * payload: { quote, note, bookTitle, chapterTitle, author, lang, paper, ink, coverUrl, isPublic, sharePath, parts }
 */
export function openShareCard(payload, onClose) {
  if (!payload?.quote || !String(payload.quote).trim()) return;
  modal ??= buildModal();
  const prefs = loadPrefs();
  const dateStr = formatCardDate();
  const shareUrl = buildShareUrl({
    isPublic: Boolean(payload.isPublic),
    origin: location.origin,
    sharePath: payload.sharePath,
    parts: payload.parts,
  });
  const initialNote = String(payload.note || '').trim();

  revokePreview();
  state = {
    payload,
    prefs,
    dateStr,
    shareUrl,
    canQr: Boolean(shareUrl),
    showNote: Boolean(initialNote),
    noteText: initialNote,
    filename: sanitizeFilename(payload.bookTitle, dateStr),
    mobile: matchMedia('(pointer: coarse), (hover: none)').matches || /Android|iPhone|iPad|iPod|Mobile/i.test(navigator.userAgent),
    view: 'edit',
    share: null,
    sharedAt: -Infinity,
    blob: null,
    painting: null,
    previewUrl: '',
    onClose,
  };

  setStatus('');
  syncControls();
  syncActions();
  modal.stage.scrollTop = modal.options.scrollTop = 0;
  // 上一张不留在新面板里闪一下。
  modal.img.removeAttribute('src');
  modal.img.alt = '';
  modal.truncNote.hidden = true;
  modal.root.hidden = false;
  if (!modal.behind.length) {
    modal.behind = [...document.body.children].filter((node) => node !== modal.root && !node.inert);
    for (const node of modal.behind) node.inert = true;
  }
  document.documentElement.classList.add('sc-open');
  modal.closeBtn.focus({ preventScroll: true });
  schedulePaint(0);
}
