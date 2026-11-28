# SimdPaddleOCR 评估（ClipNest OCR 选型）

> 评估日期：2026-11-26  
> 评估对象：`Sdcb.SimdPaddleOCR` 2.0.0 + `Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny` 1.0.0  
> **已接入 ClipNest（2026-11-26）**：图片预览「识别文字」→ `text_content` → FTS 搜索。  
> 结论先行：**值得采用。推荐 Tiny 模型 + 按需 OCR（图片预览里的「识别文字」按钮），暂不做全量自动 OCR。** 纯托管、无原生依赖、模型内嵌、26MB 级工作集、约 0.5s/张，和 ClipNest 的本地化、低占用、整体打包方向高度匹配。小号 UI 文字准确率一般，必要时再做 2× 放大或换 Small / Medium 模型。

---

## 1. 它是什么

`Sdcb.SimdPaddleOCR` 是 sdcb（PaddleSharp / OpenVINO.NET 作者）在 2026 年发布的**纯 C# PP-OCRv6 推理库**：

- 完整 DET（检测）+ CLS（方向）+ REC（识别）流水线
- 推理引擎是纯 C# 的 SimdOnnx，手写 SIMD Kernel / GEMM
- 运行时分派 AVX-512/VNNI、AVX2/FMA、ARM64 NEON、`Vector<T>` 或标量
- **不依赖 Paddle Inference、ONNX Runtime、OpenCV 等原生库**
- 核心只接收交错像素内存（BGR24 / RGB24 / BGRA32 / RGBA32），不负责图片解码

对我们最关键的一点：**模型直接以程序集嵌入资源加载，不下载、不写临时文件**，非常适合“绿色包 / 单文件 / 离线”的桌面工具。

## 2. 包与依赖

| 包 | 体积（实测 nupkg） | 说明 |
| --- | --- | --- |
| `Sdcb.SimdPaddleOCR` 2.0.0 | 0.9 MB | 核心；`net10.0` + `netstandard2.0` |
| `Sdcb.SimdPaddleOCR.ModelProvider` 1.0.0 | 7.5 KB | 模型契约，传递引用 |
| `Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny` 1.0.0 | 5.5 MB | Tiny DET+REC+字典；`Default` 含 CLS |
| `Sdcb.SimdPaddleOCR.Models.TextLineOrientation` 1.0.0 | ~1.0 MB（DLL） | 文本行方向 CLS，被中文模型包传递引用 |

**接入后的实际增量（解压后的 DLL）：约 9.2 MB**

```text
Sdcb.SimdPaddleOCR.dll                          2.2 MB
Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny.dll     6.0 MB
Sdcb.SimdPaddleOCR.Models.TextLineOrientation.dll 1.0 MB
Sdcb.SimdPaddleOCR.ModelProvider.dll            7.5 KB
```

其他事实：

- 目标框架：核心 `net10.0;netstandard2.0`；ModelProvider 与模型包 `netstandard2.0`
- ClipNest 是 `net10.0-windows`，走 `net10.0` 路径，唯一直接依赖是 ModelProvider
- CPU：AVX → AVX2 → AVX-512/VNNI → Vector/标量自动探测
- GPU：Vulkan（Windows/Linux/Android）与 Metal（macOS），仅 `net10.0`；`OcrBackend.Auto` 无合适 GPU 时自动回 CPU
- 输入：只接受交错像素内存，不提供图片路径/文件 API；我们用 WPF `FormatConvertedBitmap` 转 BGRA32 即可
- 许可：本项目 Apache-2.0；PP-OCRv6 模型来自 PaddleOCR 生态，标记 Apache-2.0，分发时需保留来源与第三方声明
- 线程安全：文档未承诺；集成时用 `SemaphoreSlim(1,1)` 串行、单实例懒加载

## 3. PoC 实测

环境：Windows 11 / .NET 10 / x64 CPU；输入是我们主窗口的 1200×780 UI 截图；Tiny 模型。

| 指标 | 实测 |
| --- | --- |
| 模型加载（冷启动） | **452–662 ms** |
| 单张识别 | **501–521 ms** |
| 进程工作集 | **26 MB** |
| 识别结果 | 56 行 / 476 字 |

**准确率观察（UI 截图）**

主内容、数字、英文基本正确：

```text
随手存 M2 测试：标签、来源与时间筛选
搜索图片、链接、文本..
快速面板ctrl+Alt+Space
SHA-256 821bf24c15da..·命中 e次·20字
2026-11-26 09:58:31
本地SQLite ·WAL 模式
数据仅存本机
```

小号 UI 标签有误识，典型例子：

| 原文字 | Tiny 识别 |
| --- | --- |
| 类型 | 美型 |
| 标签 | 标笠 |
| 文本 | 文茶 |
| CLIPNEST | CLIPWEST |
| 0 次 | e 次 |

结论：

