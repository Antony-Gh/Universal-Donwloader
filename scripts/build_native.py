#!/usr/bin/env python3
"""
Cross-platform builder for the optional C++17 native acceleration shared library (`ud_native`).

Outputs the shared library to:
  - `dist/` (copied alongside C# / PyInstaller builds)
  - `universal_downloader/_native/` (picked up by Python & PyInstaller)
"""

from __future__ import annotations

import argparse
import os
import platform
import shutil
import subprocess
import sys
from pathlib import Path

ROOT_DIR = Path(__file__).resolve().parent.parent
NATIVE_DIR = ROOT_DIR / "native"
CPP_SRC = NATIVE_DIR / "ud_native.cpp"


def expected_library_name(target_os: str | None = None) -> str:
    os_name = (target_os or platform.system()).lower()
    if os_name.startswith("win"):
        return "ud_native.dll"
    if os_name in {"darwin", "macos"}:
        return "libud_native.dylib"
    return "libud_native.so"


def build_with_compiler(out_file: Path, arch: str | None = None) -> bool:
    sys_name = platform.system().lower()
    out_file.parent.mkdir(parents=True, exist_ok=True)

    if sys_name.startswith("win"):
        # Prefer MSVC cl if available in an active Developer Command Prompt; otherwise MinGW g++/clang++
        if shutil.which("cl"):
            cmd = [
                "cl",
                "/nologo",
                "/O2",
                "/std:c++17",
                "/LD",
                "/DUD_NATIVE_EXPORTS",
                str(CPP_SRC),
                f"/Fe:{out_file}",
            ]
            subprocess.run(cmd, check=True, cwd=str(NATIVE_DIR))
            return out_file.is_file()

        cxx = shutil.which("g++") or shutil.which("clang++")
        if not cxx:
            for probe in (
                r"C:\mingw64\bin\g++.exe",
                r"C:\msys64\mingw64\bin\g++.exe",
                r"C:\msys64\ucrt64\bin\g++.exe",
                r"C:\ProgramData\mingw64\mingw64\bin\g++.exe",
            ):
                if os.path.isfile(probe):
                    cxx = probe
                    break
        if not cxx:
            return False
        cmd = [
            cxx,
            "-O3",
            "-std=c++17",
            "-shared",
            "-DUD_NATIVE_EXPORTS",
            "-Wall",
            "-Wextra",
            "-static-libgcc",
            "-static-libstdc++",
            str(CPP_SRC),
            "-o",
            str(out_file),
        ]
        subprocess.run(cmd, check=True, cwd=str(NATIVE_DIR))
        return out_file.is_file()

    if sys_name == "darwin":
        cxx = shutil.which("clang++") or shutil.which("g++")
        if not cxx:
            return False
        cmd = [
            cxx,
            "-O3",
            "-std=c++17",
            "-fPIC",
            "-dynamiclib",
            "-fvisibility=hidden",
            "-DUD_NATIVE_EXPORTS",
            str(CPP_SRC),
            "-o",
            str(out_file),
        ]
        if arch in {"arm64", "x86_64"}:
            cmd[1:1] = ["-arch", arch]
        subprocess.run(cmd, check=True, cwd=str(NATIVE_DIR))
        return out_file.is_file()

    # Linux / POSIX
    cxx = shutil.which("g++") or shutil.which("clang++")
    if not cxx:
        return False
    cmd = [
        cxx,
        "-O3",
        "-std=c++17",
        "-fPIC",
        "-shared",
        "-fvisibility=hidden",
        "-DUD_NATIVE_EXPORTS",
        str(CPP_SRC),
        "-o",
        str(out_file),
    ]
    subprocess.run(cmd, check=True, cwd=str(NATIVE_DIR))
    return out_file.is_file()


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Build C++17 ud_native acceleration library.")
    parser.add_argument("--arch", choices=["arm64", "x86_64"], default=None, help="Optional macOS target architecture.")
    parser.add_argument(
        "--out-dir",
        action="append",
        default=[],
        help="Additional output directory to copy the compiled shared library into.",
    )
    args = parser.parse_args(argv)

    lib_name = expected_library_name()
    build_dir = NATIVE_DIR / "build"
    built_path = build_dir / lib_name

    if not build_with_compiler(built_path, arch=args.arch):
        print(f"ERROR: No suitable C++17 compiler found on {platform.system()}", file=sys.stderr)
        return 1

    targets = [
        ROOT_DIR / "dist",
        ROOT_DIR / "universal_downloader" / "_native",
    ]
    for extra in args.out_dir:
        targets.append(Path(extra))

    for target_dir in targets:
        target_dir.mkdir(parents=True, exist_ok=True)
        dest = target_dir / lib_name
        shutil.copy2(built_path, dest)
        print(f"[ud_native] Staged -> {dest} ({dest.stat().st_size:,} bytes)")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
