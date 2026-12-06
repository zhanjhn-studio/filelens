# FileLens 万览

**一个本地运行、支持大多数常见文件格式的预览器。**
把文件拖进来，或者从左侧磁盘位置浏览；图片、视频、3D 模型、文档、表格、演示、代码、压缩包、电子书和字体，都会用适合它的方式打开，而不是只显示一个图标。

- 所有文件只在本机流转，不上传云端
- 一个页面里完成浏览、搜索、预览、查看详情
- 62 个样例文件放在 `samples/`，可直接试试
- 深色 / 浅色主题，桌面与移动端自适应
- 提供 Windows 独立版 `FileLens.exe`，不需要安装 Python
- 可注册到 Windows 右键“打开方式”，不抢占默认程序

---

## 快速开始

### Windows 独立版（推荐）

从 [Releases](https://github.com/zhanjhn-studio/filelens/releases/latest) 下载 `FileLens-1.0.0-win64.zip`，解压后双击：

```text
FileLens\FileLens.exe
```

如果使用本地构建，路径同样是 `dist\FileLens\FileLens.exe`。

- 不需要安装 Python，也不需要联网
- 启动后会打开 **FileLens 自己的窗口**，文件预览直接嵌入程序内（WebView2），不再调用默认浏览器，也不会弹出黑色 cmd
- 关闭窗口即停止本地服务；文件选择、3D、PDF、Office 等都在窗口内完成
- 请保留 `_internal` 文件夹以及 `licenses`、`README.md`，不要只单独移动 exe
- 首次运行如遇 Windows SmartScreen，选择“更多信息 → 仍要运行”（本地未签名程序）

#### 加入 Windows“打开方式”

双击 `注册打开方式.cmd`。

之后右键任意支持的文件 →“打开方式”，即可看到 **FileLens 万览**。这只会把应用加入候选项，不会抢占当前默认程序。如果“打开方式”窗口没有立即刷新，关闭后重新打开一次，或重启资源管理器。

需要撤销时双击 `移除打开方式.cmd`。注册会覆盖当前 exe 的路径；移动或重新解压程序后，重新运行一次注册脚本即可。

### 从源码运行

双击 **`启动 FileLens.cmd`**（需要 Python 3.10+）。

服务会绑定到 `127.0.0.1`，并自动打开默认浏览器。控制台窗口就是服务进程；关闭窗口或按 `Ctrl+C` 即可停止。

### 命令行

```powershell
cd "path\to\filelens"
python server.py
```

可选参数：

| 参数 | 说明 |
| --- | --- |
| `--port 8765` | 指定起点端口；被占用时自动向后顺延 |
| `--no-browser` | 不自动打开浏览器 |
| `--path "D:\某个位置"` | 启动后直接打开指定文件或文件夹 |
| `--register` | 注册到 Windows 右键“打开方式” |
| `--unregister` | 从 Windows 右键“打开方式”移除 |

默认地址为 `http://127.0.0.1:8765/`。如果端口被占用，请查看控制台打印的实际地址。

### 构建 Windows 独立版

在源码目录双击 `build_exe.cmd`。它会完成三步：

1. 用 PyInstaller 构建内嵌 Python 服务 `FileLensServer.exe`
2. 用系统自带的 C# 编译器构建 WebView2 桌面启动器 `FileLens.exe`
3. 把 WebView2 DLL、脚本、许可证、样例和文档组装到 `dist\FileLens`

产物为 `dist\FileLens\FileLens.exe`，同目录下的 `_internal` 是服务运行时资源，必须一起分发。构建配置见 `FileLens.spec`，桌面启动器源码在 `launcher/`，图标和版本信息在 `assets/`。

### 环境要求

**独立版**：Windows 10 / 11 64 位、Chrome 或 Edge、支持 WebGL 的显卡环境即可，无需 Python。

**源码运行 / 构建**：额外需要 Python 3.10+（本机已在 Python 3.14 上验证）。3D 预览需要 WebGL（建议开启硬件加速）。所有前端资源已随应用打包，预览过程无需联网。

独立版使用 Windows 自带的 **Microsoft Edge WebView2 Runtime**（Windows 10/11 通常已安装；如缺失，可从微软官网安装 WebView2 Runtime）。

---

## 支持范围

应用识别 **300+ 个扩展名**，并为下列格式提供直接预览或合理的降级策略。

### 图像

| 格式 | 方式 |
| --- | --- |
| JPG / JPEG / PNG / APNG / GIF / WebP / AVIF / BMP / ICO / SVG | 浏览器原生渲染 |
| TIFF / TIF / HEIC / HEIF / PSD | 本机 Pillow / pillow-heif / 内置 PSD 解码器转码预览 |
| 多帧图像 | 显示首帧；GIF / 动画 WebP 由浏览器播放 |

图片预览支持滚轮缩放、拖动平移、适应窗口、1:1、旋转、棋盘格/深色/浅色背景。

### 视频与音频

- 视频：MP4 / M4V / MOV / WebM / MKV / OGV / AVI / WMV / FLV / MPEG / TS / 3GP 等
- 音频：MP3 / WAV / FLAC / AAC / M4A / OGG / Opus / WMA / AIFF / ALAC / APE 等（MIDI 仅识别，不渲染）
- 音频会读取标题、艺术家、专辑、内嵌封面，并绘制真实波形
- 能否播放取决于浏览器是否内置对应编码；如果浏览器不支持该编码，会给出提示和“用默认应用打开”入口
- 不进行视频转码，因此 AVI / WMV / 部分 MKV 编码可能只能交给系统播放器

### 3D 模型

| 格式 | 预览方式 |
| --- | --- |
| GLB / glTF | Three.js PBR 渲染；支持 Draco、KTX2 纹理压缩与 Meshopt 解码 |
| STL / OBJ / PLY / 3MF / AMF | 本地解析网格；OBJ 会尝试读取同名 MTL 材质 |
| FBX / DAE / 3DS | Three.js 场景与材质渲染；支持带骨骼/节点动画的 FBX 与 glTF |
| USDZ / USD / USDA / USDC | 本地 USD 解析与贴图 |
| GCODE | 打印路径/移动轨迹线框预览 |
| KMZ | 压缩的 KML/COLLADA 场景 |

3D 视口支持轨道旋转、滚轮缩放、右键平移、自动旋转、线框模式、网格开关、Y/Z 轴向上切换、三档背景，以及动画片段的播放/暂停与切换。侧栏会显示尺寸、三角面、顶点、网格/材质和动画数量。

### 文档

| 格式 | 预览方式 |
| --- | --- |
| PDF | 浏览器内置 PDF 引擎；支持分页、缩放、搜索、打印 |
| DOCX / DOCM / DOTX | `docx-preview` 本地还原版式、页眉页脚与表格 |
| DOC / WPS（旧版 Word） | 只读文本提取；不还原版式 |
| RTF | `rtf.js` 富文本渲染 |
| ODT / OTT | 直接解析 ZIP 封装中的 ODF 内容；简化版式 |
| EPUB | 内置阅读器：目录、章节、图片、字号调整 |

### 表格

- XLSX / XLSM / XLTX / XLS / ODS / CSV / TSV
- 多工作表切换、行列头、合并单元格、列宽、公式栏
- 公式显示文件缓存的计算结果；没有缓存时显示 `=公式` 本身
- 工作簿较大时先加载 300 行、90 列，可继续加载更多行

### 演示

- PPTX / PPTM / PPSX / PPSM / POTX：本地逐页还原，浮动页导航
- PPT / PPS（旧版）：文本提取
- ODP / OTP：解析页面、文字、图片和页面比例，简化版式

### 文本与代码

- Markdown（GFM）、纯文本、日志、JSON、JSONL、XML、YAML、TOML、INI、CSV、源代码
- 语法高亮、行号、自动换行、字号调整、复制
- JSON 可展开/折叠树形视图，JSONL 可切换表格/原始文本
- Markdown 支持阅读/源码切换、目录、表格、代码高亮和相对图片链接
- HTML 在隔离的 Shadow DOM 中渲染：脚本、表单、iframe 被移除，远程资源默认拦截，可手动加载

### 其他

| 类型 | 支持 |
| --- | --- |
| 压缩包 | ZIP / RAR（v3 & v5）/ 7Z / TAR / GZ / BZ2 / XZ / CAB / ISO 等；浏览目录并直接预览包内文件 |
| 邮件 | EML：发件人、收件人、主题、HTML/纯文本、附件；远程图片默认拦截 |
| 电子书 | EPUB |
| 字幕 | SRT / VTT / ASS / SSA，展示时间轴与文本 |
| 字体 | TTF / OTF / WOFF / WOFF2 / TTC，真实字形、字号滑杆、样张与字形表 |
| 数据库 | SQLite：表/视图列表、结构、前 250 行只读预览 |
| 二进制 | 十六进制 + ASCII，安全读取前 64 KB |
| 设计稿 | 8 位 RGB/灰度/CMYK PSD 可直接预览；16 位 PSD 不支持 |
| 网页 | HTML / HTM / XHTML |

### 识别但不直接渲染

Apple iWork（Pages / Numbers / Keynote）、Outlook MSG、MOBI/AZW3、相机 RAW、16 位/32 位 PSD、STEP / IGES / 3DM / SKP / 3ds Max / Blender / Cinema 4D 等 CAD 与设计源文件会显示“已识别，暂不渲染”，并提供下载、默认应用打开、定位文件等操作。

---

## 使用方式

- **浏览文件夹**：左侧“位置”和“磁盘”，或首页快捷位置。
- **切换视图**：文件列表右上角可在列表 / 网格之间切换；网格会显示图片缩略图。
- **搜索**：输入即筛选当前文件夹；按 `Enter` 递归搜索子文件夹。
- **预览**：单击文件即可预览；`Enter` 可打开当前键盘选中的项目。
- **详情**：预览栏右侧的详情按钮，查看尺寸、页数、时长、EXIF、字体、文档属性等。
- **更多操作**：预览栏 `…` 菜单提供默认应用打开、资源管理器定位、复制路径等。
- **批量导入**：把多个文件一次拖入窗口；它们会进入“本次导入”临时列表，原路径不会被修改。

### 快捷键

| 快捷键 | 动作 |
| --- | --- |
| `Ctrl+O` | 打开文件选择器 |
| `Ctrl+K` | 聚焦搜索框 |
| `↑` / `↓` | 在文件列表中移动 |
| `Enter` | 打开当前项目 / 预览 |
| `Space` | 预览当前项目 |
| `[` / `]` | 上一个 / 下一个文件 |
| `←` / `Backspace` | 返回上一级文件夹 |
| `Esc` | 关闭浮层 / 详情 / 搜索 |
| `?` | 快捷键与关于 |
| 图片内 `+` / `-` / `F` / `1` / `R` | 缩放、适应、1:1、旋转 |

---

## 隐私与安全

- 服务只监听 `127.0.0.1`，不对局域网开放。
- 每次启动生成随机访问令牌；API、原文件、缩略图和字体请求都需要令牌。
- 文件内容不会上传到第三方服务；没有遥测、没有外部 CDN 依赖。
- HTML / 邮件正文在隔离的 Shadow DOM 中渲染，脚本与表单被移除；远程图片默认拦截。
- Server 拒绝非本机 Host 请求，并设置 CSP、`nosniff`、`no-referrer` 等响应头。
- 拖入的临时文件写入 `.cache/uploads/`；启动时会清理超过 7 天的临时导入；缓存缩略图与转码图像也位于 `.cache/`，可随时删除。
- 如果你把端口暴露到公网，令牌会失效；不要这样做。

---

## 目录结构

```text
filelens/
├─ server.py                 # 本地 HTTP 服务、文件浏览 API、图像转码、元数据、SQLite、邮件
├─ 启动 FileLens.cmd         # Windows 一键启动
├─ web/
│  ├─ index.html             # 应用外壳
│  ├─ css/                   # 界面与各类预览样式
│  ├─ js/                    # 浏览器端应用、预览调度、各类阅读器
│  └─ vendor/                # 离线打包的第三方前端引擎
├─ vendor/python/            # 本地 Python 依赖（Pillow、HEIC、PDF、字体、音频标签）
├─ samples/                  # 62 个可直接打开的样例文件
├─ licenses/                 # 第三方许可证
├─ assets/                   # 应用图标、Windows 版本信息
├─ launcher/                 # C# WebView2 桌面启动器
├─ vendor/webview2/          # WebView2 SDK 运行库
├─ FileLens.spec             # PyInstaller 服务端构建配置
├─ build_exe.cmd             # 双击构建 dist\FileLens\FileLens.exe
├─ 注册打开方式.cmd / .ps1    # 把 FileLens 加入右键“打开方式”
├─ 移除打开方式.cmd / .ps1    # 撤销打开方式注册
├─ README.md
└─ THIRD_PARTY_NOTICES.md
```

`.cache/` 在首次预览时自动创建；`dist/`、`build/` 为本地构建产物，不纳入版本控制。

---

## 已知限制

- 旧版 Word `.doc` 与旧版 PowerPoint `.ppt` 只做文本提取，不还原版式；完整效果请用默认应用打开。
- 电子表格的公式依赖文件内缓存值；没有缓存时显示公式本身，不进行重算。
- PPTX/ODP 的复杂动画、SmartArt、部分图表与精确字体度量可能与原生应用有差异。
- 没有 OCR，扫描版 PDF/图片中的文字不可检索。
- 不含视频转码器；浏览器不支持的编码需交给系统播放器。
- 不支持受 DRM 保护的 EPUB/PDF。
- 8 位 PSD 通过内置解码器读取拼合图；16 位 PSD、PSB 不支持。
- Apple iWork、MSG、MOBI/AZW3、RAW 等格式只识别，不渲染。
- 字体预览不解析可变字体轴，只展示默认实例。
- 3D 预览依赖 WebGL；显卡驱动或浏览器禁用硬件加速时可能无法创建上下文。
- STEP / IGES 等 CAD 实体格式、3D 场景工程文件（Blender / Max / C4D）不直接渲染，只识别并交给默认应用。
- 复杂 3D 场景的灯光、相机、材质节点和贴图通道可能与原生软件存在差异；超大模型会受内存与显卡性能限制。

---

## 样例文件

`samples/` 中提供了一组覆盖各条预览链路的文件，包括：

- 图像：PNG / JPG / WebP / BMP / TIFF / HEIC / PSD / SVG
- 3D：GLB / glTF / STL / OBJ / PLY / 3MF / FBX / DAE / 3DS / AMF / USDZ / GCODE
- 媒体：MP4 / MP3 / WAV
- 文档：DOCX / PDF / RTF / ODT / Markdown / TXT
- 表格：XLSX / XLS / ODS / CSV
- 演示：PPTX / ODP
- 其他：EPUB / EML / 字体 / 字幕 / SQLite / 二进制 / XML / HTML
- 压缩包：ZIP / 7Z / TAR.GZ / RAR3 / RAR5

文件均为演示用途；部分样例来自本机工作区，部分为生成的测试文件。

---

## 故障排查

**浏览器没有自动打开**
独立版是程序内嵌预览，不需要浏览器。若窗口空白，请确认 `FileLensServer.exe`、`_internal` 文件夹与 `FileLens.exe` 在同一目录；若提示 WebView2 初始化失败，请安装 Microsoft Edge WebView2 Runtime。

**独立版提示缺少文件 / 无法启动**
不要只复制 `FileLens.exe`；整个 `FileLens` 文件夹（包含 `_internal`、`FileLensServer.exe` 和 WebView2 DLL）需要保持完整。若从压缩包运行，请先完整解压，不要直接在压缩软件预览窗口中双击。

**端口被占用**
服务会自动顺延端口；程序窗口会正常加载实际地址。源码运行时也可以显式指定 `python server.py --port 9000`。

**PDF 显示空白**
点击预览顶部“新窗口打开”，或确认 Chrome/Edge 的 PDF 查看器未被禁用。

**视频/音频无法播放**
浏览器缺少对应编码；使用“用默认应用打开”或下载原文件。MP4（H.264/AAC）、WebM、MP3、FLAC、WAV 的兼容性最好。

**图片预览失败**
HEIC 转码依赖随包携带的 `pillow-heif`；如果 Python 版本或平台不匹配，可删除 `vendor/python` 后按 `requirements-optional.txt` 重新安装。独立版已内置全部依赖，不要改动 `_internal` 内的文件。常见 JPEG/PNG/WebP/GIF 不依赖这些包。

**大压缩包打开较慢**
压缩包会在浏览器内通过 libarchive WASM 解压目录；打开时会把整个压缩包读入内存。超大压缩包建议先用系统工具解压。

**首页没有最近文件**
最近记录保存在浏览器 `localStorage` 中，更换浏览器或清除站点数据后会重置。

---

## 第三方组件

详细清单与许可证见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 和 `licenses/`。3D 查看器由 Three.js 及 Draco / Basis Universal / Meshopt 解码器组成；独立版桌面窗口使用 Microsoft Edge WebView2 Runtime，全部随应用离线打包。

主要引擎：

- **PDF**：浏览器原生 PDF 查看器
- **DOCX**：docx-preview
- **XLSX / XLS / ODS / CSV**：SheetJS Community Edition
- **PPTX**：pptx-preview
- **RTF**：rtf.js
- **Markdown**：marked + DOMPurify
- **代码高亮**：highlight.js
- **压缩包**：libarchive.js（WASM）
- **EPUB / ZIP**：JSZip
- **3D**：Three.js + GLTFLoader / STLLoader / OBJLoader / FBXLoader / 3MFLoader / PLYLoader / ColladaLoader / TDSLoader / USDLoader / AMFLoader / GCodeLoader / KMZLoader
- **3D 压缩**：Draco、Basis Universal / KTX2、Meshopt、fflate
- **图像与元数据**：Pillow、pillow-heif、pypdf、mutagen、fontTools
- **字体样张**：Noto Sans SC 子集（SIL OFL 1.1）

---

**FileLens 万览 · 看清每一种文件。**
