"""Sastry Labs Serial Monitor: everything except the window.

Link        one thread that owns the COM port
Assembler   turns the received bytes into lines
render      turns a line into the text on the screen and in the log
"""
import json
import os
import queue
import re
import sys
import threading
import time
from datetime import datetime
from pathlib import Path

import serial
from serial.tools import list_ports

NAME = "Sastry Labs Serial Monitor"
VERSION = "1.0.0"
BAUDS = ["9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600"]
FORMATS = ["8N1", "8E1", "8O1", "8N2", "7E1", "7O1"]
ENDINGS = {"None": b"", "LF": b"\n", "CR": b"\r", "CR+LF": b"\r\n"}


def stamp(t):
    d = datetime.fromtimestamp(t)
    return f"{d:%d-%m-%Y, %H:%M:%S}.{d.microsecond // 10000:02d}"


# ---- ports

def ports():
    """[(name, label)] of the COM ports, lowest number first."""
    def order(p):
        return int("".join(c for c in p.device if c.isdigit()) or 0)
    out = []
    for p in sorted(list_ports.comports(), key=order):
        text = (p.description or "").replace(f"({p.device})", "").strip()
        label = p.device + (f"  {text}" if text and text != "n/a" else "")
        if p.vid is not None:
            label += f"  ({p.vid:04X}:{p.pid:04X})"
        out.append((p.device, label))
    return out


def explain(e):
    text = str(e)
    if "denied" in text.lower() or "PermissionError" in text:
        return "The port is in use by another program"
    if "FileNotFound" in text:
        return "The port was not found. Is the device plugged in?"
    return f"The port can't be opened: {text}"


class Link(threading.Thread):
    """Owns the COM port. Calls emit(link, kind, *data) from its own thread:

    open(again)  failed(text)  lost(text)  closed()  rx(t, data)  tx(t, data, is_hex)  note(text)  unsent(text)
    """
    CHUNK = 512

    def __init__(self, port, baud, fmt, emit, dtr=True, rts=True, reconnect=False, factory=serial.Serial, retry=0.5):
        super().__init__(daemon=True)
        self.port, self.baud, self.fmt, self.dtr, self.rts = port, baud, fmt, dtr, rts
        self.reconnect, self.factory, self.retry = reconnect, factory, retry
        self.send_event = emit
        self.jobs = queue.Queue()
        self.closing = threading.Event()

    # ---- called from the window
    def write(self, data, is_hex=False):
        self.jobs.put(("write", data, is_hex))

    def set_line(self, baud, fmt):
        self.baud, self.fmt = baud, fmt
        self.jobs.put(("line",))

    def set_pins(self, dtr, rts):
        self.dtr, self.rts = dtr, rts
        self.jobs.put(("pins",))

    def close(self):
        self.closing.set()

    # ---- the thread
    def emit(self, kind, *data):
        self.send_event(self, kind, *data)

    def run(self):
        again = False
        try:
            while not self.closing.is_set():
                try:
                    s = self.open_port()
                except (serial.SerialException, OSError, ValueError) as e:
                    if not again:
                        self.emit("failed", explain(e))
                        return
                    self.closing.wait(self.retry)
                    if not self.reconnect:
                        return
                    continue
                self.emit("open", again)
                again = True
                try:
                    self.serve(s)
                except (serial.SerialException, OSError) as e:
                    self.emit("lost", str(e))
                finally:
                    try:
                        s.close()
                    except (serial.SerialException, OSError):
                        pass
                if not self.reconnect:
                    return
                while not self.jobs.empty():        # what was waiting is not for the restarted device
                    self.jobs.get_nowait()
                self.closing.wait(self.retry)
        finally:
            self.emit("closed")

    def open_port(self):
        s = self.factory()
        s.port, s.timeout = self.port, 0.01
        s.dtr, s.rts = self.dtr, self.rts           # set before opening, so an "off" pin never pulses on
        self.apply_line(s)
        s.open()
        try:
            s.set_buffer_size(rx_size=65536)
        except (AttributeError, serial.SerialException):
            pass
        return s

    def apply_line(self, s):
        s.baudrate = self.baud
        s.bytesize, s.parity, s.stopbits = int(self.fmt[0]), self.fmt[1], int(self.fmt[2])
        s.write_timeout = 2 + self.CHUNK * 12 / self.baud

    def serve(self, s):
        while not self.closing.is_set():
            try:
                while not self.closing.is_set():
                    self.do(s, self.jobs.get_nowait())
            except queue.Empty:
                pass
            data = s.read(1)
            if data:
                t = time.time()
                n = s.in_waiting
                self.emit("rx", t, data + s.read(n) if n else data)

    def do(self, s, job):
        if job[0] == "write":
            _, data, is_hex = job
            t = time.time()
            try:
                for i in range(0, len(data), self.CHUNK):
                    s.write(data[i:i + self.CHUNK])
            except serial.SerialTimeoutException:
                self.emit("unsent", "Not sent: the device is not accepting data")
                return
            self.emit("tx", t, data, is_hex)
            return
        try:
            if job[0] == "line":
                self.apply_line(s)
                self.emit("note", f"Changed to {self.baud} {self.fmt}")
            else:
                s.dtr, s.rts = self.dtr, self.rts
        except (serial.SerialException, ValueError) as e:
            self.emit("note", f"The port refused the setting: {e}")


