<div align="center">

<img src="assets/logo-512.png" width="112" alt="FileLens 万览" />

# FileLens 万览

### 看清每一种文件 · 本地优先的全格式文件预览器

**一个纯原生 Windows 应用，把文件拖进来，用适合它的方式打开，而不是只显示一个图标。**

[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-0078D4?logo=windows)](https://www.microsoft.com/windows)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![WinUI](https://img.shields.io/badge/WinUI-3-0078D4)](https://learn.microsoft.com/windows/apps/winui/winui3/)
[![Windows App SDK](https://img.shields.io/badge/Windows%20App%20SDK-2.7-0078D4)](https://learn.microsoft.com/windows/apps/windows-app-sdk/)
[![Privacy](https://img.shields.io/badge/privacy-local%20only-success)](#隐私与安全)

<br />

> **本地优先 · 原生体验**：基于 WinUI 3 / Windows App SDK 构建，单个原生窗口完成浏览、搜索、预览与详情；所有文件只在本机流转。

</div>

---

## 目录

- [设计原则](#设计原则)
- [功能一览](#功能一览)
- [格式支持矩阵](#格式支持矩阵)
- [界面导览](#界面导览)
- [快捷键](#快捷键)
- [命令行与系统集成](#命令行与系统集成)
- [快捷方式与系统集成](#快捷方式与系统集成)
- [项目结构](#项目结构)
- [架构设计](#架构设计)
- [构建与运行](#构建与运行)
- [发布与分发](#发布与分发)
- [路线图](#路线图)
- [已知限制](#已知限制)
- [隐私与安全](#隐私与安全)
- [技术栈](#技术栈)
- [贡献](#贡献)
- [许可证](#许可证)

---

## 设计原则

- **本地优先**：所有文件只在本机读取，不联网、不上传、无遥测、不监听任何端口
- **诚实降级**：不支持的格式明确告诉你"已识别，暂不渲染"以及原因，绝不给一个空白面板
- **最小依赖面**：不引入任何第三方 UI 库或预览引擎，仅依赖微软官方的 Windows App SDK NuGet 包
- **可测试的分层**：ViewModel 不碰 UI，磁盘访问全部经 `FileSystemService`，预览全部经 `IPreviewer`
- **解压即用**：配置为免打包应用，产物文件夹拷走就能跑，不需要 MSIX 安装

---

## 功能一览

### 文件浏览

| 能力 | 说明 |
| --- | --- |
| 快捷位置 | 主页、桌面、下载、文档、图片、视频、音乐，以及所有就绪的本地磁盘 |
| 导航 | 面包屑路径、后退 / 前进 / 上一级 / 刷新、完整导航历史 |
| 视图 | 列表视图（名称 / 类型 / 大小 / 修改时间）与网格视图，运行时切换 |
| 布局 | 三栏（位置 · 文件列表 · 预览），两条分隔条均可拖动调整宽度 |
| 搜索 | 输入即筛选当前文件夹；按 `Enter` 递归搜索子文件夹，上限 500 条 |
| 排序 | 文件夹优先，其次按名称排序（不区分大小写） |
| 类型识别 | 300+ 扩展名 → 文件族 + Segoe Fluent 图标 + 分类强调色 |

### 预览

全部预览由 `PreviewService` 按责任链调度（越具体的格式越靠前，`HexPreviewer` 永远兜底），结果统一交给 `PreviewHost` 渲染。

| 预览器 | 支持格式 | 行为 |
| --- | --- | --- |
| `MediaPreviewer` | 视频 / 音频 | `MediaPlayerElement` 原生播放，带传输控制条 |
| `WebViewPreviewer` | PDF / HTML / SVG | 系统 WebView2 承载；HTML 自动剥离脚本、表单、iframe 与远程资源 |
| `SpreadsheetPreviewer` | XLSX / XLSM / ODS / CSV / TSV | 直接解析 OOXML / ODF，多工作表切换、行列网格、前 300 行 |
| `WordPreviewer` | DOCX / DOCM / ODT / OTT | 提取段落、标题与表格文字，保留标题层级 |
| `PresentationPreviewer` | PPTX / PPSX / ODP | 按页提取幻灯片文字 |
| `EbookPreviewer` | EPUB | 读取 OPF 元数据、目录与前几章正文 |
| `EmailPreviewer` | EML | MIME 头解码、正文、附件清单 |
| `FontPreviewer` | TTF / OTF / WOFF / WOFF2 / TTC | 解析 name 表（家族/样式/完整名），字号滑杆样张 |
| `DatabasePreviewer` | SQLite / DB | 只读列出表与视图、列结构、前 250 行（系统 `winsqlite3.dll`） |
| `ArchivePreviewer` | ZIP / TAR / GZ / TGZ / JAR / APK 等 | 列目录（上限 800 条），显示每个条目的大小 |
| `Model3DPreviewer` | STL / OBJ / PLY / GLB / glTF / OFF / 3MF / DAE / GCODE | ✅ **WebGL 三维视口**：轨道旋转、滚轮缩放、右键平移、线框模式、地面网格；GCODE 渲染为打印路径 |
| `SubtitlePreviewer` | SRT / VTT / ASS / SSA | 解析为带时间轴的逐条字幕卡片 |
| `ImagePreviewer` | JPG / PNG / GIF / WebP / BMP / ICO / TIFF / SVG / AVIF / HEIC / PSD 等 | WIC 解码 + 缩放 / 平移 / 旋转 / 适应窗口 / 背景切换 |
| `JsonPreviewer` | JSON / JSON5 / JSONC / GeoJSON | 自动缩进格式化；非法 JSON 保留原文 |
| `TextPreviewer` | 文本、Markdown、代码、配置、日志等 90+ 扩展名 | BOM 编码探测、行数统计，上限 2 MB |
| `HexPreviewer` | 任意其他二进制文件 | 十六进制 + ASCII 对照，前 64 KB |
| `Placeholder` | 无法解析的文件 | 显示文件族图标与具体原因 |

> 所有预览均带标题、类型、大小等上下文信息；文本、表格、文档内容均支持选择复制。

### 操作与详情

- **详情面板**：名称、位置、类型、大小、修改时间、创建时间、扩展名、只读、文件属性；文件夹额外显示子文件夹数与文件数
- **`…` 操作菜单**：用默认应用打开、在资源管理器中定位、复制完整路径
- **拖放**：把文件或文件夹拖进窗口任意位置，自动定位并预览
- **文件选择器**：`Ctrl+O` 打开原生 `FileOpenPicker`
- **主题**：标题栏按钮循环切换 浅色 → 深色 → 跟随系统；Mica 背景
- **状态栏**：实时显示项目数、当前选中文件与大小，右下角标注"本地运行 · 文件不上传"

---

## 格式支持矩阵

识别覆盖 **300+ 扩展名**，按文件族归类：

| 文件族 | 代表扩展名 | 当前预览 |
| --- | --- | --- |
| 图像 | `jpg` `png` `gif` `webp` `avif` `bmp` `ico` `tiff` `heic` `psd` `svg` `jxl` `dds` | ✅ WIC 解码 + 缩放 / 平移 / 旋转 |
| 矢量 / 设计稿 | `svg` `ai` `eps` `psb` `xd` `sketch` `fig` | ⚠️ SVG 可渲染，其余仅识别 |
| 视频 / 音频 | `mp4` `mkv` `mov` `webm` `avi` `wmv` `flv` `ts` `mp3` `wav` `flac` `m4a` `ogg` | ✅ `MediaPlayerElement` 原生播放（依赖系统编解码器） |
| 3D 模型 | `glb` `gltf` `stl` `obj` `ply` `off` `3mf` `dae` `gcode` | ✅ WebGL 三维视口（旋转 / 缩放 / 平移 / 线框） |
| PDF | `pdf` | ✅ 系统 WebView2 查看器 |
| 文档 | `docx` `docm` `odt` `ott` `doc` `wps` `rtf` | ✅ 段落 / 标题 / 表格文字提取 |
| 电子表格 | `xlsx` `xlsm` `ods` `csv` `tsv` `xls` | ✅ 多工作表、行列网格（OOXML / ODF 原生解析） |
| 演示文稿 | `pptx` `ppsx` `odp` `ppt` | ✅ 逐页文字提取 |
| 电子书 | `epub` | ✅ 元数据、目录、前几章正文；其余格式仅识别 |
| 网页 | `html` `htm` `xhtml` `svg` | ✅ WebView2 隔离渲染 |
| 文本 / 代码 | `txt` `md` `log` `yaml` `toml` `xml` `cs` `js` `py` `rs` `go` `sql` … | ✅ 原生（含编码探测） |
| JSON | `json` `json5` `jsonc` `geojson` | ✅ 自动格式化 |
| 字幕 | `srt` `vtt` `ass` `ssa` `sbv` `ttml` | ✅ 时间轴逐条卡片 |
| 压缩包 | `zip` `tar` `tgz` `gz` `jar` `apk` `whl` `epub` … | ✅ 目录列表（ZIP / TAR / GZip 原生解析） |
| 邮件 | `eml` | ✅ 头字段 / 正文 / 附件清单 |
| 数据库 | `sqlite` `db` `db3` | ✅ 表结构 + 前 250 行只读预览 |
| 字体 | `ttf` `otf` `woff` `woff2` `ttc` | ✅ name 表 + 字号样张 |
| 程序 / 二进制 | `exe` `dll` `bin` `dat` `pdb` | ✅ 十六进制 dump |
| 其他 | 任意未知扩展名、无扩展名小文件 | ✅ 十六进制 / 文本自动判定 |

> 完整映射表见 [`filelens/Services/FileTypeRegistry.cs`](filelens/Services/FileTypeRegistry.cs)。

---

## 界面导览

```
┌──────────────────────────────────────────────────────────────────────────┐
│  ◈  FileLens 万览 · 看清每一种文件                    🌓   ─  □  ✕     │  ← 自定义标题栏（Mica）
├──────────────────────────────────────────────────────────────────────────┤
│  ←  →  ↑  ⟳  │ D: › filelen › samples │  🔍 筛选… Enter 递归搜索 │ 打开 ▾ │  ← 命令栏
├───────────────┬──────────────────────────────┬───────────────────────────┤
│ FILELENS 万览  │ 名称        类型   大小  时间  │ 📄 示例-数据.json   ⓘ  ⋯ │
│               ├──────────────────────────────┼───────────────────────────┤
│ 位置           │ 📁 3D-Draco-Box   文件夹      │  {                        │
│  🏠 主页       │ 📁 3D-Duck-glTF   文件夹      │    "project": "FileLens", │
│  🖥 桌面       │ 🧊 示例-3D-齿轮   3D 模型     │    "version": "1.0.0",    │
│  ⬇ 下载       │ 🧊 示例-3D-雕像   3D 模型     │    "localFirst": true,    │
│  📄 文档       │ 📝 示例-3D-晶体   代码/配置   │    ...                    │
│  🖼 图片       │ { } 示例-数据.json JSON       │  }                        │
│  🎬 视频       │ ...                          │                           │
│  ♪ 音乐        │                              │  ← 预览区（可切换详情）   │
│               │  ← 列表 / 网格，可拖动分栏    │                           │
│ 磁盘           │                              │                           │
│  💽 本地磁盘 C:│                              │                           │
│  💽 本地磁盘 D:│                              │                           │
├───────────────┴──────────────────────────────┴───────────────────────────┤
│  59 个项目 · 示例-数据.json · 658 B              本地运行 · 文件不上传    │  ← 状态栏
└──────────────────────────────────────────────────────────────────────────┘
```

---

## 快捷键

| 快捷键 | 动作 | 快捷键 | 动作 |
| --- | --- | --- | --- |
| `Ctrl+O` | 打开文件选择器 | `↑` / `↓` | 在文件列表中移动选中 |
| `Ctrl+K` | 聚焦搜索框 | `Enter` | 打开当前项目 / 预览 |
| `Alt+←` / `Alt+→` | 后退 / 前进 | `Space` | 切换当前项目详情 |
| `←` / `Backspace` | 返回上一级文件夹 | `Esc` | 关闭详情 / 清除搜索 |
| `F5` | 刷新当前文件夹 | 搜索框内 `Enter` | 递归搜索子文件夹 |
| 搜索框内 `Esc` | 清除搜索 | 双击列表项 | 打开文件夹 / 外部打开文件 |

---

## 命令行与系统集成

```powershell
filelens.exe                                      # 打开用户主页
filelens.exe --path "D:\某个文件夹"                # 直接打开指定文件夹
filelens.exe --path "D:\报告\示例.json"            # 打开所在文件夹并自动选中、预览该文件
filelens.exe --path="D:\图片\a.png"                # 等号形式
filelens.exe "D:\报告\示例.pdf"                    # 尾参数形式（供右键「打开方式」使用）
```

`App.ParseStartPath` 支持 `--path` / `-p` / `--path=` 与裸尾路径四种形式；传入**文件**时会导航到其所在目录并自动选中，传入**文件夹**时直接浏览。

> 右键「打开方式」注册由 `scripts/Register-FileLens.ps1` 自动完成，详见下一节。

---

## 快捷方式与系统集成

`scripts/` 目录提供两条一键脚本，全部写入当前用户注册表（`HKCU`），**不需要管理员权限**，也**不会替换你现有的默认程序**。

| 脚本 | 作用 |
| --- | --- |
| `安装快捷方式.cmd` | 双击运行：注册右键菜单 + 「打开方式」 + 创建桌面与开始菜单快捷方式 |
| `移除快捷方式.cmd` | 双击运行：清除上述所有注册与快捷方式 |

也可以直接调用 PowerShell 脚本：

```powershell
.\scripts\Register-FileLens.ps1 -DesktopShortcut -StartMenu
.\scripts\Unregister-FileLens.ps1
```

注册完成后你会得到：

- **桌面快捷方式** `FileLens 万览.lnk`
- **开始菜单条目** `FileLens 万览`
| **右键菜单**「用 FileLens 预览」，对任意文件与文件夹生效（使用系统放大镜图标，而非产品 logo） |
- **「打开方式」列表**：涵盖 28 种常见格式（文本、图像、PDF、音视频、压缩包、3D 模型、字体、字幕、数据库等）

脚本会自动定位最近一次构建的 `filelens.exe`；也可显式指定：

```powershell
.\scripts\Register-FileLens.ps1 -ExePath 'D:\apps\FileLens\filelens.exe'
```

---

## 项目结构

```text
filelens/                                  # 仓库根目录
├─ filelens.slnx                          # 解决方案（.NET 新格式）
├─ README.md                              # 本文档
├─ .gitignore                             # 忽略 bin/ obj/ .vs/ 等
├─ assets/                                # 仓库级品牌资源（logo）
├─ scripts/                               # 快捷方式与系统集成
│  ├─ Register-FileLens.ps1               # 注册右键菜单 / 打开方式 / 快捷方式
│  ├─ Unregister-FileLens.ps1             # 完整撤销
│  ├─ 安装快捷方式.cmd                     # 双击运行的包装脚本
│  └─ 移除快捷方式.cmd
└─ filelens/                              # WinUI 3 项目
   ├─ App.xaml / App.xaml.cs              # 应用入口、全局资源、--path 解析
   ├─ MainWindow.xaml(.cs)                # Mica 窗口、自定义 TitleBar、根 Frame
   ├─ MainPage.xaml(.cs)                  # 三栏界面、事件、快捷键、分隔条拖动
   ├─ Models/
   │  ├─ Observable.cs                    # 轻量 INotifyPropertyChanged 基类
   │  ├─ FileKind.cs                      # 文件族枚举、图标字形、分类强调色
   │  ├─ FileItem.cs                      # 列表项、大小格式化、元数据行
   │  ├─ FileLocation.cs                  # 左侧快捷位置
   │  └─ PreviewModels.cs                 # PreviewKind / PreviewResult 及各结构化数据模型
   ├─ Services/
   │  ├─ FileTypeRegistry.cs              # 300+ 扩展名 → 文件族映射
   │  ├─ FileSystemService.cs             # 目录枚举、递归搜索、元数据读取
   │  ├─ PreviewService.cs                # 预览责任链调度 + 图片 / JSON / 文本 / 十六进制渲染器
   │  ├─ OfficePreviewers.cs              # Word / 表格 / 演示文稿的 OOXML & ODF 解析
   │  ├─ StructuredPreviewers.cs          # 媒体 / WebView / 压缩包 / EPUB / 邮件 / 字体 / 3D / 字幕 / SQLite
   │  └─ NativeSqlite.cs                  # 系统 winsqlite3.dll 只读绑定（零 NuGet 依赖）
   ├─ Controls/PreviewHost.xaml(.cs)      # 统一渲染全部 PreviewKind 的预览宿主
   ├─ ViewModels/MainViewModel.cs         # 导航历史、筛选、选中、预览、主题状态
   ├─ Converters/Converters.cs            # XAML 值转换器（可见性 / 颜色 / 图片源）
   ├─ Assets/                             # 应用图标与磁贴资源
   ├─ Properties/
   │  ├─ launchSettings.json              # Unpackaged / Package 启动配置
   │  └─ PublishProfiles/win-*.pubxml     # x64 / x86 / ARM64 发布配置
   ├─ Package.appxmanifest                # 应用清单（正式打包时使用）
   ├─ app.manifest                        # DPI / 兼容性清单
   └─ filelens.csproj
```

---

## 架构设计

```text
┌─────────────────────────────────────────────────────────────┐
│                    View  (XAML + code-behind)                 │
│   MainWindow ── Frame ── MainPage                             │
│   三栏布局 / 命令栏 / 列表 / 预览 / 详情 / 状态栏              │
└──────────────────────────┬──────────────────────────────────┘
                           │ x:Bind (编译期绑定) + 事件
┌──────────────────────────▼──────────────────────────────────┐
│                      MainViewModel                           │
│   导航历史 / 当前路径 / 筛选 / 选中 / 视图模式 / 主题 / 状态    │
│   ← 不引用任何 UI 控件，纯状态 + 命令                          │
└──────────┬──────────────────────────────┬───────────────────┘
           │                              │
┌──────────▼──────────────┐   ┌───────────▼────────────────────┐
│   FileSystemService      │   │        PreviewService           │
│   目录枚举 / 递归搜索     │   │  IPreviewer[] 责任链（16 个渲染器）│
│   元数据 / 快捷位置       │   │  Media → WebView → Office → 结构化→│
│  Image → Text → Hex → Placeholder │
                               └───────────┬────────────────────┘
                                           │ PreviewResult
                               ┌───────────▼────────────────────┐
                               │           PreviewHost            │
                               │  按 Kind 组合原生视觉树：         │
                               │  媒体 / WebView2 / 表格 / 文档    │
                               │  图片查看器 / 十六进制 / 信息面板  │
                               └────────────────────────────────┘
```

**关键实现细节**

- **异步与取消**：目录加载、递归搜索、预览分别持有独立 `CancellationTokenSource`，快速切换选中不会堆积旧任务
- **并发安全的文件读取**：所有 `FileStream` 使用 `FileShare.ReadWrite`，预览正在被其他程序写入的文件不会抛异常
- **编码探测**：文本预览先读 4 字节判断 BOM，无 BOM 回退 UTF-8
- **体积上限**：文本预览 2 MB、十六进制 64 KB、递归搜索 500 条，避免超大文件冻结 UI
- **`x:Bind` 空值处理**：预览区维护一个非 null 的 `PreviewResult.Empty()` 状态，避免绑定路径中断导致所有分区同时可见
- **主题**：`RequestedTheme` 应用于 `XamlRoot.Content`，运行时切换无需重启

---

## 构建与运行

### 环境要求

| 项 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 1809 (build 17763) 或更高 / Windows 11 |
| SDK | .NET 10 SDK（项目目标 `net10.0-windows10.0.26100.0`） |
| IDE | Visual Studio 2026（含 **Windows App SDK** 工作负载），或纯 `dotnet` CLI |
| 运行时 | Windows App SDK 2.7（本机已安装即可；发布时随包分发） |
| 架构 | `x64` / `ARM64`（`x86` 也能编译，但未提供安装包） |

### 命令行构建

```powershell
git clone https://github.com/zhanjhn-studio/filelens.git
cd filelens

# Debug（x64）
dotnet build filelens\filelens.csproj -p:Platform=x64

# Release
dotnet build filelens\filelens.csproj -c Release -p:Platform=x64

# ARM64（可在 x64 机器上交叉编译）
dotnet build filelens\filelens.csproj -c Release -p:Platform=ARM64 -p:RuntimeIdentifier=win-arm64
```

产物：

```text
filelens\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe
filelens\bin\ARM64\Release\net10.0-windows10.0.26100.0\win-arm64\filelens.exe
```

> `RuntimeIdentifier` 默认取当前进程架构，所以 x64 上 `-p:Platform=x64` 时无需再写 RID。

### 运行

本项目配置为 **免打包（unpackaged）应用**（`WindowsPackageType=None` + `EnableMsixTooling=false`）。WinAppSDK 引导程序在启动时从机器级运行时解析依赖，因此**双击 exe 即可运行，无需安装 MSIX、无需注册包身份**。

```powershell
.\filelens\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe
.\filelens.exe --path "D:\某个位置\示例.json"
```

> ⚠️ 请直接运行 `bin\...\win-x64\` 下的 exe，不要从 `obj\` 或项目根目录启动。

### 自检：`--info`

不确定手上这份是哪个架构、有没有走模拟层时：

```powershell
filelens.exe --info
```

```text
FileLens 万览 — 运行信息
--------------------------------------------
程序架构     : ARM64
本机 CPU     : ARM64
模拟层运行   : 否
运行时版本   : .NET 10.0.15
...
```

架构取自 `IsWow64Process2`，因此即使在 ARM64 设备上跑的是 x64 版本，也能如实报告「程序架构 x64 / 本机 CPU ARM64 / 模拟层运行 是」。不在终端里启动时，报告会写入 `%LOCALAPPDATA%\FileLens\info.txt` 并自动打开。

### 关于 ARM64

应用对 ARM64 是**原生**支持，不是靠模拟层：

- `Platforms` 包含 `ARM64`，`RuntimeIdentifier` 默认跟随进程架构，`build-all.ps1` 会完整跑一遍 arm64 流水线
- 现代码（`coreclr.dll`、`clrjit.dll`、`WebView2Loader.dll` 等）都是真正的 `0xAA64` ARM64 二进制（`Microsoft.WinUI.dll` 是纯 IL 程序集，两种架构下字节一致，属正常现象）
- 缩略图解码改为按核数并行，在核数较少的 ARM64 平板 / 二合一设备上也能快速填充列表
- 缺少 WebView2 运行时或 Windows App SDK 时给出可读提示，不留空白面板

### 在 Visual Studio 中

请使用 **「filelens (Unpackaged)」** 启动配置（`launchSettings.json` 中 `commandName: Project`）。

「filelens (Package)」为 MSIX 打包配置，仅在正式发布时使用；打包应用需要注册调试身份，直接跑未注册的 exe 会报 `REGDB_E_CLASSNOTREG`。

---

## 发布与分发

### 一键构建全部架构

```powershell
.\build\build-all.ps1
```

脚本会为 **x64** 与 **ARM64** 分别产出三个文件：

```text
dist\
├─ FileLens-万览-1.0.0-win-x64\                    # 便携版目录（解压即用）
├─ FileLens-万览-1.0.0-win-x64.zip                 # 便携版压缩包
├─ FileLens-万览-1.0.0-win-x64-安装程序.exe         # 单文件安装包
├─ FileLens-万览-1.0.0-win-arm64\                  # 同上，ARM64 原生版
├─ FileLens-万览-1.0.0-win-arm64.zip
└─ FileLens-万览-1.0.0-win-arm64-安装程序.exe
```

只构建某一个架构、或跳过安装包：

```powershell
.\build\build-all.ps1 -Architectures arm64
.\build\build-all.ps1 -SkipInstaller
```

### 两个必须注意的坑

**1. 从 `bin\` 打包，不要从 `publish\` 打包。**
本项目是免打包应用，运行时需要 `filelens.pri` 与编译后的 `*.xbf`。`dotnet publish` 不会带上这些文件，用它打包出来的程序会在 `MainWindow` 构造函数里抛 `XamlParseException` 直接闪退。脚本因此固定从 Release **build** 输出目录打包，并对这几个文件做存在性校验。

**2. 每个架构必须单独编译、单独打包。**
`coreclr.dll`、`clrjit.dll`、`WebView2Loader.dll`、`Microsoft.DiaSymReader.Native.*.dll` 等都是原生二进制，架构不同内容就不同。**不能**用一个架构的产物冒充另一个，否则装上去必然启动失败。脚本对两个架构各跑一遍完整流水线。

### 单文件安装程序

`installer/` 是一个 WinForms 项目：把上面生成的 `payload.zip` 作为清单资源嵌进去，再 `PublishSingleFile` 打成**一个** exe（自带 .NET 运行时，无需联网、无需额外下载）。

用户双击后：检测到未安装 → 显示安装界面（可选目录，默认 `%LOCALAPPDATA%\Programs\FileLens`，需管理员权限的目录会提示）；检测到已安装 → 切换为维护模式（打开 / 修复重装 / 卸载）。

关于架构，安装程序会做三件事：

- 用 `IsWow64Process2` 读取**真实** CPU 架构（不是被模拟层改写过的值），并在界面上显示 `安装包 x64 · 本机 x64`
- 检测 Windows App SDK 运行时是否已按本包架构注册；缺失时给出下载入口，而不是让用户装完打不开
- 安装前清理旧目录里**另一架构**的原生运行时文件，避免 x64 与 ARM64 文件混在一起；若检测到是跨架构替换，会先向用户确认

> 在 ARM64 设备上请使用 `win-arm64` 的安装包。x64 包也能跑，但会经由模拟层，预览解码会明显更慢。安装完成后可用 `filelens.exe --info` 查看当前运行架构与是否走模拟。

**Windows App SDK 运行时是必需项**：本应用是免打包应用，启动时从机器级运行时解析 WinUI。用户机器上若没有对应架构的运行时，安装程序会提示下载，应用本身在缺少 WebView2 时也会给出可读提示而非空白窗口。

---

## 路线图

按性价比排序，欢迎认领：

- [x] **全格式预览引擎**：媒体、PDF / HTML、Office、EPUB、压缩包、邮件、字体、SQLite、3D、字幕、图片、文本、JSON、十六进制均已接入
- [x] 原生媒体播放（`MediaPlayerElement`）
- [x] 图片查看器：缩放、平移、旋转、适应窗口、背景切换
- [x] 三维模型可视化视口：WebGL 渲染、轨道相机、线框模式、GCODE 路径
- [x] 快捷方式与系统集成：桌面 / 开始菜单快捷方式、右键菜单、「打开方式」注册
- [ ] 更完整的 Office 版式还原（页眉页脚、合并单元格、图表、字体度量）
- [ ] RAR / 7Z / BZ2 / XZ / ZST 解压支持（当前支持 ZIP / TAR / GZip）
- [ ] 网格视图缩略图（异步缓存，避免阻塞 UI）
- [ ] 最近文件、收藏夹、`ApplicationData` 持久化
- [ ] 右键「打开方式」注册 / 撤销脚本
- [ ] 语法高亮（当前为等宽字体纯文本，语言字段已预留）
- [ ] 从文件路径加载字体以渲染真实字形样张
- [ ] MSIX 正式打包与代码签名、自动更新
- [ ] 单元测试与 UI 自动化测试

---

## 已知限制

- **三维模型**：使用 WebGL 实时渲染，支持轨道旋转、滚轮缩放、右键平移、线框模式与地面网格；FBX / USDZ / 3DS 等二进制场景格式暂不支持几何解析
- **Office 版式**：DOCX / XLSX / PPTX / ODF 提取文字与表格数据，不还原复杂版式、图表、SmartArt 与精确字体度量
- **压缩格式**：ZIP / TAR / GZ / TGZ 由托管代码解析；RAR / 7Z / TAR.BZ2 / TAR.XZ 借助系统自带的 `tar.exe`（Windows 10 1809+）；裸 `.bz2` / `.xz` / `.zst` 单文件流使用系统中已安装的 `bzip2` / `xz` / `zstd` 解码
- **媒体编解码**：能否播放取决于系统已安装的编解码器；不支持时可用默认应用打开
- **PDF / HTML**：依赖系统 WebView2 Runtime；HTML 会剥离脚本、表单、iframe 与远程资源
- **字体样张**：解析 name 表的字体信息，样张使用系统默认字体渲染（WinUI 无法从任意文件路径加载字体）
- **图片编解码**：依赖 Windows WIC；HEIC / AVIF / PSD 等格式需系统安装对应编解码器
- **大文件**：文本预览截断至前 2 MB，十六进制仅读前 64 KB，递归搜索最多 500 条结果，表格 / 数据库前 300 / 250 行
- **无语法高亮 / 无 OCR / 无视频转码 / 无公式重算**
- **隐藏文件**：枚举时跳过 `Hidden` 与 `System` 属性项，暂不提供显示开关
- **权限**：受账户权限限制的目录会静默跳过，不弹错误
- **文件关联**：当前版本未附带右键注册脚本，需手动配置
- **单窗口**：暂不支持多标签页 / 多窗口

---

## 隐私与安全

- 所有文件**只在本机读取**，不上传、不联网、无遥测、无第三方 CDN 依赖
- 应用**不监听任何端口**，不存在本地 HTTP 攻击面
- 不写入用户文件：默认应用打开、资源管理器定位、复制路径均为只读/系统操作
- 只读访问：所有预览均通过 `FileAccess.Read` + `FileShare.ReadWrite` 打开
- 无云同步、无账号、无使用统计

---

## 技术栈

| 类别 | 选型 |
| --- | --- |
| UI 框架 | WinUI 3（Windows App SDK 2.7）、XAML、`x:Bind` 编译期绑定 |
| 视觉 | Fluent Design、Mica backdrop、自定义 `TitleBar`、Segoe Fluent Icons |
| 运行时 | .NET 10、C# 13、`ImplicitUsings` + `Nullable` |
| 数据 | 自实现 `Observable` / `INotifyPropertyChanged`，`ObservableCollection<T>` |
| 文件 | `System.IO` + `System.IO.Compression` + `System.Formats.Tar` + `Windows.Storage`（WIC）+ `Windows.Storage.Pickers` |
| 媒体 / 网页 | `MediaPlayerElement` + `WebView2`（系统运行时，无第三方前端资产） |
| 三维 | WebView2 + 原生 WebGL 着色器（自写轨道相机与 Phong 光照，无 three.js 依赖） |
| 压缩 | `System.IO.Compression` + `System.Formats.Tar` + 系统 `tar.exe`（RAR / 7Z / BZ2 / XZ） |
| 数据库 | 系统 `winsqlite3.dll` P/Invoke 只读绑定 |
| 序列化 / 解析 | `System.Text.Json`、`System.Xml.Linq` |
| 部署 | 免打包（`WindowsPackageType=None`）；`build\build-all.ps1` 一键产出 x64 / ARM64 便携版 + 单文件离线安装程序 |
| 第三方 NuGet | **仅** `Microsoft.WindowsAppSDK` / `Microsoft.Windows.SDK.BuildTools` 官方包 |

---

## 贡献

欢迎提 Issue 与 PR。建议流程：

1. Fork 仓库并创建功能分支
2. 新增预览器时实现 `IPreviewer` 并在 `PreviewService` 构造函数的责任链中注册，注意**顺序**（越具体的放前面，`HexPreviewer` 永远兜底）
3. 保持 ViewModel 不引用 UI 控件、磁盘访问走 `FileSystemService`
4. 提交前跑 `dotnet build ... -c Release -p:Platform=x64`，确保 0 警告 0 错误
5. 附上改动说明与验证方式

---

## 许可证

本仓库目前**未附带项目自身的开源许可证文件**。版权归 zhanjhn-studio 工作室所有；如需开源、商用或二次分发，请先与工作室确认授权条款。

> 💡 建议：确定授权方式后补一个 `LICENSE` 文件（MIT / Apache-2.0 / 专有均可），并把本节与顶部徽章同步更新。

---

<div align="center">

**FileLens 万览 · 看清每一种文件。**

*本地运行 · 不上传 · 不追踪*

</div>
