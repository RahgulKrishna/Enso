"""Opens the Ensō APK on an Android emulator and taps through first use, like a new user would.

Run by .github/workflows/android.yml (job "emulator") with the emulator already booted:
    python3 scripts/android/smoke.py out/Enso.apk
    python3 scripts/android/smoke.py out/Enso.apk widget     (job "widget": only the home screen widget)

It reads the screen through uiautomator (the app's web view shows up there with its text and button
positions), so it needs no test hooks in the app. Every step's screen text, any error on screen and the
app's errors from logcat go to the run's annotations and summary; screenshots go to the shots/ folder.
Exits 1 if a step didn't reach the screen it should.
"""

import base64
import html
import json
import os
import re
import subprocess
import sys
import time
import zlib
from datetime import date, timedelta

PKG = "com.rahgulkrishna.enso"
APK = sys.argv[1] if len(sys.argv) > 1 else "out/Enso.apk"
ONLY_WIDGET = "widget" in sys.argv[2:]
SHOTS = "shots"
os.makedirs(SHOTS, exist_ok=True)

failures: list[str] = []
summary: list[str] = ["# Ensō on the Android emulator", ""]
shot_no = 0
passed: list[str] = []


def adb(*args: str, check: bool = False, timeout: int = 60) -> str:
    r = subprocess.run(["adb", *args], capture_output=True, text=True, timeout=timeout)
    if check and r.returncode != 0:
        raise RuntimeError(f"adb {' '.join(args)} failed: {r.stderr or r.stdout}")
    return r.stdout


def screen() -> str:
    """The current screen as uiautomator XML ('' if the dump failed, e.g. while the screen is changing)."""
    # the last dump is removed first: when a new one fails, reading the old file would show a screen that's gone
    for _ in range(3):
        xml = adb("shell", "rm -f /sdcard/ui.xml; uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; cat /sdcard/ui.xml 2>/dev/null",
                  timeout=45)
        if "<node" in xml:
            return xml
        time.sleep(1)
    return ""


def in_front() -> bool:
    """True if Ensō is the app on screen."""
    return any(PKG in line for line in adb("shell", "dumpsys", "activity", "activities").splitlines() if "ResumedActivity" in line)


def crashes() -> str:
    """What Android's crash log says about Ensō ('' if it never crashed)."""
    log = adb("logcat", "-d", "-b", "crash", "-v", "brief", timeout=60)
    return log[-1500:] if PKG in log else ""


def texts(xml: str) -> list[str]:
    found = []
    for m in re.finditer(r'(?:text|content-desc)="([^"]+)"', xml):
        t = m.group(1).replace("&amp;", "&").replace("&quot;", '"').replace("&#10;", " ").strip()
        if t and t not in found:
            found.append(t)
    return found


def wait_for(*wanted: str, seconds: int = 30) -> tuple[str | None, str]:
    """Waits until any of the texts is on screen. Returns (the text found or None, the last screen)."""
    end = time.time() + seconds
    xml = ""
    while time.time() < end:
        xml = screen()
        joined = " | ".join(texts(xml))
        for w in wanted:
            if w.lower() in joined.lower():
                return w, xml
        time.sleep(1.5)
    return None, xml


_size: tuple[int, int] | None = None


def screen_size() -> tuple[int, int]:
    global _size
    if _size is None:
        m = re.search(r"(\d+)x(\d+)", adb("shell", "wm", "size"))
        _size = (int(m.group(1)), int(m.group(2))) if m else (1080, 2400)
    return _size


def find(label: str, xml: str, sized: bool = True) -> tuple[int, int, int, int] | None:
    """Bounds of the first element whose text starts with the label ("You$": whose text is exactly "You").
    Off the screen a web element's box can shrink to nothing; sized=False returns that box too (for reports)."""
    exact = label.endswith("$")
    label = label.rstrip("$")
    for m in re.finditer(r"<node [^>]*>", xml):
        node = m.group(0)
        t = re.search(r'(?:text|content-desc)="([^"]*)"', node)
        b = re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node)
        text = t.group(1).strip().lower() if t else ""
        if t and b and (text == label.lower() if exact else text.startswith(label.lower())):
            x1, y1, x2, y2 = map(int, b.groups())
            if not sized or (x2 > x1 and y2 > y1):
                return x1, y1, x2, y2
    return None


def placed(xml: str) -> list[tuple[str, str]]:
    """Every text on the screen with its box: the same list before and after a swipe means the page didn't move."""
    return re.findall(r'<node [^>]*?(?:text|content-desc)="([^"]+)"[^>]*?bounds="([^"]*)"', xml)


def hide_keyboard() -> None:
    """Closes the on-screen keyboard if it's up (the name box opens it by itself), so it can't cover a button."""
    adb("shell", "input", "keyevent", "111")  # Escape
    time.sleep(1)
    if "mInputShown=true" in adb("shell", "dumpsys", "input_method"):
        adb("shell", "input", "keyevent", "4")  # Back only closes the keyboard while it's up
        time.sleep(1)


