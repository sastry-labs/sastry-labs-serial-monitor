"""Tests without a window. Run: python -m unittest test_core"""
import queue
import tempfile
import threading
import time
import unittest
from pathlib import Path

import serial

import core
from core import Assembler, AutoLog, Line, Link, encode, parse_hex, plain


class FakeSerial:
    """A pretend modem on a pretend port. replies: {command: reply}."""
    replies = {b"AT\r\n": b"OK\r\n", b"ATI\r\n": b"Test modem 1.0\r\nOK\r\n", b"AT+CSQ\r\n": b"+CSQ: 21,0\r\n\r\nOK\r\n", b"BAD\r\n": b"ERROR\r\n"}
    present = True
    stuck = False
    last = None

    def __init__(self):
        self.port = self.baudrate = self.bytesize = self.parity = self.stopbits = None
        self.dtr = self.rts = None
        self.buffer, self.lock, self.written, self.is_open = b"", threading.Lock(), b"", False
        self.pins_at_open = None

    def open(self):
        if not type(self).present:
            raise serial.SerialException("could not open port 'COM7': FileNotFoundError(2, ...)")
        self.is_open, self.pins_at_open = True, (self.dtr, self.rts)
        type(self).last = self

    def feed(self, data):
        with self.lock:
            self.buffer += data

    @property
    def in_waiting(self):
        return len(self.buffer)

    def read(self, n):
        if not type(self).present:
            raise serial.SerialException("ClearCommError failed")
        if not self.buffer:
            time.sleep(0.005)
        with self.lock:
            out, self.buffer = self.buffer[:n], self.buffer[n:]
        return out

    def write(self, data):
        if type(self).stuck:
            raise serial.SerialTimeoutException("Write timeout")
        self.written += data
        self.feed(self.replies.get(bytes(data), b""))

    def close(self):
        self.is_open = False


class Lines(unittest.TestCase):
    def feed(self, *chunks, hexa=False):
        a = Assembler()
        a.hex = hexa
        out = []
        for i, c in enumerate(chunks):
            out += a.rx(i, c)
        return [bytes(x.raw) for x in out], a.open and bytes(a.open.raw)

    def test_line_ends(self):
        self.assertEqual(self.feed(b"a\r\nb\nc\rd"), ([b"a\r\n", b"b\n", b"c\r"], b"d"))
        self.assertEqual(self.feed(b"a\r", b"\nb"), ([b"a\r\n"], b"b"))
        self.assertEqual(self.feed(b"AT\r\r\nOK\r\n"), ([b"AT\r\r\n", b"OK\r\n"], None))
        self.assertEqual(self.feed(b"a\n\nb"), ([b"a\n", b"\n"], b"b"))

    def test_any_split_gives_the_same_lines(self):
        data = b"one\r\ntwo\n\r\nthree\rfour\r\r\nfive"
        whole = self.feed(data)
        for i in range(len(data)):
            for j in range(i, len(data)):
                self.assertEqual(self.feed(data[:i], data[i:j], data[j:]), whole)

    def test_time_is_the_first_byte(self):
        a = Assembler()
        a.rx(10, b"he")
        self.assertEqual(a.rx(20, b"llo\n")[0].t, 10)

    def test_endless_line_is_cut_and_nothing_lost(self):
        done, rest = self.feed(b"x" * 4500)
        self.assertEqual([len(x) for x in done] + [len(rest)], [2000, 2000, 500])

    def test_hex_view_splits_at_pauses(self):
        self.assertEqual(self.feed(b"\x01\x0a\x0d", b"\x02", hexa=True), ([b"\x01\x0a\x0d"], b"\x02"))
        a = Assembler()
        a.hex = True
        self.assertEqual(a.rx(0, b"\x01") + a.rx(0.01, b"\x02"), [])
        self.assertEqual(a.open.raw, b"\x01\x02")


class Text(unittest.TestCase):
    T = time.mktime((2026, 12, 23, 14, 32, 7, 0, 0, -1)) + 0.43

    def show(self, raw, kind="rx", is_hex=False, **o):
        return plain(Line(self.T, kind, raw, is_hex), **o)

    def test_timestamp_and_arrows(self):
        self.assertEqual(self.show(b"OK\r\n"), "23-12-2026, 14:32:07.43 -> OK\n")
        self.assertEqual(self.show(b"AT\r\n", "tx"), "23-12-2026, 14:32:07.43 <- AT\n")
        self.assertEqual(self.show(b"OK\r\n", timestamp=False), "OK\n")
        self.assertEqual(self.show(b"AT\r\n", "tx", timestamp=False), "<- AT\n")
        self.assertIsNone(self.show(b"AT\r\n", "tx", sent=False))

    def test_special_characters(self):
        show = lambda raw, **o: self.show(raw, timestamp=False, **o)
        self.assertEqual(show(b"OK\r\n", crlf=True), "OK<CR><LF>\n")
        self.assertEqual(show(b"a\x00\xffb\tc"), "a<00><FF>b\tc\n")
        self.assertEqual(show("25 °C ü 日".encode()), "25 °C ü 日\n")
        self.assertEqual(show(b"\x1b[0;32mI (31) boot\x1b[0m\r\n"), "I (31) boot\n")
        self.assertEqual(show(b"\x1b[0mx", crlf=True), "<1B>[0mx\n")
        self.assertEqual(show(b"\x01\x0a", hexa=True), "01 0A\n")
        self.assertEqual(self.show(b"\x01\x03", "tx", True, timestamp=False), "<- 01 03\n")
        for i in range(256):
            show(bytes([i]))

    def test_hex_input(self):
        for text in ("01 03 0a", "01030A", "0x01, 0x03,0x0A", " 1 3 A "):
            self.assertEqual(parse_hex(text), b"\x01\x03\x0a")
        for text in ("", "xyz", "123", "01 G0", "0x"):
            self.assertRaises(ValueError, parse_hex, text)

    def test_encode(self):
        self.assertEqual([encode("AT", e, False) for e in core.ENDINGS], [b"AT", b"AT\n", b"AT\r", b"AT\r\n"])
        self.assertEqual(encode("41", "CR+LF", True), b"A")
        self.assertEqual(encode("", "CR", False), b"\r")
        self.assertRaises(ValueError, encode, "", "None", False)