- Tiny 的速度和内存非常优秀，适合按需 OCR；
- 小字准确率一般，UI 截图场景建议识别前把图片长边放大到 1600–2000px（或 2×），再做对比测试；
- 如果放大后仍不满足，再评估 Small / Medium 模型（本次网络镜像太慢，未完成这两个包的下载/对比）。

## 4. 与 ClipNest 的匹配度

**优点**

- 纯托管、无原生依赖：不破坏单文件/绿色打包，不引入 Paddle/ONNX/OpenCV 运行时
- 模型内嵌：离线可用，无需下载或解压临时模型
- net10.0 正好是项目目标框架，NativeAOT 也支持（x64 需 `IlcInstructionSet=avx2`）
- 低内存（26MB 工作集）、约 0.5s/张，可以放后台队列或按需触发
- 支持逐字坐标框（`returnCtcAlignment: true` + `EstimateCharacterBoxes()`），后续可做文字高亮
- Apache-2.0，专利授权明确；项目活跃、作者在 .NET OCR 生态有长期积累

**风险 / 限制**

- 项目较新（2.0.0，2026-10），生产案例少于 PaddleOCR 原生绑定或 Tesseract
- 小字准确率有限；截图中 9–12px 的 UI 标签容易错
- 模型加载有 0.5s 级冷启动，不能放 UI 线程
- 文档未承诺线程安全，必须串行推理
- 包体 +9.2MB；Tiny 已是当前最小模型，想再省只能去掉 CLS（方向分类，截图通常不需要）

## 5. 包体影响

当前 `dist\ClipNest` 是 **34MB**，但其中 **33MB 是 SQLitePCLRaw 的全平台 `runtimes` 目录**（linux/macos/android/…），因为现在是 RID 无关的 `dotnet build` 产物。

Windows-only 正式发布应使用：

```bash
dotnet publish src/ClipNest.App -c Release -r win-x64 --self-contained false -o dist/ClipNest
```

这样只会带 `win-x64` 原生资源，应用本体约 3–4MB；加上 OCR 的 9.2MB，合计约 **13MB**，仍远低于 30MB 目标。单文件压缩后还会更小。

## 6. 建议的集成方案

1. 新建 `ClipNest.Ocr`（`net10.0-windows` + `UseWPF`），引用 Core、`Sdcb.SimdPaddleOCR`、`ChineseV6Tiny`。
2. `OcrService`：
   - 首次使用时懒加载 `PaddleOcrAll.LoadAsync(ChineseV6TinyModels.Default)`；
   - `SemaphoreSlim(1,1)` 串行推理，后台线程执行，带 `CancellationToken`；
   - 输入 WPF `BitmapSource`，转 BGRA32 后调用 `Run`；
   - 小图/小字先放大到长边 ≥ 1600px 再识别（需实测确认收益）；
   - 输出 `result.Text` 和 `result.Lines`（含文字框，可做高亮）。
3. 存储：
   - 图片的 `text_content` 存 OCR 文本；FTS5 已有 `UPDATE OF text_content` 触发器，搜索自动生效；
   - 新增 `UpdateOcrTextAsync(id, text)`（接口 + SQLite + 测试 fake）；
   - 图片的列表摘要会自动显示 OCR 文本。
4. UI：
   - 图片预览增加「识别文字」按钮，识别后显示 OCR 结果块；
   - 不做全量自动 OCR，避免每张截图都吃 CPU；后续可在设置页加「自动识别图片文字」开关（默认关）；
   - 不新增命令行参数。
5. 测试：
   - 单元：OCR 文本整理、`UpdateOcrText`、FTS 搜索命中；
   - 冒烟：固定测试图 + Tiny 模型，断言包含关键词，并记录耗时/内存。

## 7. 复现

```bash
dotnet run --project tools/ocr-eval/SimdOcrPoC/SimdOcrPoC.csproj -c Release -- "D:\Company\数据\20261126 文件随手存\main-preview.png"
```

输出保存在 `tools/ocr-eval/result-tiny.txt`。

## 8. 结论

- **推荐采用 Sdcb.SimdPaddleOCR + ChineseV6Tiny**，先接「识别文字」按需识别，不做全量自动 OCR。
- 纯托管、模型内嵌、低内存、0.5s/张，和 ClipNest 的产品约束匹配。
- 小字准确率是主要短板；先用 2× 放大验证，不够再评估 Small / Medium。
- 包体增量 9.2MB，Windows-only 发布后整体仍在 30MB 以内。

## 参考

- [GitHub: sdcb/SimdPaddleOCR](https://github.com/sdcb/SimdPaddleOCR)
- [NuGet: Sdcb.SimdPaddleOCR](https://www.nuget.org/packages/Sdcb.SimdPaddleOCR)
- [NuGet: Models.ChineseV6Tiny](https://www.nuget.org/packages/Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny)
- [项目页：sdcb.ai/en/simdpaddleocr](https://sdcb.ai/en/simdpaddleocr/)
- [发布说明（cnblogs）](https://www.cnblogs.com/sdcb/p/22863347/20260907-simdpaddleocr-intro)
