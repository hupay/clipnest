# 随手存（ClipNest）

> **AI 协作作品 · MIT 协议**：本项目的需求、设计与代码由作者借助 AI 助手协作创作，并经人工审阅。详见 [LICENSE](LICENSE) 与文末「作者与声明」。

Windows 桌面剪贴板实时仓库：图片、链接、文本、文件在复制瞬间自动入库，按类型 / 来源 / 时间归类，本地检索、预览、一键复用。数据永久保存在本机，不自动清理。

## 交付物

| 路径 | 内容 |
| --- | --- |
| `report/index.html` | 需求定义、技术选型、架构与实施路线 |
| `prototype/index.html` | 可交互界面原型（主界面 / 快速面板 / 深浅主题） |
| `src/` | M1 .NET 代码骨架（6 个项目） |
| `tests/` | 单元测试（52 项）+ 冒烟测试（17 项） |
| `tools/ocr-eval/` | SimdPaddleOCR 评估报告与 PoC |
| `src/ClipNest.App/Assets/ClipNest.ico` | 应用 / 窗口 / 托盘图标（16–256px） |
| `tools/make-icon.ps1` | 图标生成脚本 |
| `build.ps1` / `publish.ps1` | 一键构建 / 单文件发布脚本 |

> 构建产物（`dist/`）与本地数据不纳入源码仓库；程序界面截图见 [`docs/screenshots/`](docs/screenshots/)。Windows 可执行文件请从 [Releases](../../releases) 下载，或在本地按「构建与输出」小节生成。

设计文档与原型直接用浏览器打开，无需构建。

## 界面预览

以下截图来自 Windows 本机运行（截图存于 [`docs/screenshots/`](docs/screenshots/)）。

**主窗口 · 列表视图** — 左侧按内容 / 类型 / 来源 / 时间筛选，中间条目列表，右侧预览与标签 / 项目归档：

![主窗口列表视图](docs/screenshots/01-主窗口-列表视图.png)

**空状态** — 全新数据库的初始界面（中的提示引导手动捕获）：

![空状态](docs/screenshots/02-空状态.png)

## 核心结论

- **形态**：Windows 托盘常驻、单实例、全局快捷键
- **采集方式**：默认手动捕获（主窗口 `Ctrl+V` / 「获取剪贴板」按钮 / `Ctrl+Alt+C` / 托盘）；支持直接拖入文件；实时监听默认关闭，可在设置页开启
- **拖入文件**：主窗口拖入文件即可入库；单张图片按图片处理（可预览/OCR），单个视频自动抽帧做封面，多文件或目录按文件列表处理，来源记为「拖入」
- **视频**：单个视频文件（拖入/复制）按视频类型入库；自动截取约第 1 秒的一帧做封面；预览可「播放视频」，无封面时可「生成封面」
- **图片**：单张图片文件（QQ / 资源管理器）自动按图片入库并生成 320px JPEG 缩略图；点击预览图、双击卡片或「查看大图」全屏预览
- **开机启动**：默认开启，登录后以 `--minimized` 静默进入托盘，不弹窗
- **数据保留**：永久保存，不自动清理；删除由用户手动触发
- **快速面板**：`Ctrl+Alt+Space` 呼出，搜索 / ↑↓ 选择 / Enter 或点击复制
- **标签与筛选**：预览区添加标签 / 归档项目；侧栏按内容 / 类型 / 标签 / 项目 / 来源 / 时间筛选
- **OCR**：图片预览「识别文字」，Tiny 模型本地推理，识别文本写入 FTS 可搜索
- **数据打包**：设置页「导出全部 / 导入打包」，整库 zip 含标签/项目/分类/图片，导入按哈希去重
- **参数**：日常无需命令行参数；仅开机启动内部使用 `--minimized`
- **设置页**：基础信息、开机启动 / 暂停监听开关、打开数据目录与日志
- **技术栈**：.NET 10 LTS + WPF（备选 Tauri 2）
- **存储**：SQLite WAL + FTS5 trigram + 内容寻址 Blob
- **去重**：SHA-256 `content_hash` 唯一索引；命中即跳过，不新增行、不复制文件，只更新 `last_seen_at` / `hit_count`
- **单文件发布**：框架依赖约 11.8MB（已实测）；自包含可选
- **指标**：冷启动 ≤ 800 ms、空闲内存 ≤ 80 MB、搜索 p95 ≤ 100 ms、单文件包 ≤ 30 MB
- **性能**：网格视图按行虚拟化（只实例化视口附近卡片），缩略图后台预解码 + 32MB LRU 缓存，预览大图后台解码并缓存；切换类型不再整表重建和重复解码

## M1 代码骨架

