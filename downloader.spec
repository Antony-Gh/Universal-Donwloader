# -*- mode: python ; coding: utf-8 -*-
"""
PyInstaller specification file for Universal Media Downloader.
Compiles downloader.py and the universal_downloader package into a
standalone, single-file Windows executable (downloader.exe).
"""

import os
import sys
from PyInstaller.utils.hooks import collect_all, collect_submodules, collect_data_files

block_cipher = None

# Collect curl_cffi (TLS impersonation) and yt_dlp_ejs (YouTube EJS challenge solver JS scripts)
extra_binaries = []
extra_datas = []
extra_hidden = []
_native_dir = os.path.join("universal_downloader", "_native")
if os.path.isdir(_native_dir):
    for _fname in os.listdir(_native_dir):
        if _fname.endswith((".dll", ".so", ".dylib")):
            extra_binaries.append((os.path.join(_native_dir, _fname), os.path.join("universal_downloader", "_native")))
for _pkg in ("curl_cffi", "yt_dlp_ejs", "yt_dlp_plugins"):
    try:
        _c_datas, _c_bins, _c_hidden = collect_all(_pkg)
        extra_datas.extend(_c_datas)
        extra_binaries.extend(_c_bins)
        extra_hidden.extend(_c_hidden)
    except Exception:
        pass

# Collect all submodules from yt_dlp and universal_downloader
hidden_imports = [
    "sqlite3",
    "ctypes",
    "urllib",
    "mutagen",
    "certifi",
] + collect_submodules("universal_downloader") + collect_submodules("yt_dlp") + extra_hidden

datas = [
    ("app_config.json", "."),
] + collect_data_files("certifi") + extra_datas

# Exclude heavy optional ML/dev/GUI/test packages and unused image codec plugins
heavy_excludes = [
    "tkinter",
    "matplotlib",
    "numpy",
    "pandas",
    "scipy",
    "onnxruntime",
    "torch",
    "cv2",
    "playwright",
    "PySide6",
    "PyQt5",
    "PyQt6",
    "shiboken6",
    "PIL._avif",
    "pytest",
    "_pytest",
    "pluggy",
    "pytestqt",
    "pygments",
    "setuptools",
    "pkg_resources",
    "wheel",
    "pip",
    "PyInstaller",
    "trio",
    "sniffio",
    "anyio",
    "_pyrepl",
    "unittest",
    "pydoc",
    "doctest",
    "lib2to3",
]

a = Analysis(
    ["downloader.py"],
    pathex=["."],
    binaries=extra_binaries,
    datas=datas,
    hiddenimports=hidden_imports,
    hookspath=[],
    hooksconfig={},
    runtime_hooks=[],
    excludes=heavy_excludes,
    win_no_prefer_redirects=False,
    win_private_assemblies=False,
    cipher=block_cipher,
    noarchive=False,
)

pyz = PYZ(a.pure, a.zipped_data, cipher=block_cipher)

exe = EXE(
    pyz,
    a.scripts,
    a.binaries,
    a.zipfiles,
    a.datas,
    [],
    name="downloader",
    debug=False,
    bootloader_ignore_signals=False,
    strip=sys.platform.startswith("linux"),
    upx=False,
    upx_exclude=[],
    runtime_tmpdir=None,
    console=True,  # Console mode is required for IPC stdout / stderr JSON streaming
    disable_windowed_traceback=False,
    target_arch=None,
    codesign_identity=None,
    entitlements_file=None,
    icon="assets/icon.ico",
)
