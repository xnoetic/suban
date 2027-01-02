// 安卓浏览器不把超过 2 MiB 的图片地址交给长按菜单，菜单里就没有「下载图片」。微信里图太大也存不下。
const MAX_URL = 2 * 1024 * 1024;
const fits = (blob) => Math.ceil(blob.size / 3) * 4 + 32 <= MAX_URL;

// 让长按菜单能拿到完整的图，不依赖浏览器页面里的临时 blob 地址。
// 纸纹让 PNG 常有两三 MB，放不下时长按的这张改用 JPEG，系统分享仍交 PNG。
// 内置浏览器缺少 FileReader 时，调用方仍可用 blob 地址显示原图。
export async function mobilePreview(png, toJpeg) {
  try {
    let blob = png;
    for (const quality of [0.92, 0.85, 0.75, 0.6]) {
      if (fits(blob)) break;
      blob = await toJpeg(quality);
    }
    return await new Promise((resolve) => {
      const reader = new FileReader();
      reader.onloadend = () => resolve(reader.result);
      reader.readAsDataURL(blob);
    });
  } catch {
    return null;
  }
}

// 提前备好 PNG。探测和分享用同一份文件，避免把书名、链接等另作文本发送。
export function prepareShare(blob, filename, browser = navigator, FileType = globalThis.File) {
  try {
    if (typeof browser.share !== 'function' || typeof browser.canShare !== 'function') return null;
    const data = { files: [new FileType([blob], filename, { type: 'image/png' })] };
    return browser.canShare(data) ? data : null;
  } catch {
    // 有些内置浏览器没有 File 构造器，或者探测文件分享时抛错。原图仍可长按。
    return null;
  }
}

/**
 * 「保存到相册」怎么走：安卓直接下载，相册多半会自动收录；苹果的网页下载只进「文件」，
 * 要经系统菜单的「存储图像」才进相册；微信里两样都不行，只能长按。iPad 会自称 Macintosh。
 */
export function saveRoute(native, userAgent = '') {
  if (/MicroMessenger/i.test(userAgent)) return 'hold';
  if (/iPhone|iPad|iPod|Macintosh/i.test(userAgent)) return native ? 'share' : 'hold';
  return 'download';
}

/**
 * 底部按钮的点按，一次点按只算一下。有的安卓浏览器会连发两下 click：第一下切到放大原图，
 * 「返回编辑」正好顶到手指底下，第二下又切回来，看着像没反应；也有的只给 pointerup 不给 click。
 */
export function pressGuard(viewOf, now = () => performance.now()) {
  let last = { at: -Infinity };
  return {
    reset() { last = { at: -Infinity }; },
    bind(btn, run) {
      let down = null;
      let timer = 0;
      const fire = () => {
        clearTimeout(timer);
        const at = now();
        const view = viewOf();
        // 同一颗连着来，或画面刚切过去、落在新露出的按钮上，都是同一次点按的余波。
        if (at - last.at < 600 && (last.btn === btn || last.view !== view)) return;
        last = { at, btn, view };
        run();
      };
      btn.addEventListener('click', fire);
      btn.addEventListener('pointerdown', (e) => { down = e.pointerType === 'mouse' ? null : { x: e.clientX, y: e.clientY }; });
      btn.addEventListener('pointercancel', () => { down = null; });
      btn.addEventListener('pointerup', (e) => {
        const from = down;
        down = null;
        if (!from || Math.hypot(e.clientX - from.x, e.clientY - from.y) > 12) return;
        clearTimeout(timer);
        timer = setTimeout(fire, 350);
      });
    },
  };
}

/**
 * 有的安卓浏览器报告能分享文件，真分享时却立刻报 Share failed，系统菜单根本没弹出来。
 * 网页不能直接把图片塞给微信，只能先存图，再把微信叫起来。叫不起来时页面还在前台，由 onStuck 说明。
 */
export function openWechat(onStuck, page = globalThis) {
  page.location.href = 'weixin://';
  page.setTimeout(() => { if (!page.document.hidden && page.document.hasFocus()) onStuck(); }, 2000);
}

export function shareHint(view, native, userAgent) {
  const wechat = /MicroMessenger/i.test(userAgent);
  if (view === 'save') {
    if (wechat) return '长按图片，选择「保存图片」';
    if (/iPhone|iPad|iPod/i.test(userAgent)) {
      return native ? '长按图片存到「照片」，或在系统分享中选「存储图像」' : '长按图片，选择存储到「照片」';
    }
    return '长按图片，选择「保存图片」或「下载图片」';
  }
  // 微信里长按总能直接转发，系统分享菜单里却不一定有微信自己。
  if (wechat) return '长按图片，选择「发送给朋友」';
  if (native) return '在系统分享菜单中选择微信等应用';
  if (saveRoute(native, userAgent) === 'download') return '已交给浏览器下载，没有就长按保存，再到微信从相册发送';
  return '长按图片保存，再到微信里从相册发送';
}
