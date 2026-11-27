"""Exercise the shipping executable on a private Windows desktop and clipboard."""

# Portions adapted from ToolFolio, copyright (c) 2026 ToolFolio contributors (MIT).

import argparse
import ctypes
from ctypes import wintypes
import os
from pathlib import Path
import shutil
import subprocess
import struct
import sys
import tempfile
import time
import uuid
import xml.etree.ElementTree as ET


TESTS = Path(__file__).resolve().parent
PROJECT = TESTS.parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(PROJECT))
import build


class StartupInfo(ctypes.Structure):
    _fields_ = [
        ("cb", wintypes.DWORD), ("reserved", wintypes.LPWSTR),
        ("desktop", wintypes.LPWSTR), ("title", wintypes.LPWSTR),
        *[(name, wintypes.DWORD) for name in ("x", "y", "width", "height", "cols", "rows", "fill", "flags")],
        ("show", wintypes.WORD), ("reserved_size", wintypes.WORD),
        ("reserved_data", ctypes.c_void_p), ("stdin", wintypes.HANDLE),
        ("stdout", wintypes.HANDLE), ("stderr", wintypes.HANDLE),
    ]


class ProcessInfo(ctypes.Structure):
    _fields_ = [("handle", wintypes.HANDLE), ("thread", wintypes.HANDLE),
                ("pid", wintypes.DWORD), ("tid", wintypes.DWORD)]


def function(library, name, result, *arguments):
    fn = getattr(library, name)
    fn.restype, fn.argtypes = result, arguments
    return fn


def checked(result):
    if not result:
        raise ctypes.WinError(ctypes.get_last_error())
    return result


def verify_release(executable):
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    handle, word, ptr = wintypes.HANDLE, wintypes.DWORD, ctypes.c_void_p
    load = function(kernel, "LoadLibraryExW", handle, wintypes.LPCWSTR, handle, word)
    free = function(kernel, "FreeLibrary", wintypes.BOOL, handle)
    find = function(kernel, "FindResourceW", handle, handle, ptr, ptr)
    size = function(kernel, "SizeofResource", word, handle, handle)
    resource = function(kernel, "LoadResource", handle, handle, handle)
    lock = function(kernel, "LockResource", ptr, handle)
    module = checked(load(str(executable), None, 2))

    def read(kind, identifier):
        item = checked(find(module, identifier, kind))
        address = checked(lock(checked(resource(module, item))))
        return ctypes.string_at(address, checked(size(module, item)))

    try:
        manifest = ET.fromstring(read(24, 1).rstrip(b"\0"))
        if (manifest.find(".//{*}requestedExecutionLevel").get("level") != "asInvoker" or
                manifest.find(".//{*}supportedOS").get("Id") != "{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" or
                manifest.find(".//{*}dpiAwareness").text.split(",")[0] != "PerMonitorV2" or
                manifest.find(".//{*}longPathAware").text != "true"):
            raise ValueError("Incomplete embedded application manifest.")
        group = read(14, 32512)
        entries = list(struct.iter_unpack("<4BHHIH", group[6:]))
        sizes = []
        for width, height, _, _, _, _, length, identifier in entries:
            image = read(3, identifier)
            expected = (width or 256, height or 256)
            if (len(image) != length or image[:8] != b"\x89PNG\r\n\x1a\n" or
                    struct.unpack(">II", image[16:24]) != expected):
                raise ValueError("Invalid embedded icon image.")
            sizes.append(expected)
        if sizes != [(n, n) for n in build.ICON_SIZES]:
            raise ValueError("Missing embedded icon size.")
        print("PASS  shipping manifest and all six embedded icon dimensions", flush=True)
    finally:
        free(module)