class Port(unittest.TestCase):
    def setUp(self):
        self.fake = type("Fake", (FakeSerial,), {})
        self.events = queue.Queue()

    def link(self, **o):
        link = Link("COM7", 115200, "8E1", lambda _, *e: self.events.put(e), factory=self.fake, retry=0.02, **o)
        link.start()
        self.addCleanup(link.close)
        return link

    def wait(self, kind):
        while True:
            e = self.events.get(timeout=3)
            if e[0] == kind:
                return e

    def test_send_receive_close(self):
        link = self.link(dtr=False, rts=False)
        self.assertEqual(self.wait("open"), ("open", False))
        s = self.fake.last
        self.assertEqual((s.baudrate, s.bytesize, s.parity, s.stopbits, s.pins_at_open), (115200, 8, "E", 1, (False, False)))
        link.write(b"AT\r\n")
        tx, rx = self.wait("tx"), self.wait("rx")
        self.assertEqual((tx[2], rx[2]), (b"AT\r\n", b"OK\r\n"))
        self.assertLessEqual(tx[1], rx[1])
        link.set_line(9600, "8N1")
        self.wait("note")
        self.assertEqual((s.baudrate, s.parity), (9600, "N"))
        link.close()
        self.wait("closed")
        self.assertFalse(s.is_open)

    def test_missing_port(self):
        self.fake.present = False
        self.link(reconnect=True)
        self.assertIn("not found", self.wait("failed")[1])
        self.wait("closed")

    def test_unplug_without_reconnect(self):
        self.link()
        self.wait("open")
        self.fake.present = False
        self.wait("lost")
        self.wait("closed")

    def test_unplug_with_reconnect(self):
        link = self.link(reconnect=True)
        self.wait("open")
        self.fake.present = False
        self.wait("lost")
        link.write(b"old")
        time.sleep(0.1)
        self.fake.present = True
        self.assertEqual(self.wait("open"), ("open", True))
        self.fake.present = False
        self.wait("lost")
        link.close()
        self.wait("closed")

    def test_device_not_accepting(self):
        link = self.link()
        self.wait("open")
        self.fake.stuck = True
        link.write(b"x")
        self.wait("unsent")
        self.fake.stuck = False
        link.write(b"AT\r\n")
        self.wait("rx")

    def test_long_write_is_complete(self):
        link = self.link()
        self.wait("open")
        link.write(bytes(range(256)) * 10)
        self.wait("tx")
        self.assertEqual(self.fake.last.written, bytes(range(256)) * 10)


class Files(unittest.TestCase):
    def setUp(self):
        d = tempfile.TemporaryDirectory()
        self.addCleanup(d.cleanup)
        self.dir = Path(d.name)

    def test_log_name_and_no_overwrite(self):
        a, b = AutoLog(self.dir / "logs", "COM7"), AutoLog(self.dir / "logs", "COM7")
        a.write("25 °C\n")
        a.close()
        b.close()
        self.assertNotEqual(a.path, b.path)
        self.assertRegex(a.path.name, r"^COM7_\d\d-\d\d-\d{4}_\d\d-\d\d-\d\d(_2)?\.log$")
        self.assertEqual(a.path.read_text("utf-8"), "25 °C\n")

    def test_settings(self):
        f = self.dir / "s.json"
        self.assertEqual(core.load_settings(f)["theme"], "dark")
        for bad in ("", "[]", "{", '{"theme": 5}', "null"):
            f.write_text(bad)
            self.assertEqual(core.load_settings(f)["theme"], "dark")
        core.save_json(f, {"theme": "light", "log_folder": "x", "sequence": {"lines": [{"command": "AT"}]}})
        s = core.load_settings(f)
        self.assertEqual((s["theme"], s["log_folder"], s["sequence"]["lines"][0]["delay"]), ("light", "x", "1000"))

    def test_sequence_files(self):
        t = self.dir / "a.txt"
        t.write_text("AT\n\nAT+CSQ\n")
        self.assertEqual([x["command"] for x in core.load_sequence(t)["lines"]], ["AT", "AT+CSQ"])
        j = self.dir / "a.json"
        for bad in ("[]", "{}", '{"lines": [1]}', "{"):
            j.write_text(bad)
            self.assertRaises(ValueError, core.load_sequence, j)

    def test_real_port_list(self):
        for name, label in core.ports():
            self.assertTrue(label.startswith(name))


if __name__ == "__main__":
    unittest.main()
