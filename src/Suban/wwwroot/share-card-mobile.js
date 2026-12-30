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
  return '长按图片保存，再到微信里从相册发送';
}
