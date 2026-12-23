"""Sastry Labs Serial Monitor: the window."""
import json
import os
import queue
import sys
import threading
import time
import tkinter as tk
from collections import deque
from pathlib import Path
from tkinter import filedialog

import customtkinter as ctk
import serial

import core
from core import NAME, VERSION

# colours: (light theme, dark theme)
WINDOW, PANEL, FIELD = ("#eef0f3", "#1b1d21"), ("#f8f9fa", "#22252a"), ("#ffffff", "#141619")
BORDER, TEXT, MUTED = ("#c9ced6", "#3a3e45"), ("#22252a", "#e4e6ea"), ("#5e646e", "#9ba1ab")
BLUE, BLUE_HOVER, HOVER = ("#1f6fb8", "#2670b5"), ("#185a96", "#2f80ca"), ("#e2e6eb", "#30343a")
GOOD, WARN, BAD = ("#3b6d11", "#97c459"), ("#854f0b", "#ef9f27"), ("#b3261e", "#f28b82")
TAGS = {"time": MUTED, "info": MUTED, "tx": ("#185fa5", "#85b7eb"), "rx": TEXT, "special": WARN}
SELECT = "Select a COM port"
MAX_STORED = 100000                 # lines kept for "Save log"; the auto log keeps all
MAX_SHOWN = 20000                   # lines on the screen
SETTINGS = "Sastry_Labs_Serial_Monitor_settings.json"


def button(master, text, command, main=False, width=70, **o):
    colours = dict(fg_color=BLUE, hover_color=BLUE_HOVER, text_color="white", border_width=0) if main else \
        dict(fg_color=PANEL, hover_color=HOVER, text_color=TEXT, border_width=1, border_color=BORDER)
    return ctk.CTkButton(master, text=text, command=command, width=width, height=30, corner_radius=6, **colours, **o)


def entry(master, width=60, **o):
    return ctk.CTkEntry(master, width=width, height=30, corner_radius=6, border_width=1, fg_color=FIELD,
                        border_color=BORDER, text_color=TEXT, placeholder_text_color=MUTED, **o)


def menu(master, values, width, **o):
    return ctk.CTkOptionMenu(master, values=values, width=width, height=30, corner_radius=6, dynamic_resizing=False,
                             fg_color=FIELD, button_color=BORDER, button_hover_color=HOVER, text_color=TEXT,
                             text_color_disabled=TEXT, dropdown_fg_color=PANEL, dropdown_hover_color=HOVER, dropdown_text_color=TEXT, **o)


def check(master, text, on=False, command=None):
    c = ctk.CTkCheckBox(master, text=text, command=command, width=20, checkbox_width=18, checkbox_height=18,
                        corner_radius=4, border_width=1, border_color=MUTED, fg_color=BLUE, hover_color=BLUE_HOVER,
                        text_color=TEXT)
    if on:
        c.select()
    return c


def caption(master, text):
    return ctk.CTkLabel(master, text=text, text_color=MUTED, height=16, font=ctk.CTkFont(size=11), anchor="w")


def set_text(widget, text):
    widget.delete(0, "end")
    widget.insert(0, text)


