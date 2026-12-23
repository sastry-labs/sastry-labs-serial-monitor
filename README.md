# Sastry Labs Serial Monitor

The only serial monitor you need as your daily driver.

A clean serial monitor for Windows, in the spirit of the Arduino 1.x one. It is a single `.exe`: nothing to install, and it never opens the previous COM port by itself.

![Sastry Labs Serial Monitor](screenshot.png)

## Features

- **COM ports with names**: the list shows the device and its USB ID, and refreshes by itself when something is plugged in.
- **Clean start**: no port selected, 9600 baud, 8N1, every time. Only the theme, the log folder, the command sequence and your choice to hide the license window are remembered.
- **Any baud rate**: pick 9600 to 921600, or type your own. Data bits, parity and stop bits have their own lists.
- **Send line** with None, LF, CR or CR+LF. Up and Down bring back earlier commands. Tick **Hex** to send raw bytes such as `01 03 00 0A`; no line ending is added to them.
- **Timestamps** in the form `DD-MM-YYYY, HH:MM:SS.ss`, with `->` for received and `<-` for sent lines.
- **Show CR/LF** makes hidden characters visible, and **Hex view** shows every byte.
- **Logs**: save everything on the screen, or tick **Auto log to file** for a new file at each connection, such as `COM7_23-12-2026_14-32-07.log`. Logs use the same view options as the screen.
- **Command sequence**: a list of commands, each with its own delay. Send them all, repeat them, or step through them one by one. It can wait for a reply such as `OK`, and stop on `ERROR`.
- **Reconnect** after the device is unplugged or reset.
- **DTR and RTS** can be turned off for boards that restart when the port opens.
- Dark and light theme.

## Use

Run `Sastry_Labs_Serial_Monitor.exe`. It is about 130 KB and uses only what Windows already has: Windows 11, or Windows 10 with .NET Framework 4.8 (part of Windows 10 since version 1903). The settings and logs are kept next to it, so the folder can be moved or put on a USB stick. If that folder is write-protected, they go to `%APPDATA%\Sastry Labs Serial Monitor`.

- Your USB adapter still needs its own driver (CH340, CP210x, FTDI and so on).
- Windows may warn about an unknown publisher at the first start, because the file is not signed.
- DTR and RTS are on by default, as in the Arduino IDE. Some USB boards send nothing without DTR.

A sequence can also be loaded from a plain text file with one command per line.

## Build

```
build.bat
```

This creates `bin\Sastry_Labs_Serial_Monitor.exe`. Nothing has to be installed: it uses the C# compiler that is part of Windows. That compiler knows C# 5, so the code uses no newer language features.

`build.bat test` also builds and runs the tests. They use a pretend modem, so no hardware is needed.

| File | What it does |
| --- | --- |
| `src/MainWindow.cs`, `src/MainWindow.xaml` | The window |
| `src/TextView.cs` | The big text area; draws only the visible rows |
| `src/Serial.cs` | COM port and port list |
| `src/Core.cs` | Lines, text, logs, sequences and settings |
| `src/Theme.xaml` | Look of the controls |
| `tests/Tests.cs` | Tests |

## License

[MIT](LICENSE): free to use, change and share, also commercially, as long as the copyright notice and license text stay with it. The program shows this at the start until you tick **Don't show again**; the **About** button (**i**) opens it later. No other software is included.
