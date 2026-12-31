// 《S.》式书页夹片系统：纸边外沿签耳、互动图解/四柱命例/跨书互引/本卷校记簿四类真实夹片，支持抽出停靠、3D 翻面与多看式全屏精看。
import { icon } from './icon.js';
import { bring, closeOnOtherPanel, focusPassage, makeRoom, openPanel, revealPassage } from './reader-ui.js';
import { paged } from './flow.js';
import { availableInsertTabs, filterVariants, visibleVariantFilters } from './inserts-core.js';
import { getReaderMeta, getVariantsSync, loadVariants, variantCount } from './reader-meta.js';

const text = document.querySelector('.text');
const page = document.querySelector('.page');
const metaEl = document.getElementById('reader-meta');

if (text && page && metaEl) {
  const meta = getReaderMeta();

  const FIG_NAMES = {
    shengke: '五行生克',
    hetu: '生数与成数',
    ganhe: '十干合化',
    zhi: '十二支冲合',
    nayin: '六十甲子纳音',
  };

  const figures = [...text.querySelectorAll('.fig[data-fig]')];
  const cases = [...text.querySelectorAll('.case')];
  const xrefs = Array.isArray(meta.xrefs) ? meta.xrefs : [];
  const totalVariants = variantCount();

  const tabs = availableInsertTabs({
    figureCount: figures.length,
    caseCount: cases.length,
    xrefCount: xrefs.length,
    variantCount: totalVariants,
  });

  if (tabs.length > 0) {
    const mobileQuery = matchMedia('(max-width: 999px)');
    const railHideQuery = matchMedia('(max-width: 1199px)');
    const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
    const scrollBehavior = () => (reduceMotion.matches ? 'auto' : 'smooth');

    /* ==== 1. 夹片抽屉与全屏图解容器 ==== */
    const drawer = document.createElement('aside');
    drawer.id = 'insert-drawer';
    drawer.className = 'insert-drawer';
    drawer.setAttribute('role', 'dialog');
    drawer.setAttribute('aria-modal', 'false');
    drawer.setAttribute('aria-label', '书页夹片');
    drawer.hidden = true;
    drawer.innerHTML = `
      <div class="insert-head">
        <strong class="insert-title"></strong>
        <div class="insert-head-actions">
          <button type="button" class="plain insert-zoom" hidden>全屏精看</button>
          <button type="button" class="plain insert-flip" hidden aria-pressed="false">翻面</button>
          <button type="button" class="plain sign shut insert-close" title="关上" aria-label="关上夹片"></button>
        </div>
      </div>
      <div class="insert-stage">
        <div class="insert-card">
          <div class="insert-face insert-front"></div>
          <div class="insert-face insert-back"></div>
        </div>
      </div>
    `;
    document.body.append(drawer);

    const toc = document.querySelector('.toc');
    const stage = drawer.querySelector('.insert-stage');
    const titleEl = drawer.querySelector('.insert-title');
    const zoomBtn = drawer.querySelector('.insert-zoom');
    const flipBtn = drawer.querySelector('.insert-flip');
    const closeBtn = drawer.querySelector('.insert-close');
    closeBtn.append(icon('shut'));
    const cardEl = drawer.querySelector('.insert-card');
    const frontEl = drawer.querySelector('.insert-front');
    const backEl = drawer.querySelector('.insert-back');

    // 多看式全屏交互图遮罩
    const lightbox = document.createElement('dialog');
    lightbox.className = 'fig-lightbox';
    lightbox.setAttribute('role', 'dialog');
    lightbox.setAttribute('aria-modal', 'true');
    lightbox.setAttribute('aria-label', '互动图解全屏查看');
    lightbox.innerHTML = `
      <div class="fig-lightbox-bar">
        <strong class="fig-lightbox-title"></strong>
        <button type="button" class="plain sign shut fig-lightbox-close" title="退出全屏" aria-label="退出全屏"></button>
      </div>
      <div class="fig-lightbox-body"></div>
    `;
    lightbox.querySelector('.fig-lightbox-close').append(icon('shut'));
    document.body.append(lightbox);

    let activeState = null; // { kind, index, trigger }

    /* ==== 2. 宽屏纸边外沿签耳 + 窄屏页眉快捷入口 ==== */
    const tabRail = document.createElement('div');
    tabRail.className = 'insert-tabs';
    tabRail.setAttribute('role', 'group');
    tabRail.setAttribute('aria-label', '书页夹片');
    for (const t of tabs) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'insert-tab';
      btn.dataset.kind = t.kind;
      btn.dataset.tone = t.tone;
      btn.setAttribute('aria-expanded', 'false');
      btn.setAttribute('aria-controls', drawer.id);
      const label = document.createElement('span');
      label.textContent = t.label;
      btn.append(label);
      btn.addEventListener('click', () => {
        if (!drawer.hidden && activeState?.kind === t.kind) closeDrawer({ restoreFocus: true });
        else openInsert(t.kind, 0, btn);
      });
      tabRail.append(btn);
    }
    page.append(tabRail);

    function fit() {
      if (!railHideQuery.matches) {
        // 翻页阅读的纸是外面那一层，.page 跟着往左走
        const sheet = paged() ? page.parentElement : page;
        const edge = Math.min(sheet.getBoundingClientRect().right, document.documentElement.clientWidth - tabRail.offsetWidth - 8);
        tabRail.style.left = `${Math.round(edge)}px`;
      }
      if (drawer.hidden) return;
      // 宽屏借用目录栏。正文与旁批都留在原处，便于边读边对照。
      if (toc) toc.inert = !mobileQuery.matches && !paged();
      const beside = paged() && !mobileQuery.matches ? Math.min(416, innerWidth * 0.36) : 0;
      drawer.style.setProperty('--insert-space', `${beside || text.getBoundingClientRect().left - 32}px`);
      makeRoom(beside && beside + 16);
    }
    const resize = new ResizeObserver(fit);
    resize.observe(page);
    resize.observe(text);
    resize.observe(page.parentElement);
    addEventListener('resize', fit);
    document.addEventListener('dengxia:flow-change', () => { closeDrawer(); fit(); });
    fit();

    // 服务端先排好页眉的高度，脚本接手后再露出可用的按钮。
    const quickBar = page.querySelector('.insert-quick-links');
    if (quickBar) {
      for (const button of quickBar.querySelectorAll('button'))
        button.addEventListener('click', () => openInsert(button.dataset.kind, 0, button));
      quickBar.hidden = false;
    }

    // 为文内每个互动图解和四柱命例右上角注入「抽出对照 / 钉作夹片」轻按钮
    figures.forEach((figEl, idx) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'insert-pin-btn';
      btn.textContent = '抽出对照';
      btn.addEventListener('click', () => openInsert('figure', idx, btn));
      figEl.prepend(btn);
    });

    cases.forEach((caseEl, idx) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'insert-pin-btn';
      btn.textContent = '钉作夹片';
      btn.addEventListener('click', () => openInsert('case', idx, btn));
      const bar = caseEl.querySelector('.case-bar');
      if (bar) bar.append(btn);
      else caseEl.prepend(btn);
    });

    const triggers = [...page.querySelectorAll('.insert-quick-btn, .insert-pin-btn')];
    for (const b of triggers) {
      b.setAttribute('aria-haspopup', 'dialog');
      b.setAttribute('aria-controls', drawer.id);
    }

    /* ==== 3. 辅助：查找某块的前一段真实原文依据与所在章题 ==== */
    function nearestContextText(el) {
      let cur = el.previousElementSibling ?? el.closest('.par-row')?.previousElementSibling;
      while (cur) {
        if (cur.matches('.par-row')) cur = [...cur.querySelectorAll('.par-primary > p[data-at]')].at(-1) ?? cur;
        if (cur.matches('p[data-at]')) return [...cur.textContent.trim()].slice(0, 140).join('');
        cur = cur.previousElementSibling ?? cur.closest('.par-row')?.previousElementSibling;
      }
      return '';
    }

    function nearestHeadingText(el) {
      let cur = el.previousElementSibling ?? el.closest('.par-row')?.previousElementSibling;
      while (cur) {
        if (cur.matches('.par-row')) cur = [...cur.querySelectorAll('.par-primary > :is(h2, h3)')].at(-1) ?? cur;
        if (cur.matches('h2, h3')) return cur.textContent.trim();
        cur = cur.previousElementSibling ?? cur.closest('.par-row')?.previousElementSibling;
      }
      return text.dataset.title || '';
    }

    function jumpToElement(targetEl) {
      if (!targetEl) return;
      closeDrawer();
      revealPassage([targetEl]);
      focusPassage(targetEl);
      bring(targetEl, { behavior: scrollBehavior() });
      targetEl.classList.add('insert-flash');
      setTimeout(() => targetEl.classList.remove('insert-flash'), 1800);
    }

    /* ==== 4. 四类真实夹片渲染器 ==== */

    function setFlipped(flipped) {
      frontEl.inert = flipped;
      backEl.inert = !flipped;
      stage.scrollTop = backEl.scrollTop = 0;
      cardEl.classList.toggle('is-flipped', flipped);
      flipBtn.setAttribute('aria-pressed', String(flipped));
      flipBtn.textContent = flipped ? '翻回正面' : '翻面';
    }

    function openLightbox(kind, name) {
      lightbox.querySelector('.fig-lightbox-title').textContent = name;
      const body = lightbox.querySelector('.fig-lightbox-body');
      body.replaceChildren();
      const fig = document.createElement('figure');
      fig.className = 'fig fig-zoomed';
      fig.dataset.fig = kind;
      fig.lang = 'zh-Hans';
      fig.innerHTML = '<div class="canvas"></div><p class="status" aria-live="polite"></p>';
      body.append(fig);
      fig.dispatchEvent(new Event('dengxia:mount', { bubbles: true }));
      lightbox.showModal();
      lightbox.querySelector('.fig-lightbox-close').focus();
    }

    function closeLightbox() {
      if (lightbox.open) lightbox.close();
    }

    function renderFigureInsert(index) {
      const safeIdx = Math.max(0, Math.min(figures.length - 1, index));
      const src = figures[safeIdx];
      const kind = src.dataset.fig;
      const name = FIG_NAMES[kind] || '互动图解';

      drawer.dataset.tone = 'zhu';
      titleEl.textContent = `图解 · ${name}`;
      zoomBtn.hidden = false;
      flipBtn.hidden = false;
      zoomBtn.onclick = () => openLightbox(kind, name);

      frontEl.replaceChildren();
      if (figures.length > 1) {
        const nav = document.createElement('div');
        nav.className = 'insert-switcher';
        figures.forEach((f, i) => {
          const b = document.createElement('button');
          b.type = 'button';
          b.textContent = FIG_NAMES[f.dataset.fig] || `图 ${i + 1}`;
          b.setAttribute('aria-pressed', String(i === safeIdx));
          b.addEventListener('click', () => openInsert('figure', i, activeState?.trigger));
          nav.append(b);
        });
        frontEl.append(nav);
      }
      const fig = document.createElement('figure');
      fig.className = 'fig insert-fig';
      fig.dataset.fig = kind;
      fig.lang = 'zh-Hans';
      fig.innerHTML = '<div class="canvas"></div><p class="status" aria-live="polite"></p>';
      frontEl.append(fig);
      fig.dispatchEvent(new Event('dengxia:mount', { bubbles: true }));

      // 背面：真实原文依据与原段跳转
      backEl.replaceChildren();
      const head = document.createElement('h3');
      head.textContent = `《${text.dataset.name || ''}》· ${nearestHeadingText(src)}`;
      const excerpt = document.createElement('p');
      excerpt.className = 'insert-quote';
      excerpt.lang = text.lang;
      const ctx = nearestContextText(src);
      excerpt.textContent = ctx ? `${ctx}${ctx.length >= 140 ? '……' : ''}` : '此图附于本节原文之后，点任一字可即时推演关系。';
      const backBtn = document.createElement('button');
      backBtn.type = 'button';
      backBtn.className = 'button';
      backBtn.textContent = '回到原文该段';
      backBtn.addEventListener('click', () => jumpToElement(src));
      backEl.append(head, excerpt, backBtn);
    }

    function renderCaseInsert(index) {
      const safeIdx = Math.max(0, Math.min(cases.length - 1, index));
      const src = cases[safeIdx];
      const heading = nearestHeadingText(src);
      const varIds = (src.dataset.variants || '').split(',').filter(Boolean);
      const readyVariants = getVariantsSync();
      if (varIds.length > 0 && !readyVariants) {
        loadVariants().then(() => {
          if (!drawer.hidden && activeState?.kind === 'case' && activeState.index === safeIdx) renderCaseInsert(safeIdx);
        });
      }
      const caseVars = readyVariants ? varIds.map((id) => readyVariants.byId.get(id)).filter(Boolean) : [];

      drawer.dataset.tone = 'zi';
      titleEl.textContent = `命例对照 · ${heading}`;
      zoomBtn.hidden = true;
      flipBtn.hidden = false;

      frontEl.replaceChildren();
      const clone = src.cloneNode(true);
      clone.removeAttribute('id');
      delete clone.dataset.caseBound;
      clone.querySelector('.insert-pin-btn')?.remove();
      clone.classList.add('insert-case');
      clone.classList.remove('is-lit', 'is-pure', 'has-luck-col', 'has-annual-col', 'has-month-col', 'has-day-col', 'has-both-transits', 'has-many-transits', 'is-derived');
      clone.querySelectorAll('.added, .monthly, .daily').forEach(a => { a.hidden = true; });
      clone.querySelectorAll('.luck button, .annual-track button, .monthly-track button, .daily-track button, .tie-chip, .case-pure-btn').forEach(b => b.setAttribute('aria-pressed', 'false'));
      frontEl.append(clone);
      clone.dispatchEvent(new Event('dengxia:mount', { bubbles: true }));
      const activeIdx = typeof src.__activeCaseEntry === 'function' ? src.__activeCaseEntry() : 0;
      if (activeIdx > 0 && typeof clone.__switchCaseEntry === 'function') clone.__switchCaseEntry(activeIdx);

      // 背面：该命例的 variants.tsv 疑误校记（如有）或原段跳转
      backEl.replaceChildren();
      const h = document.createElement('h3');
      h.textContent = caseVars.length ? '命例校记' : `出处 · ${heading}`;
      backEl.append(h);
      if (caseVars.length) {
        const list = document.createElement('ul');
        list.className = 'insert-var-list';
        for (const v of caseVars) {
          const li = document.createElement('li');
          const b = document.createElement('strong');
          b.lang = text.lang;
          const recorded = v.base ? `原录「${v.base}」` : '原录缺字';
          const comparison = v.compare ? `对校「${v.compare}」` : '';
          b.textContent = [v.verdict, recorded, comparison].filter(Boolean).join(' · ');
          const p = document.createElement('p');
          p.lang = text.lang;
          p.textContent = v.evidence || v.note || '见本卷校记簿';
          li.append(b, p);
          list.append(li);
        }
        backEl.append(list);
      } else {
        const p = document.createElement('p');
        p.className = 'insert-quote';
        p.textContent = '本卷没有为这条命例单列校记。';
        backEl.append(p);
      }
      const backBtn = document.createElement('button');
      backBtn.type = 'button';
      backBtn.className = 'button';
      backBtn.textContent = '回到原命例';
      backBtn.addEventListener('click', () => jumpToElement(src));
      backEl.append(backBtn);
    }

    function renderXrefInsert(index) {
      const safeIdx = Math.max(0, Math.min(xrefs.length - 1, index));
      const x = xrefs[safeIdx];

      drawer.dataset.tone = 'dai';
      titleEl.textContent = `跨书互引 · 《${x.title}》`;
      zoomBtn.hidden = true;
      flipBtn.hidden = false;

      frontEl.replaceChildren();
      if (xrefs.length > 1) {
        const nav = document.createElement('div');
        nav.className = 'insert-switcher';
        xrefs.forEach((item, i) => {
          const b = document.createElement('button');
          b.type = 'button';
          b.lang = text.lang;
          b.textContent = item.title;
          b.setAttribute('aria-pressed', String(i === safeIdx));
          b.addEventListener('click', () => openInsert('xref', i, activeState?.trigger));
          nav.append(b);
        });
        frontEl.append(nav);
      }

      const banner = document.createElement('div');
      banner.className = 'insert-book-banner';
      banner.style.setProperty('--cover-paper', x.coverPaper);
      banner.style.setProperty('--cover-ink', x.coverInk);

      const art = document.createElement('img');
      art.src = x.coverUrl;
      art.alt = '';
      art.className = 'insert-book-art';
      const info = document.createElement('div');
      const bt = document.createElement('strong');
      bt.lang = text.lang;
      bt.textContent = `《${x.title}》`;
      const metaLine = document.createElement('span');
      metaLine.textContent = `${x.era} · ${x.by}`;
      info.append(bt, metaLine);
      banner.append(art, info);

      const says = document.createElement('p');
      says.className = 'insert-xref-says';
      says.textContent = `${x.says}（本卷提及 ${x.countInVolume} 处）`;

      const firstAnchor = text.querySelector(`.xref[data-xid="${CSS.escape(x.id)}"]`);
      frontEl.append(banner, says);
      if (firstAnchor) {
        const locBtn = document.createElement('button');
        locBtn.type = 'button';
        locBtn.className = 'button';
        locBtn.textContent = '定位本卷首处引文';
        locBtn.addEventListener('click', () => jumpToElement(firstAnchor));
        frontEl.append(locBtn);
      }

      // 背面：目标书简介、门面原句与跳转入口
      backEl.replaceChildren();
      const bh = document.createElement('h3');
      bh.lang = text.lang;
      bh.textContent = `关于《${x.title}》`;
      const about = document.createElement('p');
      about.className = 'insert-quote';
      about.textContent = x.about;
      const phrase = document.createElement('blockquote');
      phrase.className = 'insert-phrase';
      phrase.lang = text.lang;
      phrase.textContent = x.phrase;
      const actions = document.createElement('div');
      actions.className = 'insert-actions';
      const goBook = document.createElement('a');
      goBook.className = 'button primary';
      goBook.href = x.targetUrl;
      goBook.textContent = `前往《${x.title}》`;
      const goStar = document.createElement('a');
      goStar.className = 'button';
      goStar.href = '/books?v=yuanliu';
      goStar.textContent = '看源流图谱';
      actions.append(goBook, goStar);
      backEl.append(bh, about, phrase, actions);
    }

    function renderVariantLedger(selectedFilter = '全部') {
      drawer.dataset.tone = 'qing';
      titleEl.textContent = `本卷校记簿 · ${totalVariants} 条`;
      zoomBtn.hidden = true;
      flipBtn.hidden = true;

      frontEl.replaceChildren();
      backEl.replaceChildren();

      const loaded = getVariantsSync();
      if (!loaded) {
        const loading = document.createElement('p');
        loading.className = 'insert-quote';
        loading.textContent = '正在载入本卷校记…';
        frontEl.append(loading);
        loadVariants().then(() => {
          if (!drawer.hidden && activeState?.kind === 'variant') renderVariantLedger(selectedFilter);
        });
        return;
      }
      const variants = loaded.list;
      titleEl.textContent = `本卷校记簿 · ${variants.length} 条`;

      // 仅当本卷实际存在两个及以上分类时展示筛选栏
      const filters = visibleVariantFilters(variants);
      if (filters.length > 0) {
        const filterBar = document.createElement('div');
        filterBar.className = 'insert-switcher';
        for (const f of filters) {
          const b = document.createElement('button');
          b.type = 'button';
          b.textContent = `${f.label} ${f.count}`;
          b.setAttribute('aria-pressed', String(f.label === selectedFilter));
          b.addEventListener('click', () => {
            renderVariantLedger(f.label);
            stage.scrollTop = 0;
            frontEl.querySelector('[aria-pressed="true"]')?.focus({ preventScroll: true });
          });
          filterBar.append(b);
        }
        frontEl.append(filterBar);
      }

      const { anchored, unanchored } = filterVariants(variants, selectedFilter);

      const renderRow = (v, clickable) => {
        const li = document.createElement('li');
        li.className = 'ledger-item';
        const btn = document.createElement(clickable ? 'button' : 'div');
        if (clickable) btn.type = 'button';
        btn.className = 'ledger-btn';

        const top = document.createElement('div');
        top.className = 'ledger-top';
        const diff = document.createElement('strong');
        diff.lang = text.lang;
        diff.textContent = v.omission
          ? `脱「${v.compare || v.note}」`
          : `${v.base} → ${v.note || v.compare || '（无）'}`;
        top.append(diff);
        if (v.verdict) {
          const badge = document.createElement('span');
          badge.className = 'ledger-badge';
          badge.textContent = v.verdict;
          top.append(badge);
        }

        const ctx = document.createElement('p');
        ctx.className = 'ledger-ctx';
        ctx.lang = text.lang;
        ctx.textContent = v.context || v.evidence || '';

        btn.append(top, ctx);
        if (v.evidence && v.evidence !== v.context) {
          const ev = document.createElement('p');
          ev.className = 'ledger-ev';
          ev.textContent = v.evidence;
          btn.append(ev);
        }

        if (clickable) {
          btn.addEventListener('click', () => {
            // v1 不能匹配 v10，命例按本卷的绝对位置回跳。
            const target = text.querySelector(`.vref[data-vid="${CSS.escape(v.id)}"]`)
              || text.querySelector(`.case[data-case-at="${v.blockAt}"]`);
            jumpToElement(target);
          });
        }
        li.append(btn);
        return li;
      };

      if (anchored.length > 0) {
        const ul = document.createElement('ul');
        ul.className = 'ledger-list';
        for (const v of anchored) ul.append(renderRow(v, true));
        frontEl.append(ul);
      }
      if (unanchored.length > 0) {
        const sub = document.createElement('h4');
        sub.className = 'ledger-sub';
        sub.textContent = `本卷其余校记（${unanchored.length} 条）`;
        const ul = document.createElement('ul');
        ul.className = 'ledger-list';
        for (const v of unanchored) ul.append(renderRow(v, false));
        frontEl.append(sub, ul);
      }
      if (anchored.length === 0 && unanchored.length === 0) {
        const empty = document.createElement('p');
        empty.className = 'insert-quote';
        empty.textContent = '当前筛选下没有校记。';
        frontEl.append(empty);
      }
    }

    function openInsert(kind, index, trigger) {
      const switching = !drawer.hidden && activeState?.kind === kind;
      openPanel('insert');
      activeState = { kind, index, trigger };
      drawer.hidden = false;
      fit();
      setFlipped(false);
      if (kind === 'figure') renderFigureInsert(index);
      else if (kind === 'case') renderCaseInsert(index);
      else if (kind === 'xref') renderXrefInsert(index);
      else if (kind === 'variant') renderVariantLedger('全部');

      for (const b of tabRail.querySelectorAll('.insert-tab')) {
        b.setAttribute('aria-expanded', String(b.dataset.kind === kind));
      }
      const selected = switching && frontEl.querySelector('.insert-switcher [aria-pressed="true"]');
      (selected || closeBtn).focus({ preventScroll: true });
    }

    function closeDrawer({ restoreFocus = false } = {}) {
      if (drawer.hidden) return;
      closeLightbox();
      if (toc) toc.inert = false;
      makeRoom(0);
      const returnTo = restoreFocus ? activeState?.trigger : null;
      drawer.hidden = true;
      setFlipped(false);
      for (const b of tabRail.querySelectorAll('.insert-tab')) b.setAttribute('aria-expanded', 'false');
      activeState = null;
      returnTo?.focus({ preventScroll: true });
    }

    flipBtn.addEventListener('click', () => setFlipped(!cardEl.classList.contains('is-flipped')));
    closeBtn.addEventListener('click', () => closeDrawer({ restoreFocus: true }));
    lightbox.querySelector('.fig-lightbox-close').addEventListener('click', closeLightbox);
    lightbox.addEventListener('click', (e) => { if (e.target === lightbox) closeLightbox(); });

    document.addEventListener('keydown', (e) => {
      if (e.key !== 'Escape' || e.defaultPrevented || lightbox.open || drawer.hidden) return;
      e.preventDefault();
      closeDrawer({ restoreFocus: true });
    });
    closeOnOtherPanel('insert', closeDrawer);
    document.addEventListener('dengxia:prefs-change', closeDrawer);
  }
}
