#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""FileLens 万览 — a local-first, universal file previewer.

A tiny threaded HTTP server that exposes a carefully scoped API for browsing
local folders and rendering previews.  All preview assets are served from this
machine; nothing is uploaded to a third party.
"""

from __future__ import annotations

import argparse
import base64
import ctypes
import email
import email.policy
import hashlib
import hmac
import html
import io
import json
import mimetypes
import os
import re
import secrets
import shutil
import sqlite3
import string
import struct
import subprocess
import sys
import threading
import time
import traceback
import urllib.parse
import webbrowser
import zipfile
from datetime import datetime, timezone
from email.utils import parsedate_to_datetime
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Iterable, Optional

IS_FROZEN = bool(getattr(sys, "frozen", False))
if IS_FROZEN:
    # PyInstaller one-file build: read-only resources live in _MEIPASS while
    # caches and temporary uploads stay next to the user-visible executable.
    BUNDLE_DIR = Path(getattr(sys, "_MEIPASS", Path(sys.executable).resolve().parent))
    APP_DIR = Path(sys.executable).resolve().parent
else:
    BUNDLE_DIR = Path(__file__).resolve().parent
    APP_DIR = BUNDLE_DIR

WEB_DIR = BUNDLE_DIR / "web"
CACHE_DIR = APP_DIR / ".cache"
VENDOR_DIR = BUNDLE_DIR / "vendor" / "python"
if VENDOR_DIR.exists():
    sys.path.insert(0, str(VENDOR_DIR))

VERSION = "1.0.0"
APP_NAME = "FileLens"
MAX_TEXT_BYTES = 2_600_000
MAX_UPLOAD_BYTES = 1_500_000_000
MAX_JSON_BODY = 2_000_000

# ---------------------------------------------------------------------------
# Optional engines.  Everything degrades gracefully if a wheel is absent.
# ---------------------------------------------------------------------------

ENGINE_ERRORS: dict[str, str] = {}

try:
    from PIL import Image, ImageOps, ExifTags
    PIL_OK = True
except Exception:  # pragma: no cover
    Image = ImageOps = ExifTags = None  # type: ignore
    PIL_OK = False

HEIF_OK = False
try:
    import pillow_heif  # type: ignore

    pillow_heif.register_heif_opener()
    HEIF_OK = True
except Exception:
    HEIF_OK = False

try:
    from pypdf import PdfReader  # type: ignore
    PYPDF_OK = True
except Exception as exc:
    PdfReader = None  # type: ignore
    PYPDF_OK = False
    ENGINE_ERRORS["pdf"] = f"{type(exc).__name__}: {exc}"

try:
    import mutagen  # type: ignore
    from mutagen.flac import FLAC  # type: ignore
    from mutagen.id3 import ID3  # type: ignore
    from mutagen.mp4 import MP4  # type: ignore
    MUTAGEN_OK = True
except Exception:
    mutagen = None  # type: ignore
    FLAC = ID3 = MP4 = None  # type: ignore
    MUTAGEN_OK = False

try:
    from fontTools.ttLib import TTFont, TTCollection  # type: ignore
    FONTTOOLS_OK = True
except Exception as exc:
    TTFont = TTCollection = None  # type: ignore
    FONTTOOLS_OK = False
    ENGINE_ERRORS["font"] = f"{type(exc).__name__}: {exc}"

# ---------------------------------------------------------------------------
# Format registry
# ---------------------------------------------------------------------------

# ext: (category, mode, label)
TYPE_MAP: dict[str, tuple[str, str, str]] = {}


def _reg(exts: str, category: str, mode: str, label: str) -> None:
    for ext in exts.split():
        TYPE_MAP[ext.lower().lstrip(".")] = (category, mode, label)


_reg("jpg jpeg jpe jfif png apng gif webp avif bmp ico cur tif tiff heic heif jxl psd", "image", "image", "图像")
_reg("svg", "image", "svg", "SVG 矢量图")
_reg("mp4 m4v mov webm mkv ogv avi wmv flv mpg mpeg m2ts mts ts 3gp 3g2 vob f4v ogm", "video", "video", "视频")
_reg("mp3 wav flac aac m4a ogg oga opus wma aiff aif alac ape amr", "audio", "audio", "音频")
_reg("mid midi", "audio", "unsupported", "MIDI 音频")
_reg("pdf", "pdf", "pdf", "PDF 文档")
_reg("docx docm dotx dotm", "document", "docx", "Word 文档")
_reg("doc dot wps", "document", "legacy", "旧版 Word 文档")
_reg("rtf", "document", "rtf", "RTF 文档")
_reg("odt ott", "document", "odt", "OpenDocument 文本")
_reg("xlsx xlsm xltx xltm xls ods csv tsv", "sheet", "spreadsheet", "表格")
_reg("pptx pptm ppsx ppsm potx potm", "slides", "slides", "演示文稿")
_reg("ppt pps", "slides", "legacy", "旧版 PowerPoint")
_reg("odp otp", "slides", "odp", "OpenDocument 演示")
_reg("md markdown mdx mdown", "markdown", "markdown", "Markdown 文档")
_reg("html htm xhtml shtml", "code", "html", "HTML 网页")
_reg("json geojson topojson ipynb", "data", "json", "JSON 数据")
_reg("jsonl ndjson", "data", "jsonl", "JSON Lines")
_reg("xml xsl xslt xsd plist rss atom", "data", "xml", "XML 文档")
_reg("yaml yml toml ini cfg conf env properties editorconfig gitignore gitattributes npmrc babelrc eslintrc", "code", "code", "配置文件")
_reg("sql graphql gql", "code", "code", "查询语言")
_reg("js mjs cjs jsx ts tsx vue svelte astro py pyw pyi java c h cpp cxx hpp hh cs go rs rb php swift kt kts scala lua r jl dart ex exs erl hrl clj cljs fs fsx vb vbs asm s sh bash zsh fish ps1 psm1 bat cmd awk perl pl pm tcl groovy gradle makefile mk cmake dockerfile nginx conf tex bib proto thrift sol hcl tf tfvars nix zig nim v d cr elm ml mli rst adoc textile", "code", "code", "代码")
_reg("txt log nfo me readme license changelog diff patch out err trace ics vcf", "text", "text", "文本")
_reg("srt vtt ass ssa sub", "subtitle", "subtitle", "字幕")
_reg("zip rar 7z tar gz tgz bz2 tbz2 tbz xz txz zst zstd cab iso jar apk xpi vsix crx whl egg deb rpm cpio lz lz4 archives", "archive", "archive", "压缩包")
_reg("epub", "ebook", "epub", "EPUB 电子书")
_reg("mobi azw azw3 fb2", "ebook", "unsupported", "电子书")
_reg("eml", "email", "email", "电子邮件")
_reg("msg", "email", "unsupported", "Outlook 邮件")
_reg("ttf otf woff woff2 ttc otc", "font", "font", "字体")
_reg("db sqlite sqlite3 sqlite2", "database", "sqlite", "SQLite 数据库")
_reg("exe dll msi msp sys bin dat img dmg pkg app deb2 oat odex dex class pyc pyo so dylib lib obj o a pdb cache lock ldb", "binary", "binary", "二进制文件")
_reg("psb ai eps indd sketch fig xd afdesign afphoto blend max c4d ma mb", "design", "binary", "设计文件")
_reg("stl obj gltf glb fbx 3mf ply dae 3ds wrl vrml usdz usd usda usdc amf gcode kmz", "model", "model", "3D 模型")
_reg("pages numbers key", "document", "unsupported", "Apple iWork 文档")

IMAGE_EXTS = {"jpg", "jpeg", "jpe", "jfif", "png", "apng", "gif", "webp", "avif", "bmp", "ico", "cur", "tif", "tiff", "heic", "heif", "jxl", "psd", "svg"}
BROWSER_IMAGE_EXTS = {"jpg", "jpeg", "jpe", "jfif", "png", "apng", "gif", "webp", "avif", "bmp", "ico", "cur", "svg"}
TEXT_EXTS = {ext for ext, (_, mode, _) in TYPE_MAP.items() if mode in {"text", "code", "json", "jsonl", "xml", "markdown", "subtitle", "html"}}
ARCHIVE_EXTS = {ext for ext, (cat, _, _) in TYPE_MAP.items() if cat == "archive"}

LANG_MAP = {
    "js": "javascript", "mjs": "javascript", "cjs": "javascript", "jsx": "javascript",
    "ts": "typescript", "tsx": "typescript", "py": "python", "pyw": "python",
    "c": "c", "h": "c", "cpp": "cpp", "cxx": "cpp", "hpp": "cpp", "hh": "cpp",
    "cs": "csharp", "java": "java", "go": "go", "rs": "rust", "rb": "ruby",
    "php": "php", "swift": "swift", "kt": "kotlin", "kts": "kotlin",
    "scala": "scala", "lua": "lua", "r": "r", "jl": "julia", "dart": "dart",
    "sh": "bash", "bash": "bash", "zsh": "bash", "fish": "bash",
    "ps1": "powershell", "psm1": "powershell", "bat": "dos", "cmd": "dos",
    "asm": "x86asm", "sql": "sql", "graphql": "graphql", "gql": "graphql",
    "xml": "xml", "xsl": "xml", "xslt": "xml", "plist": "xml", "svg": "xml",
    "html": "xml", "htm": "xml", "xhtml": "xml", "vue": "xml", "svelte": "xml",
    "css": "css", "scss": "scss", "sass": "scss", "less": "less",
    "json": "json", "geojson": "json", "ipynb": "json",
    "yaml": "yaml", "yml": "yaml", "toml": "ini", "ini": "ini", "cfg": "ini",
    "conf": "ini", "env": "ini", "properties": "properties",
    "md": "markdown", "markdown": "markdown", "mdx": "markdown",
    "dockerfile": "dockerfile", "makefile": "makefile", "mk": "makefile",
    "cmake": "cmake", "gradle": "gradle", "groovy": "groovy",
    "nginx": "nginx", "tex": "latex", "bib": "latex", "proto": "protobuf",
    "hcl": "hcl", "tf": "hcl", "tfvars": "hcl", "nix": "nix", "vim": "vim",
    "zig": "zig", "nim": "nim", "v": "v", "d": "d", "cr": "crystal",
    "ex": "elixir", "exs": "elixir", "erl": "erlang", "hrl": "erlang",
    "clj": "clojure", "cljs": "clojure", "fs": "fsharp", "fsx": "fsharp",
    "ml": "ocaml", "mli": "ocaml", "vb": "vbnet", "vbs": "vbscript",
    "s": "x86asm", "pl": "perl", "pm": "perl", "tcl": "tcl", "awk": "awk",
    "sol": "solidity", "thrift": "thrift", "http": "http",
    "diff": "diff", "patch": "diff",
}

NATIVE_IMAGE_LABEL = {
    "jpg": "JPEG", "jpeg": "JPEG", "jpe": "JPEG", "jfif": "JPEG", "png": "PNG",
    "apng": "APNG", "gif": "GIF", "webp": "WebP", "avif": "AVIF", "bmp": "BMP",
    "ico": "ICO", "cur": "CUR", "tif": "TIFF", "tiff": "TIFF", "heic": "HEIC",
    "heif": "HEIF", "jxl": "JPEG XL", "psd": "Photoshop", "svg": "SVG",
    "mp4": "MP4", "webm": "WebM", "mkv": "Matroska", "mov": "QuickTime",
    "mp3": "MP3", "wav": "WAV", "flac": "FLAC", "ogg": "Ogg", "opus": "Opus",
    "pdf": "PDF", "docx": "DOCX", "xlsx": "XLSX", "pptx": "PPTX", "epub": "EPUB",
}

EXTRA_MIME = {
    "md": "text/markdown", "markdown": "text/markdown", "mdx": "text/markdown",
    "jsonl": "application/x-ndjson", "ndjson": "application/x-ndjson",
    "toml": "application/toml", "ini": "text/plain", "cfg": "text/plain",
    "env": "text/plain", "log": "text/plain", "nfo": "text/plain",
    "psd": "image/vnd.adobe.photoshop", "heic": "image/heic", "heif": "image/heif",
    "avif": "image/avif", "jxl": "image/jxl", "tif": "image/tiff", "tiff": "image/tiff",
    "mkv": "video/x-matroska", "m4v": "video/x-m4v", "mov": "video/quicktime",
    "flac": "audio/flac", "opus": "audio/opus", "m4a": "audio/mp4", "aac": "audio/aac",
    "7z": "application/x-7z-compressed", "rar": "application/vnd.rar",
    "tgz": "application/gzip", "bz2": "application/x-bzip2", "xz": "application/x-xz",
    "zst": "application/zstd", "cab": "application/vnd.ms-cab-compressed",
    "iso": "application/x-iso9660-image", "jar": "application/java-archive",
    "apk": "application/vnd.android.package-archive", "vsix": "application/octet-stream",
    "epub": "application/epub+zip", "eml": "message/rfc822",
    "woff": "font/woff", "woff2": "font/woff2", "ttf": "font/ttf", "otf": "font/otf",
    "ttc": "font/collection", "otc": "font/collection",
    "sqlite": "application/vnd.sqlite3", "sqlite3": "application/vnd.sqlite3",
    "db": "application/vnd.sqlite3", "wasm": "application/wasm",
    "webmanifest": "application/manifest+json",
    "srt": "text/plain", "vtt": "text/vtt", "ass": "text/plain", "ssa": "text/plain",
    "doc": "application/msword", "ppt": "application/vnd.ms-powerpoint",
    "xls": "application/vnd.ms-excel",
    "docx": "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    "xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    "pptx": "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    "odt": "application/vnd.oasis.opendocument.text",
    "ods": "application/vnd.oasis.opendocument.spreadsheet",
    "odp": "application/vnd.oasis.opendocument.presentation",
}
for _e, _m in EXTRA_MIME.items():
    mimetypes.add_type(_m, "." + _e)
mimetypes.add_type("text/javascript", ".mjs")
mimetypes.add_type("application/wasm", ".wasm")

ACTIVE_RAW_EXTS = {"svg", "html", "htm", "xhtml", "shtml", "xml", "xsl", "xslt", "mhtml"}

CATEGORY_LABELS = {
    "image": "图片", "video": "视频", "audio": "音频", "pdf": "PDF",
    "document": "文档", "sheet": "表格", "slides": "演示", "markdown": "Markdown",
    "code": "代码", "text": "文本", "data": "数据", "archive": "压缩包",
    "ebook": "电子书", "email": "邮件", "font": "字体", "subtitle": "字幕",
    "database": "数据库", "binary": "二进制", "design": "设计文件", "model": "3D 模型",
}

FILTERS = [
    {"id": "all", "label": "全部"},
    {"id": "image", "label": "图片"},
    {"id": "model", "label": "3D"},
    {"id": "video", "label": "视频"},
    {"id": "audio", "label": "音频"},
    {"id": "pdf", "label": "PDF"},
    {"id": "document", "label": "文档"},
    {"id": "sheet", "label": "表格"},
    {"id": "slides", "label": "演示"},
    {"id": "archive", "label": "压缩包"},
    {"id": "code", "label": "代码"},
    {"id": "text", "label": "文本"},
]

# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------


def now_iso(ts: Optional[float] = None) -> str:
    return datetime.fromtimestamp(ts if ts is not None else time.time(), tz=timezone.utc).isoformat()


def natural_key(value: str) -> list[Any]:
    return [int(part) if part.isdigit() else part.casefold() for part in re.split(r"(\d+)", value)]


def ext_of(path: str | Path) -> str:
    name = os.path.basename(str(path))
    if "." not in name:
        return ""
    return name.rsplit(".", 1)[-1].lower()


def safe_float(value: Any) -> Optional[float]:
    try:
        f = float(value)
        if f != f or f in (float("inf"), float("-inf")):
            return None
        return f
    except Exception:
        return None


def human_mime(path: str) -> str:
    mime, _ = mimetypes.guess_type(path)
    if mime:
        return mime
    ext = ext_of(path)
    return EXTRA_MIME.get(ext, "application/octet-stream")


def detect_type(path: str) -> tuple[str, str, str]:
    ext = ext_of(path)
    if ext in TYPE_MAP:
        return TYPE_MAP[ext]
    # File names such as Dockerfile, Makefile, README
    name = os.path.basename(path).lower()
    if name in {"dockerfile", "makefile", "jenkinsfile", "vagrantfile", "gemfile", "rakefile", "procfile"}:
        return ("code", "code", "代码")
    if name.startswith("readme") or name in {"license", "licence", "changelog", "authors", "copying"}:
        return ("text", "text", "文本")
    if looks_text(path, read_bytes=4096):
        return ("text", "text", "文本")
    return ("binary", "binary", "二进制文件")


def looks_text(path: str | Path, read_bytes: int = 4096) -> bool:
    try:
        with open(path, "rb") as fh:
            chunk = fh.read(read_bytes)
    except OSError:
        return False
    if not chunk:
        return True
    if chunk.startswith((b"\xff\xfe", b"\xfe\xff", b"\xef\xbb\xbf")):
        return True
    if b"\x00" in chunk:
        return False
    controls = sum(1 for b in chunk if b < 9 or (13 < b < 32))
    return controls / max(1, len(chunk)) < 0.02


def type_label(ext: str, category: str, mode: str, path: str) -> str:
    if ext == "pdf":
        return "PDF 文档"
    if ext in NATIVE_IMAGE_LABEL and category in {"image", "video", "audio"}:
        return f"{NATIVE_IMAGE_LABEL[ext]} {'图像' if category == 'image' else CATEGORY_LABELS[category]}"
    if category == "archive" and ext in {"zip", "rar", "7z"}:
        return f"{ext.upper()} 压缩包"
    if ext in {"docx", "doc", "rtf", "odt"}:
        return "Word 文档" if ext in {"docx", "doc"} else f"{ext.upper()} 文档"
    if ext in {"xlsx", "xls", "ods", "csv", "tsv"}:
        return f"{ext.upper()} 表格"
    if ext in {"pptx", "ppt", "odp"}:
        return f"{ext.upper()} 演示"
    if ext in {"ttf", "otf", "woff", "woff2", "ttc"}:
        return f"{ext.upper()} 字体"
    if category == "code":
        return f"{ext.upper()} 代码" if ext else "代码文件"
    if category == "model":
        return f"{ext.upper()} 3D 模型" if ext else "3D 模型"
    return CATEGORY_LABELS.get(category, "文件")


def category_icon(category: str, ext: str) -> str:
    if category == "image" and ext == "svg":
        return "svg"
    return {
        "image": "image", "video": "video", "audio": "audio", "pdf": "pdf",
        "document": "doc", "sheet": "sheet", "slides": "slides",
        "markdown": "markdown", "code": "code", "text": "text",
        "data": "data", "archive": "archive", "ebook": "book",
        "email": "mail", "font": "font", "subtitle": "subtitle",
        "database": "database", "binary": "binary", "design": "design", "model": "cube",
    }.get(category, "file")


def detect_encoding(data: bytes) -> tuple[str, str]:
    """Return (text, encoding).  Tuned for Chinese/Windows environments."""
    if data.startswith(b"\xef\xbb\xbf"):
        return data.decode("utf-8-sig", errors="replace"), "UTF-8 BOM"
    if data.startswith(b"\xff\xfe\x00\x00"):
        return data.decode("utf-32-le", errors="replace"), "UTF-32 LE"
    if data.startswith(b"\x00\x00\xfe\xff"):
        return data.decode("utf-32-be", errors="replace"), "UTF-32 BE"
    if data.startswith(b"\xff\xfe"):
        return data.decode("utf-16-le", errors="replace"), "UTF-16 LE"
    if data.startswith(b"\xfe\xff"):
        return data.decode("utf-16-be", errors="replace"), "UTF-16 BE"
    try:
        return data.decode("utf-8"), "UTF-8"
    except UnicodeDecodeError:
        pass
    # GB18030 is a superset of GBK/GB2312 and handles the vast majority of
    # legacy Chinese documents on Windows.
    for enc, label in (("gb18030", "GB18030 / GBK"), ("big5", "Big5"), ("shift_jis", "Shift-JIS")):
        try:
            text = data.decode(enc)
            # Reject decodings that are mostly unassigned / box drawing noise.
            sample = text[:4000]
            bad = sum(1 for ch in sample if ch == "\ufffd" or (ord(ch) < 32 and ch not in "\r\n\t"))
            if bad <= max(2, len(sample) * 0.005):
                return text, label
        except UnicodeDecodeError:
            continue
    return data.decode("cp1252", errors="replace"), "Windows-1252"


def path_is_dir(path: str) -> bool:
    try:
        return os.path.isdir(path)
    except OSError:
        return False


def coerce_path(raw: str) -> str:
    if not raw:
        return os.path.expanduser("~")
    raw = raw.strip().strip('"')
    if raw in {"~", "home"}:
        return os.path.expanduser("~")
    if re.match(r"^[A-Za-z]:$", raw):
        raw += "\\"
    if raw.startswith("/") and os.name == "nt":
        # Tolerate file URLs and slash-only paths where possible.
        raw = raw.replace("/", "\\")
    return os.path.abspath(os.path.expanduser(os.path.expandvars(raw)))


def is_hidden(path: str, st: Optional[os.stat_result] = None) -> bool:
    name = os.path.basename(path)
    if name.startswith(".") and name not in {".env", ".gitignore", ".npmrc"}:
        return True
    if st is not None and os.name == "nt":
        return bool(getattr(st, "st_file_attributes", 0) & (2 | 4))
    return False


def fmt_duration(seconds: Any) -> str:
    s = safe_float(seconds)
    if s is None:
        return ""
    s = int(round(s))
    h, rem = divmod(s, 3600)
    m, sec = divmod(rem, 60)
    if h:
        return f"{h}:{m:02d}:{sec:02d}"
    return f"{m}:{sec:02d}"


# ---------------------------------------------------------------------------
# Windows shell integration
# ---------------------------------------------------------------------------


def _guid(name: str) -> Any:
    class GUID(ctypes.Structure):
        _fields_ = [
            ("Data1", ctypes.c_ulong),
            ("Data2", ctypes.c_ushort),
            ("Data3", ctypes.c_ushort),
            ("Data4", ctypes.c_ubyte * 8),
        ]

    vals = name.strip("{}").split("-")
    g = GUID()
    g.Data1 = int(vals[0], 16)
    g.Data2 = int(vals[1], 16)
    g.Data3 = int(vals[2], 16)
    rest = bytes.fromhex(vals[3] + vals[4])
    for i, b in enumerate(rest):
        g.Data4[i] = b
    return g


def known_folder(guid: str, fallback: Path) -> Path:
    if os.name != "nt":
        return fallback
    try:
        g = _guid(guid)
        path_ptr = ctypes.c_wchar_p()
        hr = ctypes.windll.shell32.SHGetKnownFolderPath(ctypes.byref(g), 0, None, ctypes.byref(path_ptr))
        if hr == 0 and path_ptr.value:
            value = Path(path_ptr.value)
            ctypes.windll.ole32.CoTaskMemFree(path_ptr)
            if value.exists():
                return value
    except Exception:
        pass
    return fallback


def volume_label(root: str) -> str:
    if os.name != "nt":
        return root
    try:
        buf = ctypes.create_unicode_buffer(261)
        fs = ctypes.create_unicode_buffer(261)
        ok = ctypes.windll.kernel32.GetVolumeInformationW(
            ctypes.c_wchar_p(root), buf, 261, None, None, None, fs, 261
        )
        if ok and buf.value:
            return buf.value
    except Exception:
        pass
    return ""


def quick_locations() -> list[dict[str, Any]]:
    home = Path.home()
    candidates = [
        ("桌面", known_folder("{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", home / "Desktop"), "desktop"),
        ("下载", known_folder("{374DE290-123F-4565-9164-39C4925E467B}", home / "Downloads"), "download"),
        ("文档", known_folder("{FDD39AD0-238F-46AF-ADB4-6C85480369C7}", home / "Documents"), "doc"),
        ("图片", known_folder("{33E28130-4E1E-4676-835A-98395C3BC3BB}", home / "Pictures"), "image"),
        ("音乐", known_folder("{4BD8D571-6D19-48D3-BE97-422220080E43}", home / "Music"), "audio"),
        ("视频", known_folder("{18989B1D-99B5-455B-841C-AB7C74E4DDFC}", home / "Videos"), "video"),
    ]
    out = []
    seen = set()
    for label, path, icon in candidates:
        try:
            rp = os.path.abspath(str(path))
        except Exception:
            continue
        if rp in seen or not os.path.isdir(rp):
            continue
        seen.add(rp)
        out.append({"label": label, "path": rp, "icon": icon})
    if str(APP_DIR) not in seen:
        out.append({"label": "FileLens 目录", "path": str(APP_DIR), "icon": "folder"})
    samples = APP_DIR / "samples"
    if samples.is_dir():
        out.append({"label": "示例文件", "path": str(samples), "icon": "cube"})
    return out


def drive_locations() -> list[dict[str, Any]]:
    drives = []
    for letter in string.ascii_uppercase:
        root = f"{letter}:\\"
        if os.path.exists(root):
            item: dict[str, Any] = {"path": root, "label": volume_label(root) or f"本地磁盘 ({letter}:)"}
            try:
                usage = shutil.disk_usage(root)
                item.update({
                    "total": usage.total,
                    "used": usage.used,
                    "free": usage.free,
                    "percent": round(usage.used / usage.total * 100, 1) if usage.total else 0,
                })
            except OSError:
                pass
            drives.append(item)
    if not drives:
        drives.append({"path": "/", "label": "根目录"})
    return drives


# ---------------------------------------------------------------------------
# Metadata builders
# ---------------------------------------------------------------------------


def base_entry(path: str, st: os.stat_result) -> dict[str, Any]:
    name = os.path.basename(path.rstrip("\\/")) or path
    is_dir = os.path.isdir(path)
    ext = "" if is_dir else ext_of(path)
    if is_dir:
        category, mode, label = "folder", "folder", "文件夹"
    else:
        category, mode, label = detect_type(path)
        label = type_label(ext, category, mode, path)
    return {
        "name": name,
        "path": path,
        "isDir": is_dir,
        "size": int(st.st_size) if not is_dir else 0,
        "mtime": st.st_mtime,
        "ctime": st.st_ctime,
        "ext": ext,
        "category": category,
        "mode": mode,
        "kind": label,
        "icon": "folder" if is_dir else category_icon(category, ext),
        "hidden": is_hidden(path, st),
        "hasThumb": (not is_dir) and ext in IMAGE_EXTS,
    }


def zip_core_props(zf: zipfile.ZipFile) -> dict[str, str]:
    props: dict[str, str] = {}
    try:
        data = zf.read("docProps/core.xml")
    except KeyError:
        return props
    try:
        text = data.decode("utf-8", "ignore")
        for key in ("title", "creator", "subject", "description", "lastModifiedBy", "revision", "created", "modified"):
            m = re.search(rf"<[^>]*{key}[^>]*>(.*?)</[^>]*{key}>", text, re.S | re.I)
            if m:
                props[key] = html.unescape(re.sub(r"<[^>]+>", "", m.group(1))).strip()
    except Exception:
        pass
    return props


def office_stats(path: str, ext: str) -> dict[str, Any]:
    result: dict[str, Any] = {}
    try:
        with zipfile.ZipFile(path) as zf:
            names = zf.namelist()
            result["parts"] = len(names)
            result["office"] = zip_core_props(zf)
            if ext in {"docx", "docm", "dotx", "dotm"}:
                try:
                    xml = zf.read("word/document.xml")
                    texts = re.findall(rb"<w:t[^>]*>(.*?)</w:t>", xml, re.S)
                    plain = "".join(html.unescape(t.decode("utf-8", "ignore")) for t in texts)
                    cjk = len(re.findall(r"[\u3400-\u9fff]", plain))
                    latin = len(re.findall(r"[A-Za-z0-9]+", plain))
                    result.update({
                        "words": cjk + latin,
                        "characters": len(plain),
                        "paragraphs": xml.count(b"<w:p ") + xml.count(b"<w:p>"),
                        "sections": xml.count(b"<w:sectPr"),
                    })
                except Exception:
                    pass
            elif ext in {"xlsx", "xlsm", "xltx", "xltm"}:
                try:
                    xml = zf.read("xl/workbook.xml").decode("utf-8", "ignore")
                    sheets = re.findall(r'<sheet[^>]*name="([^"]+)"', xml)
                    result["sheets"] = [html.unescape(s) for s in sheets]
                    result["sheetCount"] = len(sheets)
                except Exception:
                    pass
            elif ext in {"pptx", "pptm", "ppsx", "ppsm", "potx", "potm"}:
                slides = [n for n in names if re.match(r"ppt/slides/slide\d+\.xml$", n)]
                result["slideCount"] = len(slides)
                try:
                    pres = zf.read("ppt/presentation.xml").decode("utf-8", "ignore")
                    size = re.search(r'<p:sldSz[^>]*cx="(\d+)"[^>]*cy="(\d+)"', pres)
                    if size:
                        result["slideSize"] = f"{int(size.group(1))/914400:.2f} × {int(size.group(2))/914400:.2f} in"
                except Exception:
                    pass
            elif ext == "epub":
                try:
                    container = zf.read("META-INF/container.xml").decode("utf-8", "ignore")
                    opf_path = re.search(r'full-path="([^"]+)"', container)
                    if opf_path:
                        opf = zf.read(opf_path.group(1)).decode("utf-8", "ignore")
                        title = re.search(r"<dc:title[^>]*>(.*?)</dc:title>", opf, re.S)
                        creator = re.search(r"<dc:creator[^>]*>(.*?)</dc:creator>", opf, re.S)
                        if title:
                            result["title"] = html.unescape(title.group(1)).strip()
                        if creator:
                            result["author"] = html.unescape(creator.group(1)).strip()
                except Exception:
                    pass
    except Exception:
        pass
    return result


def inspect_psd(path: str) -> dict[str, Any]:
    try:
        with open(path, "rb") as fh:
            header = fh.read(26)
        if len(header) < 26:
            return {}
        sig, ver, ch, h, w, depth, mode = struct.unpack(">4sH6xHIIHH", header)
        if sig != b"8BPS":
            return {}
        modes = {0: "Bitmap", 1: "Grayscale", 2: "Indexed", 3: "RGB", 4: "CMYK", 7: "Multichannel", 8: "Duotone", 9: "Lab"}
        return {"width": w, "height": h, "channels": ch, "depth": depth, "colorMode": modes.get(mode, str(mode)), "format": "PSD"}
    except Exception:
        return {}


def svg_metadata(path: str) -> dict[str, Any]:
    """Read the declared canvas size from an SVG without executing it."""
    try:
        with open(path, "rb") as fh:
            head = fh.read(12000).decode("utf-8", "ignore")
        result: dict[str, Any] = {"format": "SVG", "mode": "Vector"}
        def length(value: str) -> Optional[float]:
            m = re.match(r"\s*([\d.]+)\s*(px|pt|pc|mm|cm|in)?\s*$", value or "", re.I)
            if not m:
                return None
            number = float(m.group(1))
            unit = (m.group(2) or "px").lower()
            return number * {"px": 1, "pt": 1.3333, "pc": 16, "mm": 3.7795, "cm": 37.795, "in": 96}.get(unit, 1)
        width = None
        height = None
        wm = re.search(r'<svg[^>]*\bwidth\s*=\s*["\']([^"\']+)', head, re.I)
        hm = re.search(r'<svg[^>]*\bheight\s*=\s*["\']([^"\']+)', head, re.I)
        if wm:
            width = length(wm.group(1))
        if hm:
            height = length(hm.group(1))
        vm = re.search(r'viewBox\s*=\s*["\']([^"\']+)', head, re.I)
        if vm:
            bits = re.split(r"[\s,]+", vm.group(1).strip())
            if len(bits) == 4:
                try:
                    vb_w, vb_h = float(bits[2]), float(bits[3])
                    if not width and not height:
                        width, height = vb_w, vb_h
                    elif width and not height:
                        height = width * vb_h / vb_w
                    elif height and not width:
                        width = height * vb_w / vb_h
                except Exception:
                    pass
        if width:
            result["width"] = round(width)
        if height:
            result["height"] = round(height)
        return result
    except Exception:
        return {}


def image_metadata(path: str, ext: str) -> dict[str, Any]:
    meta: dict[str, Any] = {}
    if ext == "psd":
        meta.update(inspect_psd(path))
        return meta
    if ext == "svg":
        return svg_metadata(path)
    if not PIL_OK:
        return meta
    try:
        with Image.open(path) as im:
            meta.update({
                "width": im.width,
                "height": im.height,
                "format": im.format or ext.upper(),
                "mode": im.mode,
                "frames": int(getattr(im, "n_frames", 1) or 1),
                "animated": bool(getattr(im, "is_animated", False)),
                "dpi": list(im.info.get("dpi", [])) if im.info.get("dpi") else None,
            })
            try:
                exif = im.getexif()
                picked = {}
                names = {
                    271: "Make", 272: "Model", 305: "Software", 306: "DateTime",
                    36867: "DateTimeOriginal", 33434: "ExposureTime", 33437: "FNumber",
                    34855: "ISO", 37386: "FocalLength", 42036: "LensModel",
                }
                for tag, label in names.items():
                    if tag in exif:
                        picked[label] = str(exif[tag])
                if picked:
                    meta["exif"] = picked
            except Exception:
                pass
    except Exception as exc:
        meta["error"] = str(exc)
    return meta


def pdf_metadata(path: str) -> dict[str, Any]:
    if not PYPDF_OK:
        return {}
    try:
        reader = PdfReader(path, strict=False)
        info = reader.metadata or {}
        result = {
            "pages": len(reader.pages),
            "encrypted": bool(reader.is_encrypted),
            "title": str(getattr(info, "title", "") or ""),
            "author": str(getattr(info, "author", "") or ""),
            "subject": str(getattr(info, "subject", "") or ""),
            "creator": str(getattr(info, "creator", "") or ""),
            "producer": str(getattr(info, "producer", "") or ""),
        }
        return {k: v for k, v in result.items() if v not in ("", None)}
    except Exception:
        return {}


def media_metadata(path: str, category: str) -> dict[str, Any]:
    if not MUTAGEN_OK:
        return {}
    try:
        f = mutagen.File(path, easy=True)
        if f is None:
            raw = mutagen.File(path)
            f = raw
        if f is None:
            return {}
        result: dict[str, Any] = {}
        tags = getattr(f, "tags", None)
        if tags:
            mapping = {
                "title": ("title", "TIT2", "\xa9nam"),
                "artist": ("artist", "TPE1", "\xa9ART"),
                "album": ("album", "TALB", "\xa9alb"),
                "albumartist": ("albumartist", "TPE2", "aART"),
                "date": ("date", "TDRC", "\xa9day"),
                "genre": ("genre", "TCON", "\xa9gen"),
                "tracknumber": ("tracknumber", "TRCK", "trkn"),
                "composer": ("composer", "TCOM", "\xa9wrt"),
                "comment": ("comment", "COMM", "\xa9cmt"),
            }
            for key, candidates in mapping.items():
                for cand in candidates:
                    try:
                        if cand in tags:
                            val = tags[cand]
                            if isinstance(val, list):
                                val = val[0]
                            if isinstance(val, tuple):
                                val = " / ".join(str(v) for v in val if v is not None)
                            result[key] = str(val).strip("\x00 ")
                            break
                    except Exception:
                        continue
        info = getattr(f, "info", None)
        if info:
            for attr, key in (
                ("length", "duration"), ("bitrate", "bitrate"), ("sample_rate", "sampleRate"),
                ("channels", "channels"), ("bits_per_sample", "bitsPerSample"),
                ("codec", "codec"), ("codec_description", "codec"),
            ):
                if hasattr(info, attr):
                    value = getattr(info, attr)
                    if value not in (None, 0):
                        result[key] = value
        if result.get("duration"):
            result["durationLabel"] = fmt_duration(result["duration"])
        result["container"] = getattr(f, "type", None) if isinstance(getattr(f, "type", None), str) else None
        return result
    except Exception:
        return {}


def font_metadata(path: str) -> dict[str, Any]:
    if not FONTTOOLS_OK:
        return {}
    try:
        count = 1
        if ext_of(path) in {"ttc", "otc"}:
            coll = TTCollection(path, lazy=True)
            count = len(coll.fonts)
            font = coll.fonts[0]
        else:
            font = TTFont(path, lazy=True, fontNumber=0)
        names: dict[str, str] = {}
        try:
            for record in font["name"].names:
                if record.nameID in {1, 2, 4, 5, 6}:
                    key = {1: "family", 2: "subfamily", 4: "fullName", 5: "version", 6: "postscriptName"}[record.nameID]
                    if key not in names:
                        try:
                            names[key] = record.toUnicode()
                        except Exception:
                            pass
        except Exception:
            pass
        result: dict[str, Any] = {
            "family": names.get("family"),
            "subfamily": names.get("subfamily"),
            "fullName": names.get("fullName") or names.get("family"),
            "version": names.get("version"),
            "postscriptName": names.get("postscriptName"),
            "glyphs": None,
            "fonts": count,
        }
        try:
            result["glyphs"] = len(font.getBestCmap() or {})
        except Exception:
            pass
        try:
            result["unitsPerEm"] = int(font["head"].unitsPerEm)
            result["weightClass"] = int(font["OS/2"].usWeightClass)
            result["widthClass"] = int(font["OS/2"].usWidthClass)
            result["italic"] = bool(font["OS/2"].fsSelection & 1)
        except Exception:
            pass
        try:
            result["vendor"] = names.get("version", "")
        except Exception:
            pass
        result = {k: v for k, v in result.items() if v not in (None, "")}
        font.close()
        return result
    except Exception:
        return {}


def email_metadata(path: str) -> dict[str, Any]:
    try:
        with open(path, "rb") as fh:
            msg = email.message_from_binary_file(fh, policy=email.policy.default)
        attachments = sum(1 for part in msg.walk() if part.get_filename() or part.get_content_disposition() == "attachment")
        result = {
            "subject": str(msg.get("subject", "") or ""),
            "from": str(msg.get("from", "") or ""),
            "to": str(msg.get("to", "") or ""),
            "date": str(msg.get("date", "") or ""),
            "attachments": attachments,
        }
        return {k: v for k, v in result.items() if v}
    except Exception:
        return {}


def build_info(path: str) -> dict[str, Any]:
    st = os.stat(path)
    entry = base_entry(path, st)
    info = dict(entry)
    info.update({
        "mime": human_mime(path),
        "created": st.st_ctime,
        "accessed": st.st_atime,
        "readonly": not os.access(path, os.W_OK),
        "size": int(st.st_size),
    })
    cat, mode, ext = entry["category"], entry["mode"], entry["ext"]
    details: dict[str, Any] = {}
    if not entry["isDir"]:
        if cat == "image":
            details["image"] = image_metadata(path, ext)
        elif cat == "pdf":
            details["pdf"] = pdf_metadata(path)
        elif cat in {"audio", "video"}:
            details["media"] = media_metadata(path, cat)
        elif cat == "font":
            details["font"] = font_metadata(path)
        elif cat == "email":
            details["email"] = email_metadata(path)
        if ext in {"docx", "docm", "dotx", "dotm", "xlsx", "xlsm", "xltx", "xltm", "pptx", "pptm", "ppsx", "ppsm", "potx", "potm", "epub"}:
            details["office"] = office_stats(path, ext)
        if mode == "image" and ext not in IMAGE_EXTS:
            details["image"] = details.get("image", {})
    # A lightweight hint for the client about which URL to use.
    if cat == "image":
        image_info = details.setdefault("image", {})
        image_info["conversion"] = ext not in BROWSER_IMAGE_EXTS
        image_info["native"] = ext in BROWSER_IMAGE_EXTS
        info["image"] = image_info
    info["details"] = details
    info["canPreview"] = mode not in {"unsupported", "legacy"}
    info["mode"] = mode
    return info


def list_dir(path: str, show_hidden: bool = False) -> dict[str, Any]:
    entries: list[dict[str, Any]] = []
    total = 0
    hidden_total = 0
    skipped = 0
    try:
        with os.scandir(path) as it:
            for de in it:
                total += 1
                try:
                    st = de.stat(follow_symlinks=False)
                    if is_hidden(de.path, st):
                        hidden_total += 1
                        if not show_hidden:
                            continue
                    entries.append(base_entry(de.path, st))
                except OSError:
                    skipped += 1
                    continue
    except PermissionError as exc:
        raise PermissionError(f"没有权限读取此文件夹：{exc}") from exc
    entries.sort(key=lambda e: (not e["isDir"], natural_key(e["name"])))
    parent = os.path.dirname(path.rstrip("\\/")) or None
    if parent and not os.path.isdir(parent):
        parent = None
    return {
        "path": path,
        "parent": parent,
        "entries": entries,
        "total": total,
        "hidden": hidden_total,
        "skipped": skipped,
        "showHidden": show_hidden,
    }


# ---------------------------------------------------------------------------
# Image conversion
# ---------------------------------------------------------------------------


def read_psd_composite(path: str) -> Any:
    """Decode the flattened composite of a common 8-bit PSD.

    PSD's layer data is intentionally skipped.  This is enough for a faithful
    preview of most flattened/marked-for-web files without pulling in NumPy.
    """
    if Image is None:
        raise RuntimeError("图像引擎不可用")
    with open(path, "rb") as fh:
        header = fh.read(26)
        if len(header) < 26:
            raise ValueError("不是有效的 PSD 文件")
        sig, ver, ch, h, w, depth, mode = struct.unpack(">4sH6xHIIHH", header)
        if sig != b"8BPS" or ver != 1:
            raise ValueError("仅支持 PSD v1")
        if depth != 8:
            raise ValueError(f"暂不支持 {depth} 位 PSD，请导出为 8 位")
        if mode not in {1, 3, 4}:
            raise ValueError("暂不支持该 PSD 颜色模式（支持 RGB / 灰度 / CMYK）")

        def skip_block() -> None:
            raw = fh.read(4)
            if len(raw) < 4:
                raise ValueError("PSD 数据不完整")
            length = struct.unpack(">I", raw)[0]
            fh.seek(length, os.SEEK_CUR)

        skip_block()  # color mode data
        skip_block()  # image resources
        skip_block()  # layer and mask info

        comp_raw = fh.read(2)
        if len(comp_raw) < 2:
            raise ValueError("PSD 缺少图像数据")
        compression = struct.unpack(">H", comp_raw)[0]
        payload = fh.read()
        plane_size = w * h
        if compression == 0:
            if len(payload) < plane_size * ch:
                raise ValueError("PSD 图像数据被截断")
            planes = [payload[i * plane_size:(i + 1) * plane_size] for i in range(ch)]
        elif compression == 1:
            counts_len = h * ch * 2
            if len(payload) < counts_len:
                raise ValueError("PSD RLE 数据被截断")
            counts = struct.unpack(f">{h * ch}H", payload[:counts_len])
            offset = counts_len
            decoded_planes: list[bytes] = []
            for c in range(ch):
                rows = []
                for row in range(h):
                    count = counts[c * h + row]
                    raw = payload[offset:offset + count]
                    offset += count
                    out = bytearray()
                    i = 0
                    while i < len(raw) and len(out) < w:
                        n = raw[i]
                        i += 1
                        if n <= 127:
                            take = n + 1
                            out.extend(raw[i:i + take])
                            i += take
                        elif n >= 129:
                            out.extend(bytes([raw[i]]) * (257 - n))
                            i += 1
                    if len(out) < w:
                        out.extend(b"\x00" * (w - len(out)))
                    rows.append(bytes(out[:w]))
                decoded_planes.append(b"".join(rows))
            planes = decoded_planes
        else:
            raise ValueError("不支持的 PSD 压缩方式")

        if mode == 1:
            return Image.frombytes("L", (w, h), planes[0])
        if mode == 4:
            return Image.merge("CMYK", [Image.frombytes("L", (w, h), p) for p in planes[:4]])
        if ch >= 4:
            rgba = [Image.frombytes("L", (w, h), p) for p in planes[:4]]
            return Image.merge("RGBA", rgba)
        return Image.merge("RGB", [Image.frombytes("L", (w, h), p) for p in planes[:3]])


def open_image(path: str) -> Any:
    if ext_of(path) == "psd":
        return read_psd_composite(path)
    if Image is None:
        raise RuntimeError("图像引擎不可用")
    return Image.open(path)


def image_to_webp(path: str, max_side: int, frame: int | None = None, quality: int = 95) -> bytes:
    im = open_image(path)
    try:
        if frame is not None and frame > 0:
            try:
                im.seek(frame)
            except Exception:
                pass
        if getattr(im, "is_animated", False):
            try:
                im.seek(0)
            except Exception:
                pass
        im = ImageOps.exif_transpose(im)
        if im.mode not in {"RGB", "RGBA"}:
            if "A" in im.mode or (im.mode == "P" and "transparency" in im.info):
                im = im.convert("RGBA")
            else:
                im = im.convert("RGB")
        if max(im.size) > max_side:
            im.thumbnail((max_side, max_side), Image.Resampling.LANCZOS)
        out = io.BytesIO()
        im.save(out, format="WEBP", quality=quality, method=4, alpha_quality=100)
        return out.getvalue()
    finally:
        try:
            im.close()
        except Exception:
            pass


def cache_key(*parts: Any) -> str:
    h = hashlib.sha256()
    for part in parts:
        h.update(str(part).encode("utf-8", "surrogatepass"))
        h.update(b"\x00")
    return h.hexdigest()


def cover_art(path: str) -> tuple[bytes, str] | None:
    if not MUTAGEN_OK:
        return None
    try:
        ext = ext_of(path)
        data = None
        mime = "image/jpeg"
        if ext == "mp3":
            tags = ID3(path)
            for key in tags.keys():
                if key.startswith("APIC"):
                    frame = tags[key]
                    data = frame.data
                    mime = frame.mime or mime
                    break
        elif ext == "flac":
            audio = FLAC(path)
            if audio.pictures:
                data = audio.pictures[0].data
                mime = audio.pictures[0].mime or mime
        else:
            audio = MP4(path)
            covers = audio.tags.get("covr") if audio.tags else None
            if covers:
                data = bytes(covers[0])
                try:
                    with Image.open(io.BytesIO(data)) as im:
                        mime = Image.MIME.get(im.format, mime)
                except Exception:
                    pass
        if data:
            return data, mime
    except Exception:
        return None
    return None


# ---------------------------------------------------------------------------
# Email rendering
# ---------------------------------------------------------------------------


def parse_email(path: str) -> dict[str, Any]:
    with open(path, "rb") as fh:
        msg = email.message_from_binary_file(fh, policy=email.policy.default)
    attachments: list[dict[str, Any]] = []
    inline: dict[str, str] = {}
    html_body = ""
    text_body = ""
    for index, part in enumerate(msg.walk()):
        if part.is_multipart():
            continue
        ctype = part.get_content_type()
        disp = part.get_content_disposition()
        filename = part.get_filename()
        payload = part.get_payload(decode=True) or b""
        if filename or disp == "attachment":
            attachments.append({
                "index": index,
                "filename": filename or f"attachment-{len(attachments)+1}",
                "contentType": ctype,
                "size": len(payload),
            })
        elif ctype == "text/html" and not html_body:
            try:
                html_body = payload.decode(part.get_content_charset() or "utf-8", "replace")
            except Exception:
                html_body = payload.decode("utf-8", "replace")
        elif ctype == "text/plain" and not text_body:
            try:
                text_body = payload.decode(part.get_content_charset() or "utf-8", "replace")
            except Exception:
                text_body = payload.decode("utf-8", "replace")
        elif ctype.startswith("image/") and disp == "inline":
            cid = (part.get("Content-ID") or "").strip("<>")
            if cid and len(payload) < 8_000_000:
                inline[cid] = f"data:{ctype};base64,{base64.b64encode(payload).decode('ascii')}"
    for cid, data_uri in inline.items():
        html_body = re.sub(rf"cid:{re.escape(cid)}", data_uri, html_body, flags=re.I)
    headers = {
        "subject": str(msg.get("subject", "") or ""),
        "from": str(msg.get("from", "") or ""),
        "to": str(msg.get("to", "") or ""),
        "cc": str(msg.get("cc", "") or ""),
        "date": str(msg.get("date", "") or ""),
    }
    try:
        dt = parsedate_to_datetime(headers["date"]) if headers["date"] else None
        if dt:
            headers["dateISO"] = dt.isoformat()
    except Exception:
        pass
    return {
        "headers": {k: v for k, v in headers.items() if v},
        "html": html_body,
        "text": text_body,
        "attachments": attachments,
    }


def get_email_attachment(path: str, index: int) -> tuple[bytes, str, str]:
    with open(path, "rb") as fh:
        msg = email.message_from_binary_file(fh, policy=email.policy.default)
    for i, part in enumerate(msg.walk()):
        if i != index:
            continue
        payload = part.get_payload(decode=True) or b""
        filename = part.get_filename() or f"attachment-{index}"
        return payload, part.get_content_type(), filename
    raise FileNotFoundError("附件不存在")


# ---------------------------------------------------------------------------
# SQLite
# ---------------------------------------------------------------------------


def sqlite_quote(name: str) -> str:
    return '"' + name.replace('"', '""') + '"'


def sqlite_overview(path: str, table: Optional[str] = None, limit: int = 250) -> dict[str, Any]:
    uri = f"file:{urllib.parse.quote(Path(path).as_posix(), safe='/:')}?mode=ro"
    con = sqlite3.connect(uri, uri=True, timeout=2)
    con.row_factory = sqlite3.Row
    try:
        con.execute("PRAGMA query_only = ON")
        objects = con.execute(
            "SELECT name, type, sql FROM sqlite_master WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY type, name"
        ).fetchall()
        tables = [{"name": r["name"], "type": r["type"]} for r in objects]
        selected = table or (tables[0]["name"] if tables else None)
        result: dict[str, Any] = {"tables": tables, "selected": selected, "rows": [], "columns": [], "rowCount": 0}
        if selected:
            if selected not in {t["name"] for t in tables}:
                raise ValueError("表不存在")
            cur = con.execute(f"SELECT * FROM {sqlite_quote(selected)} LIMIT {max(1, min(limit, 500))}")
            columns = [d[0] for d in cur.description or []]
            rows = []
            for row in cur.fetchall():
                vals = []
                for value in row:
                    if isinstance(value, bytes):
                        vals.append(f"<BLOB {len(value)} bytes>")
                    else:
                        vals.append(value)
                rows.append(vals)
            count = None
            try:
                count = con.execute(f"SELECT COUNT(*) FROM {sqlite_quote(selected)}").fetchone()[0]
            except Exception:
                pass
            result.update({"columns": columns, "rows": rows, "rowCount": count or 0, "limit": limit, "schema": next((o["sql"] for o in objects if o["name"] == selected), "")})
        return result
    finally:
        con.close()


# ---------------------------------------------------------------------------
# HTTP handler
# ---------------------------------------------------------------------------

TOKEN = ""
PORT = 0
SERVER_ARGS: argparse.Namespace


class FileLensHandler(BaseHTTPRequestHandler):
    server_version = f"FileLens/{VERSION}"
    protocol_version = "HTTP/1.1"

    # ---- low-level responses -------------------------------------------------

    def log_message(self, fmt: str, *args: Any) -> None:
        if os.environ.get("FILELENS_DEBUG") == "1":
            sys.stdout.write("[%s] %s\n" % (time.strftime("%H:%M:%S"), fmt % args))

    def _host_ok(self) -> bool:
        host = (self.headers.get("Host") or "").strip().lower()
        if host.startswith("["):
            hostname = host[1:host.find("]")] if "]" in host else host
        else:
            hostname = host.split(":", 1)[0]
        return hostname in {"127.0.0.1", "localhost", "::1"}

    def _origin_ok(self) -> bool:
        origin = self.headers.get("Origin")
        if not origin:
            return True
        allowed = {f"http://127.0.0.1:{PORT}", f"http://localhost:{PORT}"}
        return origin.rstrip("/") in allowed

    def _token_ok(self, query: dict[str, list[str]]) -> bool:
        supplied = self.headers.get("X-FileLens-Token") or (query.get("t", [None])[0])
        return bool(supplied) and hmac.compare_digest(str(supplied), TOKEN)

    def _guard(self, query: dict[str, list[str]], require_token: bool = True) -> bool:
        if not self._host_ok():
            self._json_error(HTTPStatus.FORBIDDEN, "仅允许通过本机地址访问。")
            return False
        if not self._origin_ok():
            self._json_error(HTTPStatus.FORBIDDEN, "来源校验失败。")
            return False
        if require_token and not self._token_ok(query):
            self._json_error(HTTPStatus.FORBIDDEN, "访问令牌无效，请从启动窗口重新打开 FileLens。")
            return False
        return True

    def _security_headers(self) -> None:
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("X-Frame-Options", "SAMEORIGIN")
        self.send_header("Permissions-Policy", "camera=(), microphone=(), geolocation=()")

    def _send_body(self, status: int, body: bytes, content_type: str, extra: Optional[dict[str, str]] = None) -> None:
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self._security_headers()
        if extra:
            for key, value in extra.items():
                self.send_header(key, value)
        self.end_headers()
        if self.command != "HEAD":
            try:
                self.wfile.write(body)
            except (BrokenPipeError, ConnectionResetError):
                pass

    def _json(self, data: Any, status: int = 200) -> None:
        body = json.dumps(data, ensure_ascii=False, default=str).encode("utf-8")
        self._send_body(status, body, "application/json; charset=utf-8", {"Cache-Control": "no-store"})

    def _json_error(self, status: int, message: str, detail: str = "") -> None:
        payload = {"error": message}
        if detail:
            payload["detail"] = detail
        self._json(payload, int(status))

    def _index(self) -> None:
        try:
            markup = (WEB_DIR / "index.html").read_text("utf-8")
        except OSError:
            self._json_error(500, "找不到前端文件。")
            return
        markup = markup.replace("__FILELENS_TOKEN__", TOKEN).replace("__FILELENS_VERSION__", VERSION)
        body = markup.encode("utf-8")
        csp = (
            "default-src 'self'; "
            "script-src 'self' 'unsafe-eval' 'wasm-unsafe-eval'; "
            "style-src 'self' 'unsafe-inline'; "
            "img-src 'self' data: blob: https: http:; media-src 'self' blob:; "
            "font-src 'self' data:; connect-src 'self' blob:; "
            "worker-src 'self' blob:; frame-src 'self' blob: data:; "
            "object-src 'none'; base-uri 'none'; form-action 'none'"
        )
        self._send_body(200, body, "text/html; charset=utf-8", {
            "Cache-Control": "no-store",
            "Content-Security-Policy": csp,
        })

    def _static(self, path: str) -> None:
        rel = path.lstrip("/")
        if not rel:
            return self._index()
        candidate = (WEB_DIR / rel).resolve()
        try:
            candidate.relative_to(WEB_DIR.resolve())
        except ValueError:
            self._json_error(404, "文件不存在。")
            return
        if not candidate.is_file():
            self._json_error(404, "文件不存在。")
            return
        mime = human_mime(str(candidate))
        if candidate.suffix.lower() == ".mjs":
            mime = "text/javascript"
        if candidate.suffix.lower() == ".js":
            mime = "text/javascript"
        if candidate.suffix.lower() == ".wasm":
            mime = "application/wasm"
        if candidate.suffix.lower() == ".css":
            mime = "text/css"
        try:
            body = candidate.read_bytes()
        except OSError:
            self._json_error(404, "无法读取文件。")
            return
        extra = {"Cache-Control": "public, max-age=86400"}
        if candidate.name in {"index.html"}:
            extra["Cache-Control"] = "no-store"
        elif path.startswith("/css/") or path.startswith("/js/"):
            # The app shell evolves with the local checkout; always revalidate.
            extra["Cache-Control"] = "no-cache, max-age=0, must-revalidate"
        self._send_body(200, body, mime, extra)

    # ---- routing ------------------------------------------------------------

    def do_HEAD(self) -> None:
        self.do_GET()

    def do_GET(self) -> None:
        try:
            self._route_get()
        except (BrokenPipeError, ConnectionResetError):
            pass
        except Exception:
            traceback.print_exc()
            try:
                self._json_error(500, "服务器内部错误。", traceback.format_exc(limit=2))
            except Exception:
                pass

    def do_POST(self) -> None:
        try:
            self._route_post()
        except (BrokenPipeError, ConnectionResetError):
            pass
        except Exception:
            traceback.print_exc()
            try:
                self._json_error(500, "服务器内部错误。", traceback.format_exc(limit=2))
            except Exception:
                pass

    def _route_get(self) -> None:
        parsed = urllib.parse.urlsplit(self.path)
        path = urllib.parse.unquote(parsed.path)
        query = urllib.parse.parse_qs(parsed.query, keep_blank_values=True)
        if path == "/" or path == "/index.html":
            self._index()
            return
        if path.startswith("/vendor/") or path.startswith("/css/") or path.startswith("/js/") or path in {"/favicon.svg", "/favicon.ico", "/manifest.webmanifest"}:
            self._static(path)
            return
        if path == "/api/ping":
            if not self._guard(query, require_token=False):
                return
            self._json({"ok": True, "app": APP_NAME, "version": VERSION})
            return
        if not self._guard(query):
            return
        if path == "/api/bootstrap":
            self._api_bootstrap()
        elif path == "/api/list":
            self._api_list(query)
        elif path == "/api/info":
            self._api_info(query)
        elif path == "/api/text":
            self._api_text(query)
        elif path == "/api/raw":
            self._api_file(query, download=False)
        elif path == "/api/download":
            self._api_file(query, download=True)
        elif path == "/api/thumb":
            self._api_thumb(query)
        elif path == "/api/image":
            self._api_image(query)
        elif path == "/api/cover":
            self._api_cover(query)
        elif path == "/api/email":
            self._api_email(query)
        elif path == "/api/email/attachment":
            self._api_email_attachment(query)
        elif path == "/api/sqlite":
            self._api_sqlite(query)
        elif path == "/api/legacy-text":
            self._api_legacy_text(query)
        elif path == "/api/search":
            self._api_search(query)
        else:
            self._json_error(404, "接口不存在。")

    def _route_post(self) -> None:
        parsed = urllib.parse.urlsplit(self.path)
        path = urllib.parse.unquote(parsed.path)
        query = urllib.parse.parse_qs(parsed.query, keep_blank_values=True)
        if not self._guard(query):
            return
        if path == "/api/upload":
            self._api_upload(query)
        elif path == "/api/reveal":
            self._api_reveal()
        elif path == "/api/open-external":
            self._api_open_external()
        else:
            self._json_error(404, "接口不存在。")

    # ---- API implementations ------------------------------------------------

    def _api_bootstrap(self) -> None:
        home = str(Path.home())
        start = None
        if getattr(SERVER_ARGS, "path", None):
            start = coerce_path(SERVER_ARGS.path)
            if not os.path.exists(start):
                start = None
        self._json({
            "app": APP_NAME,
            "version": VERSION,
            "platform": sys.platform,
            "python": sys.version.split()[0],
            "home": home,
            "cwd": os.getcwd(),
            "appDir": str(APP_DIR),
            "quick": quick_locations(),
            "drives": drive_locations(),
            "start": start,
            "filters": FILTERS,
            "categories": CATEGORY_LABELS,
            "capabilities": {
                "images": PIL_OK,
                "heic": HEIF_OK,
                "pdf": PYPDF_OK,
                "audioTags": MUTAGEN_OK,
                "fonts": FONTTOOLS_OK,
                "archives": True,
                "office": True,
                "rtf": True,
                "sqlite": True,
                "models": True,
            },
            "supportedExtCount": len(TYPE_MAP),
            "ups": 30,
        })

    def _api_list(self, query: dict[str, list[str]]) -> None:
        raw = (query.get("path") or [""])[0]
        if not raw:
            self._json({"path": "", "parent": None, "entries": [], "total": 0, "home": True})
            return
        target = coerce_path(raw)
        if not os.path.exists(target):
            self._json_error(404, "路径不存在。")
            return
        if not os.path.isdir(target):
            self._json({"path": target, "parent": os.path.dirname(target), "entries": [], "file": build_info(target)})
            return
        show_hidden = (query.get("hidden") or ["0"])[0] in {"1", "true", "yes"}
        try:
            self._json(list_dir(target, show_hidden))
        except PermissionError as exc:
            self._json_error(403, str(exc))
        except OSError as exc:
            self._json_error(400, f"无法读取文件夹：{exc}")

    def _api_info(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not target or not os.path.exists(target):
            self._json_error(404, "文件不存在。")
            return
        try:
            self._json(build_info(target))
        except PermissionError:
            self._json_error(403, "没有权限读取此文件。")
        except Exception as exc:
            self._json_error(500, "读取文件信息失败。", str(exc))

    def _api_text(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        try:
            size = os.path.getsize(target)
            with open(target, "rb") as fh:
                data = fh.read(MAX_TEXT_BYTES)
            if not data and size > 0:
                self._json_error(400, "无法读取文件。")
                return
            if b"\x00" in data[:4096] and not data.startswith((b"\xff\xfe", b"\xfe\xff")):
                self._json({"binary": True, "size": size})
                return
            text, encoding = detect_encoding(data)
            truncated = size > len(data)
            if truncated:
                text += "\n\n… 文件较大，预览已截断 …"
            ext = ext_of(target)
            self._json({
                "binary": False,
                "content": text,
                "encoding": encoding,
                "bytes": len(data),
                "size": size,
                "truncated": truncated,
                "lines": text.count("\n") + (0 if text.endswith("\n") else 1),
                "language": LANG_MAP.get(ext, "plaintext"),
                "name": os.path.basename(target),
            })
        except PermissionError:
            self._json_error(403, "没有权限读取此文件。")
        except Exception as exc:
            self._json_error(500, "文本解码失败。", str(exc))

    def _api_file(self, query: dict[str, list[str]], download: bool) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        try:
            size = os.path.getsize(target)
        except OSError:
            self._json_error(404, "文件不存在。")
            return
        ext = ext_of(target)
        mime = human_mime(target)
        # Prevent local active content from ever executing as our origin.
        active = ext in ACTIVE_RAW_EXTS
        if ext in {"js", "mjs", "cjs", "css"}:
            mime = "text/plain; charset=utf-8"
        if active and ext != "svg":
            mime = "text/html; charset=utf-8" if ext in {"html", "htm", "xhtml", "shtml"} else "text/plain; charset=utf-8"
        range_header = self.headers.get("Range")
        start = 0
        end = size - 1
        status = 200
        if range_header and not download:
            m = re.match(r"bytes=(\d*)-(\d*)", range_header)
            if m:
                if not m.group(1) and m.group(2):
                    suffix = int(m.group(2) or 0)
                    start = max(0, size - suffix)
                    end = size - 1
                else:
                    if m.group(1):
                        start = int(m.group(1))
                    if m.group(2):
                        end = min(int(m.group(2)), size - 1)
                if start > end or start >= size:
                    self.send_response(416)
                    self.send_header("Content-Range", f"bytes */{size}")
                    self.send_header("Content-Length", "0")
                    self._security_headers()
                    self.end_headers()
                    return
                status = 206
        length = max(0, end - start + 1)
        filename = os.path.basename(target)
        self.send_response(status)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(length))
        self.send_header("Accept-Ranges", "bytes")
        if status == 206:
            self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        disposition = "attachment" if download else "inline"
        ascii_name = filename.encode("ascii", "ignore").decode("ascii") or "file"
        quoted = urllib.parse.quote(filename, safe="")
        self.send_header("Content-Disposition", f"{disposition}; filename=\"{ascii_name}\"; filename*=UTF-8''{quoted}")
        self.send_header("Cache-Control", "private, max-age=0, must-revalidate")
        self._security_headers()
        if active:
            self.send_header(
                "Content-Security-Policy",
                "sandbox; default-src 'none'; img-src data: blob:; style-src 'unsafe-inline'; font-src data:",
            )
        if ext in {"woff", "woff2", "ttf", "otf", "ttc", "otc"}:
            self.send_header("Access-Control-Allow-Origin", f"http://127.0.0.1:{PORT}")
        self.end_headers()
        if self.command == "HEAD":
            return
        try:
            with open(target, "rb") as fh:
                fh.seek(start)
                remaining = length
                while remaining > 0:
                    chunk = fh.read(min(1024 * 1024, remaining))
                    if not chunk:
                        break
                    self.wfile.write(chunk)
                    remaining -= len(chunk)
        except (BrokenPipeError, ConnectionResetError):
            pass
        except OSError:
            pass

    def _api_thumb(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        ext = ext_of(target)
        if ext not in IMAGE_EXTS or ext == "svg":
            self._json_error(415, "此文件没有缩略图。")
            return
        if not PIL_OK:
            self._json_error(503, "图像引擎不可用。")
            return
        try:
            side = max(64, min(int((query.get("w") or ["360"])[0]), 900))
        except ValueError:
            side = 360
        st = os.stat(target)
        key = cache_key("thumb-v2", target, st.st_mtime_ns, st.st_size, side)
        out_dir = CACHE_DIR / "thumbs"
        out_dir.mkdir(parents=True, exist_ok=True)
        out_path = out_dir / f"{key}.webp"
        if not out_path.exists():
            try:
                data = image_to_webp(target, side, quality=80)
            except Exception as exc:
                self._json_error(415, "无法生成缩略图。", str(exc))
                return
            tmp = out_path.with_suffix(".tmp")
            tmp.write_bytes(data)
            os.replace(tmp, out_path)
        try:
            body = out_path.read_bytes()
        except OSError:
            self._json_error(500, "缩略图缓存不可用。")
            return
        self._send_body(200, body, "image/webp", {"Cache-Control": "private, max-age=31536000, immutable"})

    def _api_image(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        ext = ext_of(target)
        if ext in {"svg", "html", "htm"}:
            self._api_file(query, download=False)
            return
        if not PIL_OK and ext != "psd":
            self._json_error(503, "图像引擎不可用。")
            return
        try:
            max_side = max(320, min(int((query.get("max") or ["6000"])[0]), 8000))
        except ValueError:
            max_side = 6000
        try:
            frame = int((query.get("frame") or ["0"])[0])
        except ValueError:
            frame = 0
        st = os.stat(target)
        key = cache_key("image-v3", target, st.st_mtime_ns, st.st_size, max_side, frame)
        out_dir = CACHE_DIR / "images"
        out_dir.mkdir(parents=True, exist_ok=True)
        out_path = out_dir / f"{key}.webp"
        if not out_path.exists():
            try:
                data = image_to_webp(target, max_side, frame=frame, quality=94)
            except Exception as exc:
                self._json_error(415, "无法解码此图像。", str(exc))
                return
            tmp = out_path.with_suffix(".tmp")
            tmp.write_bytes(data)
            os.replace(tmp, out_path)
        try:
            body = out_path.read_bytes()
        except OSError:
            self._json_error(500, "图像缓存不可用。")
            return
        self._send_body(200, body, "image/webp", {"Cache-Control": "private, max-age=31536000, immutable"})

    def _api_cover(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        art = cover_art(target)
        if not art:
            self._send_body(204, b"", "image/jpeg", {"Cache-Control": "private, max-age=60"})
            return
        data, mime = art
        self._send_body(200, data, mime, {"Cache-Control": "private, max-age=86400"})

    def _api_email(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target) or ext_of(target) != "eml":
            self._json_error(404, "邮件文件不存在。")
            return
        try:
            self._json(parse_email(target))
        except Exception as exc:
            self._json_error(500, "无法解析邮件。", str(exc))

    def _api_email_attachment(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "邮件文件不存在。")
            return
        try:
            index = int((query.get("index") or ["0"])[0])
            data, mime, filename = get_email_attachment(target, index)
        except Exception as exc:
            self._json_error(404, "附件不存在。", str(exc))
            return
        quoted = urllib.parse.quote(filename, safe="")
        self._send_body(200, data, mime, {
            "Content-Disposition": f"attachment; filename*=UTF-8''{quoted}",
            "Cache-Control": "private, max-age=3600",
        })

    def _api_sqlite(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "数据库不存在。")
            return
        try:
            table = (query.get("table") or [None])[0]
            self._json(sqlite_overview(target, table))
        except Exception as exc:
            self._json_error(500, "无法读取 SQLite 数据库。", str(exc))

    def _api_legacy_text(self, query: dict[str, list[str]]) -> None:
        target = coerce_path((query.get("path") or [""])[0])
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        try:
            data = Path(target).read_bytes()[:40_000_000]
            runs: list[tuple[int, str]] = []
            # UTF-16LE printable runs (the dominant encoding in legacy Office).
            for m in re.finditer(rb"(?:[\x20-\x7e]\x00|[\x00-\xff][\x4e-\x9f]|[\x00-\xff][\x30-\x4f]){4,}", data):
                try:
                    text = m.group(0).decode("utf-16le", "ignore").strip()
                    if len(text) >= 4 and sum(ch.isprintable() or ch in "\r\n\t" for ch in text) / len(text) > 0.85:
                        runs.append((m.start(), text))
                except Exception:
                    pass
            for m in re.finditer(rb"[\x20-\x7e]{8,}", data):
                text = m.group(0).decode("ascii", "ignore").strip()
                if text and sum(ch.isalnum() or ch in " .,:;!?()[]{}<>/\\'\"-_=+*&%$#@~`|" for ch in text) / len(text) > 0.8:
                    runs.append((m.start(), text))
            runs.sort(key=lambda x: x[0])
            seen = set()
            lines: list[str] = []
            for _, text in runs:
                key = text[:120]
                if key in seen:
                    continue
                seen.add(key)
                lines.append(text.replace("\x00", ""))
            content = "\n".join(lines)[:200_000]
            if not content.strip():
                content = "未能从该旧版二进制文件中提取可读文本。\n\n建议使用原生应用打开，或另存为 DOCX / PPTX / PDF 后预览。"
            self._json({"content": content, "encoding": "UTF-16 / ANSI 片段", "truncated": len(content) >= 200_000})
        except Exception as exc:
            self._json_error(500, "文本提取失败。", str(exc))

    def _api_search(self, query: dict[str, list[str]]) -> None:
        raw = (query.get("path") or [""])[0]
        q = (query.get("q") or [""])[0].strip()
        if not q:
            self._json_error(400, "请输入搜索关键词。")
            return
        target = coerce_path(raw)
        if os.path.isfile(target):
            target = os.path.dirname(target)
        if not os.path.isdir(target):
            self._json_error(404, "文件夹不存在。")
            return
        started = time.time()
        ql = q.casefold()
        results: list[dict[str, Any]] = []
        limit = 300
        truncated = False
        skipped_dirs = {"node_modules", ".git", ".cache", "__pycache__", "System Volume Information", "$RECYCLE.BIN", "Recovery", "Windows", "WinSxS", "AppData"}
        stack = [target]
        visited = 0
        while stack:
            if time.time() - started > 6 or len(results) >= limit:
                truncated = True
                break
            current = stack.pop()
            try:
                with os.scandir(current) as it:
                    for de in it:
                        visited += 1
                        if visited > 60000:
                            truncated = True
                            break
                        try:
                            st = de.stat(follow_symlinks=False)
                        except OSError:
                            continue
                        if is_hidden(de.path, st):
                            continue
                        if de.is_dir(follow_symlinks=False):
                            if de.name.casefold() in {s.casefold() for s in skipped_dirs}:
                                continue
                            stack.append(de.path)
                        if ql in de.name.casefold():
                            item = base_entry(de.path, st)
                            item["searchRank"] = 0 if de.name.casefold().startswith(ql) else 1
                            results.append(item)
                            if len(results) >= limit:
                                truncated = True
                                break
                    if truncated:
                        break
            except (PermissionError, OSError):
                continue
        results.sort(key=lambda e: (e.get("searchRank", 1), e["isDir"] is False, e["name"].casefold()))
        self._json({"query": q, "path": target, "entries": results, "truncated": truncated, "ms": round((time.time() - started) * 1000)})

    # ---- POST endpoints -----------------------------------------------------

    def _read_json_body(self) -> dict[str, Any]:
        try:
            length = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            length = 0
        if length <= 0 or length > MAX_JSON_BODY:
            return {}
        body = self.rfile.read(length)
        try:
            return json.loads(body.decode("utf-8"))
        except Exception:
            return {}

    def _api_upload(self, query: dict[str, list[str]]) -> None:
        raw_name = (query.get("name") or ["upload.bin"])[0]
        name = os.path.basename(urllib.parse.unquote(raw_name)).replace("\x00", "")
        name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", name).strip(" .")
        if not name:
            name = "upload.bin"
        try:
            length = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            self._json_error(400, "上传长度无效。")
            return
        if length > MAX_UPLOAD_BYTES:
            self._json_error(413, "文件太大，无法上传预览。")
            return
        batch = (query.get("batch") or [""])[0]
        if batch and not re.fullmatch(r"[A-Za-z0-9_-]{6,48}", batch):
            self._json_error(400, "导入批次标识无效。")
            return
        if batch:
            folder = CACHE_DIR / "uploads" / f"batch-{batch}"
        else:
            stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
            folder = CACHE_DIR / "uploads" / f"{stamp}-{secrets.token_hex(4)}"
        folder.mkdir(parents=True, exist_ok=True)
        dest = folder / name
        if dest.exists():
            stem, suffix = os.path.splitext(name)
            counter = 2
            while dest.exists():
                dest = folder / f"{stem} ({counter}){suffix}"
                counter += 1
        received = 0
        try:
            with open(dest, "wb") as fh:
                remaining = length
                while remaining > 0:
                    chunk = self.rfile.read(min(1024 * 1024, remaining))
                    if not chunk:
                        break
                    fh.write(chunk)
                    received += len(chunk)
                    remaining -= len(chunk)
            if received != length:
                raise OSError("上传中断")
            st = os.stat(dest)
            entry = base_entry(str(dest), st)
            entry["upload"] = True
            entry["originalName"] = name
            entry["size"] = int(st.st_size)
            self._json({"ok": True, "file": entry, "dir": str(folder), "batch": batch or None})
        except Exception as exc:
            try:
                if dest.exists():
                    dest.unlink()
            except Exception:
                pass
            try:
                if folder.exists() and not any(folder.iterdir()):
                    folder.rmdir()
            except Exception:
                pass
            self._json_error(500, "上传失败。", str(exc))

    def _api_reveal(self) -> None:
        if os.name != "nt":
            self._json_error(501, "当前平台不支持。")
            return
        body = self._read_json_body()
        target = coerce_path(str(body.get("path") or ""))
        if not os.path.exists(target):
            self._json_error(404, "文件不存在。")
            return
        try:
            subprocess.Popen(["explorer", "/select,", target], close_fds=True)
            self._json({"ok": True})
        except Exception as exc:
            self._json_error(500, "无法打开资源管理器。", str(exc))

    def _api_open_external(self) -> None:
        body = self._read_json_body()
        target = coerce_path(str(body.get("path") or ""))
        if not os.path.isfile(target):
            self._json_error(404, "文件不存在。")
            return
        try:
            if os.name == "nt":
                os.startfile(target)  # type: ignore[attr-defined]
            elif sys.platform == "darwin":
                subprocess.Popen(["open", target])
            else:
                subprocess.Popen(["xdg-open", target])
            self._json({"ok": True})
        except Exception as exc:
            self._json_error(500, "无法调用系统应用。", str(exc))


class FileLensServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True

    def handle_error(self, request: Any, client_address: Any) -> None:
        exc = sys.exc_info()[1]
        if isinstance(exc, (ConnectionResetError, ConnectionAbortedError, BrokenPipeError)):
            return
        super().handle_error(request, client_address)


def prepare_dirs() -> None:
    for sub in ("thumbs", "images", "uploads"):
        (CACHE_DIR / sub).mkdir(parents=True, exist_ok=True)
    # Prune old temporary uploads (kept for a week for repeat previews).
    cutoff = time.time() - 7 * 24 * 3600
    uploads = CACHE_DIR / "uploads"
    try:
        for child in uploads.iterdir():
            try:
                if child.is_dir() and child.stat().st_mtime < cutoff:
                    shutil.rmtree(child, ignore_errors=True)
            except OSError:
                pass
    except OSError:
        pass


def choose_port(preferred: int) -> int:
    candidates = []
    if preferred:
        candidates.append(preferred)
    candidates.extend(port for port in range(8765, 8805) if port != preferred)
    for port in candidates:
        try:
            with __import__("socket").socket(__import__("socket").AF_INET, __import__("socket").SOCK_STREAM) as s:
                s.setsockopt(__import__("socket").SOL_SOCKET, __import__("socket").SO_REUSEADDR, 1)
                s.bind(("127.0.0.1", port))
            return port
        except OSError:
            continue
    raise SystemExit("没有可用的本地端口（8765-8804）。")


OPEN_WITH_MODES = {
    "image", "svg", "video", "audio", "pdf", "code", "text", "xml", "json",
    "jsonl", "markdown", "html", "subtitle", "docx", "spreadsheet", "slides",
    "rtf", "odt", "odp", "archive", "epub", "email", "font", "database",
    "sqlite", "legacy", "model",
}
OPEN_WITH_PROG_ID = "FileLens.File"
OPEN_WITH_APP_NAME = "FileLens.exe"


def open_with_extensions() -> list[str]:
    extensions = {
        ext for ext, (_, mode, _) in TYPE_MAP.items()
        if mode in OPEN_WITH_MODES
    }
    return sorted(extensions)


def open_with_command() -> str:
    """Return the shell command that receives the selected file as %1."""
    if IS_FROZEN:
        return f'"{Path(sys.executable).resolve()}" "%1"'
    return f'"{Path(sys.executable).resolve()}" "{Path(__file__).resolve()}" "%1"'


def _winreg_module():
    if os.name != "nt":
        raise RuntimeError("打开方式注册仅支持 Windows。")
    import winreg  # type: ignore
    return winreg


def _open_with_list_path(ext: str) -> str:
    return (
        "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\FileExts"
        f"\\.{ext}\\OpenWithList"
    )


def _add_open_with_list(winreg, ext: str) -> None:
    path = _open_with_list_path(ext)
    try:
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, path) as key:
            names = []
            index = 0
            while True:
                try:
                    name, value, _ = winreg.EnumValue(key, index)
                except OSError:
                    break
                names.append((name, value))
                index += 1
            if any(name != "MRUList" and value == OPEN_WITH_APP_NAME for name, value in names):
                return
            used = {name for name, _ in names if len(name) == 1}
            letter = next((c for c in "abcdefghijklmnopqrstuvwxyz" if c not in used), None)
            if letter is None:
                return
            winreg.SetValueEx(key, letter, 0, winreg.REG_SZ, OPEN_WITH_APP_NAME)
            try:
                current, _, _ = winreg.QueryValueEx(key, "MRUList")
            except OSError:
                current = ""
            mru = letter + "".join(ch for ch in str(current) if ch != letter)
            winreg.SetValueEx(key, "MRUList", 0, winreg.REG_SZ, mru[:26])
    except OSError:
        pass


def _remove_open_with_list(winreg, ext: str) -> None:
    path = _open_with_list_path(ext)
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path, 0, winreg.KEY_READ | winreg.KEY_WRITE) as key:
            index = 0
            remove = []
            while True:
                try:
                    name, value, _ = winreg.EnumValue(key, index)
                except OSError:
                    break
                if name != "MRUList" and value == OPEN_WITH_APP_NAME:
                    remove.append(name)
                index += 1
            if not remove:
                return
            for name in remove:
                try:
                    winreg.DeleteValue(key, name)
                except OSError:
                    pass
            try:
                current, _, _ = winreg.QueryValueEx(key, "MRUList")
            except OSError:
                current = ""
            mru = "".join(ch for ch in str(current) if ch not in remove)
            if mru:
                winreg.SetValueEx(key, "MRUList", 0, winreg.REG_SZ, mru[:26])
    except OSError:
        pass


def _delete_registry_tree(winreg, root, path: str) -> None:
    try:
        with winreg.OpenKey(root, path, 0, winreg.KEY_READ | winreg.KEY_WRITE) as key:
            while True:
                try:
                    child = winreg.EnumKey(key, 0)
                except OSError:
                    break
                _delete_registry_tree(winreg, root, f"{path}\\{child}")
    except FileNotFoundError:
        return
    except OSError:
        return
    try:
        winreg.DeleteKey(root, path)
    except OSError:
        pass


def register_open_with() -> int:
    """Register FileLens per-user under Applications and the Default Apps model."""
    winreg = _winreg_module()
    exe = Path(sys.executable).resolve() if IS_FROZEN else Path(__file__).resolve()
    command = open_with_command()
    extensions = open_with_extensions()
    icon = f'"{exe}",0'
    app_key = rf"Software\Classes\Applications\{OPEN_WITH_APP_NAME}"

    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, app_key) as key:
        winreg.SetValueEx(key, "FriendlyAppName", 0, winreg.REG_SZ, "FileLens 万览")
        winreg.SetValueEx(key, "ApplicationCompany", 0, winreg.REG_SZ, "FileLens")
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, app_key + r"\DefaultIcon") as key:
        winreg.SetValueEx(key, "", 0, winreg.REG_SZ, icon)
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, app_key + r"\shell\open\command") as key:
        winreg.SetValueEx(key, "", 0, winreg.REG_SZ, command)
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, app_key + r"\SupportedTypes") as key:
        for ext in extensions:
            winreg.SetValueEx(key, f".{ext}", 0, winreg.REG_SZ, "")

    prog_key = rf"Software\Classes\{OPEN_WITH_PROG_ID}"
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, prog_key) as key:
        winreg.SetValueEx(key, "FriendlyTypeName", 0, winreg.REG_SZ, "FileLens 万览")
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, prog_key + r"\DefaultIcon") as key:
        winreg.SetValueEx(key, "", 0, winreg.REG_SZ, icon)
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, prog_key + r"\shell\open\command") as key:
        winreg.SetValueEx(key, "", 0, winreg.REG_SZ, command)

    # OpenWithProgids makes the app visible in Explorer's "Open with" menu
    # without changing the user's current default application.
    for ext in extensions:
        ext_key = rf"Software\Classes\.{ext}\OpenWithProgids"
        try:
            with winreg.CreateKey(winreg.HKEY_CURRENT_USER, ext_key) as key:
                winreg.SetValueEx(key, OPEN_WITH_PROG_ID, 0, winreg.REG_NONE, b"")
        except OSError:
            pass
        _add_open_with_list(winreg, ext)

    cap_key = r"Software\FileLens\Capabilities"
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, cap_key) as key:
        winreg.SetValueEx(key, "ApplicationName", 0, winreg.REG_SZ, "FileLens 万览")
        winreg.SetValueEx(
            key, "ApplicationDescription", 0, winreg.REG_SZ,
            "本地运行的全格式文件预览器，支持 3D 模型、Office、PDF、压缩包等。",
        )
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, cap_key + r"\FileAssociations") as key:
        for ext in extensions:
            winreg.SetValueEx(key, f".{ext}", 0, winreg.REG_SZ, OPEN_WITH_PROG_ID)
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, r"Software\RegisteredApplications") as key:
        winreg.SetValueEx(key, "FileLens", 0, winreg.REG_SZ, cap_key)

    try:
        import ctypes
        ctypes.windll.shell32.SHChangeNotify(0x08000000, 0, None, None)
    except Exception:
        pass

    print(f"已注册 FileLens 到 Windows 打开方式，共 {len(extensions)} 种扩展名。")
    print(f"程序：{exe}")
    print("现在可以右键文件 → 打开方式 → FileLens 万览。不会修改现有默认应用。")
    return 0


def unregister_open_with() -> int:
    winreg = _winreg_module()
    _delete_registry_tree(winreg, winreg.HKEY_CURRENT_USER, rf"Software\Classes\Applications\{OPEN_WITH_APP_NAME}")
    _delete_registry_tree(winreg, winreg.HKEY_CURRENT_USER, rf"Software\Classes\{OPEN_WITH_PROG_ID}")
    for ext in open_with_extensions():
        try:
            with winreg.OpenKey(
                winreg.HKEY_CURRENT_USER,
                rf"Software\Classes\.{ext}\OpenWithProgids",
                0,
                winreg.KEY_SET_VALUE,
            ) as key:
                winreg.DeleteValue(key, OPEN_WITH_PROG_ID)
        except OSError:
            pass
        _remove_open_with_list(winreg, ext)
    _delete_registry_tree(winreg, winreg.HKEY_CURRENT_USER, r"Software\FileLens")
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\RegisteredApplications", 0, winreg.KEY_SET_VALUE) as key:
            winreg.DeleteValue(key, "FileLens")
    except OSError:
        pass
    try:
        import ctypes
        ctypes.windll.shell32.SHChangeNotify(0x08000000, 0, None, None)
    except Exception:
        pass
    print("已从 Windows 打开方式中移除 FileLens。")
    return 0


def _redirect_frozen_output() -> None:
    """Windowed builds have no console; keep startup diagnostics in a log file."""
    if not IS_FROZEN:
        return
    try:
        CACHE_DIR.mkdir(parents=True, exist_ok=True)
        log = open(CACHE_DIR / "filelens.log", "a", encoding="utf-8", buffering=1)
        sys.stdout = log
        sys.stderr = log
    except Exception:
        pass


def _show_error(message: str) -> None:
    if os.name == "nt":
        try:
            import ctypes
            ctypes.windll.user32.MessageBoxW(None, message, "FileLens 万览", 0x10)
            return
        except Exception:
            pass
    print(message)


def run_control_window(httpd, url: str, opened_path: Optional[str] = None, auto_open: bool = True) -> None:
    """Small native control window used by the windowed standalone build."""
    import tkinter as tk

    bg = "#0e120d"
    fg = "#eef1e7"
    muted = "#8d9887"
    accent = "#d7ff63"
    blue = "#8bd3ff"
    root = tk.Tk()
    root.title("FileLens 万览")
    root.geometry("430x252")
    root.resizable(False, False)
    root.configure(bg=bg)
    try:
        icon = BUNDLE_DIR / "assets" / "filelens.ico"
        if icon.exists():
            root.iconbitmap(default=str(icon))
    except Exception:
        pass

    tk.Label(root, text="◈  FileLens 万览", bg=bg, fg=accent,
             font=("Microsoft YaHei UI", 18, "bold")).pack(anchor="w", padx=22, pady=(18, 0))
    tk.Label(root, text="本地预览服务已启动", bg=bg, fg=fg,
             font=("Microsoft YaHei UI", 11)).pack(anchor="w", padx=23, pady=(3, 0))

    url_label = tk.Label(root, text=url, bg=bg, fg=blue, cursor="hand2",
                         font=("Consolas", 10, "underline"))
    url_label.pack(anchor="w", padx=23, pady=(9, 0))

    if opened_path:
        name = Path(opened_path).name
        if len(name) > 46:
            name = name[:43] + "…"
        tk.Label(root, text=f"已打开：{name}", bg=bg, fg=muted,
                 font=("Microsoft YaHei UI", 9)).pack(anchor="w", padx=23, pady=(4, 0))
    else:
        tk.Label(root, text="把文件拖进浏览器页面即可预览", bg=bg, fg=muted,
                 font=("Microsoft YaHei UI", 9)).pack(anchor="w", padx=23, pady=(4, 0))

    frame = tk.Frame(root, bg=bg)
    frame.pack(anchor="w", padx=20, pady=(16, 0))

    stopping = False

    def open_browser():
        # ShellExecute / webbrowser.open can block for several seconds while
        # the default browser starts. Never run it on Tk's UI thread.
        def _open():
            try:
                webbrowser.open(url)
            except Exception:
                pass

        threading.Thread(target=_open, daemon=True).start()

    def stop():
        nonlocal stopping
        if stopping:
            return
        stopping = True
        try:
            httpd.shutdown()
        except Exception:
            pass
        try:
            httpd.server_close()
        except Exception:
            pass
        try:
            root.destroy()
        except Exception:
            pass

    tk.Button(frame, text="打开浏览器", command=open_browser, bg=accent, fg="#182101",
              activebackground="#ecffa4", activeforeground="#182101", relief="flat",
              bd=0, padx=16, pady=7, font=("Microsoft YaHei UI", 10, "bold"),
              cursor="hand2").pack(side="left")
    tk.Button(frame, text="退出 FileLens", command=stop, bg="#222a1f", fg=fg,
              activebackground="#303a2b", activeforeground=fg, relief="flat",
              bd=0, padx=14, pady=7, font=("Microsoft YaHei UI", 10),
              cursor="hand2").pack(side="left", padx=(8, 0))

    tk.Label(root, text="关闭此窗口即停止本地服务", bg=bg, fg="#5f6b5a",
             font=("Microsoft YaHei UI", 8)).pack(anchor="w", padx=23, pady=(13, 0))

    url_label.bind("<Button-1>", lambda _event: open_browser())
    root.protocol("WM_DELETE_WINDOW", stop)
    threading.Thread(target=httpd.serve_forever, kwargs={"poll_interval": 0.25}, daemon=True).start()
    if auto_open:
        root.after(700, open_browser)
    root.mainloop()


def main() -> None:
    global TOKEN, PORT, SERVER_ARGS
    _redirect_frozen_output()
    if os.environ.get("FILELENS_DIAGNOSE"):
        print("bundle:", BUNDLE_DIR)
        print("app:", APP_DIR)
        print("engines:", {"pdf": PYPDF_OK, "font": FONTTOOLS_OK})
        print("errors:", ENGINE_ERRORS)
        raise SystemExit(0)
    parser = argparse.ArgumentParser(description="FileLens 万览 · 本地文件预览器")
    parser.add_argument("--port", type=int, default=8765, help="监听端口（默认 8765，自动顺延）")
    parser.add_argument("--no-browser", action="store_true", help="启动后不打开浏览器")
    parser.add_argument("--path", default=None, help="启动后直接打开的文件或文件夹")
    parser.add_argument("--register", action="store_true", help="注册到 Windows 右键“打开方式”")
    parser.add_argument("--unregister", action="store_true", help="从 Windows 右键“打开方式”移除")
    parser.add_argument("--headless", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument("--port-file", default=None, help=argparse.SUPPRESS)
    parser.add_argument("target", nargs="?", default=None, help="Windows 打开方式传入的文件或文件夹")
    parser.add_argument("--token", default=None, help=argparse.SUPPRESS)
    args = parser.parse_args()
    SERVER_ARGS = args
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
        sys.stderr.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
    except Exception:
        pass
    if args.unregister:
        try:
            raise SystemExit(unregister_open_with())
        except PermissionError:
            print("权限不足：请双击“移除打开方式.cmd”，它会用当前用户的正常权限写入注册表。")
            raise SystemExit(1)
    if args.register:
        try:
            raise SystemExit(register_open_with())
        except PermissionError:
            print("权限不足：请双击“注册打开方式.cmd”，它会用当前用户的正常权限写入注册表。")
            raise SystemExit(1)
    if args.path is None and args.target:
        args.path = args.target
    prepare_dirs()
    TOKEN = args.token or secrets.token_urlsafe(24)
    PORT = choose_port(args.port)
    try:
        httpd = FileLensServer(("127.0.0.1", PORT), FileLensHandler)
    except OSError as exc:
        _show_error(f"无法启动本地服务：{exc}")
        raise SystemExit(1)
    if args.port_file:
        try:
            Path(args.port_file).write_text(str(PORT), encoding="utf-8")
        except Exception:
            pass
    url = f"http://127.0.0.1:{PORT}/"
    bar = "─" * 58
    print()
    print(f"  ◈  {APP_NAME} 万览  v{VERSION}")
    print(f"  {bar}")
    print("  本地文件预览器 · 所有内容只在本机流转")
    print(f"  打开地址   {url}")
    print(f"  工作目录   {APP_DIR}")
    print(f"  引擎状态   Pillow {'✓' if PIL_OK else '×'}   HEIC {'✓' if HEIF_OK else '×'}   "
          f"PDF {'✓' if PYPDF_OK else '×'}   Media {'✓' if MUTAGEN_OK else '×'}   Font {'✓' if FONTTOOLS_OK else '×'}")
    print(f"  {bar}")
    print("  按 Ctrl+C 停止服务。")
    print()
    if IS_FROZEN and not args.headless:
        try:
            run_control_window(httpd, url, args.path, auto_open=not args.no_browser)
        except Exception as exc:
            _show_error(f"无法创建 FileLens 控制窗口：{exc}")
            try:
                httpd.server_close()
            except Exception:
                pass
            raise SystemExit(1)
        return
    if not args.headless and not args.no_browser:
        threading.Timer(0.7, lambda: webbrowser.open(url)).start()
    try:
        httpd.serve_forever(poll_interval=0.25)
    except KeyboardInterrupt:
        print("\n  正在停止 FileLens …")
    finally:
        httpd.shutdown()
        httpd.server_close()


if __name__ == "__main__":
    main()
