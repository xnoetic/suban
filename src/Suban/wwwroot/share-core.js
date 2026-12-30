// 划线给谁看、草稿与发表状态。纯函数，同步、签条和工作台共用。
const OPENNESS = ['private', 'anonymous', 'public'];
const MAX_NOTE = 2000;
const MAX_LINKS = 2;
const LINK_RE = /https?:\/\/|www\./gi;

/** 几条并到一起，按最严的那一条；没写和不认得的都算私密，所以并来并去不会把谁的笔记公开出去。 */
export const strictest = (each) => OPENNESS[Math.min(...each.map((v) => Math.max(0, OPENNESS.indexOf(v))))] ?? 'private';

/** 是否处于未发表草稿态（新建待发表，或已发表后有未提交修改）。 */
export const isDraft = (mark) => Boolean(mark && (mark.draft === true || typeof mark.draft === 'string'));

/** 供编辑区显示的最新文字：已发表想法有未发表修改时取草稿文字，否则取已保存笔记。 */
export const draftNote = (mark) => (typeof mark?.draft === 'string' ? mark.draft : (mark?.note ?? ''));

/** 校验公开想法的硬限制（与服务端 Admittance 一致）。 */
export function fitsPublic(note) {
  const text = `${note ?? ''}`.trim();
  if (!text) return { ok: false, error: '先写下想法再发表' };
  if ([...text].length > MAX_NOTE) return { ok: false, error: `公开想法请控制在 ${MAX_NOTE} 字以内` };
  if ((text.match(LINK_RE) ?? []).length > MAX_LINKS) return { ok: false, error: `公开想法里最多放 ${MAX_LINKS} 个链接` };
  return { ok: true };
}

/**
 * 改写笔记正文：默认公开或已有公开想法时先暂存草稿，点对勾发表后才对外公开。
 * 共享关着时没有对勾可点，草稿也不会同步，所以改了字就直接存下并收回私密。
 */
export function editNote(mark, text, { defaultPublic = false, sharing = true } = {}) {
  const next = `${text ?? ''}`.trim();
  const seen = strictest([mark.visibility]);
  if (seen === 'public') {
    const { draft: _, ...rest } = mark;
    if (next === (mark.note ?? '')) return rest;
    if (sharing) return { ...rest, draft: next };
  }
  const { draft: _, visibility: __, moderation: ___, ...rest } = mark;
  if (!next) {
    // 草稿本来是要公开的，字删光了就还是匿名划线；再写时照样先进草稿。
    const open = seen !== 'private' || mark.draft === true;
    return { ...rest, note: '', ...(open && { visibility: 'anonymous' }) };
  }
  const wasEmpty = !(mark.note ?? '');
  const stagePublic = (sharing && mark.draft === true) || (wasEmpty && seen === 'anonymous' && defaultPublic);
  if (stagePublic) return { ...rest, note: next, draft: true };
  return { ...rest, note: next, ...(seen === 'anonymous' && { visibility: 'anonymous' }) };
}

/** 换一种可见性。切到「公开想法」时先进入未发表草稿态，需点对勾才发表；切回私密/匿名时直接提交并清除草稿。 */
export function shared(mark, visibility) {
  const { visibility: _, moderation, draft: __, ...rest } = mark;
  const text = draftNote(mark).trim();
  const wanted = strictest([visibility]);
  if (wanted === 'public') {
    if (!text) return { ...rest, note: '', visibility: 'anonymous' };
    if (strictest([mark.visibility]) === 'public') return { ...mark };
    return { ...rest, note: text, draft: true };
  }
  if (wanted === 'private') return { ...rest, note: text };
  return { ...rest, note: text, visibility: wanted };
}

/** 点对勾正式发表想法（或清空已发表想法收回为匿名划线）。 */
export function publish(mark) {
  const { visibility: _, moderation: __, draft: ___, ...rest } = mark;
  const text = draftNote(mark).trim();
  if (!text) {
    if (strictest([mark.visibility]) === 'public') return { ok: true, cleared: true, mark: { ...rest, note: '', visibility: 'anonymous' } };
    return { ok: false, error: '先写下想法再发表' };
  }
  const fit = fitsPublic(text);
  if (!fit.ok) return fit;
  return { ok: true, cleared: false, mark: { ...rest, note: text, visibility: 'public' } };
}

/** 可见性眼睛图示与提示文案：睁眼（eye）表示别人看得到，闭眼（lid）表示别人看不到。 */
export function standingInfo(mark) {
  const seen = strictest([mark?.visibility]);
  if (seen === 'public') {
    if (typeof mark?.draft === 'string') return { icon: 'lid', text: '未发表的想法', label: ['hidden', 'removed'].includes(mark.moderation) ? '有未发表的修改，旧版已被折叠或下架' : '有未发表的修改，目前别人仍看到旧版' };
    if (mark?.moderation === 'hidden') return { icon: 'lid', text: '已折叠', label: '已折叠，别人看不到' };
    if (mark?.moderation === 'removed') return { icon: 'lid', text: '已下架', label: '已下架，别人看不到' };
    if (mark?.moderation === 'pending') return { icon: 'lid', text: '等放行', label: '等放行，现在只有你看得到' };
    return { icon: 'eye', text: '', label: '公开，别人看得到' };
  }
  if (mark?.draft === true) return { icon: 'lid', text: '未发表的想法', label: '未发表的想法，只有你看得到' };
  if (seen === 'anonymous') return { icon: 'lid', text: '', label: '仅匿名计入热划，想法别人看不到' };
  return { icon: 'lid', text: '', label: '仅自己可见，别人看不到' };
}

/** 兼容旧调用：返回当前可见性状态可读说明。 */
export function standing(mark) {
  const info = standingInfo(mark);
  return info.text || info.label;
}
