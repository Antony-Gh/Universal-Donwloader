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
TEST_SRC = NATIVE_DIR / "ud_native_tests.cpp"


def expected_library_name(target_os: str | None = None) -> str:
    os_name = (target_os or platform.system()).lower()
    if os_name.startswith("win"):
        return "ud_native.dll"
    if os_name in {"darwin", "macos"}:
        return "libud_native.dylib"
    return "libud_native.so"


def _find_compiler() -> tuple[str | None, bool]:
    sys_name = platform.system().lower()
    if sys_name.startswith("win"):
        if shutil.which("cl"):
            return "cl", True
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
        return cxx, False
    if sys_name == "darwin":
        return (shutil.which("clang++") or shutil.which("g++")), False
    return (shutil.which("g++") or shutil.which("clang++")), False


def build_with_compiler(out_file: Path, arch: str | None = None) -> bool:
    sys_name = platform.system().lower()
    out_file.parent.mkdir(parents=True, exist_ok=True)
    cxx, is_msvc = _find_compiler()
    if not cxx:
        return False

    if sys_name.startswith("win"):
        if is_msvc:
            cmd = [
                cxx,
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
        if arch == "universal":
            arm_slice = out_file.parent / f"{out_file.stem}.arm64{out_file.suffix}"
            x64_slice = out_file.parent / f"{out_file.stem}.x86_64{out_file.suffix}"
            build_with_compiler(arm_slice, arch="arm64")
            build_with_compiler(x64_slice, arch="x86_64")
            subprocess.run(
                ["lipo", "-create", str(arm_slice), str(x64_slice), "-output", str(out_file)],
                check=True,
                cwd=str(NATIVE_DIR),
            )
            return out_file.is_file()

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


def run_native_tests(build_dir: Path, built_lib: Path) -> None:
    if not TEST_SRC.is_file():
        raise FileNotFoundError(f"Missing C++ test source: {TEST_SRC}")

    cxx, is_msvc = _find_compiler()
    if not cxx:
        raise RuntimeError("No C++17 compiler available to run ud_native_tests.")

    exe_name = "ud_native_tests.exe" if platform.system().lower().startswith("win") else "ud_native_tests"
    test_exe = build_dir / exe_name

    if is_msvc:
        import_lib = built_lib.with_suffix(".lib")
        cmd = [
            cxx,
            "/nologo",
            "/O2",
            "/std:c++17",
            str(TEST_SRC),
            str(import_lib),
            f"/Fe:{test_exe}",
        ]
    else:
        cmd = [
            cxx,
            "-O2",
            "-std=c++17",
            "-Wall",
            "-Wextra",
            str(TEST_SRC),
            str(built_lib),
            "-o",
            str(test_exe),
        ]
        if platform.system().lower().startswith("win"):
            cmd.extend(["-static-libgcc", "-static-libstdc++"])
        elif platform.system().lower() == "linux":
            cmd.append(f"-Wl,-rpath,{build_dir}")

    subprocess.run(cmd, check=True, cwd=str(NATIVE_DIR))
    env = os.environ.copy()
    if platform.system().lower().startswith("win"):
        env["PATH"] = f"{build_dir}{os.pathsep}{env.get('PATH', '')}"
    subprocess.run([str(test_exe)], check=True, env=env)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Build C++17 ud_native acceleration library.")
    parser.add_argument(
        "--arch",
        choices=["arm64", "x86_64", "universal"],
        default=None,
        help="Optional macOS target architecture (universal creates a fat arm64+x86_64 dylib via lipo).",
    )
    parser.add_argument(
        "--out-dir",
        action="append",
        default=[],
        help="Additional output directory to copy the compiled shared library into.",
    )
    parser.add_argument(
        "--test",
        action="store_true",
        help="Compile and run standalone C++17 ud_native_tests after building.",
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

    if args.test:
        run_native_tests(build_dir, built_path)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
