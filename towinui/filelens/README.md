# FileLens 万览 · WinUI 3 版

**从 0 重写的原生 Windows 版本。** 用 WinUI 3 / Windows App SDK 构建应用外壳与本地文件浏览体验，不再需要 Python 服务和浏览器。

> 这是工作室新项目 `towinui/` 中的独立实现，与仓库根目录的 Python + Web 版本并行存在。

---

## 为什么这样重写

原版本的核心资产是 `web/` 下那套预览引擎（Three.js、SheetJS、docx-preview、pdf.js、libarchive-WASM 等），它们撑起了 330 多种格式。用 C#/XAML 从零重写这些渲染器不现实，也不划算。因此这一版采用分层策略：

- **WinUI 原生做「壳」**：Fluent/Mica 窗口、自定义标题栏、三栏布局、位置/磁盘导航、列表与网格视图、搜索、详情、主题切换、拖放、文件选择器、系统关联 —— 这些是重写能立刻获得收益的部分。
- **预览区做可插拔的 `IPreviewer` 抽象**：原生能做好且做得漂亮的格式直接 C# 实现；复杂格式保留接口，后续可挂 WebView2 复用原前端引擎，不必丢掉已有积累。

---

## 当前已实现

| 能力 | 说明 |
| --- | --- |
| 文件浏览 | 磁盘/快捷位置导航、面包屑、前进/后退/上一级/刷新、导航历史 |
| 视图 | 列表（名称/类型/大小/修改时间）与网格，可运行时切换；两栏宽度可拖动调整 |
| 搜索 | 输入即筛选当前文件夹；`Enter` 递归搜索子文件夹（上限 500 条） |
| 类型识别 | 300+ 扩展名 → 文件族 + 图标 + 强调色（`Services/FileTypeRegistry.cs`） |
| 预览 | 图片（WIC）、文本/代码/Markdown、JSON（自动格式化）、十六进制 + ASCII（前 64 KB） |
| 降级 | 未移植的格式显示诚实的「已识别，暂不渲染」说明，而不是空白 |
| 详情 | 名称、位置、类型、大小、时间、创建时间、属性、只读等元数据 |
| 操作 | 默认应用打开、资源管理器定位、复制路径 |
| 集成 | 拖放文件/文件夹、`Ctrl+O` 文件选择器、`--path` 命令行 / 右键「打开方式」 |
| 外观 | Mica 背景、深色/浅色/跟随系统主题切换、状态栏 |
| 快捷键 | `Ctrl+O` / `Ctrl+K` / `↑↓` / `Enter` / `Space` / `Backspace` / `Esc` / `F5` / `Alt+←→` |

### 尚未移植的预览

3D 模型、PDF、Office（Word/Excel/PPT）、EPUB、音视频、压缩包、字体、邮件、SQLite —— 这些当前走占位说明。接入路径已留好：实现 `IPreviewer` 并注册到 `PreviewService` 即可；对需要 WebGL/DOM 的引擎，可新增一个 `WebView2Previewer` 复用原项目的 `web/vendor/` 离线资产。

---

## 项目结构

```text
towinui/filelens/filelens/
├─ App.xaml / App.xaml.cs           # 应用入口、主题资源、--path 命令行解析
├─ MainWindow.xaml(.cs)             # Mica 窗口、自定义 TitleBar、根 Frame
├─ MainPage.xaml(.cs)               # 三栏主界面、事件与快捷键、分隔条拖动
├─ Models/
│  ├─ Observable.cs                 # 轻量 INotifyPropertyChanged 基类
│  ├─ FileKind.cs                   # 文件族枚举、图标与强调色
│  ├─ FileItem.cs                   # 列表项 + 元数据行
│  └─ FileLocation.cs               # 左侧快捷位置
├─ Services/
│  ├─ FileTypeRegistry.cs           # 扩展名 → 类型映射
│  ├─ FileSystemService.cs          # 目录枚举、递归搜索、元数据读取
│  └─ PreviewService.cs             # IPreviewer 调度 + 各原生预览器
├─ ViewModels/MainViewModel.cs     # 导航历史、筛选、选中、预览、主题状态
└─ Converters/Converters.cs         # XAML 值转换器
```

设计上保持零第三方 NuGet 依赖（只用 Windows App SDK 自带控件），ViewModel 不直接碰 UI，磁盘访问全部经 `FileSystemService`。

---

## 构建与运行

要求：Visual Studio 2026 / .NET 10 SDK、Windows 10 1809+、Windows App SDK 2.7 运行时。

```powershell
cd towinui\filelens
dotnet build filelens\filelens.csproj -p:Platform=x64
```

本项目配置为 **免打包（unpackaged）应用**（`WindowsPackageType=None`），产物可直接双击运行，无需 MSIX 安装或注册包身份——与原 FileLens「解压即用」的定位一致。

```powershell
.\filelens\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe
# 可选：直接打开某个文件或文件夹
.\filelens.exe --path "D:\某个位置\示例.json"
```

在 Visual Studio 中请使用 **「filelens (Unpackaged)」** 启动配置；「filelens (Package)」需要 MSIX 打包身份，仅用于正式发布。

---

## 隐私

所有文件只在本机读取，不联网、不上传、无遥测。应用不监听任何端口。

---

**FileLens 万览 · 看清每一种文件。**
