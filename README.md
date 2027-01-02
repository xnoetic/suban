# 素版 · Suban

> 素纸成版，把字稳稳印在纸上。

**素版（Suban）** 是面向中文古籍、现代著作与世界文学原典的 **.NET 10 Razor Class Library (RCL)** 排版与阅读交互引擎（另提供无 MVC/Razor 依赖、兼容 NativeAOT 的纯 C# 内核 `Suban.Core`），由 `xnoetic/dengxia`（灯下）、`xnoetic/wenmai`（文脉）与 `xnoetic/longe`（Longe 拾页笔记）共用，作为唯一的排版真相源。

## 核心能力

- **六类显式文体档位（`ReadingProfile`）**：
  - `Classical`：传统古籍（双行夹注、五色套印批校、历代古注、白话释义、校记与源流互引）
  - `Novel`：章回小说（对偶联排回目、嵌诗、诗引与回末收束）
  - `ModernProse`：现代小说、散文与教材（多级数字编号、五色栏目带、史料右对齐出处、KaTeX 公式）
  - `Poetry`：绝律、歌行、词牌上下阕、楚辞、散曲、现代诗与外文诗（`Stanza` 诗节与行内折行保真）
  - `Drama`：元杂剧、明清传奇与西方戏剧（`DramaCue` 科介与 `DramaLine` 曲牌唱词/台词）
  - `Multilingual`：古今 / 英中（53:47）/ 等权（50:50）双本对照阅读（`Parallel`）
- **零字符偏移不变量**：全文本经 `TextFormat.Place` 计算精确 Rune 字位偏移；简繁即时切换、批校标签、翻页分页均不改变字符坐标，确保划线、笔记、进度与跨篇引文永久对齐。
- **零外部前端框架**：原生 CSS（朱批/铜镜双主题 OKLCH 变量）+ 原生 ES Module（左右翻页 `pager`、双本对照 `parallel`、旁注 `sidenotes`、精确划线与移动选字 `marks`、自托管霞鹜文楷 2× 书摘分享卡 `share-card`），由 `AssetBundler` 启动时拓扑打包并 Brotli/Gzip 预压缩。
- **正文里的链接不挡阅读**：宿主可以在行内排 `<a class="text-link">`（图层键 `link`），字仍是正文的字，下面一道细线；拖选、长按选字、划线、夹注弹窗和「批校」开关都照常。
- **清晰的宿主隔离**：通过 `ReaderHostOptions` 与 `CustomBlock` / `IBlockExtensionRenderer` 接入宿主专属能力（如灯下的交互图解/3D 经脉，文脉的文学史/脉络返回条与双轨 AI），素版自身不碰数据库、账户与业务路由。

## 正文写法约定

下面几种写法用于 `ModernProse`（教材、散文选本），排版都不改变原文字位：剥去 HTML 标签后与 `TextFormat.PlainText` 逐字相同。

**同一篇里混排诗和剧本**：用 `:::` 圈出一段。标记行不计入原文，`TextFormat.CheckWorkVolume` 会报出没收尾或名字不认识的区块（`bad_region`）。

```markdown
::: 诗
白日依山尽，
黄河入海流。
:::

::: 剧本
〔黄昏，楼上。〕
甲　你看，河水到了那边就不见了。
:::
```

`> ` 开头的段落仍按引诗排，不加古籍的朱圈。

**注音**：照常写成 `踌躇（chóuchú）`、`写真（しゃしん）`，页面把读音排到字上；括号和读音仍是原文，照样计字、能划线。读音和汉字对不上的括号（如 `助詞（から）`、`速度（speed）`）保持原样。

**外文**：英、日、俄文段落和对话自动识别，左对齐、不缩进，并标上 `lang`，供浏览器断词和读屏软件换语音。

**简繁转换**：带假名的句子自动保留日文字形，同一段里的中文照常转换。`Book.ScriptPolicy` 可以按书改：

- `Auto`（默认）：只保护带假名的句子，表格里看同一行有没有假名。
- `MixedForeign`：没有假名、又看不出是中文的词（「写真」「駅」）也保留，用于简体底本的日语教材。
- `Preserve`：正文一律不转换。

## 在宿主项目中引用

`xnoetic/dengxia`、`xnoetic/wenmai` 与 `xnoetic/longe` 均通过公开仓库 `git submodule` 挂载到 `vendor/suban` 锁定版本：

```bash
git submodule add https://github.com/xnoetic/suban.git vendor/suban
```

Web 宿主项目直接引用 submodule 内的 `Suban.csproj`；无 MVC/Razor 依赖或需 NativeAOT 的宿主（如 `longe`）可引用 `Suban.Core.csproj` 并直接调用 `SubanFragmentRenderer`：

```xml
<ItemGroup>
  <ProjectReference Include="..\..\vendor\suban\src\Suban\Suban.csproj" />
  <!-- 或无 Razor 依赖的纯 C# 内核： -->
  <!-- <ProjectReference Include="..\..\vendor\suban\src\Suban.Core\Suban.Core.csproj" /> -->
</ItemGroup>
```

克隆宿主仓库时须一并拉取 submodule（`git clone --recurse-submodules <repo>`，或克隆、新建 worktree 后执行 `git submodule update --init --recursive`）。

注册与挂载：

```csharp
builder.Services.AddSuban();
// ...
app.MapSubanAssets();
```

## 本机运行与验证

```bash
# 编译全解决方案（TreatWarningsAsErrors=true）
dotnet build Suban.slnx

# 运行全部 C# 单元与集成测试
dotnet test Suban.slnx

# 运行全部原生前端 JS 核心单测
node --test tests/Suban.Tests/js/*.test.mjs

# 启动六类文体预览 Demo
dotnet run --project samples/Suban.Demo --urls http://localhost:5199
```

## 许可

[Apache-2.0](LICENSE)。自带的霞鹜文楷、KaTeX 和 ICU 简繁数据各按自己的许可证，见 [NOTICE](NOTICE)。
