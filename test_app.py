"""Tests of the window with a pretend modem. Run: python -m unittest test_app
Set SHOTS to a folder to also save screenshots there."""
import json
import os
import tempfile
import time
import unittest
from pathlib import Path

import core
from app import SELECT, SETTINGS, App
from test_core import FakeSerial

PORTS = [("COM3", "COM3  Bluetooth link"), ("COM7", "COM7  USB-SERIAL CH340  (1A86:7523)")]


class Window(unittest.TestCase):
    def setUp(self):
        d = tempfile.TemporaryDirectory()
        self.addCleanup(d.cleanup)
        self.dir = Path(d.name)
        self.fake = type("Fake", (FakeSerial,), {})
        self.ports = list(PORTS)
        self.errors = []
        self.app = self.make()

    def make(self, license=False):
        if not license and not (self.dir / SETTINGS).exists():
            core.save_json(self.dir / SETTINGS, {"hide_license": True})
        app = App(self.dir, self.fake, lambda: list(self.ports))
        app.report_callback_exception = lambda *e: self.errors.append(e)
        self.until(lambda: app.known is not None, app)
        return app

    def tearDown(self):
        if not self.app.stopping:
            self.app.quit_app()
        self.assertEqual(self.errors, [])

    def until(self, test, app=None, seconds=5):
        end = time.time() + seconds
        while not test():
            self.assertLess(time.time(), end, "waited too long")
            (app or self.app).update()
            time.sleep(0.005)

    def pause(self, seconds):
        end = time.time() + seconds
        while time.time() < end:
            self.app.update()
            time.sleep(0.005)

    def connect(self):
        self.app.choose_port(PORTS[1][1])
        self.app.connect_click()
        self.until(lambda: self.app.state_name == "on")

    def screen(self):
        return self.app.text.get("1.0", "end-1c")

    def status(self):
        return self.app.status_label.cget("text")

    def sequence(self, *commands, delay="10", **o):
        self.app.put_sequence(core.clean_sequence({"lines": [{"command": c, "delay": delay} for c in commands]} | o))

    # ---- connection
    def test_starts_clean(self):
        a = self.app
        self.assertEqual((a.port_menu.get(), a.baud.get(), a.format.get(), a.state_name), (SELECT, "9600", "8N1", "off"))
        a.connect_click()
        self.assertEqual(self.status(), "Select a COM port first")
        self.assertEqual((a.start_button.cget("state"), a.next_button.cget("state")), ("normal", "disabled"))
        self.connect()
        a.baud.set("115200")
        a.line_changed()
        a.quit_app()
        saved = (self.dir / SETTINGS).read_text("utf-8")
        self.assertNotIn("COM7", saved)
        self.assertNotIn("115200", saved)
        self.app = self.make()
        self.assertEqual((self.app.port_menu.get(), self.app.baud.get(), self.app.port), (SELECT, "9600", ""))

    def test_send_receive_and_view(self):
        a = self.app
        self.connect()
        a.command.insert(0, "AT")
        a.send_click()
        self.until(lambda: "OK" in self.screen())
        self.assertRegex(self.screen(), r"\d\d-\d\d-\d{4}, \d\d:\d\d:\d\d\.\d\d <- AT\n\d\d-\d\d-\d{4}, \d\d:\d\d:\d\d\.\d\d -> OK\n$")
        self.assertEqual(a.command.get(), "")
        a.show_time.toggle()
        self.assertTrue(self.screen().endswith("<- AT\nOK\n"))
        a.show_crlf.toggle()
        self.assertTrue(self.screen().endswith("<- AT<CR><LF>\nOK<CR><LF>\n"))
        a.show_sent.toggle()
        self.assertNotIn("AT", self.screen())
        a.show_hex.toggle()
        self.assertTrue(self.screen().endswith("4F 4B 0D 0A\n"))
        a.clear()
        self.assertEqual(self.screen(), "")

    def test_partial_line_shows_at_once(self):
        a = self.app
        self.connect()
        a.show_time.deselect()
        a.clear()
        self.fake.last.feed(b"log")
        self.until(lambda: self.screen() == "log")
        self.fake.last.feed(b"in: ")
        self.until(lambda: self.screen() == "login: ")
        self.fake.last.feed(b"ok\r\nnext")
        self.until(lambda: self.screen() == "login: ok\nnext")
        a.redraw()
        self.assertEqual(self.screen(), "login: ok\nnext")
        a.command.insert(0, "x")
        a.send_click()
        self.until(lambda: self.screen() == "login: ok\nnext\n<- x\n")

    def test_messages_for_mistakes(self):
        a = self.app
        a.send_click()
        self.assertEqual(self.status(), "Connect to a COM port first")
        self.connect()
        a.send_hex.toggle()
        a.command.insert(0, "zz")
        a.send_click()
        self.assertIn("not hex", self.status())
        self.assertEqual(a.command.get(), "zz")
        a.command.delete(0, "end")
        a.command.insert(0, "01 03")
        a.send_click()
        self.until(lambda: "<- 01 03" in self.screen())
        self.assertEqual(self.fake.last.written, b"\x01\x03")
        a.baud.set("fast")
        a.line_changed()
        self.assertIn("baud rate", self.status())

    def test_open_fails(self):
        self.fake.present = False
        self.app.choose_port(PORTS[1][1])
        self.app.connect_click()
        self.until(lambda: self.app.state_name == "off")
        self.assertIn("not found", self.status())

    def test_unplug_and_reconnect(self):
        a = self.app
        a.reconnect.toggle()
        self.connect()
        self.fake.present = False
        self.until(lambda: a.state_name == "waiting")
        self.fake.present = True
        self.until(lambda: a.state_name == "on")
        self.assertIn("COM7 reconnected", self.screen())
        a.reconnect.toggle()
        self.fake.present = False
        self.until(lambda: a.state_name == "off")
        self.assertEqual(self.status(), "COM7 was disconnected")
        self.fake.present = True
        self.connect()
        a.connect_click()
        self.until(lambda: a.state_name == "off")
        self.assertTrue(self.screen().endswith("COM7 closed\n"))

    def test_port_list_keeps_the_choice(self):
        a = self.app
        a.choose_port(PORTS[1][1])
        a.port_menu.set(PORTS[1][1])
        self.ports.append(("COM12", "COM12  CP210x"))
        a.refresh()
        self.until(lambda: "Plugged in: COM12  CP210x" == self.status())
        self.assertEqual(a.port_menu.get(), PORTS[1][1])
        del self.ports[1]
        a.refresh()
        self.until(lambda: "not plugged in" in a.port_menu.get())
        self.ports.append(PORTS[1])
        self.until(lambda: a.port_menu.get() == PORTS[1][1])        # by the automatic refresh

    def test_history(self):
        a = self.app
        self.connect()
        for c in ("one", "two", "two"):
            a.command.insert(0, c)
            a.send_click()
        a.command.insert(0, "dra")
        got = []
        for step in (-1, -1, -1, 1, 1, 1):
            a.recall(step)
            got.append(a.command.get())
        self.assertEqual(got, ["two", "one", "one", "two", "dra", "dra"])

    # ---- logs
    def test_auto_log_and_save(self):
        a = self.app
        a.auto_check.toggle()
        self.connect()
        a.send_text("AT")
        self.until(lambda: "OK" in self.screen())
        self.fake.last.feed(b"no line end")
        self.until(lambda: "no line end" in self.screen())
        a.write_log(self.dir / "saved.log")
        self.assertEqual((self.dir / "saved.log").read_text("utf-8").rstrip("\n"), self.screen())
        a.connect_click()
        self.until(lambda: a.state_name == "off")
        logs = list((self.dir / "logs").glob("COM7_*.log"))
        self.assertEqual(len(logs), 1)
        self.assertEqual(logs[0].read_text("utf-8"), self.screen())

    def test_flood(self):
        a = self.app
        a.auto_check.toggle()
        self.connect()
        data = b"".join(b"line %06d abcdefghijklmnopqrstuvwxyz\r\n" % i for i in range(25000))
        start = time.time()
        self.fake.last.feed(data)
        self.until(lambda: a.received == len(data), seconds=30)
        self.speed = len(data) / (time.time() - start)
        print(f"\n{self.speed / 1000:.0f} kB/s")
        self.assertGreater(self.speed, 92160, "slower than 921600 baud")
        shown = self.screen().splitlines()
        self.assertTrue(shown[-1].endswith("line 024999 abcdefghijklmnopqrstuvwxyz"))
        self.assertLessEqual(len(shown), 21001)
        numbers = [int(x.split("line ")[1][:6]) for x in shown]
        self.assertEqual(numbers, list(range(numbers[0], 25000)))
        a.connect_click()
        self.until(lambda: a.state_name == "off")
        log = next((self.dir / "logs").glob("*.log")).read_text("utf-8")
        self.assertEqual(log.count(" -> line "), 25000)

    # ---- sequence
    def test_sequence_all_and_repeat(self):
        a = self.app
        self.connect()
        self.sequence("AT", "", "AT+CSQ", repeat_on=True, repeat="3")
        a.rows[0].on.select()
        a.start_click()
        self.assertEqual(a.start_button.cget("text"), "Stop")
        self.until(lambda: not a.job)
        self.assertEqual(self.status(), "Sequence finished")
        self.until(lambda: self.fake.last.written == b"AT\r\nAT+CSQ\r\n" * 3)

    def test_sequence_delay(self):
        self.connect()
        self.sequence("AT", "AT", "AT", delay="200")
        start = time.time()
        self.app.start_click()
        self.until(lambda: not self.app.job)
        self.assertTrue(0.39 <= time.time() - start < 0.8)      # never shorter than asked

    def test_sequence_waits_for_reply(self):
        a = self.app
        self.connect()
        self.sequence("AT", "BAD", "AT", wait_on=True)
        a.start_click()
        self.until(lambda: not a.job)
        self.assertEqual(self.status(), 'Sequence stopped: "ERROR" after "BAD"')
        self.assertEqual(self.fake.last.written, b"AT\r\nBAD\r\n")
        self.sequence("SILENT", "AT", wait_on=True, timeout="100")
        a.start_click()
        self.until(lambda: not a.job)
        self.assertIn('no "OK" after "SILENT"', self.status())

    def test_sequence_stop_and_unplug(self):
        a = self.app
        self.connect()
        self.sequence("AT", repeat_on=True, repeat="0")
        a.start_click()
        self.pause(0.2)
        self.assertTrue(a.job)
        a.start_click()
        self.assertFalse(a.job)
        a.start_click()
        a.remove_row(a.rows[0])             # deleting the active line must not break the run
        self.pause(0.1)
        self.fake.present = False
        self.until(lambda: a.state_name == "off")
        self.assertFalse(a.job)

    def test_sequence_one_by_one(self):
        a = self.app
        self.connect()
        self.sequence("A", "B", "C", auto=False)
        a.rows[1].on.deselect()
        for expected in (b"A\r\n", b"A\r\nC\r\n", b"A\r\nC\r\nA\r\n"):
            a.send_next()
            self.until(lambda: self.fake.last.written == expected)
        self.assertEqual(a.start_button.cget("state"), "disabled")

    def test_sequence_is_remembered(self):
        self.sequence("AT", "ATI", delay="250", wait_on=True)
        self.app.toggle_theme()
        self.app.quit_app()
        self.assertEqual(json.loads((self.dir / SETTINGS).read_text("utf-8"))["theme"], "light")
        self.app = self.make()
        self.assertEqual([(r.command.get(), r.delay.get()) for r in self.app.rows], [("AT", "250"), ("ATI", "250")])

    # ---- license
    def test_license(self):
        self.app.quit_app()
        (self.dir / SETTINGS).unlink()
        a = self.app = self.make(license=True)
        self.until(lambda: a.license)
        self.pause(0.5)
        text = a.license.text.get("1.0", "end")
        for part in (core.VERSION, "Free to use", "Copyright (c) 2026 Sastry Labs", 'WITHOUT WARRANTY OF ANY KIND',
                     "Chris Liechti", "Tom Schimansky", "Alberto Sottile", "Google Inc.", "OpenSSL", "Meta Platforms",
                     "Regents of the University", "PYTHON SOFTWARE FOUNDATION", "Bootloader Exception"):
            self.assertIn(part, text)
        self.shoot("license_dark", a.license)
        a.license.close()                   # not ticked: comes back
        a.quit_app()
        a = self.app = self.make()
        self.until(lambda: a.license)
        a.license.hide.toggle()
        a.license.close()
        a.quit_app()
        a = self.app = self.make()
        self.pause(0.6)
        self.assertIsNone(a.license)
        a.show_license()                    # the button still opens it
        self.assertTrue(a.license.hide.get())
        first = a.license
        a.show_license()
        self.assertIs(a.license, first)

    # ---- sizes
    def shoot(self, name, window=None):
        if os.environ.get("SHOTS"):
            from PIL import ImageGrab
            import ctypes
            window = window or self.app
            window.lift()
            self.pause(0.4)
            hwnd = ctypes.windll.user32.GetParent(window.winfo_id())
            ImageGrab.grab(window=hwnd).save(Path(os.environ["SHOTS"]) / f"{name}.png")

    def outside(self):
        """Visible widgets that stick out of their parent."""
        bad = []

        def walk(w):
            for c in w.winfo_children():
                if c.winfo_class() in ("Menu", "Toplevel") or not c.winfo_ismapped():
                    continue
                if c is self.app.list._parent_canvas:
                    continue                # its content scrolls
                if c.winfo_x() < -1 or c.winfo_y() < -1 or c.winfo_x() + c.winfo_width() > w.winfo_width() + 1 \
                        or c.winfo_y() + c.winfo_height() > w.winfo_height() + 1:
                    bad.append((str(c), c.winfo_geometry(), w.winfo_geometry()))
                walk(c)
        walk(self.app)
        return bad

    def test_window_sizes(self):
        a = self.app
        self.connect()
        self.sequence("AT", "AT+CSQ", "AT+CREG?", "AT+CGATT=1", "AT+CIFSR", delay="1000")
        for c in ("ATI", "AT+CSQ", "AT"):
            a.send_text(c)
            self.pause(0.05)
        boxes = {}
        for size in ("1100x700", "760x460", "900x600", "1700x950"):
            a.geometry(size)
            self.pause(0.6)
            self.assertEqual(self.outside(), [], size)
            boxes[size] = (a.box.winfo_width(), a.box.winfo_height(), a.command.winfo_width(), a.port_menu.winfo_width())
            self.shoot(f"dark_{size}")
        for small, big in zip(boxes["760x460"], boxes["1700x950"]):
            self.assertGreater(big, small)
        self.assertGreater(boxes["760x460"][1], 100)
        a.geometry("1100x700")
        a.toggle_theme()
        self.pause(0.5)
        self.shoot("light_1100x700")
        before = a.box.winfo_width()
        a.toggle_side()
        self.pause(0.4)
        self.assertGreater(a.box.winfo_width(), before + 200)
        self.assertEqual(self.outside(), [])
        self.shoot("light_no_side")
        a.toggle_side()
        self.pause(0.4)
        self.assertAlmostEqual(a.box.winfo_width(), before, delta=12)


if __name__ == "__main__":
    unittest.main()