# ---- lines

class Line:
    __slots__ = ("t", "kind", "raw", "hex")

    def __init__(self, t, kind, raw=b"", is_hex=False):
        self.t, self.kind, self.raw, self.hex = t, kind, raw, is_hex


class Assembler:
    """Collects received bytes into lines. The time of a line is the time of its first byte.

    A line ends at LF, CR or CR LF. In hex view a pause ends it instead, because binary data has no line ends."""
    MAX = 2000
    GAP = 0.03
    TOKENS = re.compile(rb"[^\r\n]+|\r+\n?|\n")

    def __init__(self):
        self.open, self.hex, self.last = None, False, 0

    def rx(self, t, data):
        """Returns the lines that are now complete; the rest stays in self.open."""
        done = []
        if self.hex:
            if self.open and t - self.last > self.GAP:
                done += self.flush()
            self.add(t, data, done)
        else:
            for token in self.TOKENS.findall(data):
                # A CR may be the first half of a CR LF, so it ends the line only when something else follows.
                if self.open and self.open.raw.endswith(b"\r") and token[:1] not in b"\r\n":
                    done += self.flush()
                self.add(t, token, done)
                if token.endswith(b"\n"):
                    done += self.flush()
        self.last = t
        return done

    def add(self, t, data, done):
        while data:
            if self.open is None:
                self.open = Line(t, "rx")
            room = self.MAX - len(self.open.raw)
            self.open.raw += data[:room]
            data = data[room:]
            if data:
                done += self.flush()

    def flush(self):
        line, self.open = self.open, None
        return [line] if line else []


# ---- text

ANSI = re.compile(r"\x1b\[[0-9;?]*[ -/]*[@-~]")
NAMES = {"\r": "<CR>", "\n": "<LF>"}
SPECIAL = re.compile(r"([\x00-\x08\x0a-\x1f\x7f-\x9f\udc80-\udcff]+)")


def readable(raw):
    """[(text, is_special)]. Bytes that are not text are shown as <hex>."""
    out = []
    for i, part in enumerate(SPECIAL.split(raw.decode("utf-8", "surrogateescape"))):
        if not part:
            continue
        if i % 2:
            part = "".join(NAMES.get(c) or f"<{ord(c) - 0xDC00 if ord(c) > 0xDC00 else ord(c):02X}>" for c in part)
        out.append((part, bool(i % 2)))
    return out


def render(line, timestamp=True, sent=True, crlf=False, hexa=False):
    """[(text, tag)] of one line without its line end, or None if it is hidden."""
    if line.kind == "tx" and not sent:
        return None
    out = [(stamp(line.t) + " ", "time")] if timestamp else []
    if line.kind == "info":
        return out + [("-- " + line.raw.decode("utf-8"), "info")]
    if line.kind == "tx":
        out.append(("<- ", "tx"))
    elif timestamp:
        out.append(("-> ", "rx"))
    if hexa or line.hex:
        return out + [(line.raw.hex(" ").upper(), line.kind)]
    raw = line.raw
    if not crlf:
        raw = ANSI.sub("", raw.rstrip(b"\r\n").decode("utf-8", "surrogateescape")).encode("utf-8", "surrogateescape")
    return out + [(text, "special" if special else line.kind) for text, special in readable(raw)]


def plain(line, **options):
    parts = render(line, **options)
    return None if parts is None else "".join(text for text, _ in parts) + "\n"


# ---- sending

def parse_hex(text):
    """'01 03 0A', '01030A' and '0x01, 0x03' are all fine. Raises ValueError with a message for the user."""
    out = b""
    for part in re.split(r"[\s,;:]+", text.strip()):
        digits = re.sub(r"^0[xX]", "", part)
        if not digits:
            continue
        if not re.fullmatch(r"[0-9a-fA-F]+", digits):
            raise ValueError(f'"{part}" is not hex. Example: 01 03 00 0A')
        if len(digits) == 1:
            digits = "0" + digits
        if len(digits) % 2:
            raise ValueError(f'"{part}" has an odd number of hex digits')
        out += bytes.fromhex(digits)
    if not out:
        raise ValueError("Type the bytes to send. Example: 01 03 00 0A")
    return out


