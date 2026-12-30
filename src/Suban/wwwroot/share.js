// 签条和工作台上的「谁能看到」、发表草稿按钮与点赞人查看。同步与共读开启、且读者未关闭共享时露出（#sync-state 里有 community）。
import { icon } from './icon.js';
import { answerOf, request } from './request.js';
import { draftNote, editNote, isDraft, publish, shared, standingInfo, strictest } from './share-core.js';

const sharing = (() => { try { return JSON.parse(document.getElementById('sync-state')?.textContent ?? 'null')?.community ?? null; } catch { return null; } })();
const CHOICES = [['private', '仅自己可见'], ['anonymous', '匿名参与热划'], ['public', '公开想法']];

export const canShare = () => sharing !== null && sharing.visibility !== 'private';
export const defaultPublic = () => sharing?.visibility === 'public';
/** 新划的一处用哪一档。默认开着共享时：纯划线匿名参与热划，写下想法后先进草稿，点对勾才正式公开。 */
export const usual = () => {
  if (!canShare()) return 'private';
  return sharing.visibility === 'public' || sharing.visibility === 'anonymous' ? 'anonymous' : 'private';
};

const el = (tag, className = '', textContent = '') => Object.assign(document.createElement(tag), { className, textContent });

/** 拉取本人有赞的公开想法汇总（book 为空时返回全部可见书目），失败返回空表不打扰阅读。 */
export async function loadMyLikes(book = '') {
  if (!canShare()) return {};
  try {
    const q = book ? `?book=${encodeURIComponent(book)}` : '';
    const r = await fetch(`/api/community/mine/likes${q}`, { cache: 'no-store', redirect: 'error' });
    if (!r.ok) return {};
    const data = await r.json();
    return data && typeof data.likes === 'object' && data.likes ? data.likes : {};
  } catch {
    return {};
  }
}

/** 想法主人的点赞数徽章 + 点击展开/收起点赞人名单。 */
export function likePill(uid, count, { onResize, host } = {}) {
  const wrap = el('span', 'like-owner');
  const btn = Object.assign(el('button', 'plain like-pill'), { type: 'button' });
  btn.setAttribute('aria-expanded', 'false');
  const num = el('span', 'like-count', String(count));
  btn.append(icon('like'), num);
  btn.title = `${count} 人点赞，点击查看`;
  btn.setAttribute('aria-label', `${count} 人点赞，点击查看点赞的人`);
  wrap.append(btn);

  let panel = null;
  let loaded = false;
  let loading = false;

  const resize = () => {
    onResize?.();
    dispatchEvent(new Event('dengxia:share-resize'));
  };

  btn.addEventListener('pointerdown', (e) => e.preventDefault());
  btn.addEventListener('click', async () => {
    const open = btn.getAttribute('aria-expanded') === 'true';
    if (open) {
      btn.setAttribute('aria-expanded', 'false');
      if (panel) panel.hidden = true;
      resize();
      return;
    }
    btn.setAttribute('aria-expanded', 'true');
    if (!panel) {
      panel = el('div', 'likers-box');
      panel.setAttribute('role', 'region');
      panel.setAttribute('aria-label', '点赞的人');
      if (host) host.append(panel);
      else wrap.after(panel);
    }
    panel.hidden = false;
    if (loaded || loading) {
      resize();
      return;
    }
    loading = true;
    panel.replaceChildren(el('p', 'likers-empty', '正在取…'));
    resize();
    try {
      const r = await fetch(`/api/community/marks/${uid}/likes`, { cache: 'no-store', redirect: 'error' });
      if (!r.ok) throw new Error();
      const data = await r.json();
      if (!panel.isConnected) return;
      const list = Array.isArray(data.likers) ? data.likers : [];
      if (typeof data.likes === 'number') {
        num.textContent = String(data.likes);
        btn.title = `${data.likes} 人点赞，点击查看`;
        btn.setAttribute('aria-label', `${data.likes} 人点赞，点击查看点赞的人`);
      }
      if (!list.length) {
        panel.replaceChildren(el('p', 'likers-empty', '暂时还没有人点赞。'));
      } else {
        const ul = el('ul', 'likers-list');
        for (const who of list) {
          const li = el('li');
          li.append(el('span', 'likers-pen', who.pen || '灯下读者'));
          if (who.at) li.append(Object.assign(el('time', '', new Date(who.at).toLocaleDateString('zh-CN')), { dateTime: who.at }));
          ul.append(li);
        }
        panel.replaceChildren(ul);
        if (data.more) panel.append(el('p', 'likers-more', `仅列最近 ${list.length} 位，共 ${data.likes} 人点赞。`));
      }
      loaded = true;
    } catch {
      if (panel.isConnected) panel.replaceChildren(el('p', 'likers-empty', '没有取到点赞名单，请稍后再试。'));
    } finally {
      loading = false;
      resize();
    }
  });

  return Object.assign(wrap, {
    cleanup() { panel?.remove(); panel = null; },
  });
}

