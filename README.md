<div align="center">

# FileLens 万览

### 看清每一种文件 · 本地优先的全格式文件预览器

**一个纯原生 Windows 应用，把文件拖进来，用适合它的方式打开，而不是只显示一个图标。**

[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-0078D4?logo=windows)](https://www.microsoft.com/windows)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![WinUI](https://img.shields.io/badge/WinUI-3-0078D4)](https://learn.microsoft.com/windows/apps/winui/winui3/)
[![Windows App SDK](https://img.shields.io/badge/Windows%20App%20SDK-2.7-0078D4)](https://learn.microsoft.com/windows/apps/windows-app-sdk/)
[![Privacy](https://img.shields.io/badge/privacy-local%20only-success)](#隐私与安全)

<br />

> **v2.0 架构重写**：本版本从 0 用 **WinUI 3 / Windows App SDK** 重写，取代了早期的 Python + 浏览器方案。
> 不再需要 Python 环境、不再启动本地 HTTP 服务、不再调用默认浏览器 —— 一个原生窗口完成全部工作。
> 旧的 Python + Web 实现完整保留在 Git 历史中（见 `14a8268` / `7d0ae17`），随时可回溯。

</div>

---

## 目录

- [为什么重写](#为什么重写)
- [设计原则](#设计原则)
- [功能一览](#功能一览)
- [格式支持矩阵](#格式支持矩阵)
- [界面导览](#界面导览)
- [快捷键](#快捷键)
- [命令行与系统集成](#命令行与系统集成)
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

## 为什么重写

早期版本是一个本地 Python HTTP 服务 + 浏览器前端：功能覆盖很广，但启动链路长（服务进程 → 端口 → 令牌 → 浏览器），Windows 集成也始终隔着一层。

这一版把**应用外壳**彻底原生化。但有一条务实的边界：

> 原项目 90% 的价值在 `web/vendor/` 下那套离线预览引擎 —— Three.js、SheetJS、docx-preview、pdf.js、libarchive-WASM 等，撑起了 330 多种格式。用 C#/XAML 从零复刻这些渲染器既不现实也不划算。

因此采用**分层策略**，而不是简单粗暴地"全部重写"：

| 层 | 做法 | 理由 |
| --- | --- | --- |
| **壳（原生 WinUI）** | 窗口、导航、列表、搜索、详情、主题、拖放、文件关联 | 重写收益最大：更快的启动、真正的 Fluent 质感、原生系统集成 |
| **预览（可插拔）** | 定义 `IPreviewer` 接口；原生擅长的格式直接 C# 实现 | 图片、文本、JSON、十六进制用原生做，质量不输甚至更好 |
| **复杂格式（预留）** | 保留接口与降级说明，后续挂 WebView2 复用原 JS 引擎 | 不丢掉已有的引擎积累，需要时一次性拿回 PDF / Office / 3D |

结果：**零 Python 依赖、零 HTTP 服务、零浏览器、零外部 CDN**。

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

| 预览器 | 支持格式 | 行为 |
| --- | --- | --- |
| `ImagePreviewer` | JPG / PNG / GIF / WebP / BMP / ICO / TIFF / SVG / AVIF / HEIC / PSD 等 | 经 `StorageFile` + WIC 解码，等比例显示；无编解码器时自动降级 |
| `JsonPreviewer` | `.json` / `.json5` / `.jsonc` / `.geojson` | 自动缩进格式化；非法 JSON 保留原文；支持注释与尾逗号 |
| `TextPreviewer` | 文本、Markdown、代码、配置、字幕、日志等 90+ 扩展名 | 自动探测 BOM 编码（UTF-8 / UTF-16 LE / BE），显示行数，上限 2 MB |
| `HexPreviewer` | 任意其他二进制文件 | 十六进制 + ASCII 对照，安全读取前 64 KB |
| `Placeholder` | 尚未移植的格式 | 显示文件族图标与具体原因说明 |

> 文本与 JSON 预览支持选择复制；所有预览均带标题、类型、大小等上下文信息。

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
| 图像 | `jpg` `png` `gif` `webp` `avif` `bmp` `ico` `tiff` `heic` `psd` `svg` `jxl` `dds` | ✅ 原生 WIC |
| 矢量 / 设计稿 | `svg` `ai` `eps` `psb` `xd` `sketch` `fig` | ⚠️ 部分可渲染，其余仅识别 |
| 视频 | `mp4` `mkv` `mov` `webm` `avi` `wmv` `flv` `ts` | 🔜 待接媒体引擎 |
| 音频 | `mp3` `wav` `flac` `aac` `m4a` `ogg` `opus` `wma` | 🔜 待接媒体引擎 |
| 3D 模型 | `glb` `gltf` `stl` `obj` `ply` `fbx` `dae` `3ds` `usdz` `3mf` `gcode` | 🔜 待接 WebGL / Three.js |
| PDF / 文档 | `pdf` `docx` `doc` `rtf` `odt` `wps` | 🔜 待接文档引擎 |
| 电子表格 | `xlsx` `xls` `ods` `csv` `tsv` | 🔜 待接 SheetJS |
| 演示文稿 | `pptx` `ppt` `odp` `key` | 🔜 待接演示引擎 |
| 电子书 | `epub` `mobi` `azw3` `fb2` `djvu` `cbz` | 🔜 待接阅读器 |
| 文本 / 代码 | `txt` `md` `log` `json` `yaml` `toml` `xml` `html` `cs` `js` `py` `rs` `go` `sql` … | ✅ 原生（含语法分类） |
| 字幕 | `srt` `vtt` `ass` `ssa` `sbv` `ttml` | ✅ 按文本预览 |
| 压缩包 | `zip` `rar` `7z` `tar` `gz` `xz` `zst` `iso` `cab` | 🔜 待接 WASM 解压 |
| 邮件 / 数据库 / 字体 | `eml` `msg` `sqlite` `db` `ttf` `otf` `woff2` | 🔜 仅显示元数据 |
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

> 当前版本尚未附带右键「打开方式」注册脚本（旧版 `.cmd/.ps1` 已随架构重写移除）。如需接入，把上述路径形式注册到 `HKCU\Software\Classes\*\shell` 即可，不会抢占默认程序。

---

## 项目结构

```text
filelens/                                  # 仓库根目录
├─ filelens.slnx                          # 解决方案（.NET 新格式）
├─ README.md                              # 本文档
├─ .gitignore                             # 忽略 bin/ obj/ .vs/ 等
└─ filelens/                              # WinUI 3 项目
   ├─ App.xaml / App.xaml.cs              # 应用入口、全局资源、--path 解析
   ├─ MainWindow.xaml(.cs)                # Mica 窗口、自定义 TitleBar、根 Frame
   ├─ MainPage.xaml(.cs)                  # 三栏界面、事件、快捷键、分隔条拖动
   ├─ Models/
   │  ├─ Observable.cs                    # 轻量 INotifyPropertyChanged 基类
   │  ├─ FileKind.cs                      # 文件族枚举、图标字形、分类强调色
   │  ├─ FileItem.cs                      # 列表项、大小格式化、元数据行
   │  └─ FileLocation.cs                  # 左侧快捷位置
   ├─ Services/
   │  ├─ FileTypeRegistry.cs              # 300+ 扩展名 → 文件族映射
   │  ├─ FileSystemService.cs             # 目录枚举、递归搜索、元数据读取
   │  └─ PreviewService.cs                # IPreviewer 调度 + 4 个原生预览器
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
│   目录枚举 / 递归搜索     │   │  IPreviewer[] 责任链             │
│   元数据 / 快捷位置       │   │  Image → Json → Text → Hex       │
└─────────────────────────┘   │  → Placeholder（诚实降级）        │
                               └───────────┬────────────────────┘
                                           │ 预留扩展点
                               ┌───────────▼────────────────────┐
                               │  WebView2Previewer (规划中)      │
                               │  复用 Three.js / SheetJS / pdf.js │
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
| 架构 | `x86` / `x64` / `ARM64` 均可 |

### 命令行构建

```powershell
git clone https://github.com/zhanjhn-studio/filelens.git
cd filelens

# Debug（x64）
dotnet build filelens\filelens.csproj -p:Platform=x64

# Release
dotnet build filelens\filelens.csproj -c Release -p:Platform=x64
```

产物：

```text
filelens\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe
```

### 运行

本项目配置为 **免打包（unpackaged）应用**（`WindowsPackageType=None` + `EnableMsixTooling=false`）。WinAppSDK 引导程序在启动时从机器级运行时解析依赖，因此**双击 exe 即可运行，无需安装 MSIX、无需注册包身份**。

```powershell
.\filelens\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe
.\filelens.exe --path "D:\某个位置\示例.json"
```

> ⚠️ 请直接运行 `bin\...\win-x64\` 下的 exe，不要从 `obj\` 或项目根目录启动。

### 在 Visual Studio 中

请使用 **「filelens (Unpackaged)」** 启动配置（`launchSettings.json` 中 `commandName: Project`）。

「filelens (Package)」为 MSIX 打包配置，仅在正式发布时使用；打包应用需要注册调试身份，直接跑未注册的 exe 会报 `REGDB_E_CLASSNOTREG`。

---

## 发布与分发

项目自带三个平台的发布配置（`Properties/PublishProfiles/win-{x64,x86,arm64}.pubxml`）：`SelfContained=true`、`PublishSingleFile=False`、文件系统输出。

```powershell
dotnet publish filelens\filelens.csproj -c Release -p:Platform=x64 -p:PublishProfile=win-x64.pubxml
```

发布目录：

```text
filelens\bin\Release\net10.0-windows10.0.26100.0\win-x64\publish\
```

分发时把整个 `publish\` 文件夹打包即可，**不要只单独拷贝 `filelens.exe`** —— 同目录下的 WinAppSDK 运行时 DLL 与 `Assets/` 资源必须一起分发。

正式上架 Microsoft Store 或需要系统级文件关联时，把 `WindowsPackageType` 改回默认（MSIX）并使用「filelens (Package)」配置打包签名。

---

## 路线图

按性价比排序，欢迎认领：

- [ ] **接 WebView2 复用原 `web/vendor/` 离线引擎** —— 一次性拿回 PDF / Office / 3D / 压缩包 / EPUB 预览，最大的功能跃迁
- [ ] 原生媒体播放（`MediaPlayerElement`）接管视频与音频
- [ ] 图片查看器增强：滚轮缩放、拖动平移、适应窗口、1:1、旋转、棋盘格背景
- [ ] 网格视图缩略图（异步缓存，避免阻塞 UI）
- [ ] 最近文件、收藏夹、`localStorage` → `ApplicationData` 持久化
- [ ] 右键「打开方式」注册 / 撤销脚本（替代旧版 `.cmd`）
- [ ] 语法高亮（当前为等宽字体纯文本，语言字段已预留）
- [ ] SQLite / 压缩包 / 字体 / 邮件的原生结构化预览
- [ ] MSIX 正式打包与代码签名、自动更新
- [ ] 单元测试与 UI 自动化测试

---

## 已知限制

- **预览覆盖**：3D、PDF、Office、EPUB、音视频、压缩包、字体、邮件、SQLite 目前仅显示类型与元数据，不做内容渲染
- **图片编解码**：依赖 Windows WIC；HEIC / AVIF / PSD 等格式需系统安装对应编解码器，否则自动降级为占位说明
- **大文件**：文本预览截断至前 2 MB，十六进制仅读前 64 KB，递归搜索最多 500 条结果
- **无语法高亮 / 无 OCR / 无视频转码 / 无公式重算**
- **隐藏文件**：枚举时跳过 `Hidden` 与 `System` 属性项，暂不提供显示开关
- **权限**：受账户权限限制的目录会静默跳过，不弹错误
- **文件关联**：当前版本未附带右键注册脚本，需手动配置
- **单窗口**：暂不支持多标签页 / 多窗口

---

## 隐私与安全

- 所有文件**只在本机读取**，不上传、不联网、无遥测、无第三方 CDN 依赖
- 应用**不监听任何端口**（与早期 Python 服务版本不同，不存在本地 HTTP 攻击面）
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
| 文件 | `System.IO` + `Windows.Storage`（WIC 图像解码）+ `Windows.Storage.Pickers` |
| 序列化 | `System.Text.Json` |
| 部署 | 免打包（`WindowsPackageType=None`）+ 可选 MSIX、三平台发布配置 |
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

早期 Python + Web 版本使用过的第三方组件许可证（Apache-2.0、SIL OFL 1.1、MIT 等）保存在 Git 历史中的 `licenses/` 目录；当前 WinUI 版本仅依赖微软官方 Windows App SDK 包，不引入第三方前端引擎。

> 💡 建议：确定授权方式后补一个 `LICENSE` 文件（MIT / Apache-2.0 / 专有均可），并把本节与顶部徽章同步更新。

---

<div align="center">

**FileLens 万览 · 看清每一种文件。**

*本地运行 · 不上传 · 不追踪*

</div>