def run_private(executable, sandbox, shipped, environment, token):
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    handle, word, boolean = wintypes.HANDLE, wintypes.DWORD, wintypes.BOOL
    string, pointer = wintypes.LPCWSTR, ctypes.c_void_p
    current = function(user32, "GetProcessWindowStation", handle)
    create_station = function(user32, "CreateWindowStationW", handle, string, word, word, pointer)
    set_station = function(user32, "SetProcessWindowStation", boolean, handle)
    create_desktop = function(user32, "CreateDesktopW", handle, string, pointer, pointer, word, word, pointer)
    close_station = function(user32, "CloseWindowStation", boolean, handle)
    close_desktop = function(user32, "CloseDesktop", boolean, handle)
    get_info = function(user32, "GetUserObjectInformationW", boolean, handle, ctypes.c_int, pointer, word, pointer)
    create = function(kernel, "CreateProcessW", boolean, string, wintypes.LPWSTR, pointer, pointer,
                      boolean, word, pointer, string, ctypes.POINTER(StartupInfo), ctypes.POINTER(ProcessInfo))
    wait = function(kernel, "WaitForSingleObject", word, handle, word)
    terminate = function(kernel, "TerminateProcess", boolean, handle, wintypes.UINT)
    exit_code = function(kernel, "GetExitCodeProcess", boolean, handle, ctypes.POINTER(word))
    close = function(kernel, "CloseHandle", boolean, handle)

    original = checked(current())
    station_name = "RightLoomQA" + token
    try:
        station = checked(create_station(station_name, 0, 0x02000000, None))
    except PermissionError as error:
        raise SystemExit(f"BLOCKED  CreateWindowStationW: {error}. "
                         "Private clipboard and window checks require a Windows desktop session.") from None
    desktop = None
    try:
        label = ctypes.create_unicode_buffer(256)
        checked(get_info(station, 2, label, ctypes.sizeof(label), None))
        if label.value.casefold() != station_name.casefold():
            raise RuntimeError("The test station must be private to this run.")
        checked(set_station(station))
        desktop_name = "Checks" + token
        desktop = checked(create_desktop(desktop_name, None, None, 0, 0x02000000, None))
        environment["RIGHTLOOM_TEST_DESKTOP"] = label.value + "\\" + desktop_name
        block = ctypes.create_unicode_buffer("\0".join(k + "=" + v for k, v in sorted(environment.items())) + "\0\0")

        def launch(program, arguments):
            startup, process = StartupInfo(), ProcessInfo()
            startup.cb = ctypes.sizeof(startup)
            startup.desktop = label.value + "\\" + desktop_name
            command = ctypes.create_unicode_buffer(subprocess.list2cmdline([str(program), *map(str, arguments)]))
            checked(create(str(program), command, None, None, False, 0x08000400, block,
                           str(sandbox), ctypes.byref(startup), ctypes.byref(process)))
            close(process.thread)
            return process

        process = launch(executable, [sandbox, "runner"])
        try:
            if wait(process.handle, 180000) != 0:
                checked(terminate(process.handle, 124))
                wait(process.handle, 5000)
                raise TimeoutError("WPF acceptance checks exceeded three minutes")
            status = word()
            checked(exit_code(process.handle, ctypes.byref(status)))
            checks_exit = status.value
        finally:
            close(process.handle)
        smoke = launch(shipped, [])
        callback = ctypes.WINFUNCTYPE(boolean, wintypes.HWND, wintypes.LPARAM)
        enumerate_windows = function(user32, "EnumDesktopWindows", boolean, handle, callback, wintypes.LPARAM)
        window_pid = function(user32, "GetWindowThreadProcessId", word, wintypes.HWND, ctypes.POINTER(word))
        title = function(user32, "GetWindowTextW", ctypes.c_int, wintypes.HWND, wintypes.LPWSTR, ctypes.c_int)
        send = function(user32, "PostMessageW", boolean, wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
        found = []

        @callback
        def find_main(hwnd, _):
            pid = word()
            window_pid(hwnd, ctypes.byref(pid))
            if pid.value == smoke.pid:
                text = ctypes.create_unicode_buffer(150)
                title(hwnd, text, len(text))
                if text.value == "右枢 · RightLoom":
                    found.append(hwnd)
            return True

        try:
            deadline = time.monotonic() + 15
            while not found and time.monotonic() < deadline and wait(smoke.handle, 75) == 258:
                enumerate_windows(desktop, find_main, 0)
            if not found:
                raise RuntimeError("The shipping executable did not open its main window on the private desktop.")
            again = launch(shipped, [])
            try:
                status = word()
                if wait(again.handle, 5000) != 0 or not exit_code(again.handle, ctypes.byref(status)) or status.value:
                    raise RuntimeError("The second launch did not hand off to the existing window.")
                if wait(smoke.handle, 0) != 258:
                    raise RuntimeError("The original window exited during reactivation.")
            finally:
                if wait(again.handle, 0) == 258:
                    terminate(again.handle, 124)
                    wait(again.handle, 5000)
                close(again.handle)
            checked(send(found[0], 0x0010, 0, 0))
            status = word()
            if wait(smoke.handle, 5000) != 0 or not exit_code(smoke.handle, ctypes.byref(status)) or status.value:
                raise RuntimeError("The shipping executable did not close normally.")
            print("PASS  production EXE opens, accepts a second launch and closes on the isolated desktop", flush=True)
        finally:
            if wait(smoke.handle, 0) == 258:
                terminate(smoke.handle, 124)
                wait(smoke.handle, 5000)
            close(smoke.handle)
        return checks_exit
    finally:
        set_station(original)
        if desktop:
            close_desktop(desktop)
        close_station(station)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--built", action="store_true", help="use the existing release executable")
    parser.add_argument("--headless", action="store_true", help="run release, registry, offscreen UI and headless runner checks")
    parser.add_argument("--preview-dir", type=Path, help="retain the six offscreen workbench renders")
    parser.add_argument("--visual-review", action="store_true", help="render and validate the seven shipping preview pages")
    options = parser.parse_args()
    released = build.BUILD / "RightLoom.exe" if options.built else build.compile_app()
    verify_release(released)
    with tempfile.TemporaryDirectory(prefix="rightloom-checks-") as directory:
        sandbox = Path(directory)
        shutil.copyfile(released, sandbox / released.name)
        build.compile_exe(sandbox / "Fixture Vendor.dll", [TESTS / "fixtures/Vendor.cs"], None)
        harness = build.compile_exe(sandbox / "RightLoomChecks.exe", sorted(TESTS.glob("*.cs")),
                                    "RightLoom.Tests.TestHarness", references=[released])
        token = uuid.uuid4().hex
        environment = dict(os.environ, RIGHTLOOM_TEST_ID=token, RIGHTLOOM_TEST_EXE=str(released),
                           RIGHTLOOM_DATA_DIR=str(sandbox / "Data"))
        for key, name in (("LOCALAPPDATA", "Local"), ("APPDATA", "Roaming"),
                          ("USERPROFILE", "Profile"), ("TEMP", "Temp"), ("TMP", "Temp")):
            path = sandbox / name
            path.mkdir(exist_ok=True)
            environment[key] = str(path)
        try:
            if options.visual_review:
                output = sandbox / "visual"
                subprocess.run([str(released), "--preview", str(output)], env=environment, cwd=sandbox, timeout=90, check=True)
                subprocess.run([str(harness), str(sandbox), "visual", str(output)], env=environment, cwd=sandbox,
                               timeout=30, check=True)
                destination = options.preview_dir or (build.BUILD / "visual-review")
                destination.mkdir(parents=True, exist_ok=True)
                for image in output.glob("*.png"):
                    shutil.copyfile(image, destination / image.name)
                print(f"PASS  seven verified shipping previews in {destination}", flush=True)
                return
            subprocess.run([str(harness), str(sandbox), "guard-profile"], env=environment, cwd=sandbox, timeout=90, check=True)
            transactions = subprocess.run([str(harness), str(sandbox), "transactions"], env=environment, cwd=sandbox,
                                          timeout=90)
            # The process has released RegLoadAppKey. The next suite gets a fresh private hive.
            (sandbox / "registry.hiv").unlink(missing_ok=True)
            headless = subprocess.run([str(harness), str(sandbox), "headless"], env=environment, cwd=sandbox,
                                      timeout=90)
            subprocess.run([str(harness), str(sandbox), "probes"], env=environment, cwd=sandbox,
                           timeout=60, check=True)
            menus = subprocess.run([str(harness), str(sandbox), "menus"], env=environment, cwd=sandbox,
                                   timeout=90)
            subprocess.run([str(harness), str(sandbox), "live-engine"], env=environment, cwd=sandbox,
                           timeout=90, check=True)
            if transactions.returncode or headless.returncode or menus.returncode:
                raise SystemExit(f"Acceptance failed (transactions={transactions.returncode}, "
                                 f"headless={headless.returncode}, menus={menus.returncode}).")
            if options.preview_dir:
                options.preview_dir.mkdir(parents=True, exist_ok=True)
                for view in ("workbench", "hotkeys", "actions"):
                    for theme in ("light", "dark"):
                        image = sandbox / f"{view}-{theme}.png"
                        if struct.unpack(">II", image.read_bytes()[16:24]) != (1160, 720):
                            raise ValueError(f"Invalid preview size: {image.name}")
                        shutil.copyfile(image, options.preview_dir / image.name)
            result = 0 if options.headless else run_private(harness, sandbox, released, environment, token)
            if result:
                raise SystemExit(f"Private runner acceptance failed ({result:#x}).")
        finally:
            log = sandbox / "checks.log"
            if log.is_file():
                print(log.read_text(encoding="utf-8-sig"), end="", flush=True)


if __name__ == "__main__":
    main()