/** 做一行。change(next) 收到换过可见性或正式发表后的那一条，没存下就返回 false；update 在笔记或审核变了以后重画。 */
export function shareRow(change) {
  const row = el('div', 'share');
  const pick = el('select', 'share-pick');
  pick.setAttribute('aria-label', '谁能看到');
  for (const [value, name] of CHOICES) pick.append(new Option(name, value));

  const state = el('span', 'share-state');
  const eyeBox = el('span', 'share-eye');
  const labelBox = el('span', 'share-label');
  state.append(eyeBox, labelBox);

  const pub = Object.assign(el('button', 'plain sign share-publish'), { type: 'button', hidden: true });
  pub.append(icon('done'));
  pub.title = '发表想法';
  pub.setAttribute('aria-label', '发表想法');

  const likesSlot = el('span', 'share-likes');
  const notice = el('span', 'share-notice');
  notice.setAttribute('role', 'status');
  notice.setAttribute('aria-live', 'polite');

  row.append(pick, state, pub, likesSlot, notice);

  let mark = null;
  let eyeName = '';
  let likeInfo = null;
  let activePill = null;
  let flashTimer = 0;
  let turn = 0; // 第几句提示；后来又说了别的，等回来的旧结果就不再说

  function flash(message, isError = false, stay = false) {
    turn++;
    clearTimeout(flashTimer);
    notice.textContent = message;
    notice.classList.toggle('is-error', isError);
    dispatchEvent(new Event('dengxia:share-resize'));
    if (message && !stay) {
      flashTimer = setTimeout(() => {
        notice.textContent = '';
        notice.classList.remove('is-error');
        dispatchEvent(new Event('dengxia:share-resize'));
      }, isError ? 4000 : 2600);
    }
  }

  function renderLikes() {
    const show = likeInfo && likeInfo.likes > 0 && mark && strictest([mark.visibility]) === 'public';
    if (!show) {
      if (activePill) { activePill.cleanup(); activePill = null; }
      likesSlot.replaceChildren();
      likesSlot.hidden = true;
      return;
    }
    likesSlot.hidden = false;
    if (activePill && activePill.dataset.uid === String(likeInfo.uid) && activePill.dataset.likes === String(likeInfo.likes)) return;
    if (activePill) activePill.cleanup();
    activePill = likePill(likeInfo.uid, likeInfo.likes, { host: row });
    activePill.dataset.uid = String(likeInfo.uid);
    activePill.dataset.likes = String(likeInfo.likes);
    likesSlot.replaceChildren(activePill);
  }

  function update(next) {
    mark = next;
    const now = strictest([mark.visibility]);
    const draft = isDraft(mark);
    const hasText = Boolean(draftNote(mark).trim());
    pick.value = draft ? 'public' : now;
    pick.options[2].disabled = !hasText && now !== 'public';
    row.dataset.visibility = now;
    row.dataset.draft = draft ? '1' : '0';

    const info = standingInfo(mark);
    row.dataset.eye = info.icon;
    if (eyeName !== info.icon) {
      eyeName = info.icon;
      eyeBox.replaceChildren(icon(info.icon));
    }
    if (labelBox.textContent !== info.text) labelBox.textContent = info.text;
    state.title = info.label;
    state.setAttribute('aria-label', info.label);

    pub.hidden = !draft;
    renderLikes();
  }

  async function doPublish() {
    if (!mark || !isDraft(mark)) return;
    const res = publish(mark);
    if (!res.ok) {
      flash(res.error, true);
      return;
    }
    // 对勾发表后就收起，键盘焦点先挪到旁边；等收起了再挪，下拉框也已经跟着签条隐去了。
    if (document.activeElement === pub) pick.focus({ preventScroll: true });
    if (change(res.mark) === false) return; // 没存下，由外面说明
    if (res.cleared) return flash('已收回为匿名划线');
    // 账户收下以后别人才看得到，没收下不先说成了。
    flash('正在发表…', false, true);
    const now = turn;
    const got = await Promise.resolve(window.__dengxiaSync?.sent(res.mark.id)).catch(() => 'waiting');
    if (now !== turn) return;
    if (got === 'sent') flash(mark.moderation ? standingInfo(mark).label : '已发表，别人看得到');
    else flash(got === 'refused' ? '没能发表，请改一改再试' : got === 'changed' ? '这条在别处也改过，请看过再发表' : '还没送到，同步以后别人才看得到', true);
  }

  // 防止点击发表按钮时先触发签条 textarea 的 focusout 收起
  pub.addEventListener('pointerdown', (e) => e.preventDefault());
  pub.addEventListener('click', doPublish);

  pick.addEventListener('change', () => {
    const next = shared(mark, pick.value);
    if (change(next) === false) return;
    if (pick.value === 'public' && isDraft(next)) flash('点击对勾即可发表');
    else flash('');
    dispatchEvent(new Event('dengxia:share-resize'));
  });

  function setLikes(info) {
    likeInfo = info ?? null;
    renderLikes();
  }

  return Object.assign(row, { update, setLikes, flash, publish: doPublish });
}

/** 发一次改动。做不成的抛出一句能直接给读者看的话。 */
export async function tell(method, url, value) {
  let r;
  try {
    r = await request(method, url, value);
  } catch { throw new Error('没有连上，请稍后再试。'); }
  const said = await answerOf(r);
  if (r.ok) return said;
  throw Object.assign(new Error(r.status === 401 ? '登录以后才能这样做。' : r.status === 429 ? '做得太勤了，过一会儿再试。' : `${said?.error ?? '没有做成，请稍后再试'}`.replace(/。?$/, '。')), { status: r.status });
}
