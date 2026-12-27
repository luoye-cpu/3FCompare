#!/usr/bin/env python3
"""Click the GainMap child control of a running FFF.Player without taking over the mouse."""
import ctypes
import sys
from ctypes import wintypes

user32 = ctypes.windll.user32
BM_CLICK = 0x00F5
WM_MOUSEMOVE = 0x0200
WM_LBUTTONDOWN = 0x0201
WM_LBUTTONUP = 0x0202
MK_LBUTTON = 0x0001
PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
EnumChildProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)


def proc_exe_name(pid):
    k32 = ctypes.windll.kernel32
    h = k32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
    if not h:
        return ""
    try:
        buf = ctypes.create_unicode_buffer(1024)
        size = wintypes.DWORD(len(buf))
        if k32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)):
            return __import__("os").path.basename(buf.value)
        return ""
    finally:
        k32.CloseHandle(h)


def find_by_proc(name):
    hit = []

    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(hwnd, _):
        if not user32.IsWindowVisible(hwnd) or user32.GetWindowTextLengthW(hwnd) <= 0:
            return True
        pid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        if proc_exe_name(pid.value).lower() == name.lower():
            r = wintypes.RECT()
            user32.GetClientRect(hwnd, ctypes.byref(r))
            hit.append((r.right * r.bottom, hwnd))
        return True

    user32.EnumWindows(cb, 0)
    return max(hit)[1] if hit else None


def find_child(hwnd, text):
    out = []

    def cb(h, _):
        n = user32.GetWindowTextLengthW(h)
        if n > 0:
            buf = ctypes.create_unicode_buffer(n + 1)
            user32.GetWindowTextW(h, buf, n + 1)
            if text.lower() in buf.value.lower():
                out.append((h, buf.value))
        return True

    user32.EnumChildWindows(hwnd, EnumChildProc(cb), 0)
    return out


def main():
    proc = sys.argv[1] if len(sys.argv) > 1 else "FFF.Player.exe"
    text = sys.argv[2] if len(sys.argv) > 2 else "GainMap"
    hwnd = find_by_proc(proc)
    if not hwnd:
        print("NOWINDOW", proc)
        return 1
    kids = find_child(hwnd, text)
    print("WINDOW", hwnd, "MATCH", kids)
    if not kids:
        return 2
    for h, label in kids:
        r = wintypes.RECT()
        user32.GetClientRect(h, ctypes.byref(r))
        cx, cy = (r.right - r.left) // 2, (r.bottom - r.top) // 2
        lp = (cy << 16) | (cx & 0xFFFF)
        user32.SendMessageW(h, WM_MOUSEMOVE, 0, lp)
        user32.SendMessageW(h, WM_LBUTTONDOWN, MK_LBUTTON, lp)
        user32.SendMessageW(h, WM_LBUTTONUP, 0, lp)
        print("MOUSECLICKED", h, label, "client", cx, cy)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
