# -*- mode: python ; coding: utf-8 -*-
# Build with:
#   pyinstaller FileLens.spec --noconfirm --clean
from pathlib import Path

block_cipher = None
ROOT = Path(SPECPATH)
datas = [
    (str(ROOT / "web"), "web"),
    (str(ROOT / "vendor" / "python"), "vendor/python"),
    (str(ROOT / "assets"), "assets"),
]

a = Analysis(
    [str(ROOT / "server.py")],
    pathex=[],
    binaries=[],
    datas=datas,
    hiddenimports=[
        "uuid", "timeit",
        "xml", "xml.etree", "xml.etree.ElementTree",
        "xml.dom", "xml.dom.minidom", "xml.parsers", "xml.parsers.expat",
        "xml.sax", "xml.sax.saxutils",
    ],
    hookspath=[],
    hooksconfig={},
    runtime_hooks=[],
    excludes=["test", "unittest", "pydoc_data"],
    noarchive=False,
    optimize=0,
)
pyz = PYZ(a.pure, a.zipped_data, cipher=block_cipher)

exe = EXE(
    pyz,
    a.scripts,
    [],
    exclude_binaries=True,
    name="FileLensServer",
    debug=False,
    bootloader_ignore_signals=False,
    strip=False,
    upx=False,
    console=False,
    disable_windowed_traceback=False,
    argv_emulation=False,
    target_arch=None,
    codesign_identity=None,
    entitlements_file=None,
    icon=str(ROOT / "assets" / "filelens.ico"),
    version=str(ROOT / "assets" / "version_info.txt"),
)

coll = COLLECT(
    exe,
    a.binaries,
    a.datas,
    strip=False,
    upx=False,
    upx_exclude=[],
    name="FileLensServer",
)

