# AGENTS.md — 素版 / Suban

## 定位与边界

`xnoetic/suban` 是灯下（`dengxia`）、文脉（`wenmai`）与 Longe（`longe`，用于拾页笔记素版排印）共用的公共排版与阅读交互引擎（.NET 10 RCL `Suban` 与无 MVC/Razor 依赖、支持 NativeAOT 的纯 C# 内核 `Suban.Core`，命名空间均为 `Suban`）。

- **只放通用排版与阅读引擎**：文本解析、Rune 偏移模型、六类 `ReadingProfile`、简繁转换、批校/脚注/古注/白话/对照、零依赖 CSS/JS、霞鹜文楷与 KaTeX、`AssetBundler`、共享 Razor 视图与测试。
- **严禁放入**：任何版权书稿或语料、Supabase 连接与业务表代码、账户/登录/分组逻辑、密钥、特定产品的专有业务组件（灯下排盘/3D 经脉留在 `dengxia`，文脉文学史/开屏/RAG 留在 `wenmai`，通过 `CustomBlock` + `IBlockExtensionRenderer` 与 `ReaderHostOptions` 挂接）。
- **颜色规范**：全部样式只使用 `src/Suban/wwwroot/tokens.css` 的明暗 OKLCH 变量（明为朱批，暗为铜镜），新增任何样式须在明暗两套主题和桌面/手机端实测通过。站点壳子（页头导航、账户菜单、页脚、手机底栏）暂由宿主维护，经 `AssetBundlerOptions.ReaderShellCss` 注入。
- **零字符偏移铁律**：任何新增块类型或段落分类规则不得改变原文字符的 Rune 偏移；剥去 HTML 标签后须与 `TextFormat.PlainText` 逐字一致。
- **两处渲染须同步**：`_Blocks.cshtml`（阅读页）与 `Typography/BlockHtmlRenderer.cs`（无 Razor 宿主）各有一份块模板，改动任意一处须同步另一处，由 `FragmentMatchesTheReaderPageView` 逐块比对。

## 验证（不依赖 GitHub CI）

本仓库不建 GitHub Actions 工作流；所有构建与测试在提交推送前于本机或验证机跑完：

```bash
dotnet build Suban.slnx
dotnet test Suban.slnx
node --test tests/Suban.Tests/js/*.test.mjs
```

## 下游联动升级（dengxia / wenmai / longe）

`xnoetic/dengxia`、`xnoetic/wenmai` 与 `xnoetic/longe` 均通过 git submodule（`vendor/suban`）锁定并引用本仓库。

- **排版问题统一在这里收**：灯下、文脉、Longe 遇到排版与阅读引擎的 bug，或想优化排版，都先到本仓库提 issue，再在这里改；下游各仓不各自打补丁。本仓库公开，issue、PR 和测试里不得贴受限教材的原文或截图，用自拟的例句复现。
- **issue 修完的标准**：`suban` 合入后，`dengxia`、`wenmai` 与 `longe` 都升级并校验通过，才算完成；在 issue 里写明修复提交和下游各仓的升级提交。
- **每次更新 `suban` 必须同步升级下游引用**：凡向 `suban` 提交并推送更新，必须同步将 `dengxia`、`wenmai` 与 `longe` 的 `vendor/suban` submodule 指针升级到 `suban` 最新版本，不得让下游引用滞后（`longe` 若变动了嵌入拾页的样式源须同步按其 `apps/README.md` 重新签名拾页包）。
- **升级后必须分别校验**：升级下游各仓的 `vendor/suban` 后，分别按各仓各自的 `AGENTS.md` 跑完完整构建与测试（含 C#、JS 及宿主扩展测试），确保各仓基于锁定的 `vendor/suban` 均可正常编译并通过测试。
- **发现适配问题立即同步更新**：校验过程中若发现接口、排版、样式、脚本或构建适配问题，必须同步修复 `suban` 与对应的 `dengxia` / `wenmai` / `longe`（重新推送 `suban`、更新下游 `vendor/suban` 指针并复验全绿），不得留下带适配缺陷或未校验的升级。
