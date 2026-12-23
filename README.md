# Sastry Labs Serial Monitor

The only serial monitor you need as your daily driver.

A clean serial monitor for Windows, in the spirit of the Arduino 1.x one. It is a single `.exe`: nothing to install, and it never opens the previous COM port by itself.

![Sastry Labs Serial Monitor](screenshot.png)

## Features

- **COM ports with names**: the list shows the device and its USB ID, and refreshes by itself when something is plugged in.
- **Clean start**: no port selected, 9600 baud, 8N1, every time. Only the theme, the log folder, the command sequence and your choice to hide the license window are remembered.
- **Any baud rate**: pick 9600 to 921600, or type your own.
- **Send line** with None, LF, CR or CR+LF. Up and Down bring back earlier commands. Tick **Hex** to send raw bytes such as `01 03 00 0A`; no line ending is added to them.
- **Timestamps** in the form `DD-MM-YYYY, HH:MM:SS.ss`, with `->` for received and `<-` for sent lines.
- **Show CR/LF** makes hidden characters visible, and **Hex view** shows every byte.
- **Logs**: save everything on the screen, or tick **Auto log to file** for a new file at each connection, such as `COM7_23-12-2026_14-32-07.log`. Logs use the same view options as the screen.
- **Command sequence**: a list of commands, each with its own delay. Send them all, repeat them, or step through them one by one. It can wait for a reply such as `OK`, and stop on `ERROR`.
- **Reconnect** after the device is unplugged or reset.
- **DTR and RTS** can be turned off for boards that restart when the port opens.
- Dark and light theme.

## Use

Run `Sastry_Labs_Serial_Monitor.exe` on 64-bit Windows 10 or 11. The settings and logs are kept next to it, so the folder can be moved or put on a USB stick. If that folder is write-protected, they go to `%APPDATA%\Sastry Labs Serial Monitor`.

- Your USB adapter still needs its own driver (CH340, CP210x, FTDI and so on).
- Windows may warn about an unknown publisher at the first start, because the file is not signed.
- DTR and RTS are on by default, as in the Arduino IDE. Some USB boards send nothing without DTR.

A sequence can also be loaded from a plain text file with one command per line.

## Build

Needs Python 3 for Windows.

```
build.bat
```

This creates `dist\Sastry_Labs_Serial_Monitor.exe`. To run from source instead:

```
python -m venv .venv
.venv\Scripts\python -m pip install -r requirements.txt
.venv\Scripts\python app.py
```

The tests use a pretend modem, so no hardware is needed:

```
.venv\Scripts\python -m unittest
```

| File | What it does |
| --- | --- |
| `app.py` | The window |
| `core.py` | Serial port, lines, text, logs and settings |
| `test_core.py`, `test_app.py` | Tests |

## License

[MIT](LICENSE): free to use, change and share, also commercially, as long as the copyright notice and license text stay with it. The program shows this at the start until you tick **Don't show again**; the **License** button opens it later.

Built with [pySerial](https://github.com/pyserial/pyserial), [CustomTkinter](https://github.com/TomSchimansky/CustomTkinter), [darkdetect](https://github.com/albertosottile/darkdetect) and [PyInstaller](https://pyinstaller.org). The license texts of everything inside the `.exe` are in [THIRD_PARTY_LICENSES.txt](THIRD_PARTY_LICENSES.txt) and in the license window.
