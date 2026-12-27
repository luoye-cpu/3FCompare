#!/usr/bin/env python3
"""Launch 3FP, capture with WGC, and click a named child control mid-capture.

Used to prove that the GainMap toggle actually changes the presented pixels.
The click is delivered as BM_CLICK to the WinForms child window whose text
contains --click-text, so no mouse takeover is required.
"""
import argparse
import ctypes
import os
import subprocess
import sys
import time
from ctypes import wintypes

from windows_capture import WindowsCapture

user32 = ctypes.windll.user32
BM_CLICK = 0x00F5

EnumChildProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)


def find_hwnd(title_part, visible_only=True):
    found = []

    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def proc(hwnd, _):
        if visible_only and not user32.IsWindowVisible(hwnd):
            return True
        n = user32.GetWindowTextLengthW(hwnd)
        if n <= 0:
            return True
        buf = ctypes.create_unicode_buffer(n + 1)
        user32.GetWindowTextW(hwnd, buf, n + 1)
        if title_part.lower() in buf.value.lower():
            found.append((hwnd, buf.value))
        return True

    user32.EnumWindows(proc, 0)
    return found


def window_rect(hwnd):
    r = wintypes.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return (r.left, r.top, r.right - r.left, r.bottom - r.top)


def find_child(hwnd, text):
    out = []

    def cb(h, _):
        n = user32.GetWindowTextLengthW(h)
        if n > 0:
            buf = ctypes.create_unicode_buffer(n + 1)
            user32.GetWindowTextW(h, buf, n + 1)
            if text.lower() in buf.value.lower():
                cls = ctypes.create_unicode_buffer(128)
                user32.GetClassNameW(h, cls, 128)
                out.append((h, buf.value, cls.value))
        return True

    user32.EnumChildWindows(hwnd, EnumChildProc(cb), 0)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", required=True)
    ap.add_argument("--media", default="")
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--frames", type=int, default=24)
    ap.add_argument("--interval", type=int, default=800, help="ms between saved frames")
    ap.add_argument("--title-substr", default="")
    ap.add_argument("--scale-width", type=int, default=900)
    ap.add_argument("--click-text", default="GainMap")
    ap.add_argument("--click-at-frame", type=int, default=5)
    ap.add_argument("--env", action="append", default=[])
    a = ap.parse_args()

    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        pass

    os.makedirs(a.outdir, exist_ok=True)
    log = open(os.path.join(a.outdir, "toggle.log"), "w", encoding="utf-8", buffering=1)

    def w(msg):
        log.write(msg + "\n")
        print(msg)

    env = dict(os.environ)
    for item in a.env:
        if "=" in item:
            k, v = item.split("=", 1)
            env[k] = v

    subprocess.run(["taskkill", "/f", "/im", os.path.basename(a.exe)],
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(0.8)

    from PIL import Image
    import numpy as np

    needle = a.title_substr or os.path.splitext(os.path.basename(a.media))[0] or "FFF"
    st = {"n": 0, "want": True, "stopped": False, "hwnd": None, "clicked": False}
    t0 = time.time()
    tmp = os.path.join(a.outdir, "_tmp.png")

    def dump(frame, idx):
        try:
            frame.save_as_image(tmp)
            img = Image.open(tmp)
            hwnd = st["hwnd"]
            rect = window_rect(hwnd) if hwnd else None
            if a.scale_width and img.width > a.scale_width:
                nh = int(round(img.height * a.scale_width / img.width))
                img = img.resize((a.scale_width, nh), Image.LANCZOS)
            out = os.path.join(a.outdir, "f%03d.png" % idx)
            img.save(out)
            arr = np.asarray(img.convert("RGB"), dtype=np.float32)
            h, wpx = arr.shape[:2]
            cm = arr[h // 4: 3 * h // 4, wpx // 4: 3 * wpx // 4]
            cmean = [round(float(cm[:, :, i].mean()), 1) for i in range(3)]
            cstd = round(float(cm.mean(axis=2).std()), 1)
            w("FRAME %03d t=%.0fms center_mean=%s cstd=%.1f %dx%d rect=%s -> f%03d.png"
              % (idx, (time.time() - t0) * 1000, cmean, cstd, wpx, h, rect, idx))
        except Exception as e:
            w("FRAMEFAIL %03d %s: %s" % (idx, type(e).__name__, e))

    def try_click():
        if st["clicked"] or st["hwnd"] is None:
            return
        kids = find_child(st["hwnd"], a.click_text)
        w("CLICKSCAN %r -> %r" % (a.click_text, kids))
        if not kids:
            return
        h, text, cls = kids[0]
        r = user32.SendMessageW(h, BM_CLICK, 0, 0)
        st["clicked"] = True
        w("CLICKED hwnd=%s text=%r class=%r ret=%s" % (h, text, cls, r))

    def make_events(cap):
        @cap.event
        def on_frame_arrived(frame, ctl):
            if st["stopped"] or not st["want"]:
                return
            st["want"] = False
            idx = st["n"]
            st["n"] += 1
            dump(frame, idx)
            if st["n"] >= a.frames:
                st["stopped"] = True
                ctl.stop()

        @cap.event
        def on_closed():
            pass

    hwnd = None
    proc = subprocess.Popen([a.exe] + ([a.media] if a.media else []),
                            env=env, cwd=os.path.dirname(a.exe))
    while time.time() - t0 < 12:
        wins = [x for x in find_hwnd(needle) if window_rect(x[0])[2] > 200]
        if wins:
            hwnd = wins[0][0]
            st["hwnd"] = hwnd
            w("HWND t=%.0fms rect=%s" % ((time.time() - t0) * 1000, window_rect(hwnd)))
            break
        time.sleep(0.01)
    if not hwnd:
        w("NOWINDOW %r" % needle)
        proc.kill()
        log.close()
        return 1

    ctl = None
    for attempt in range(80):
        try:
            cap = WindowsCapture(cursor_capture=False, draw_border=False, window_hwnd=hwnd)
            make_events(cap)
            ctl = cap.start_free_threaded()
            w("CAPSTART t=%.0fms attempt=%d" % ((time.time() - t0) * 1000, attempt))
            break
        except Exception as e:
            w("CAPRETRY %s: %s" % (type(e).__name__, e))
            time.sleep(0.1)

    while not st["stopped"] and time.time() - t0 < 60:
        if st["n"] >= a.click_at_frame:
            try_click()
        if not st["want"]:
            time.sleep(a.interval / 1000.0)
            if not st["stopped"]:
                st["want"] = True
        else:
            time.sleep(0.005)

    w("CAPTURED %d frames clicked=%s total=%.0fms" % (st["n"], st["clicked"], (time.time() - t0) * 1000))
    time.sleep(0.3)
    try:
        proc.kill()
    except Exception:
        pass
    try:
        os.remove(tmp)
    except Exception:
        pass
    log.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