| 项目 | 职责 |
| --- | --- |
| `src/ClipNest.Core` | 领域模型、文本/URL 规范化、SHA-256、去重入库服务（纯逻辑，可单测） |
| `src/ClipNest.Storage` | SQLite WAL、FTS5、标签、项目、内容寻址 Blob 与缩略图 |
| `src/ClipNest.Capture` | `AddClipboardFormatListener` 监听、STA 读取、PNG/缩略图编码、采集管线、写回剪贴板 |
| `src/ClipNest.App` | WPF 主窗口、快速面板、托盘、全局热键、单实例、开机启动、设置页 |
| `src/ClipNest.Ocr` | Sdcb.SimdPaddleOCR Tiny 模型、懒加载、串行推理 |
| `src/ClipNest.Archive` | 整库 zip 导出/导入：manifest + blobs/thumbs，标签/项目/分类随包 |
| `tests/ClipNest.Tests` | 哈希、规范化、去重、SQLite 仓储、FTS、标签/项目与筛选、数据包、图片/视频条目重新归类、拖入文件构造（52 项） |
| `tests/ClipNest.SmokeTests` | 真实剪贴板端到端、手动捕获、图片文件归类、拖入图片入库、写回标记、图片编码、开机启动注册、设置持久化、OCR、缩略图缓存、网格虚拟化（17 项） |

## 构建与输出

```bash
dotnet build ClipNest.sln -c Release
```

构建产物统一输出到：

```text
dist\ClipNest\ClipNest.exe
```

不再输出到 `src\ClipNest.App\bin\Release`。也可以直接运行：

```powershell
.\build.ps1
```

OCR 依赖会在输出中增加约 9.2MB；当前 `dist` 的 33MB 主要是 SQLitePCLRaw 的全平台 `runtimes`。Windows-only 正式发布应使用 `dotnet publish -r win-x64`，整体仍可控制在 30MB 内。

## 单文件发布

```powershell
.\publish.ps1                 # 框架依赖，约 11.8MB，需 .NET 10 Desktop Runtime
.\publish.ps1 -SelfContained  # 自包含，体积更大，无需安装运行时
```

- 输出：`dist\publish\framework\ClipNest.exe` / `dist\publish\portable\ClipNest.exe`
- 已验证：单文件启动、手动捕获、SQLite、内嵌 OCR 模型、开机启动路径
- `RuntimeFrameworkVersion=10.0.8` 是当前 NuGet 镜像的兜底（10.0.15 运行时包下载失败）；缓存或镜像有 10.0.15 时可去掉
- 单文件压缩只支持自包含发布，框架依赖版不压缩

## 运行

```text
dist\publish\framework\ClipNest.exe
```

也可以运行普通构建输出 `dist\ClipNest\ClipNest.exe`。日常不需要加任何参数。开机启动由系统带 `--minimized` 调用，只在后台驻留托盘。

## 设置页

入口有两个：主窗口顶栏的「设置」按钮，以及托盘右键菜单的「设置…」。

- **概览**：已保存条目、去重命中次数、数据库大小、监听状态
- **启动与运行**：开机启动、实时监听（默认关）、暂停监听（仅实时生效）、主窗口 `Ctrl+V` / 「获取剪贴板」、全局保存 `Ctrl+Alt+C` / 快速面板 `Ctrl+Alt+Space`
- **数据位置**：数据目录（打开 / 复制路径）、数据库路径、日志位置（打开日志）
- **数据打包**：导出全部（含标签 / 分类 / 图片）/ 导入打包（按哈希去重）
- **关于**：本地保存、SHA-256 去重、永久保留、不自动清理

## 测试

```bash
# 单元测试（52 项）
dotnet test tests/ClipNest.Tests/ClipNest.Tests.csproj -c Release

# 冒烟测试（17 项：真实剪贴板、手动捕获、图片文件归类、拖入图片入库、写回标记、图片编码、开机启动注册、设置持久化、OCR 引擎、缩略图缓存、网格虚拟化）
# 注意：剪贴板用例会短暂改写当前文本，结束后恢复（原本不是文本时清空）
CLIPNEST_SMOKE=1 dotnet test tests/ClipNest.SmokeTests/ClipNest.SmokeTests.csproj -c Release
```

PowerShell 写法：

```powershell
$env:CLIPNEST_SMOKE = "1"
dotnet test tests/ClipNest.SmokeTests/ClipNest.SmokeTests.csproj -c Release
```

## 使用方式