class Flow(ctk.CTkFrame):
    """A row of widgets that continues on the next line when the window is narrow."""

    def __init__(self, master):
        super().__init__(master, fg_color="transparent", height=30)
        self.items = []
        self.bind("<Configure>", lambda e: self.arrange(e.width))

    def add(self, *widgets):
        self.items += widgets

    def arrange(self, width):
        k = self._get_widget_scaling()
        gap, x, y = round(12 * k), 0, 0
        high = max(w.winfo_reqheight() for w in self.items)
        for w in self.items:
            if x and x + w.winfo_reqwidth() > width:
                x, y = 0, y + high + round(6 * k)
            w.place_configure(x=x, y=y + (high - w.winfo_reqheight()) // 2)
            x += w.winfo_reqwidth() + gap
        height = round((y + high) / k)
        if abs(height - self.cget("height")) > 1:
            self.configure(height=height)


class Row:
    """One line of the command sequence."""

    def __init__(self, app, master, on=True, command="", delay="1000"):
        self.app = app
        self.frame = ctk.CTkFrame(master, fg_color="transparent")
        self.frame.columnconfigure(1, weight=1)
        self.on = check(self.frame, "", on)
        self.command = entry(self.frame, 60, font=app.mono)
        self.delay = entry(self.frame, 58)
        self.command.insert(0, command)
        self.delay.insert(0, delay)
        self.command.bind("<Return>", lambda e: self.send())
        self.on.grid(row=0, column=0)
        self.command.grid(row=0, column=1, sticky="ew", padx=(2, 4))
        self.delay.grid(row=0, column=2, padx=(0, 4))
        button(self.frame, "Send", self.send, width=46).grid(row=0, column=3, padx=(0, 4))
        button(self.frame, "✕", lambda: app.remove_row(self), width=28).grid(row=0, column=4)
        self.frame.pack(fill="x", pady=2)

    def send(self):
        self.app.send_text(self.command.get())

    def mark(self, on):
        if self.command.winfo_exists():
            self.command.configure(border_color=BLUE if on else BORDER)


class License(ctk.CTkToplevel):
    """The license, shown at the start until "Don't show again" is ticked."""

    def __init__(self, app):
        super().__init__(app, fg_color=WINDOW)
        self.app = app
        self.title("License information")
        k = self._get_window_scaling()
        w, h = 620, 480
        x = app.winfo_rootx() + (app.winfo_width() - round(w * k)) // 2
        y = app.winfo_rooty() + (app.winfo_height() - round(h * k)) // 2
        self.geometry(f"{w}x{h}+{max(x, 0)}+{max(y, 0)}")
        self.minsize(420, 260)
        self.transient(app)
        self.after(250, lambda: self.iconbitmap(str(core.resource("icon.ico"))))    # CustomTkinter sets its own after 200 ms
        self.columnconfigure(0, weight=1)
        self.rowconfigure(0, weight=1)

        box = ctk.CTkTextbox(self, fg_color=FIELD, border_color=BORDER, border_width=1, corner_radius=6, text_color=TEXT,
                             wrap="word", font=ctk.CTkFont(size=13))
        box.grid(row=0, column=0, columnspan=2, sticky="nsew", padx=12, pady=(12, 8))
        self.text = t = box._textbox
        size = round(13 * k)
        t.tag_configure("title", font=("Roboto", -round(16 * k), "bold"), spacing3=size // 2)
        t.tag_configure("head", font=("Roboto", -size, "bold"), spacing1=size // 2)
        t.tag_configure("body", lmargin1=round(20 * k), lmargin2=round(20 * k))
        t.insert("end", f"{NAME} {VERSION}\n", "title")
        for i, (head, body) in enumerate(core.LICENSE_POINTS, 1):
            t.insert("end", f"{i})  {head}\n", "head", body + "\n", "body")
        t.insert("end", "\nLicense text\n", "head", core.license_text() + "\n", "body")
        t.insert("end", "\n" + core.license_text("THIRD_PARTY_LICENSES.txt"), "body")
        t.configure(state="disabled")

        self.hide = check(self, "Don't show again", app.settings["hide_license"])
        self.hide.grid(row=1, column=0, sticky="w", padx=12, pady=(0, 12))
        button(self, "Close", self.close, main=True, width=90).grid(row=1, column=1, padx=12, pady=(0, 12))
        self.protocol("WM_DELETE_WINDOW", self.close)
        self.bind("<Escape>", lambda e: self.close())
        self.after(50, self.focus_set)

    def close(self):
        self.app.settings["hide_license"] = bool(self.hide.get())
        self.app.save_settings()
        self.destroy()


class App(ctk.CTk):
    def __init__(self, folder=None, factory=serial.Serial, ports=core.ports):
        self.folder = Path(folder) if folder else core.data_folder()
        self.settings = core.load_settings(self.folder / SETTINGS)
        ctk.set_appearance_mode(self.settings["theme"])
        super().__init__(fg_color=WINDOW)
        self.factory, self.list_ports = factory, ports
        self.log_folder = self.settings["log_folder"] or str(self.folder / "logs")
        self.link, self.state_name = None, "off"
        self.events = queue.Queue()
        self.lines, self.asm, self.shown = deque(maxlen=MAX_STORED), core.Assembler(), 0
        self.auto_log = None
        self.sent = self.received = 0
        self.names, self.port, self.known = {}, "", None
        self.history, self.at, self.draft = [], 0, ""
        self.rows, self.job, self.next_row = [], None, None
        self.scan_now, self.stopping = threading.Event(), False

        self.title(NAME)
        self.iconbitmap(str(core.resource("icon.ico")))
        self.geometry("1100x700")
        self.minsize(760, 460)
        self.mono = ctk.CTkFont("Consolas", 14)
        self.protocol("WM_DELETE_WINDOW", self.quit_app)
        self.build()
        self.colour()
        if self.settings["sequence"]:
            self.put_sequence(self.settings["sequence"])
        else:
            for _ in range(5):
                self.add_row()
        self.show_sequence()
        self.show_state()
        threading.Thread(target=self.scan_loop, daemon=True).start()
        self.tick()
        self.license = None
        if not self.settings["hide_license"]:
            self.after(300, self.show_license)

    def report_callback_exception(self, kind, value, trace):
        self.status(f"Internal error: {kind.__name__}: {value}", BAD)
        if sys.stderr:
            super().report_callback_exception(kind, value, trace)

    # ---- layout
    def build(self):
        self.columnconfigure(0, weight=1)
        self.rowconfigure(2, weight=1)

        head = ctk.CTkFrame(self, fg_color="transparent")
        head.grid(row=0, column=0, sticky="ew", padx=12, pady=(8, 0))
        head.columnconfigure(0, weight=1)
        ctk.CTkLabel(head, text=NAME, text_color=TEXT, font=ctk.CTkFont(size=16, weight="bold"), anchor="w").grid(
            row=0, column=0, sticky="w")
        self.side_button = button(head, "Hide sequence", self.toggle_side, width=112)
        button(head, "License", self.show_license, width=70).grid(row=0, column=1)
        self.side_button.grid(row=0, column=2, padx=8)
        self.theme_button = button(head, "", self.toggle_theme, width=96)
        self.theme_button.grid(row=0, column=3)

        top = ctk.CTkFrame(self, fg_color="transparent")
        top.grid(row=1, column=0, sticky="ew", padx=12, pady=8)
        top.columnconfigure(0, weight=1)
        for i, text in enumerate(("COM port", "", "", "Baud rate", "Data / parity / stop")):
            if text:
                caption(top, text).grid(row=0, column=i, sticky="w", padx=(0, 8))
        self.port_menu = menu(top, [SELECT], 180, command=self.choose_port)
        self.port_menu.set(SELECT)
        self.port_menu.grid(row=1, column=0, sticky="ew", padx=(0, 6))
        self.refresh_button = button(top, "Refresh", self.refresh, width=66)
        self.refresh_button.grid(row=1, column=1, padx=(0, 8))
        self.auto_refresh = check(top, "Auto", True, self.scan_now.set)
        self.auto_refresh.grid(row=1, column=2, padx=(0, 12))
        self.baud = ctk.CTkComboBox(top, values=core.BAUDS, width=100, height=30, corner_radius=6, border_width=1,
                                    fg_color=FIELD, border_color=BORDER, button_color=BORDER, button_hover_color=HOVER,
                                    text_color=TEXT, dropdown_fg_color=PANEL, dropdown_hover_color=HOVER,
                                    dropdown_text_color=TEXT, command=lambda _: self.line_changed())
        self.baud.set("9600")
        self.baud.bind("<Return>", lambda e: self.line_changed())
        self.baud.bind("<FocusOut>", lambda e: self.line_changed())
        self.baud.grid(row=1, column=3, sticky="w", padx=(0, 8))
        self.format = menu(top, core.FORMATS, 76, command=lambda _: self.line_changed())
        self.format.grid(row=1, column=4, sticky="w", padx=(0, 12))
        self.connect_button = button(top, "Connect", self.connect_click, main=True, width=104)
        self.connect_button.grid(row=1, column=5)
        self.used_line = (9600, "8N1")

        self.pane = tk.PanedWindow(self, orient="horizontal", bd=0, sashwidth=8, sashrelief="flat")
        self.pane.grid(row=2, column=0, sticky="nsew", padx=12)
        self.build_main()
        self.build_side()
        k = self._get_window_scaling()
        self.pane.add(self.main, minsize=round(400 * k), stretch="always")
        self.pane.add(self.side, minsize=round(290 * k), width=round(340 * k), stretch="never")

        foot = ctk.CTkFrame(self, fg_color="transparent")
        foot.grid(row=3, column=0, sticky="ew", padx=12, pady=(4, 6))
        foot.columnconfigure(0, weight=1)
        self.status_label = ctk.CTkLabel(foot, text="", anchor="w", height=20, width=50)
        self.status_label.grid(row=0, column=0, sticky="ew")
        self.count_label = ctk.CTkLabel(foot, text="", text_color=MUTED, height=20)
        self.count_label.grid(row=0, column=1, padx=(12, 0))

    def build_main(self):
        self.main = main = ctk.CTkFrame(self.pane, fg_color=WINDOW, bg_color=WINDOW, corner_radius=0)
        main.columnconfigure(0, weight=1)
        main.rowconfigure(1, weight=1)

        line = ctk.CTkFrame(main, fg_color="transparent")
        line.grid(row=0, column=0, sticky="ew", pady=(0, 8))
        line.columnconfigure(0, weight=1)
        caption(line, "Command").grid(row=0, column=0, sticky="w")
        caption(line, "Line ending").grid(row=0, column=2, sticky="w")
        self.command = entry(line, 100, font=self.mono, placeholder_text="Type a command, Enter to send")
        self.command.grid(row=1, column=0, sticky="ew", padx=(0, 8))
        self.command.bind("<Return>", lambda e: self.send_click())
        self.command.bind("<Up>", lambda e: self.recall(-1))
        self.command.bind("<Down>", lambda e: self.recall(1))
        self.send_hex = check(line, "Hex", command=self.hex_changed)
        self.send_hex.grid(row=1, column=1, padx=(0, 8))
        self.ending = menu(line, list(core.ENDINGS), 84)
        self.ending.set("CR+LF")
        self.ending.grid(row=1, column=2, padx=(0, 8))
        button(line, "Send", self.send_click, main=True, width=76).grid(row=1, column=3)

        self.box = ctk.CTkTextbox(main, font=self.mono, fg_color=FIELD, border_color=BORDER, border_width=1, corner_radius=6,
                                  text_color=TEXT, wrap="char", height=60, width=100)
        self.box.grid(row=1, column=0, sticky="nsew")
        self.text = self.box._textbox               # the plain Tk widget: takes many pieces in one insert
        self.text.configure(state="disabled")
        self.text.mark_set("open", "1.0")
        self.text.mark_gravity("open", "left")
        self.text.bind("<Button-1>", lambda e: self.text.focus_set())
        self.text.bind("<Control-a>", self.select_all)
        self.popup = tk.Menu(self, tearoff=False)
        self.popup.add_command(label="Copy", command=lambda: self.text.event_generate("<<Copy>>"))
        self.popup.add_command(label="Select all", command=self.select_all)
        self.popup.add_command(label="Clear", command=self.clear)
        self.text.bind("<Button-3>", lambda e: self.popup.tk_popup(e.x_root, e.y_root))

        flow = Flow(main)
        flow.grid(row=2, column=0, sticky="ew", pady=(8, 0))
        self.show_time = check(flow, "Timestamp", True, self.redraw)
        self.show_sent = check(flow, "Show sent", True, self.redraw)
        self.show_crlf = check(flow, "Show CR/LF", False, self.redraw)
        self.show_hex = check(flow, "Hex view", False, self.hex_view_changed)
        self.autoscroll = check(flow, "Autoscroll", True, lambda: self.autoscroll.get() and self.text.see("end"))
        self.reconnect = check(flow, "Reconnect", False, self.reconnect_changed)
        self.dtr = check(flow, "DTR", True, self.pins_changed)
        self.rts = check(flow, "RTS", True, self.pins_changed)
        flow.add(self.show_time, self.show_sent, self.show_crlf, self.show_hex, self.autoscroll, self.reconnect,
                 self.dtr, self.rts)

        files = Flow(main)
        files.grid(row=3, column=0, sticky="ew", pady=(6, 0))
        self.auto_check = check(files, "Auto log to file", False, self.auto_log_changed)
        files.add(button(files, "Save log", self.save_log, width=80), button(files, "Clear", self.clear, width=64),
                  self.auto_check, button(files, "Log folder", self.choose_folder, width=84),
                  button(files, "Open folder", self.open_folder, width=90))

    def build_side(self):
        self.side = side = ctk.CTkFrame(self.pane, fg_color=PANEL, bg_color=WINDOW, border_color=BORDER, border_width=1, corner_radius=8)
        side.columnconfigure(0, weight=1)
        side.rowconfigure(2, weight=1)
        ctk.CTkLabel(side, text="Command sequence", text_color=TEXT, font=ctk.CTkFont(size=13, weight="bold"),
                     anchor="w").grid(row=0, column=0, sticky="ew", padx=12, pady=(8, 0))
        caption(side, "Tick the lines to send. Delay after each line in ms.").grid(
            row=1, column=0, sticky="ew", padx=12)
        self.list = ctk.CTkScrollableFrame(side, fg_color="transparent", height=60, width=100)
        self.list.grid(row=2, column=0, sticky="nsew", padx=4, pady=4)

        low = ctk.CTkFrame(side, fg_color="transparent")
        low.grid(row=3, column=0, sticky="ew", padx=12, pady=(0, 10))
        for i in range(4):
            low.columnconfigure(i, weight=1, uniform="side")
        button(low, "Add line", self.add_row, width=40).grid(row=0, column=0, columnspan=2, sticky="ew", padx=(0, 3))
        button(low, "Load", self.load_click, width=40).grid(row=0, column=2, sticky="ew", padx=3)
        button(low, "Save", self.save_click, width=40).grid(row=0, column=3, sticky="ew", padx=(3, 0))

        o = ctk.CTkFrame(low, fg_color="transparent")
        o.grid(row=1, column=0, columnspan=4, sticky="ew", pady=8)
        o.columnconfigure(3, weight=1)
        self.auto_send = check(o, "Auto send all", True, self.show_sequence)
        self.auto_send.grid(row=0, column=0, columnspan=4, sticky="w", pady=2)
        self.repeat_on = check(o, "Repeat")
        self.repeat = entry(o, 60)
        self.repeat_on.grid(row=1, column=0, sticky="w", pady=2)
        self.repeat.grid(row=1, column=1, padx=6)
        caption(o, "times, 0 = until stopped").grid(row=1, column=2, columnspan=2, sticky="w")
        self.wait_on = check(o, "Wait for")
        self.wait_text = entry(o, 60, font=self.mono)
        self.timeout = entry(o, 60)
        self.wait_on.grid(row=2, column=0, sticky="w", pady=2)
        self.wait_text.grid(row=2, column=1, padx=6)
        caption(o, "at most, ms").grid(row=2, column=2, sticky="w")
        self.timeout.grid(row=2, column=3, sticky="w", padx=6)
        caption(o, "and stop on").grid(row=3, column=0, sticky="e", pady=2)
        self.stop_text = entry(o, 60, font=self.mono)
        self.stop_text.grid(row=3, column=1, padx=6)
        for w, text in ((self.repeat, "1"), (self.wait_text, "OK"), (self.timeout, "5000"), (self.stop_text, "ERROR")):
            w.insert(0, text)
        self.start_button = button(low, "Start", self.start_click, main=True, width=60)
        self.start_button.grid(row=2, column=0, columnspan=2, sticky="ew", padx=(0, 3))
        self.next_button = button(low, "Send next", self.send_next, width=60)
        self.next_button.grid(row=2, column=2, columnspan=2, sticky="ew", padx=(3, 0))

    # ---- theme
    def colour(self):
        dark = self.settings["theme"] == "dark"
        self.pane.configure(bg=WINDOW[dark])
        for tag, colours in TAGS.items():
            self.text.tag_configure(tag, foreground=colours[dark])
        self.text.tag_raise("sel")
        self.text.configure(selectbackground=("#b5d4f4", "#1f4e79")[dark], selectforeground=TEXT[dark],
                            inactiveselectbackground=("#b5d4f4", "#1f4e79")[dark])
        self.popup.configure(bg=PANEL[dark], fg=TEXT[dark], activebackground=HOVER[dark], activeforeground=TEXT[dark])
        self.theme_button.configure(text="Light theme" if dark else "Dark theme")

    def toggle_theme(self):
        self.settings["theme"] = "light" if self.settings["theme"] == "dark" else "dark"
        ctk.set_appearance_mode(self.settings["theme"])
        self.colour()

    def toggle_side(self):
        if str(self.side) in [str(p) for p in self.pane.panes()]:
            self.side_width = self.side.winfo_width()
            self.pane.forget(self.side)
            self.side_button.configure(text="Show sequence")
        else:
            self.pane.add(self.side, minsize=round(290 * self._get_window_scaling()), width=self.side_width, stretch="never")
            self.side_button.configure(text="Hide sequence")

    def show_license(self):
        if self.license and self.license.winfo_exists():
            self.license.lift()
        else:
            self.license = License(self)

    def save_settings(self):
        try:
            core.save_json(self.folder / SETTINGS, self.settings)
        except OSError:
            pass                            # a write-protected folder must not get in the way

    def status(self, text, colour=MUTED):
        self.status_label.configure(text=text, text_color=colour)

    # ---- the port list
    def scan_loop(self):
        """Looks for ports in its own thread, because Windows can take a while to answer."""
        while not self.stopping:
            asked = self.scan_now.wait(1)
            self.scan_now.clear()
            if asked or self.known is None or self.auto_wanted:
                try:
                    self.events.put((None, "ports", self.list_ports(), asked))
                except Exception as e:      # a driver fault must not end the automatic refresh
                    self.events.put((None, "scan_failed", str(e)))

    auto_wanted = True                      # copy of the check box; Tk may only be asked from the main thread

    def refresh(self):
        self.asked = True
        self.scan_now.set()

    asked = False

    def show_ports(self, found):
        names = dict(found)
        if self.known is not None:
            new = [names[n] for n in names if n not in self.known]
            gone = [self.known[n] for n in self.known if n not in names]
            if new or gone:
                self.status("Plugged in: " + ", ".join(new) if new else "Unplugged: " + ", ".join(gone), GOOD if new else WARN)
            elif self.asked:
                self.status(f"{len(names)} COM port{'' if len(names) == 1 else 's'} found")
        self.asked = False
        if names == self.known:
            return
        self.known = names
        self.names = {label: name for name, label in found}
        self.port_menu.configure(values=list(self.names) or ["No COM ports found"])
        if self.port:
            self.port_menu.set(names.get(self.port, f"{self.port}  (not plugged in)"))

    def choose_port(self, label):
        if label in self.names:
            self.port = self.names[label]
            self.port_menu.set(label)
        else:
            self.port_menu.set(SELECT)

    # ---- connection
    def line_settings(self):
        """(baud, format), or None after telling the user what is wrong."""
        text = self.baud.get().strip()
        if not text.isascii() or not text.isdigit() or not 50 <= int(text) <= 20000000:
            self.status("The baud rate must be a number, for example 9600", BAD)
            return None
        return int(text), self.format.get()

    def line_changed(self):
        if self.link and self.state_name in ("on", "waiting"):
            line = self.line_settings()
            if line and line != self.used_line:
                self.used_line = line
                self.link.set_line(*line)

    def connect_click(self):
        if self.link:
            self.set_state("closing")
            self.link.close()
            return
        if not self.port:
            return self.status("Select a COM port first", BAD)
        line = self.line_settings()
        if not line:
            return
        self.used_line = line
        self.link = core.Link(self.port, *line, lambda *e: self.events.put(e), bool(self.dtr.get()), bool(self.rts.get()),
                              bool(self.reconnect.get()), self.factory)
        self.set_state("opening")
        self.link.start()

    def set_state(self, state):
        self.state_name = state
        self.show_state()

    def show_state(self):
        text, status, colour = {
            "off": ("Connect", "Not connected", MUTED), "opening": ("Cancel", f"Opening {self.port}...", MUTED),
            "on": ("Disconnect", f"Connected to {self.port}, {self.used_line[0]} {self.used_line[1]}", GOOD),
            "waiting": ("Cancel", f"{self.port} was disconnected. Waiting for it to come back...", WARN),
            "closing": ("Closing...", "Closing the port...", MUTED)}[self.state_name]
        self.connect_button.configure(text=text, state="disabled" if self.state_name == "closing" else "normal")
        self.port_menu.configure(state="normal" if self.state_name == "off" else "disabled")
        self.status(status, colour)

    def reconnect_changed(self):
        if self.link:
            self.link.reconnect = bool(self.reconnect.get())

    def pins_changed(self):
        if self.link:
            self.link.set_pins(bool(self.dtr.get()), bool(self.rts.get()))

    # ---- events from the threads
    def tick(self):
        self.auto_wanted = bool(self.auto_refresh.get())
        done, size, port_event = [], 0, False
        while size < 65536:                 # then let the window breathe
            try:
                link, kind, *data = self.events.get_nowait()
            except queue.Empty:
                break
            if link is not None and link is not self.link:
                continue                    # from a connection that is already gone
            if kind == "rx":
                size += len(data[1])
                self.received += len(data[1])
                done += self.asm.rx(*data)
                self.sequence_reply(data[1])
            elif kind == "tx":
                self.sent += len(data[1])
                done += self.asm.flush() + [core.Line(data[0], "tx", data[1], data[2])]
            elif kind == "ports":
                self.show_ports(data[0])
            elif kind == "scan_failed":
                self.status(f"The COM ports can't be listed: {data[0]}", BAD)
            else:
                port_event = True
                done += self.port_event(kind, *data)
        if done or size or port_event:
            self.append(done)
            self.count_label.configure(text=f"Sent {self.sent:,} bytes, received {self.received:,} bytes")
        self.after(20, self.tick)

    def info(self, text):
        return self.asm.flush() + [core.Line(time.time(), "info", text.encode("utf-8"))]

    def port_event(self, kind, *data):
        """Handles one connection event. Returns lines for the window."""
        if kind == "open":
            if self.state_name != "closing":
                self.set_state("on")
            if self.auto_check.get() and not self.auto_log:
                self.open_log()
            return self.info(f"{self.port} {'reconnected' if data[0] else 'opened'}, {self.link.baud} {self.link.fmt}")
        if kind == "failed":
            self.fail = data[0]
            return []
        if kind == "lost":
            self.stop_sequence("Sequence stopped: the port was disconnected")
            if self.link.reconnect and self.state_name != "closing":
                self.set_state("waiting")
            else:
                self.fail = f"{self.port} was disconnected"
            return self.info(f"{self.port} was disconnected")
        if kind == "closed":
            was_open = self.state_name in ("on", "closing") and not self.fail
            self.link = None
            self.stop_sequence("")
            self.set_state("off")
            if self.fail:
                self.status(self.fail, BAD)
            self.fail = ""
            lines = self.info(f"{self.port} closed") if was_open else self.asm.flush()
            self.log_lines(lines)
            self.close_log()
            self.show_only(lines)
            return []
        if kind == "unsent":
            self.stop_sequence("")
            self.status(data[0], BAD)
        elif kind == "note":
            self.show_state()
        return self.info(data[0])

    fail = ""

    # ---- the big window
    def options(self):
        return dict(timestamp=bool(self.show_time.get()), sent=bool(self.show_sent.get()), crlf=bool(self.show_crlf.get()),
                    hexa=bool(self.show_hex.get()))

    def append(self, done):
        self.log_lines(done)
        self.show_only(done)

    def show_only(self, done):
        """Adds complete lines, then the line that is still being received."""
        self.lines.extend(done)
        options, pieces, count = self.options(), [], 0
        for line in done:
            parts = core.render(line, **options)
            if parts is not None:
                count += 1
                for text, tag in parts:
                    pieces += (text, tag)
                pieces += ("\n", "")
        t = self.text
        t.configure(state="normal")
        t.delete("open", "end-1c")
        if pieces:
            t.insert("open", *pieces)
            t.mark_set("open", "end-1c")
        if self.asm.open:
            t.insert("end-1c", *[x for part in core.render(self.asm.open, **options) for x in part])
        self.shown += count
        if self.shown > MAX_SHOWN + 1000:
            t.delete("1.0", f"{self.shown - MAX_SHOWN + 1}.0")
            self.shown = MAX_SHOWN
        t.configure(state="disabled")
        if self.autoscroll.get():
            t.see("end")

    def redraw(self):
        lines = list(self.lines)[-MAX_SHOWN:]
        kept = self.lines
        self.wipe()
        self.lines = deque(maxlen=MAX_STORED)
        self.show_only(lines)
        self.lines = kept

    def wipe(self):
        self.text.configure(state="normal")
        self.text.delete("1.0", "end")
        self.text.mark_set("open", "1.0")
        self.text.configure(state="disabled")
        self.shown = 0

    def clear(self):
        self.log_lines(self.asm.flush())
        self.lines.clear()
        self.wipe()
        self.sent = self.received = 0
        self.count_label.configure(text="")

    def hex_view_changed(self):
        done = self.asm.flush()
        self.asm.hex = bool(self.show_hex.get())
        self.log_lines(done)
        self.lines.extend(done)
        self.redraw()

    def select_all(self, event=None):
        self.text.focus_set()
        self.text.tag_add("sel", "1.0", "end-1c")
        return "break"

    # ---- logs
    def log_lines(self, lines):
        if self.auto_log and lines:
            options = self.options()
            try:
                self.auto_log.write("".join(core.plain(x, **options) or "" for x in lines))
            except OSError as e:
                self.auto_check.deselect()
                self.auto_log = None
                self.status(f"Auto log stopped: {e}", BAD)

    def open_log(self):
        try:
            self.auto_log = core.AutoLog(self.log_folder, self.port)
            self.status(f"Logging to {self.auto_log.path}", GOOD)
        except OSError as e:
            self.auto_check.deselect()
            self.status(f"The log file can't be created: {e}", BAD)

    def close_log(self):
        if self.auto_log:
            try:
                self.auto_log.close()
            except OSError:
                pass
            self.auto_log = None

    def auto_log_changed(self):
        if not self.auto_check.get():
            if self.auto_log:
                self.status(f"Log saved: {self.auto_log.path}", GOOD)
            self.close_log()
        elif self.state_name in ("on", "waiting"):
            self.open_log()
        else:
            self.status(f"A log file starts when you connect. Folder: {self.log_folder}")

    def choose_folder(self):
        folder = filedialog.askdirectory(parent=self, title="Folder for the auto log files",
                                         initialdir=self.log_folder if Path(self.log_folder).is_dir() else str(self.folder))
        if folder:
            self.log_folder = self.settings["log_folder"] = folder
            self.status(f"Auto log folder: {folder}")
            if self.auto_log:
                self.close_log()
                self.open_log()

    def open_folder(self):
        try:
            Path(self.log_folder).mkdir(parents=True, exist_ok=True)
            os.startfile(self.log_folder)
        except OSError as e:
            self.status(f"The folder can't be opened: {e}", BAD)

    def save_log(self):
        path = filedialog.asksaveasfilename(parent=self, title="Save log", defaultextension=".log",
                                            initialfile=f"{self.port or 'log'}_{time.strftime('%d-%m-%Y_%H-%M-%S')}.log",
                                            filetypes=[("Log file", "*.log"), ("Text file", "*.txt"), ("All files", "*.*")])
        if path:
            self.write_log(path)

    def write_log(self, path):
        options = self.options()
        lines = list(self.lines) + ([self.asm.open] if self.asm.open else [])
        try:
            with open(path, "w", encoding="utf-8") as f:
                f.writelines(core.plain(x, **options) or "" for x in lines)
        except OSError as e:
            return self.status(f"The log can't be saved: {e}", BAD)
        self.status(f"Saved {path}", GOOD)

    # ---- sending
    def hex_changed(self):
        self.ending.configure(state="disabled" if self.send_hex.get() else "normal")

    def send_text(self, text):
        """True if the text was handed to the port."""
        if self.state_name != "on":
            self.status("Connect to a COM port first", BAD)
            return False
        try:
            data = core.encode(text, self.ending.get(), bool(self.send_hex.get()))
        except ValueError as e:
            self.status(str(e), BAD)
            return False
        self.link.write(data, bool(self.send_hex.get()))
        return True

    def send_click(self):
        text = self.command.get()
        if self.send_text(text):
            if text and (not self.history or self.history[-1] != text):
                self.history.append(text)
            self.at, self.draft = len(self.history), ""
            self.command.delete(0, "end")
            self.show_state()

    def recall(self, step):
        if self.at == len(self.history):
            self.draft = self.command.get()
        at = min(max(self.at + step, 0), len(self.history))
        if at != self.at:
            self.at = at
            set_text(self.command, self.history[at] if at < len(self.history) else self.draft)
        self.command.icursor("end")
        return "break"

    # ---- command sequence
    def add_row(self, **o):
        self.rows.append(Row(self, self.list, **o))

    def remove_row(self, row):
        self.rows.remove(row)
        if self.next_row is row:
            self.next_row = None
        row.frame.destroy()

    def get_sequence(self):
        return {"lines": [{"on": bool(r.on.get()), "command": r.command.get(), "delay": r.delay.get()} for r in self.rows],
                "auto": bool(self.auto_send.get()), "repeat_on": bool(self.repeat_on.get()), "repeat": self.repeat.get(),
                "wait_on": bool(self.wait_on.get()), "wait": self.wait_text.get(), "timeout": self.timeout.get(),
                "stop": self.stop_text.get()}

    def put_sequence(self, d):
        for row in self.rows[:]:
            self.remove_row(row)
        for x in d["lines"]:
            self.add_row(**x)
        for box, on in ((self.auto_send, d["auto"]), (self.repeat_on, d["repeat_on"]), (self.wait_on, d["wait_on"])):
            box.select() if on else box.deselect()
        for w, text in ((self.repeat, d["repeat"]), (self.wait_text, d["wait"]), (self.timeout, d["timeout"]),
                        (self.stop_text, d["stop"])):
            set_text(w, text)
        if "ending" in d:
            self.ending.set(d["ending"])
        if "hex" in d:
            self.send_hex.select() if d["hex"] else self.send_hex.deselect()
            self.hex_changed()
        self.show_sequence()

    def load_click(self):
        if self.job:
            return self.status("Stop the sequence first", BAD)
        path = filedialog.askopenfilename(parent=self, title="Load sequence", filetypes=[
            ("Sequence or text file", "*.json *.txt"), ("All files", "*.*")])
        if path:
            try:
                self.put_sequence(core.load_sequence(path))
                self.status(f"Loaded {path}", GOOD)
            except (OSError, ValueError) as e:
                self.status(f"The sequence can't be loaded: {e}", BAD)

    def save_click(self):
        path = filedialog.asksaveasfilename(parent=self, title="Save sequence", defaultextension=".json",
                                            filetypes=[("Sequence", "*.json")])
        if path:
            try:
                core.save_json(path, self.get_sequence() | {"ending": self.ending.get(), "hex": bool(self.send_hex.get())})
                self.status(f"Saved {path}", GOOD)
            except OSError as e:
                self.status(f"The sequence can't be saved: {e}", BAD)

    def show_sequence(self):
        """Start works with "Auto send all", Send next without it."""
        auto = bool(self.auto_send.get())
        self.start_button.configure(text="Stop" if self.job else "Start", state="normal" if auto or self.job else "disabled")
        self.next_button.configure(state="disabled" if auto or self.job else "normal")
        self.auto_send.configure(state="disabled" if self.job else "normal")

    def ticked(self):
        return [r for r in self.rows if r.on.get() and r.command.get().strip()]

    def start_click(self):
        if self.job:
            return self.stop_sequence("Sequence stopped")
        if self.state_name != "on":
            return self.status("Connect to a COM port first", BAD)

        def number(widget, what, low=0):
            text = widget.get().strip()
            if not (text.isascii() and text.isdigit()) or not low <= int(text) <= 86400000:
                raise ValueError(f"{what} must be a whole number" + (f" from {low}" if low else ""))
            return int(text)
        try:
            steps = []
            for r in self.ticked():
                core.encode(r.command.get(), self.ending.get(), bool(self.send_hex.get()))
                steps.append((r, r.command.get(), number(r.delay, f'The delay of "{r.command.get()}"')))
            if not steps:
                raise ValueError("Tick at least one line that has a command")
            passes = number(self.repeat, "Repeat") if self.repeat_on.get() else 1
            wait = self.wait_text.get() if self.wait_on.get() else ""
            if self.wait_on.get() and not wait:
                raise ValueError('Type the reply to wait for, for example "OK"')
            timeout = number(self.timeout, "The longest wait", 1) if wait else 0
        except ValueError as e:
            return self.status(str(e), BAD)
        self.job = dict(steps=steps, at=0, turn=1, passes=passes, wait=wait, timeout=timeout,
                        stop=self.stop_text.get() if wait else "", reply=None, timer=None, row=None)
        self.show_sequence()
        self.sequence_step()

    def sequence_step(self):
        job = self.job
        if job["at"] == len(job["steps"]):
            job["at"], job["turn"] = 0, job["turn"] + 1
        row, text, delay = job["steps"][job["at"]]
        if job["row"]:
            job["row"].mark(False)
        job["row"] = row
        row.mark(True)
        turn = f", turn {job['turn']}" + (f" of {job['passes']}" if job["passes"] else "") if job["passes"] != 1 else ""
        self.status(f"Sequence: line {job['at'] + 1} of {len(job['steps'])}{turn}", GOOD)
        job["reply"] = "" if job["wait"] else None
        if not self.send_text(text):
            return self.stop_sequence("")
        job["at"] += 1
        if job["wait"]:
            job["timer"] = self.after(job["timeout"], lambda: self.stop_sequence(
                f'Sequence stopped: no "{job["wait"]}" after "{text}" within {job["timeout"]} ms', BAD))
        else:
            self.sequence_continue(delay)

    def sequence_continue(self, delay):
        job = self.job
        if job["at"] == len(job["steps"]) and job["turn"] == job["passes"]:
            return self.stop_sequence("Sequence finished", GOOD)
        job["timer"] = self.after(max(delay, 1), self.sequence_step)

    def sequence_reply(self, data):
        job = self.job
        if not job or job["reply"] is None:
            return
        job["reply"] = (job["reply"] + data.decode("utf-8", "replace"))[-100000:]
        good = job["reply"].find(job["wait"])
        bad = job["reply"].find(job["stop"]) if job["stop"] else -1
        if bad >= 0 and (good < 0 or bad < good):
            text = job["steps"][job["at"] - 1][1]
            self.stop_sequence(f'Sequence stopped: "{job["stop"]}" after "{text}"', BAD)
        elif good >= 0:
            job["reply"] = None
            self.after_cancel(job["timer"])
            self.sequence_continue(job["steps"][job["at"] - 1][2])

    def stop_sequence(self, text, colour=MUTED):
        if not self.job:
            return
        if self.job["timer"]:
            self.after_cancel(self.job["timer"])
        if self.job["row"]:
            self.job["row"].mark(False)
        self.job = None
        self.show_sequence()
        if text:
            self.status(text, colour)

    def send_next(self):
        """Sends one ticked line and marks the one that follows."""
        rows = self.ticked()
        if not rows:
            return self.status("Tick at least one line that has a command", BAD)
        row = self.next_row if self.next_row in rows else rows[0]
        if not self.send_text(row.command.get()):
            return
        i = rows.index(row)
        if self.next_row:
            self.next_row.mark(False)
        self.next_row = rows[(i + 1) % len(rows)]
        self.next_row.mark(True)
        self.status(f"Sent line {i + 1} of {len(rows)}" + (". Next: the first line again" if i + 1 == len(rows) else ""), GOOD)

    # ---- end
    def quit_app(self):
        self.stopping = True
        self.stop_sequence("")
        self.settings["sequence"] = self.get_sequence()
        self.save_settings()
        if self.link:
            self.link.close()
            self.link.join(1)
        self.log_lines(self.asm.flush())
        self.close_log()
        for timer in self.tk.splitlist(self.tk.call("after", "info")):
            self.tk.call("after", "cancel", timer)
        self.destroy()


if __name__ == "__main__":
    print(f"{NAME} {VERSION}") if sys.stdout else None
    App().mainloop()
