# 素版 · Suban

> 素纸成版，把字稳稳印在纸上。

**素版（Suban）** 是面向中文古籍、现代著作与世界文学原典的 **.NET 10 Razor Class Library (RCL)** 排版与阅读交互引擎，由 `xnoetic/dengxia`（灯下）与 `xnoetic/wenmai`（文脉）共用，作为唯一的排版真相源。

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

## 在宿主项目中引用

推荐通过公开仓库 `git submodule`（如 `src/suban`）锁定版本，并支持可选本地源码覆盖联调：

```xml
<Choose>
  <When Condition="'$(SubanProject)' != '' and Exists('$(SubanProject)')">
    <ItemGroup>
      <ProjectReference Include="$(SubanProject)" />
    </ItemGroup>
  </When>
  <Otherwise>
    <ItemGroup>
      <ProjectReference Include="..\suban\src\Suban\Suban.csproj" />
    </ItemGroup>
  </Otherwise>
</Choose>
```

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

# 运行全部 14 份原生前端 JS 核心单测
node --test tests/Suban.Tests/js/*.test.mjs

# 启动六类文体预览 Demo
dotnet run --project samples/Suban.Demo --urls http://localhost:5199
```
