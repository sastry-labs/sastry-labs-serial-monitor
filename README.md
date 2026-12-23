# Sastry Labs Serial Monitor

The only serial monitor you need as your daily driver.

A clean serial monitor for Windows, in the spirit of the Arduino 1.x one. It is a single `.exe`: nothing to install, and it never opens the previous COM port by itself.

![Sastry Labs Serial Monitor](screenshot.png)

## Download

**[Sastry_Labs_Serial_Monitor.exe](https://github.com/sastry-labs/sastry-labs-serial-monitor/raw/main/release/Sastry_Labs_Serial_Monitor.exe)** (version 1.1.0, about 160 KB)

## Features

- **COM ports with names**: the list shows the device and its USB ID, and refreshes by itself when something is plugged in.
- **Clean start**: no port selected, 9600 baud, 8N1, every time. Only the theme, the log folder, the command sequence and your choice to hide the license window are remembered.
- **Any baud rate**: pick 9600 to 921600, or type your own. Data bits, parity and stop bits have their own lists.
- **Send line** with None, LF, CR or CR+LF. Up and Down bring back earlier commands. Tick **Hex** to send raw bytes such as `01 03 00 0A`; no line ending is added to them.
- **Timestamps** in the form `DD-MM-YYYY, HH:MM:SS.ss`, with `->` for received and `<-` for sent lines.
- **Show CR/LF** makes hidden characters visible, and **Hex view** shows every byte.
- **Logs**: save everything on the screen, or tick **Auto log to file** for a new file at each connection, such as `COM7_23-12-2026_14-32-07.log`. Logs use the same view options as the screen.
- **Command sequence**: a list of commands, each with its own delay. Send them all, repeat them, or step through them one by one. It can wait for a reply such as `OK`, and stop on `ERROR`.
- **File transfer** with standard XMODEM (128 or 1K) and YMODEM, both ways, and raw sending. *New in 1.1.0 and not yet tested with a real device.*
- **Reconnects** by itself after the device is unplugged or reset. Only to the port you connected to, and only until you click Disconnect.
- **DTR and RTS** can be turned off for boards that restart when the port opens.
- Dark and light theme.

## How to use

**Start:** put the `.exe` in any folder and double-click it. There is nothing to install.

### Connect, send and read

![The main window with numbers](docs/main_window.png)

1. Select the **COM port**. A device you plug in later appears by itself; the round arrow looks again at once.
2. Set the **baud rate**, and the **data bits, parity and stop bits** if your device needs something other than 8, None, 1.
3. Click **Connect**.
4. Type a **command**. The Up and Down keys bring back earlier ones. Tick **Hex** to send bytes, for example `01 03 00 0A`.
5. Choose the **line ending** your device expects. If it does not answer, this is the first thing to try.
6. Click **Send** or press Enter.
7. Read the answer: `<-` was sent, `->` was received.
8. Choose what you see. These can be changed at any time, also for lines that are already there:
   - **Timestamp**, **Show sent**, **Show CR/LF** (hidden characters) and **Hex view** (every byte).
   - **Autoscroll** jumps to the newest line. Untick it to read older ones in peace.
   - **Reconnect** opens the port again by itself after the device was unplugged or reset. Untick it if you don't want that.
   - **DTR** and **RTS**: untick them before you connect if your board restarts when the port opens.
9. **Save log** saves what is there now. **Auto log to file** writes a new file for each connection to the **Log folder**.
10. Switch between dark and light, and open **About** (**i**).
11. The bar at the right: show or hide the panel, **command sequence**, and **file transfer**.

To copy text, select it with the mouse and press Ctrl+C, or right-click.

### Send a sequence of commands

<img src="docs/sequence.png" alt="The command sequence with numbers" width="422">

1. Type the commands and **tick** the ones to send.
2. Set the **delay** after each line in milliseconds. **Send** next to it sends only that line.
3. Keep **Auto send all** ticked to send the whole list, or untick it to go line by line.
4. **Repeat** the list a number of times, or until you stop it.
5. **Wait for** a reply such as `OK` before the next line. The sequence stops if the reply does not come in time, or if `ERROR` comes first.
6. Click **Start**, or **Send next** when going line by line.
7. **Save** the list to a file and **Load** it later. A plain text file with one command per line works too.

The line ending and **Hex** at the top also apply to the sequence.

### Send or receive a file

> New in version 1.1.0. It passes all tests with a simulated device, but has **not yet been tried with a real one**. If you use it, please [report how it went](https://github.com/sastry-labs/sastry-labs-serial-monitor/issues).

<img src="docs/file_transfer.png" alt="The file transfer panel with numbers" width="422">

1. Click the arrows in the bar at the right, then choose **Send** or **Receive**.
2. Choose the **file**, or drop it on the panel. When receiving, choose the folder.
3. Choose the **protocol** your device uses. XMODEM fills up the last block, so the file on the device can be a little longer. YMODEM also sends the name and the exact size.
4. **1K** sends blocks of 1024 bytes instead of 128. That is faster, but the device must support it.
5. If your device needs a command to get ready, type it here. It is sent first.
6. Click **Send file** and start the transfer on the device within 60 seconds. The order does not matter.

It needs 8 data bits. During the transfer nothing else can be sent. Received files never replace existing ones, and incomplete ones are removed.

### Good to know

- It needs .NET Framework 4.8, which Windows 11 and Windows 10 (version 1903 or later) already have. If it is missing, the app says so and offers to open Microsoft's download page.
- Your USB adapter still needs its own driver (CH340, CP210x, FTDI and so on).
- Windows may warn about an unknown publisher at the first start, because the file is not signed.
- "The port is in use by another program": close the other serial monitor first. Only one program can use a port. For the same reason, click **Disconnect** before you upload a program through the same COM port (Arduino, ESP32), and **Connect** afterwards.
- DTR and RTS are on by default, as in the Arduino IDE. Some USB boards send nothing without DTR.
- Settings and logs are kept next to the `.exe`. If that folder is write-protected, they go to `%APPDATA%\Sastry Labs Serial Monitor`.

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
| `src/Transfer.cs` | XMODEM, YMODEM and raw file transfer |
| `src/Core.cs` | Lines, text, logs, sequences and settings |
| `src/Theme.xaml` | Look of the controls |
| `tests/Tests.cs`, `tests/TransferTests.cs` | Tests |

The latest results are in [tests/RESULTS.md](tests/RESULTS.md).

## License

[MIT](LICENSE): free to use, change and share, also commercially, as long as the copyright notice and license text stay with it. The program shows this at the start until you tick **Don't show again**; the **About** button (**i**) opens it later. No other software is included.
