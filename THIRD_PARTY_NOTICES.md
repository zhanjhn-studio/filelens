# Third-Party Notices

FileLens 万览 bundles the following open-source components so that it can run fully offline.
Full license texts are in [`licenses/`](licenses/).

## Browser-side engines

| Component | Version | License | Source |
| --- | --- | --- | --- |
| [docx-preview](https://github.com/VolodymyrBaydalka/docxjs) | 0.4.1 | Apache-2.0 | `web/vendor/docx-preview.min.js` |
| [SheetJS Community Edition](https://sheetjs.com/) | 0.20.3 | Apache-2.0 | `web/vendor/xlsx.full.min.js` |
| [pptx-preview](https://www.npmjs.com/package/pptx-preview) | 1.0.7 | ISC (npm package metadata) | `web/vendor/pptx-preview.umd.js` |
| [JSZip](https://stuk.github.io/jszip/) | 3.10.2 | MIT or GPL-3.0 (dual) | `web/vendor/jszip.min.js` |
| [marked](https://marked.js.org/) | 18.4.0 | MIT | `web/vendor/marked.umd.js` |
| [DOMPurify](https://github.com/cure53/DOMPurify) | 3.5.1 | Apache-2.0 or MPL-2.0 | `web/vendor/purify.min.js` |
| [highlight.js](https://highlightjs.org/) | 11.11.1 | BSD-3-Clause | `web/vendor/highlight.min.js`, `web/vendor/highlight-langs.js` |
| [libarchive.js](https://github.com/nika-begiashvili/libarchivejs) | 2.0.2 | MIT | `web/vendor/libarchive.js`, `worker-bundle.js`, `libarchive.wasm` |
| [libarchive](https://www.libarchive.org/) (WASM core) | bundled in libarchive.js | BSD-2-Clause | `licenses/libarchive-COPYING.txt` |
| [rtf.js](https://github.com/tbluemel/rtf.js) | 3.0.9 | MIT | `web/vendor/RTFJS.bundle.min.js`, `WMFJS.bundle.min.js`, `EMFJS.bundle.min.js` |
| [Three.js](https://threejs.org/) | 0.187.0 | MIT | `web/vendor/model-viewer.js` |
| [Draco](https://github.com/google/draco) | bundled with Three.js | Apache-2.0 | `web/vendor/draco/` |
| [Basis Universal](https://github.com/BinomialLLC/basis_universal) | bundled with Three.js | Apache-2.0 | `web/vendor/basis/` |
| [fflate](https://github.com/101arrowz/fflate) | 0.8.3 | MIT | bundled in `web/vendor/model-viewer.js` |
| [meshoptimizer](https://github.com/zeux/meshoptimizer) | 1.1 | MIT | bundled in `web/vendor/model-viewer.js` |
| [Microsoft Edge WebView2 SDK](https://learn.microsoft.com/microsoft-edge/webview2/) | 1.0.3856.49 | Microsoft WebView2 SDK license | `vendor/webview2/`, copied next to the launcher |

### Note on pptx-preview

The npm package (`pptx-preview`) is used unmodified and is loaded only from the local
`web/vendor/` directory. Its package metadata declares the ISC license, while its README
states additional restrictions on redistributing or modifying the project's source code.
The unmodified distributed bundle is included here for local preview use. See
`licenses/pptx-preview-README.md`.

## Python-side engines

These packages are bundled in `vendor/python/` and are optional: common images, text and
media still work if individual Python wheels are unavailable.

| Component | Version | License |
| --- | --- | --- |
| [Pillow](https://python-pillow.org/) | 13.0.0 | HPND / PIL License |
| [pillow-heif](https://github.com/bigcat88/pillow_heif) | 1.9.0 | BSD-3-Clause |
| [pypdf](https://github.com/py-pdf/pypdf) | 7.2.0 | BSD-3-Clause |
| [mutagen](https://mutagen.readthedocs.io/) | 1.48.1 | GPL-2.0-or-later |
| [fontTools](https://github.com/fonttools/fonttools) | 4.69.1 | MIT |
| [Brotli](https://github.com/google/brotli) | 1.2.1 | MIT (WOFF2 metadata support) |

`mutagen` is used only for local audio/video tag and embedded-cover extraction. It is
distributed under GPL-2.0-or-later; if you redistribute a modified FileLens build,
review the implications of that license for your distribution.

## Fonts and media

- **Noto Sans SC subset** used by `samples/示例-字体.woff2` — Copyright Google Inc.,
  SIL Open Font License 1.1. See `licenses/OFL-NotoSansSC.txt`.
- **MDN sample media** (`samples/示例-视频.mp4`, `samples/示例-音频.mp3`) are CC0
  interactive-example assets from MDN Web Docs.
- **RAR fixtures** (`samples/示例-压缩包-RAR3.rar`, `示例-压缩包-RAR5.rar`) are from
  [ssokolow/rar-test-files](https://github.com/ssokolow/rar-test-files), used as minimal
  format test fixtures.
- **3D sample models** (`samples/示例-3D-*`): generated STL/OBJ/MTL/PLY primitives, plus
  format test models from [Khronos glTF Sample Assets](https://github.com/KhronosGroup/glTF-Sample-Assets)
  (Duck, DamagedHelmet, BoxAnimated) and [three.js examples](https://github.com/mrdoob/three.js)
  (FBX/3MF/DAE/3DS/AMF/GCODE/USDZ). Copyright remains with their original authors; they are
  included only as local format demonstrations and should be reviewed before public
  redistribution.
- Generated sample artwork, covers, ODT/ODP/EPUB/EML/HTML/XML and test documents are
  created for demonstration.

## User-provided sample documents

Some files in `samples/` are copies of documents found in the local workspace
(`主观题答题方法` PDF/DOCX, `仓库合并报告` Markdown, `梦里梦到的` PPTX). They remain
local and are included only as preview examples; delete them if you do not want them
in the sample folder.

## Application code

The FileLens application code (`server.py`, `web/index.html`, `web/css/`, `web/js/`)
is original work created for this project. No license is granted beyond personal use
on the machine where it is installed.