def encode(text, ending, is_hex):
    """The bytes to send. Hex is sent exactly as typed, without a line ending."""
    if is_hex:
        return parse_hex(text)
    data = text.encode("utf-8") + ENDINGS[ending]
    if not data:
        raise ValueError("Nothing to send")
    return data


# ---- files

class AutoLog:
    def __init__(self, folder, port):
        folder = Path(folder)
        folder.mkdir(parents=True, exist_ok=True)
        base = f"{port}_{datetime.now():%d-%m-%Y_%H-%M-%S}"
        n = 1
        while True:
            self.path = folder / (f"{base}.log" if n == 1 else f"{base}_{n}.log")
            try:
                self.file = open(self.path, "x", encoding="utf-8")
                break
            except FileExistsError:
                n += 1

    def write(self, text):
        self.file.write(text)
        self.file.flush()

    def close(self):
        self.file.close()


def load_sequence(path):
    """A saved sequence, or a text file with one command per line."""
    text = Path(path).read_text("utf-8-sig")
    if Path(path).suffix.lower() == ".json":
        return clean_sequence(json.loads(text))
    return clean_sequence({"lines": [{"command": c} for c in text.splitlines() if c.strip()]})


def clean_sequence(d):
    """Checks a sequence from a file. Raises ValueError if it is not one."""
    if not isinstance(d, dict) or not isinstance(d.get("lines"), list):
        raise ValueError("This is not a saved sequence")
    out = {"lines": []}
    for x in d["lines"]:
        if not isinstance(x, dict):
            raise ValueError("This is not a saved sequence")
        out["lines"].append({"on": bool(x.get("on", True)), "command": str(x.get("command", "")),
                             "delay": str(x.get("delay", 1000))})
    for key, default in (("auto", True), ("repeat_on", False), ("wait_on", False)):
        out[key] = bool(d.get(key, default))
    for key, default in (("repeat", "1"), ("wait", "OK"), ("timeout", "5000"), ("stop", "ERROR")):
        out[key] = str(d.get(key, default))
    if d.get("ending") in ENDINGS:
        out["ending"] = d["ending"]
    if isinstance(d.get("hex"), bool):
        out["hex"] = d["hex"]
    return out


LICENSE_POINTS = [
    ("Free to use", "Use it at home, at work and in commercial projects. There is nothing to pay, register or link to."),
    ("Free to change and share", "You may copy, change, share and sell it, also as part of your own product."),
    ("One condition", "Keep the copyright notice and the license text below with every copy or substantial part of it."),
    ("No warranty", "The software is provided \"as is\". Sastry Labs is not liable for any damage or loss of data from its use."),
    ("Other software inside", "It is built with Python, Tcl/Tk, pySerial, CustomTkinter, darkdetect, packaging, PyInstaller and the "
                              "Roboto font. Their licenses are at the end of this text."),
]


def license_text(name="LICENSE"):
    return resource(name).read_text("utf-8").strip()


def resource(name):
    """A file that is packed into the .exe."""
    return Path(getattr(sys, "_MEIPASS", app_folder())) / name


def app_folder():
    return Path(sys.executable if getattr(sys, "frozen", False) else __file__).resolve().parent


def data_folder():
    """Next to the program, so that everything moves together. If that is write-protected: the user's AppData."""
    here = app_folder()
    try:
        probe = here / f".write_test_{os.getpid()}"
        probe.touch()
        probe.unlink()
        return here
    except OSError:
        folder = Path(os.environ.get("APPDATA", Path.home())) / NAME
        folder.mkdir(parents=True, exist_ok=True)
        return folder


def load_settings(path):
    """What is remembered between starts. Never the port or its settings."""
    out = {"theme": "dark", "hide_license": False, "log_folder": "", "sequence": None}
    try:
        d = json.loads(Path(path).read_text("utf-8"))
        if d.get("theme") in ("dark", "light"):
            out["theme"] = d["theme"]
        out["hide_license"] = d.get("hide_license") is True
        if isinstance(d.get("log_folder"), str):
            out["log_folder"] = d["log_folder"]
        out["sequence"] = clean_sequence(d["sequence"])
    except (OSError, ValueError, KeyError, AttributeError):
        pass
    return out


def save_json(path, d):
    path = Path(path)
    temp = path.with_name(path.name + ".tmp")
    temp.write_text(json.dumps(d, indent=1, ensure_ascii=False), "utf-8")
    temp.replace(path)