def tap(label: str, xml: str | None = None) -> bool:
    """Taps the element whose text starts with the label, scrolling it into view first
    (the web view lists elements below the screen too; a tap there would hit the tab bar)."""
    xml = xml or screen()
    width, height = screen_size()
    last = None
    misses = 0
    up = False
    for _ in range(24):
        b = find(label, xml)
        if b is None:
            # Off the screen it has no size, so it isn't listed. It's usually below: look down. Back puts a page back
            # where it was scrolled to, which can leave it above, so once a swipe stops moving the page (its end), look
            # up instead. Where an off-screen element's empty box sits isn't reliable, so it isn't used.
            misses += 1
            if misses > 12:
                return False
            start, end = (int(height * 0.3), int(height * 0.7)) if up else (int(height * 0.7), int(height * 0.3))
            adb("shell", "input", "swipe", str(width // 2), str(start), str(width // 2), str(end), "400")
            time.sleep(1)
            before, xml = xml, screen()
            if placed(xml) == placed(before):
                if up:
                    return False  # both ends reached
                up = True
            continue
        x1, y1, x2, y2 = b
        cy = (y1 + y2) // 2
        # tap when it's in the middle of the screen, or when scrolling didn't move it (the fixed tab bar)
        if height * 0.12 < cy < height * 0.8 or (cy == last and cy < height):
            adb("shell", "input", "tap", str((x1 + x2) // 2), str(cy))
            return True
        # swipe a little over half a screen towards it, then look again
        down = cy >= height * 0.8
        start, end = (int(height * 0.7), int(height * 0.35)) if down else (int(height * 0.35), int(height * 0.7))
        last = cy
        adb("shell", "input", "swipe", str(width // 2), str(start), str(width // 2), str(end), "400")
        time.sleep(1)
        xml = screen()
    return False


def back() -> None:
    adb("shell", "input", "keyevent", "4")  # the phone's back button
    time.sleep(1.5)


def left_dp(label: str, xml: str) -> float | None:
    """How far the element starts from the left edge, in dp (CSS px)."""
    b = find(label, xml)
    m = re.search(r"(\d+)", adb("shell", "wm", "density"))
    if b is None or not m:
        return None
    return round(b[0] / (int(m.group(1)) / 160), 1)


def tap_class(cls: str, xml: str) -> bool:
    for m in re.finditer(r"<node [^>]*>", xml):
        node = m.group(0)
        b = re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node)
        if f'class="{cls}"' in node and b:
            x1, y1, x2, y2 = map(int, b.groups())
            adb("shell", "input", "tap", str((x1 + x2) // 2), str((y1 + y2) // 2))
            return True
    return False


def enso_cards() -> list[str]:
    """Ensō's cards in Recent apps."""
    return [line.strip()[:160] for line in adb("shell", "dumpsys", "activity", "recents").splitlines()
            if "Recent #" in line and PKG in line]


def clear_recents() -> bool:
    """Recent apps → Clear all, like a user swiping everything away. True if Ensō has no card left."""
    adb("shell", "input", "keyevent", "187")  # Recent apps
    time.sleep(2)
    width, height = screen_size()
    # Clear all sits past the oldest card: look to one side, then the other
    for x1, x2 in [(0.2, 0.8)] * 4 + [(0.8, 0.2)] * 8:
        b = find("Clear all", screen())
        if b:
            adb("shell", "input", "tap", str((b[0] + b[2]) // 2), str((b[1] + b[3]) // 2))
            time.sleep(2)
            break
        adb("shell", "input", "swipe", str(int(width * x1)), str(height // 2), str(int(width * x2)), str(height // 2), "300")
        time.sleep(1)
    adb("shell", "input", "keyevent", "3")  # home
    time.sleep(1)
    return not enso_cards()


def shot(name: str) -> None:
    global shot_no
    shot_no += 1
    with open(f"{SHOTS}/{shot_no:02d}-{name}.png", "wb") as f:
        f.write(subprocess.run(["adb", "exec-out", "screencap", "-p"], capture_output=True, timeout=30).stdout)


def annotate(kind: str, title: str, message: str) -> None:
    message = message.replace("%", "%25").replace("\r", "").replace("\n", "%0A")
    print(f"::{kind} title={title}::{message[:3500]}", flush=True)


def step(name: str, ok: bool, xml: str, note: str = "") -> None:
    shown = texts(xml)
    on_screen = " | ".join(shown)[:1500] or "(nothing readable on screen)"
    errorish = any(w in on_screen for w in ("Something went wrong", "Exception", "taking too long"))
    good = ok and not errorish
    if not good:
        failures.append(name)
        crashed = crashes()
        note = f"{note}\nEnsō in front: {in_front()}. {'Crash: ' + crashed if crashed else 'No crash logged.'}".strip()
    shot(re.sub(r"\W+", "-", name.lower()).strip("-"))
    summary.append(f"## {'✅' if good else '❌'} {name}")
    if note:
        summary.append(note)
    summary.append("")
    summary.append("```")
    summary.append("\n".join(shown)[:3000])
    summary.append("```")
    summary.append("")
    if good:
        # short, so every step fits in the one "steps passed" note (GitHub cuts it at about 3500 characters)
        passed.append(f"OK: {name}" + (f" ({note[:600]})" if note else ""))
    else:  # GitHub keeps only 10 annotations of a kind per step, so only failures get their own
        annotate("error", f"FAILED: {name}", (note + "\n" if note else "") + on_screen)


def app_errors() -> str:
    """The app's errors and web view console lines from logcat."""
    log = adb("logcat", "-d", "-v", "brief", timeout=60)
    keep = [
        line for line in log.splitlines()
        if re.search(r"CONSOLE|chromium.*(Uncaught|Error)|Exception|DOTNET|mono-rt|monodroid|FATAL|AndroidRuntime|"
                     r"blazor|Blazor|SmallSteps", line)
        and "ExceptionHandler" not in line
        # uiautomator starts a VM for every screen read: those lines say nothing about the app
        and not re.search(r"AndroidRuntime\(\s*\d+\): (>>>>>> START|Using default boot image|Leaving lock profiling|"
                          r"Calling main entry com\.android\.commands|Shutting down VM)", line)
    ]
    return "\n".join(keep[-120:])


# ---------- the Today widget on the launcher ----------

WIDGET_PREFS = f"/data/data/{PKG}/shared_prefs/enso.widget.xml"


def home() -> None:
    adb("shell", "input", "keyevent", "3")
    time.sleep(1.5)


def middle(b: tuple[int, int, int, int]) -> tuple[str, str]:
    return str((b[0] + b[2]) // 2), str((b[1] + b[3]) // 2)


def look(label: str, xml: str) -> tuple[int, int, int, int] | None:
    """As find(), but Android's own screens name a picture in content-desc, with its text empty."""
    for node in re.findall(r"<node [^>]*>", xml):
        b = re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node)
        names = [html.unescape(n).strip().lower() for n in re.findall(r' (?:text|content-desc)="([^"]*)"', node)]
        if b and any(n.startswith(label.lower()) for n in names):
            x1, y1, x2, y2 = map(int, b.groups())
            if x2 > x1 and y2 > y1:
                return x1, y1, x2, y2
    return None


def home_ready(seconds: int = 60) -> str:
    """Waits until the home screen can be read: after a reset the launcher needs a while. '' when it can, else why not."""
    end = time.time() + seconds
    while time.time() < end:
        home()
        if screen():
            return ""
        time.sleep(3)
    said = adb("shell", "uiautomator dump /sdcard/ui.xml 2>&1").strip()[:300]
    focus = " ".join(line.strip() for line in adb("shell", "dumpsys", "window").splitlines() if "mCurrentFocus" in line)
    return f"The home screen can't be read. uiautomator: {said}. Focus: {focus[:200]}"


def place_widget(name: str, sign: str) -> str:
    """Long press on the home screen → Widgets → Ensō → drags the widget out. '' when the home screen then shows its
    sign, else what was seen."""
    width, height = screen_size()
    seen: list[str] = []

    def note(what: str) -> str:
        xml = screen()
        seen.append(f"{what}: {' | '.join(texts(xml))[:350]}")
        return xml

    def swipe(start: float, end: float) -> None:
        adb("shell", "input", "swipe", str(width // 2), str(int(height * start)), str(width // 2), str(int(height * end)), "500")
        time.sleep(1)

    for grip in ("preview", "name"):
        unread = home_ready()
        if unread:
            seen.append(unread)
            continue
        spot = (str(width // 2), str(int(height * 0.42)))
        adb("shell", "input", "swipe", *spot, *spot, "1200")
        time.sleep(1.5)
        b = look("Widgets", note("menu"))
        if not b:
            continue
        adb("shell", "input", "tap", *middle(b))
        time.sleep(3)
        for _ in range(10):  # the apps are in a list by name
            b = find("Ensō$", screen())
            if b and b[3] < height * 0.95:
                break
            swipe(0.8, 0.5)
        if not b:
            note("Ensō isn't in the list")
            continue
        adb("shell", "input", "tap", *middle(b))
        time.sleep(3)
        xml = note("opened")
        for _ in range(14):  # its name under its picture, with room above to hold the picture
            b = look(name, xml)
            if b and height * 0.35 < b[1] < height * 0.92:
                break
            swipe(0.8, 0.55) if not b or b[1] >= height * 0.92 else swipe(0.6, 0.8)
            xml = note("moved")
        if not b:
            continue
        x, y = middle(b)
        if grip == "preview":
            y = str(b[1] - int(height * 0.08))
        adb("shell", "input", "motionevent", "DOWN", x, y)
        time.sleep(1.5)
        for part in (0.75, 0.6, 0.5, 0.45, 0.45):
            adb("shell", "input", "motionevent", "MOVE", str(width // 2), str(int(height * part)))
            time.sleep(0.4)
        adb("shell", "input", "motionevent", "UP", str(width // 2), str(int(height * 0.45)))
        time.sleep(3)
        note(f"after the drag by its {grip} from {x},{y}")
        home()
        if sign.lower() in " | ".join(texts(note("home"))).lower():
            return ""
    return f"Screen {width}x{height}. " + "\n".join(seen)


def write_widget_book(change) -> None:
    """Changes what the app saved for its widgets (the emulator is rooted), then has Android ask the widget to draw."""
    prefs = adb("shell", "cat", WIDGET_PREFS)
    m = re.search(r'(<string name="book">)(.*?)(</string>)', prefs, re.S)
    if not m:
        raise RuntimeError("no saved widget book: " + prefs[:200])
    book = json.loads(html.unescape(m.group(2)))
    change(book)
    new = prefs[:m.start(2)] + html.escape(json.dumps(book), quote=True).replace("&#x27;", "'") + prefs[m.end(2):]
    with open("widget.xml", "w", encoding="utf-8", newline="\n") as f:
        f.write(new)
    pid = adb("shell", "pidof", PKG).strip()
    if pid:
        adb("shell", "kill", "-9", *pid.split())  # it keeps the saved values in memory
        time.sleep(1)
    adb("push", "widget.xml", "/data/local/tmp/widget.xml")
    adb("shell", f"cat /data/local/tmp/widget.xml > {WIDGET_PREFS}")  # cat keeps the file's owner
    adb("shell", "am", "broadcast", "-f", "32", "-a", "android.appwidget.action.APPWIDGET_UPDATE",
        "-n", f"{PKG}/com.rahgulkrishna.enso.HomeWidget", "--eia", "appWidgetIds", "1")  # without ids Android drops it
    time.sleep(4)


def many(theme: str, habits: int):
    """Read, and "Habit 2" to "Habit 12"."""
    def change(book: dict) -> None:
        book["theme"] = theme
        book["habits"] = book["habits"][:1] + [dict(book["habits"][0], id=f"test{i}", name=f"Habit {i}", count=0)
                                               for i in range(2, habits + 1)]
    return change


def example(theme: str):
    """A week in real life, as in the design: for the pictures of every widget."""
    def change(book: dict) -> None:
        base = book["habits"][0]
        today = date.fromisoformat(book["day"])
        ago = lambda days: (today - timedelta(days=days)).isoformat()
        rows = [("Read", "book-open", "20 min", None, 1, 1), ("Walk", "footprints", "3 km", None, 1, 1),
                ("Drink water", "droplet", None, "glasses", 8, 5), ("Meditate", "leaf", "10 min", None, 1, 0),
                ("Push-ups", "dumbbell", None, "reps", 20, 0), ("Journal", "pen-line", None, None, 1, 0)]
        quits = [("Smoking", "cigarette-off", 24, [24]), ("Alcohol", "wine", 88, []), ("Scrolling", "smartphone", 12, [30, 12])]
        book["theme"] = theme
        book["habits"] = [dict(base, id=f"e{i}", name=n, icon=ic, note=note, unit=unit, target=target, count=count, createdOn=ago(60))
                          for i, (n, ic, note, unit, target, count) in enumerate(rows)]
        book["habits"] += [dict(base, id=f"q{i}", name=n, icon=ic, note=None, unit=None, target=1, count=0, createdOn=ago(100),
                                quitSince=ago(free), quitFrom=ago(100), slips=[ago(s) for s in slips] or None)
                           for i, (n, ic, free, slips) in enumerate(quits)]
        book["past"] = [{"day": ago(i), "credit": c, "scheduled": 6} for i, c in ((6, 6), (5, 4.4), (4, 5.4), (3, 2.4), (2, 4.8), (1, 3.6))]
        book.update(streak=34, consistency=78, consistencyDelta=6)
        book["top"] = [{"name": n, "icon": ic, "percent": pc} for n, ic, pc in (("Read", "book-open", 96), ("Drink water", "droplet", 88),
                       ("Meditate", "leaf", 81), ("Walk", "footprints", 64), ("Sleep by 11", "moon", 52))]
    return change


def picture(title: str, label: str) -> None:
    """Puts the widget itself in the run's annotations, as a small grey PNG in base64: the screenshots need a sign-in."""
    b = look(label, screen())
    raw = subprocess.run(["adb", "exec-out", "screencap"], capture_output=True, timeout=30).stdout
    if not b or len(raw) < 16:
        annotate("warning", f"picture {title}", "nothing to show")
        return
    w, h = int.from_bytes(raw[0:4], "little"), int.from_bytes(raw[4:8], "little")
    start = len(raw) - w * h * 4
    x1, y1, x2, y2 = b[0], b[1], min(b[2], w), min(b[3], h)
    rows = bytearray()
    for y in range(y1, y2):
        grey = [min(15, sum(raw[start + (y * w + x) * 4 + k] for k in range(3)) // 48) & 14 for x in range(x1, x2)]
        grey += [0] * (len(grey) % 2)
        rows += b"\0" + bytes(grey[i] << 4 | grey[i + 1] for i in range(0, len(grey), 2))
    chunk = lambda kind, data: len(data).to_bytes(4, "big") + kind + data + zlib.crc32(kind + data).to_bytes(4, "big")
    size = (x2 - x1 + (x2 - x1) % 2).to_bytes(4, "big") + (y2 - y1).to_bytes(4, "big")
    png = base64.b64encode(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", size + b"\x04\0\0\0\0") + chunk(b"IDAT", zlib.compress(bytes(rows), 9))
                           + chunk(b"IEND", b"")).decode()
    parts = [png[i:i + 3400] for i in range(0, len(png), 3400)]
    for i, part in enumerate(parts):  # GitHub keeps 10 of a kind in one step
        annotate(("notice", "warning")[len(pictures) % 2], f"picture {title} {i + 1}/{len(parts)}", part)
    pictures.append(title)


pictures: list[str] = []


def every_widget() -> None:
    """Each widget on an empty home screen, with the example's numbers."""
    launcher = re.search(r"packageName=(\S+)", adb("shell", "cmd", "package", "resolve-activity", "-a", "android.intent.action.MAIN",
                                                    "-c", "android.intent.category.HOME"))
    write_widget_book(example("dark"))
    for name, sign in (("Ensō today", "Drink water"), ("Ensō progress", "Today, 2 of 6 done"), ("Ensō week", "This week, "),
                       ("Ensō staying free", "Habits you're quitting"), ("Ensō overview", "Ensō overview")):
        if launcher:
            adb("shell", "pm", "clear", launcher.group(1))  # an empty home screen again
        problem = place_widget(name, sign)
        step(f"{name} is drawn (dark)", not problem, screen(), problem[:2500])
        if not problem:
            picture(f"{name} dark", name)
    if not problem:  # the overview is still there: the app turned light
        write_widget_book(example("light"))
        picture("Ensō overview light", "Ensō overview")


def widget_page() -> str:
    """The colour of the widget's page, at the empty right end of its title: "black", "white" or its numbers."""
    b = find("Today$", screen())
    raw = subprocess.run(["adb", "exec-out", "screencap"], capture_output=True, timeout=30).stdout
    if not b or len(raw) < 16:
        return "not found"
    w, h = int.from_bytes(raw[0:4], "little"), int.from_bytes(raw[4:8], "little")
    at = len(raw) - w * h * 4 + ((b[1] + b[3]) // 2 * w + b[2] - 3) * 4
    rgb = tuple(raw[at:at + 3])
    return {(0, 0, 0): "black", (255, 255, 255): "white"}.get(rgb, str(rgb))


def check_widget() -> None:
    problem = place_widget("Ensō today", "Read, ")
    step("The Today widget goes on the home screen", not problem, screen(), problem[:2500])
    if problem:
        return
    looks = {}
    for theme in ("dark", "light", "system"):
        write_widget_book(many(theme, 12))
        for night in ("no", "yes"):
            adb("shell", "cmd", "uimode", "night", night)
            time.sleep(3)
            looks[f"{theme}, phone {'dark' if night == 'yes' else 'light'}"] = widget_page()
            shot(f"widget-{theme}-{night}")
    want = {"dark, phone light": "black", "dark, phone dark": "black", "light, phone light": "white", "light, phone dark": "white",
            "system, phone light": "white", "system, phone dark": "black"}
    step("The widget is black or white as the app's theme, or the phone's with System", looks == want, screen(), str(looks))

    xml = screen()
    row = find("Habit 2", xml)
    first = [t for t in texts(xml) if t.startswith("Habit")]
    last = None
    if row:
        x = str(row[0] + 10)
        for _ in range(12):
            adb("shell", "input", "swipe", x, str(row[3]), x, str(max(10, row[3] - 160)), "500")
            time.sleep(1)
            xml = screen()
            last = look("Habit 12, not done", xml)
            if last:
                break
        time.sleep(1)
        xml = screen()
        last = look("Habit 12, not done", xml)
    if last:
        adb("shell", "input", "tap", *middle(last))
    done, xml = wait_for("Habit 12, done", seconds=15)
    step("The widget's list scrolls, and a tap on the last circle checks it", done is not None, xml,
         f"Before: {first}. Last row found: {last}. In front: Ensō {in_front()}\n" + ("" if done else app_errors()[-1500:]))

    b = look("Add habit", screen())
    if b:
        adb("shell", "input", "tap", *middle(b))
    found, xml = wait_for("What do you want to do?", "Something went wrong", seconds=60)
    step("+ on the widget opens New habit", found == "What do you want to do?", xml, "" if found else f"+ at {b}\n" + app_errors()[-1500:])
    home()
    time.sleep(3)
    b = find("Read$", screen())
    if b:
        adb("shell", "input", "tap", *middle(b))
    found, xml = wait_for("More actions", "Something went wrong", seconds=30)
    step("A habit's name on the widget opens its page", found == "More actions", xml, f"Read at {b}. Saw: {found}")
    home()
    every_widget()


def report() -> None:
    """The run's summary and annotations; exits 1 if a step failed."""
    errors = app_errors()
    js_errors = [line for line in errors.splitlines() if "Uncaught" in line and "0.0.0.1" in line]
    if js_errors:
        failures.append("JavaScript errors in the app")
        annotate("error", "JavaScript errors in the app", "\n".join(js_errors[-10:]))
    summary.extend(["## App log (errors and console)", "", "```", errors[-6000:] or "(none)", "```"])
    annotate("warning" if errors else "notice", "App log", errors[-3500:] or "(none)")

    with open(os.environ.get("GITHUB_STEP_SUMMARY", "summary.md"), "a", encoding="utf-8") as f:
        f.write("\n".join(summary) + "\n")

    # the names first: GitHub cuts a long note, and the last steps would be missing without a word
    annotate("notice", f"{len(passed)} steps passed",
             "\n".join(p.split(" (", 1)[0] for p in passed) + "\n\n" + "\n".join(passed))

    if failures:
        print("Failed: " + ", ".join(failures))
        sys.exit(1)
    print("All steps passed.")


def add_read() -> bool:
    """Through the first screens to Today, with one habit, Read."""
    adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
    for wanted, press in (("Begin", "Begin"), ("Skip", "Skip"), ("Use without an account", "Use without an account")):
        found, xml = wait_for(wanted, seconds=90)
        if not found:
            return False
        time.sleep(2)
        tap(press)
    found, xml = wait_for("What should we call you", seconds=30)
    tap_class("android.widget.EditText", xml)
    time.sleep(1)
    adb("shell", "input", "text", "Tester")
    hide_keyboard()
    tap("Get started")
    wait_for("Add your first habit", seconds=30)
    tap("Add your first habit")
    found, xml = wait_for("What do you want to do?", seconds=20)
    tap("Read", xml)
    wait_for("How many times a day?", seconds=15)
    for _ in range(4):
        tap("Next")
        time.sleep(1)
    tap("Add habit")
    found, xml = wait_for("Read, not done", seconds=20)
    return found is not None


# ---------- the run ----------

try:
    adb("wait-for-device", timeout=300)
    adb("install", "-r", "-g", APK, check=True, timeout=300)
except Exception as e:  # say why in the annotations, not only in the log
    annotate("error", "Could not install the APK", str(e))
    sys.exit(1)
adb("logcat", "-c")

if ONLY_WIDGET:
    try:
        ready = add_read()
        step("A first habit for the widget", ready, screen())
        if ready:
            adb("root", timeout=60)
            adb("wait-for-device", timeout=120)
            time.sleep(2)
            check_widget()
    except Exception as e:
        step("The widget check ran to its end", False, screen(), f"{type(e).__name__}: {e}")
    report()
    sys.exit(0)

started = time.time()
adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
# someone new sees the tour first: Begin, then Skip goes to Welcome
found, xml = wait_for("Begin", "Use without an account", "Something went wrong", "taking too long", seconds=120)
step("The tour opens first", found == "Begin", xml,
     f"Opened in {time.time() - started:.0f} s." if found else "Neither the tour nor the welcome screen appeared.")
if found == "Begin":
    time.sleep(2)
    tap("Begin", xml)
    seen, xml = wait_for("Skip", seconds=10)
    tap("Skip", xml)
found, xml = wait_for("Use without an account", "Continue with Google", "Something went wrong",
                      "taking too long", seconds=60)
step("First screen", found in ("Use without an account", "Continue with Google"), xml,
     f"Opened in {time.time() - started:.0f} s." if found else "The welcome screen never appeared.")

if found in ("Use without an account", "Continue with Google"):
    time.sleep(3)  # let the first screen settle before tapping
    tap("Continue with Google")
    # the emulator has no Google account: the account picker offers to add one, or the app says why it can't sign in
    found, xml = wait_for("Sign-in didn't work", "Sign in with Google", "Add account", "Choose an account",
                          "Something went wrong", seconds=30)
    step("Continue with Google opens Google sign-in", found not in (None, "Something went wrong"), xml,
         f"Saw: {found}")
    if failures and failures[-1].startswith("Continue with Google"):
        failures.pop()  # an emulator without Google Play sign-in can't show this reliably
    if found in ("Sign in with Google", "Add account", "Choose an account"):
        back()  # close Google's sheet
    # Google's screen sometimes takes the emulator back to its home screen: open Ensō again if so
    seen, xml = wait_for("Use without an account", seconds=15)
    if seen is None:
        adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
        seen, xml = wait_for("Use without an account", seconds=30)

    tap("Use without an account", xml)
    found, xml = wait_for("What should we call you", "Something went wrong", seconds=20)
    step("Use without an account", found == "What should we call you", xml)

    if found == "What should we call you":
        tap_class("android.widget.EditText", xml)
        time.sleep(1)
        adb("shell", "input", "text", "Tester")
        hide_keyboard()
        tap("Get started")
        found, xml = wait_for("Every circle starts with one stroke", "New habit", "Something went wrong", seconds=30)
        step("Get started opens Today", found == "Every circle starts with one stroke", xml)


        # the app opened again later should skip the welcome
        adb("shell", "am", "force-stop", PKG)
        time.sleep(2)
        launched = adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
        found, xml = wait_for("Today", "New habit", "Use without an account", "Something went wrong", seconds=60)
        note = ""
        if found is None or not in_front():
            # the emulator sometimes stays on its home screen after the launch; say what was in front, then try once more
            # (an app that crashes on start fails the second try too, so this hides nothing)
            front = [line.strip() for line in adb("shell", "dumpsys", "activity", "activities").splitlines()
                     if "ResumedActivity" in line]
            running = adb("shell", "pidof", PKG).strip() or "not running"
            note = (f"First launch didn't show the app. Monkey said: {launched.strip()[-200:]}. "
                    f"In front: {' / '.join(front)[:300]}. Process: {running}. Launched again.")
            adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
            found, xml = wait_for("Today", "New habit", "Use without an account", "Something went wrong", seconds=90)
        crashed = crashes()
        step("Opened again skips the welcome", found == "Today" and in_front() and not crashed, xml, note)

        # Settings → Appearance: Light, then Dark, then back to Settings
        tap("You$", xml)
        found, xml = wait_for("Appearance", "Something went wrong", seconds=20)
        if found == "Appearance":
            tap("Appearance", xml)
            found, xml = wait_for("System matches", "Something went wrong", seconds=15)
        if found == "System matches":
            tap("Light", xml)
            time.sleep(2)
            tap("Dark")
            time.sleep(2)
            xml = screen()
        step("Settings → Appearance: switch theme to Light and Dark", found == "System matches", xml)
        back()
        wait_for("Badges and levels", seconds=15)

        # Settings → Badges and levels, then the phone's back button returns to Settings
        tap("You$")
        found, xml = wait_for("Badges and levels", "Something went wrong", seconds=20)
        if found == "Badges and levels":
            tap("Badges and levels", xml)
            found, xml = wait_for("The eight badges", "Something went wrong", seconds=20)
        step("Badges page from Settings", found == "The eight badges", xml)

        adb("shell", "input", "keyevent", "4")  # the phone's back button
        found, xml = wait_for("Appearance", "Something went wrong", seconds=15)
        step("Back button returns to Settings", found == "Appearance", xml)

        # back from a tab goes to Today; back on Today leaves the app
        back()
        found, xml = wait_for("Every circle starts with one stroke", "Something went wrong", seconds=15)
        step("Back from Settings goes to Today", found == "Every circle starts with one stroke", xml)
        left = left_dp("Good ", xml)  # the greeting, the first line of Today
        step("Screen edge gap", left is not None and 14 <= left <= 26, xml,
             f"The greeting starts {left} dp from the left edge (the design gutter is 20 dp).")

        tap("Progress", xml)
        wait_for("Progress", seconds=10)
        tap("You$")
        found, xml = wait_for("Appearance", seconds=10)
        back()
        found, xml = wait_for("Every circle starts with one stroke", "Progress", "Something went wrong", seconds=15)
        step("Today → Progress → You, back goes to Today", found == "Every circle starts with one stroke", xml)

        # New habit with no name: Next says why instead of doing nothing
        tap("Add your first habit", xml)
        found, xml = wait_for("What do you want to do?", "Something went wrong", seconds=15)
        if found == "What do you want to do?":
            tapped = tap("Next", xml)
            found, xml = wait_for("Give your habit a name", "Something went wrong", seconds=10)
        else:
            tapped = False
        step("Add habit without a name says why", found == "Give your habit a name", xml,
             "" if tapped else "the test couldn't find the Next button to tap")
        # the hint puts the cursor in the name box; back would first close the keyboard, as on a phone
        adb("shell", "input", "keyevent", "111")  # Escape: hide the keyboard
        time.sleep(1)
        back()
        found, xml = wait_for("Every circle starts with one stroke", "Something went wrong", seconds=15)
        step("Back from New habit goes to Today", found == "Every circle starts with one stroke", xml)

        # a habit with an alarm reminder: Settings must show it as the next reminder, and Android must hold the alarm.
        # The clock goes to 20:57 first, so the new Read habit's 21:00 reminder (its time from the name) is due in a few
        # minutes and can really ring.
        adb("root", timeout=60)
        adb("wait-for-device", timeout=120)
        adb("shell", "settings", "put", "global", "auto_time", "0")
        adb("shell", "date", time.strftime("%m%d", time.gmtime()) + "2057" + time.strftime("%Y", time.gmtime()) + ".00")
        time.sleep(2)
        clock_set = adb("shell", "date").strip()
        tap("Add your first habit")
        found, xml = wait_for("What do you want to do?", "Something went wrong", seconds=15)
        if found == "What do you want to do?":
            # the Read idea: "Read once a day, every day at 21:00, with a notification on time". Each word is
            # confirmed with Next (count, days, time); at the reminder, Alarm; then Add habit works
            tap("Read", xml)
            wait_for("How many times a day?", seconds=10)
            for _ in range(3):
                tap("Next")
                time.sleep(1)
            found, xml = wait_for("How should it remind you?", seconds=10)
            tap("Alarm", xml)
            time.sleep(1)
            xml = screen()
            help_text = next((t for t in texts(xml) if t.startswith("Rings at")), "(no 'Rings at' line)")
            tap("Next", xml)
            time.sleep(1)
            tap("Add habit")
            # added: straight to Today, with "Read added" in the pill at the top for a few seconds
            found, xml = wait_for("Read added", "Read, not done", "Something went wrong", seconds=15)
            step("Add habit: Read is added, with its alarm, and Today opens", found in ("Read added", "Read, not done"), xml,
                 f"{help_text} Saw: {found}")
            # Today: "Finish reminder setup" (Display over other apps is still off here), opened into its checklist
            found, xml = wait_for("Finish reminder setup", "Something went wrong", seconds=15)
            if found == "Finish reminder setup":
                tap("Finish reminder setup", xml)
                found, xml = wait_for("Display over other apps", seconds=10)
            step("Today shows the reminder setup card, and it opens into the permissions",
                 found == "Display over other apps", xml)
            tap("You$")
            found, xml = wait_for("Permissions", "Something went wrong", seconds=20)
            tap("Permissions", xml)
            found, xml = wait_for("Next reminder", "Something went wrong", seconds=20)
            shown = texts(xml)
            nxt = next((shown[i + 1] for i, t in enumerate(shown) if t == "Next reminder" and i + 1 < len(shown)), "(no Next row)")
            alarms = [line.strip() for line in adb("shell", "dumpsys", "alarm").splitlines() if PKG in line][:8]
            problem = next((t for t in shown if "Last problem" in t), "")
            step("A habit's reminder is set on the phone", found == "Next reminder" and nxt.startswith("Read"), xml,
                 f"Clock: {clock_set}. Edit said: {help_text}. Settings Next: {nxt}. {problem} "
                 f"Android alarms: {' / '.join(alarms) or '(none)'}")

            # like a real day: the app is in the background and Android has ended its process; at 21:00 it must ring
            adb("shell", "input", "keyevent", "3")  # home
            time.sleep(2)
            adb("shell", "am", "kill", PKG)
            time.sleep(2)
            killed = adb("shell", "pidof", PKG).strip() == ""
            adb("logcat", "-c")
            rang = False
            for _ in range(36):  # up to 3 minutes
                time.sleep(5)
                notes = adb("shell", "dumpsys", "notification", "--noredact")
                if PKG in notes and ("you need to read" in notes.lower() or "Read" in notes.split(PKG, 1)[1][:4000]):
                    rang = True
                    break
            time.sleep(3)
            xml = screen()
            crash = [line for line in adb("logcat", "-d", "-v", "brief", timeout=60).splitlines()
                     if re.search(r"FATAL|AndroidRuntime|Exception|monodroid|DOTNET|SmallSteps", line)][-25:]
            step("The 21:00 reminder rings with the app closed", rang, xml,
                 f"Process ended before: {killed}. Clock now: {adb('shell', 'date').strip()}. "
                 f"Log: {' // '.join(crash) or '(nothing)'}")

            # an alarm rings with Ensō's own sound (not the notification's, which the phone can mute), kept going by a
            # foreground service so the phone can't freeze it mid-ring
            enso_log = adb("logcat", "-d", "-s", "Enso:I", timeout=60).splitlines()
            sound = next((line.strip() for line in enso_log if "sound on" in line or "couldn't play" in line
                          or "only vibrates" in line), "(no sound line)")
            kept = next((line.strip() for line in enso_log if "kept running" in line or "couldn't keep" in line), "(no line)")
            foreground = "isForeground=true" in adb("shell", "dumpsys", "activity", "services", PKG)
            players = [line.strip() for line in adb("shell", "dumpsys", "audio").splitlines() if "USAGE_ALARM" in line][:3]
            step("The alarm plays its own sound, kept going by a foreground service", "sound on" in sound and foreground, xml,
                 f"Sound: {sound}. Service: {kept}; in the foreground: {foreground}. Alarm players: {' / '.join(players) or '(none)'}")

            # "I will" in the notification: answered right there (nothing opens), the ring stops, Today shows it done
            adb("shell", "cmd", "statusbar", "expand-notifications")
            time.sleep(2)
            found, xml = wait_for("I will", seconds=10)
            will = find("I will", xml) if found else None
            if will:
                adb("shell", "input", "tap", str((will[0] + will[2]) // 2), str((will[1] + will[3]) // 2))
            time.sleep(3)
            shade = " | ".join(texts(xml))[:300]
            adb("shell", "cmd", "statusbar", "collapse")
            time.sleep(1)
            still = "isForeground=true" in adb("shell", "dumpsys", "activity", "services", PKG)
            adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
            found, xml = wait_for("Read, done", "Something went wrong", seconds=30)
            step("I will in the notification checks the habit in and stops the ring", found == "Read, done" and not still, xml,
                 f"Tapped I will: {will is not None}. Still ringing after: {still}. Shade: {shade}")
            adb("shell", "service", "call", "notification", "1")  # clear notifications
            adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
            time.sleep(3)
            back()
            wait_for("Today", seconds=15)

            # Xiaomi and others fully stop an app swiped away in Recent apps (a force stop), and Android then drops its
            # reminders. Opened again, the app must notice the one that never came and say so in Settings.
            adb("shell", "input", "keyevent", "3")  # home
            time.sleep(1)
            adb("shell", "am", "force-stop", PKG)
            time.sleep(2)
            left = [line.strip() for line in adb("shell", "dumpsys", "alarm").splitlines() if PKG in line and "RING" in line]
            tomorrow = time.gmtime(time.time() + 86400)
            # after tomorrow's 21:00 reminder, which never came: the app was force-stopped
            adb("shell", "date", time.strftime("%m%d", tomorrow) + "2105" + time.strftime("%Y", tomorrow) + ".00")
            time.sleep(2)
            adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
            found, xml = wait_for("Today", "Something went wrong", seconds=30)
            tap("You$", xml)
            found, xml = wait_for("Permissions", "Something went wrong", seconds=20)
            tap("Permissions", xml)
            found, xml = wait_for("Next reminder", "Something went wrong", seconds=20)
            problem = next((t for t in texts(xml) if "Last problem" in t), "(no problem shown)")
            step("A reminder the phone dropped (force stop) is named in Settings → Permissions", "didn't ring" in problem, xml,
                 f"Alarms left after the force stop: {len(left)}. {problem}.")
            back()
            found, xml = wait_for("Reminder logs", "Something went wrong", seconds=15)

            # Settings → Reminder logs: the day's list, and the technical log at the end, opened by a tap
            tap("Reminder logs", xml)
            found, xml = wait_for("Technical log", "Something went wrong", seconds=20)
            listed = "didn't ring" in " | ".join(texts(xml)).lower()  # the marks are read out as "didn't ring"
            opened_log = found == "Technical log" and tap("Technical log", xml)
            time.sleep(2)
            xml = screen()
            log = [t for t in texts(xml) if re.match(r"\d+ \w{3} \d", t) or t.startswith("now:")][:14]
            step("Reminder logs lists the missed one and opens the technical log", listed and bool(log), xml,
                 f"Listed as didn't ring: {listed}. Log{'' if opened_log else ' (not opened)'}: {' // '.join(log) or '(none)'}")
            back()
            wait_for("Appearance", seconds=15)
            back()
            wait_for("Today", seconds=15)

        back()
        time.sleep(2)
        top = adb("shell", "dumpsys", "activity", "activities")
        resumed = [line for line in top.splitlines() if "ResumedActivity" in line]
        left_app = not any(PKG in line for line in resumed)
        step("Back on Today leaves the app", left_app, screen(), " / ".join(r.strip() for r in resumed)[:300])

        # an alarm that opens Ensō while it isn't open (not even in Recent apps): after answering, Ensō closes and
        # leaves no card in Recent apps, as on a phone where the user was in another app
        adb("shell", "appops", "set", PKG, "SYSTEM_ALERT_WINDOW", "allow")  # "Display over other apps", as Settings asks
        adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
        found, xml = wait_for("Today", "Something went wrong", seconds=30)
        tap("You$", xml)
        found, xml = wait_for("Permissions", "Something went wrong", seconds=20)
        tap("Permissions", xml)
        found, xml = wait_for("Send a test alarm", "Something went wrong", seconds=20)
        tested = tap("Send a test alarm", xml)
        time.sleep(2)
        adb("shell", "input", "keyevent", "3")  # home
        time.sleep(2)
        cleared = clear_recents()
        adb("logcat", "-c")
        rang, xml = wait_for("Remind me in", seconds=120)  # only the alarm screen says it, not the banner
        shot("alarm-screen")
        ringing = [line.strip() for line in adb("shell", "dumpsys", "activity", "activities").splitlines() if "ResumedActivity" in line]
        own_screen = any("AlarmActivity" in line for line in ringing)
        opened_in = next((line.split("Enso", 1)[-1].strip(" :") for line in adb("logcat", "-d", "-s", "Enso:I", timeout=60).splitlines()
                          if "alarm screen shown" in line), "(not logged)")
        # a volume button silences it, as with a call, and the screen stays to be answered
        adb("shell", "input", "keyevent", "25")
        time.sleep(1.5)
        quiet = [line.split("Enso", 1)[-1].strip(" :") for line in adb("logcat", "-d", "-s", "Enso:I", timeout=60).splitlines()
                 if "silenced by" in line]
        players = [line for line in adb("shell", "dumpsys", "audio").splitlines() if "USAGE_ALARM" in line and "state:started" in line]
        xml = screen()
        step("A volume button silences the alarm, and its screen stays", bool(quiet) and not players and find("Not today", xml) is not None,
             xml, f"{' / '.join(quiet) or '(not silenced)'}. Still playing: {len(players)}")
        answered = rang is not None and tap("Not today", xml)
        time.sleep(5)
        cards = enso_cards()
        top = [line.strip() for line in adb("shell", "dumpsys", "activity", "activities").splitlines() if "ResumedActivity" in line]
        step("The alarm opens its own screen at once, and leaves no card in Recent apps",
             rang is not None and own_screen and answered and not cards, screen(),
             f"Test tapped: {tested}. Recent apps cleared first: {cleared}. Alarm screen: {rang is not None}, "
             f"its own: {own_screen}. {opened_in}. Answered: {answered}. Ensō cards after: {' / '.join(cards) or 'none'}. "
             f"In front while ringing: {' / '.join(ringing)[:160]}; after: {' / '.join(top)[:160]}")

        # the other styles and the round buttons: chosen in You → Alarm screen, then a test alarm for each
        for style, reply, button in (("Sentence", "Slide", "I will"), ("Ensō", "Buttons", "I will"), ("Full colour", "Slide", "Not today")):
            adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
            found, xml = wait_for("Today", "Something went wrong", seconds=30)
            tap("You$", xml)
            found, xml = wait_for("Alarm screen", "Something went wrong", seconds=20)
            tap("Alarm screen", xml)
            found, xml = wait_for("Full colour", "Something went wrong", seconds=20)
            chose = tap(style + "$", xml) and tap(reply + "$")
            time.sleep(1)
            chose = tap("Preview the alarm") and chose
            time.sleep(1)
            adb("shell", "input", "keyevent", "3")  # home, so only the alarm itself can show its words
            adb("logcat", "-c")
            rang, xml = wait_for("Remind me in", seconds=120)
            shot("alarm-" + {"Ensō": "enso", "Full colour": "full"}.get(style, "sentence"))
            # by day the last one is put off with "Later today" (not offered late in the evening)
            later = style == "Full colour" and find("Later today", xml) is not None
            answered = rang is not None and (tap("Later today", xml) if later else tap(button + "$", xml))
            time.sleep(3)
            gone = not any("AlarmActivity" in line for line in adb("shell", "dumpsys", "activity", "activities").splitlines()
                           if "ResumedActivity" in line)
            step(f"Alarm screen: {style} with {reply} opens and is answered", bool(chose and answered and gone), xml,
                 f"Chosen: {chose}. Shown: {rang is not None}. Answered: {answered}{" with Later today" if later else ""}. Closed: {gone}\n{app_errors()[-1500:]}")
            adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
            wait_for("Alarm screen", "Today", seconds=20)
            back()
            time.sleep(1)

        # Erase all data takes the reminder logs with it: they were about habits that are gone
        adb("shell", "monkey", "-p", PKG, "-c", "android.intent.category.LAUNCHER", "1")
        found, xml = wait_for("Today", "Something went wrong", seconds=30)
        tap("You$", xml)
        found, xml = wait_for("Backup and data", "Something went wrong", seconds=20)
        tap("Backup and data", xml)
        found, xml = wait_for("Erase all data", "Something went wrong", seconds=20)

        # a page inside an app can't download by itself: the files must really be in the phone's Downloads
        adb("shell", "rm", "-f", "/sdcard/Download/enso-*")
        tap("Download backup", xml)
        said, seen = wait_for("Backup saved to Downloads", seconds=10)
        time.sleep(4)  # the pill goes away
        tap("Export as CSV")
        time.sleep(4)
        files = adb("shell", "ls", "/sdcard/Download").split()
        backup = next((f for f in files if f.startswith("enso-backup-") and f.endswith(".json")), None)
        table = next((f for f in files if f.startswith("enso-2") and f.endswith(".csv")), None)
        inside = adb("shell", "cat", f"/sdcard/Download/{backup}") if backup else ""
        rows = adb("shell", "cat", f"/sdcard/Download/{table}") if table else ""
        step("Download backup and Export as CSV save files in the phone's Downloads",
             '"habits"' in inside and "Read" in inside and "date,habit" in rows, seen,
             f"Downloads: {files}. Backup: {inside[:120]}. CSV: {rows[:80]}. Pill: {said}")

        xml = screen()
        tap("Erase all data", xml)
        found, xml = wait_for("Erase everything", seconds=10)
        erased = found is not None and tap("Erase everything", xml)
        time.sleep(2)
        # Back puts Settings back where it was scrolled to (down at Backup and data), so Reminder logs is above the
        # screen now: tap() scrolls up to it
        back()
        found, xml = wait_for("Reminder logs", "Something went wrong", seconds=15)
        time.sleep(2)  # the "erased" pill and the page settle first, or the tap lands on nothing
        found, xml = wait_for("Reminder logs", "Something went wrong", seconds=10)
        row = find("Reminder logs", xml, sized=False)
        tap("Reminder logs", xml)
        time.sleep(3)
        after = " | ".join(texts(screen()))[:400]
        focus = [line.strip() for line in adb("shell", "dumpsys", "window").splitlines() if "mCurrentFocus" in line][:1]
        found, xml = wait_for("No reminders today", seconds=20)
        if found is None:  # the tap missed while the screen moved: once more
            found, xml = wait_for("Reminder logs", seconds=10)
            if found:
                tap("Reminder logs", xml)
            found, xml = wait_for("No reminders today", seconds=20)
        step("Erase all data also clears the reminder logs", found == "No reminders today", xml,
             f"Erased: {erased}." + ("" if found else f"\nRow at {row}, screen {screen_size()}. 3 s after the tap: {after}. "
                                     f"Focus: {' '.join(focus)}\nApp log:\n" + app_errors()[-2000:]))

report()