- 默认开机启动，登录后静默驻留托盘。
- **默认不后台监听**：主窗口 `Ctrl+V` / 「获取剪贴板」按钮 / `Ctrl+Alt+C` / 托盘「保存当前剪贴板」入库，避免误存敏感 / 临时内容。
- 设置页可开启「实时监听」，开启后复制即入库。
- 从 QQ / 资源管理器复制的单张图片文件会按图片入库并生成缩略图；历史「文件」条目在预览区可点「作为图片预览」重新归类。
- 直接把文件拖进主窗口即可入库：单张图片按图片处理，单个视频自动抽帧做封面，多文件/目录按文件列表处理，来源记为「拖入」。
- 视频条目：约第 1 秒的一帧作为封面，预览里「播放视频」调系统播放器；历史「文件」视频在预览区可点「作为视频」重新归类，无封面时可「生成封面」。
- 图片条目：点击右侧预览图、双击卡片或「查看大图」打开全屏预览，`Esc` 或点击任意处关闭。
- 侧栏按内容 / 类型 / 标签 / 项目 / 来源 / 时间筛选。
- 在预览区输入标签按 Enter 添加；点击标签芯片移除。
- 预览区「项目」输入项目名归档，或点「移出项目」。
- 图片预览点「识别文字」，识别结果自动写入并可搜索。
- 设置页「数据打包」→「导出全部」生成整库 zip；「导入打包」按哈希去重恢复。
- `Ctrl+Alt+Space` 呼出快速面板：输入搜索，↑↓ 选择，Enter 或点击复制，Esc / 失焦关闭。
- 主窗口：托盘「显示主窗口」或双击托盘图标；右上角切换「网格 / 列表」。
- 关闭主窗口 = 最小化到托盘；退出请用托盘右键菜单。
- 托盘菜单：显示主窗口 / 设置… / 暂停监听 / 开机启动 / 退出。

## OCR

- 引擎：`Sdcb.SimdPaddleOCR` 2.0.0 + `ChineseV6Tiny`，纯托管、模型内嵌、无原生依赖
- 图片预览点「识别文字」，结果写入该图片的 `text_content`；FTS5 触发器自动更新，图片文字可直接搜索
- 首次识别懒加载模型（约 0.5s），单张 1200×780 约 0.5s；小图先放大到长边 1600px
- 不做全量自动 OCR，避免每张截图都占 CPU；无新增命令行参数
- 评估与 PoC：`tools/ocr-eval/README.md`
- 包体增量约 9.2MB；Windows-only `dotnet publish -r win-x64` 后整体仍可控制在 30MB 内

## 数据打包

- 入口：设置页「数据打包」→「导出全部」/「导入打包」
- 导出为一个 zip：
  - `manifest.json`：全部条目、标签（含颜色）、项目、类型/来源/时间分类、收藏、OCR 文本、元数据
  - `blobs/` + `thumbs/`：图片原图与缩略图
- 导入按 `content_hash` 去重：重复内容不新增，只合并标签；图片文件一起恢复
- 文件类条目保存路径和元数据，不复制文件本体
- 纯本地、无命令行参数

## 开机启动

- 注册位置：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\ClipNest`
- 注册命令：`"<当前 ClipNest.exe>" --minimized`
- `config.json` 中 `AutoStart` 默认为 `true`；托盘菜单或设置页可切换，切换后立即写入或移除注册表。
- 当前注册表指向 `dist\publish\framework\ClipNest.exe`（单文件发布版）；移动后下次启动会自动刷新路径。

## 数据位置

```text
%LOCALAPPDATA%\ClipNest\
├─ db\clip.db
├─ blobs\ab\cd\<sha256>.png
├─ thumbs\ab\cd\<sha256>.png
├─ logs\clipnest.log
└─ config.json                 # AutoStart 等设置
```

## 去重行为

1. 规范化内容并计算 SHA-256。
2. 先查 `content_hash` 唯一索引。
3. 命中：只更新 `last_seen_at` 与 `hit_count`，不新增行、不复制 Blob。
4. 未命中：写 Blob（如有）→ 插入 `clip_item`；并发时由唯一索引兜底，捕获冲突后同样走「只更新」。
5. 写回剪贴板时附加 `ClipNest.Internal` 标记，监听器识别后跳过，避免自我回环。

## M1 边界

- 已实现：文本 / 链接 / 图片 / 文件 / 视频五类采集、单张图片文件自动归类、视频抽帧封面、拖入文件、手动捕获 / 实时监听可选、图片点击全屏预览、去重、全文检索、预览、复制、收藏、删除、托盘、热键、快速面板、标签、项目归档、来源 / 时间筛选、网格 / 列表视图、OCR、数据打包（整库 zip）、单文件发布（框架依赖 11.8MB）、默认开机启动、设置页。
- 暂未实现：自包含便携版验证（`publish.ps1 -SelfContained` 已备）、Small / Medium OCR 对比。
- 数据永久保存，不自动清理；删除由用户手动触发。
- 文件类内容保存的是路径 + 大小 + 修改时间，不复制文件本体；大文件不会拖慢采集。
- Office 复制表格等同时带文本和位图的内容，优先保存文本，避免把表格存成截图。

## 作者与声明

- **作者**：流沙（公众号：编程之悟） <346945297@qq.com>
- **性质**：AI 协作创作作品。本项目的需求梳理、架构设计、代码实现与文档撰写均在作者主导下借助人工智能助手协作完成，并经人工审阅与本地测试验证（52 项单测通过、解决方案 0 警告 0 错误）。
- **许可**：[MIT License](LICENSE)。使用与分发请保留版权声明与 AI 协作声明。
- **反馈**：问题与建议请提 Issue，或邮件至 346945297@qq.com。
