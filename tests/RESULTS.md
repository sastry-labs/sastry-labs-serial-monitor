# Test results

**Version 1.0.2, 23-12-2026, Windows 11: 39 tests, 0 failed.**

Run them yourself with `build.bat test`. The code is in [Tests.cs](Tests.cs).

Tested file: `release/Sastry_Labs_Serial_Monitor.exe`, SHA-256 `571eece261a677967e444ad2fed63edb2b18d32357e6de0cbcec03d78f8f6c40`

## Automatic tests

The window and connection tests use a simulated device, not a real COM port.

| Test | Result | Time |
| --- | --- | --- |
| Lines end at cr lf or both | Pass | 2 ms |
| Lines do not depend on the chunks | Pass | 1 ms |
| Line time is the first byte | Pass | 0 ms |
| Lines without end are cut | Pass | 0 ms |
| Lines in hex view end at a pause | Pass | 3 ms |
| Text timestamps and arrows | Pass | 6 ms |
| Text special characters | Pass | 171 ms |
| Hex input | Pass | 1 ms |
| Encode line endings | Pass | 2 ms |
| Log files are never overwritten | Pass | 4 ms |
| Settings survive a damaged file | Pass | 85 ms |
| Sequence files | Pass | 13 ms |
| Real port list | Pass | 9 ms |
| Real port that does not exist | Pass | 1 ms |
| Link sends receives and closes | Pass | 101 ms |
| Link reports a missing port | Pass | 12 ms |
| Link reconnects | Pass | 173 ms |
| Link survives a device that does not listen | Pass | 50 ms |
| Window starts clean | Pass | 617 ms |
| Window send receive and view | Pass | 234 ms |
| Window unfinished line shows at once | Pass | 242 ms |
| Window messages for mistakes | Pass | 196 ms |
| Window pins | Pass | 175 ms |
| Window unplug and reconnect | Pass | 736 ms |
| Window port list keeps the choice | Pass | 1192 ms |
| Window command history | Pass | 156 ms |
| Window logs | Pass | 265 ms |
| Flood | Pass | 2006 ms |
| Framework is found | Pass | 0 ms |
| Window autoscroll | Pass | 293 ms |
| Window select and copy | Pass | 156 ms |
| Sequence all and repeat | Pass | 443 ms |
| Sequence delay | Pass | 622 ms |
| Sequence waits for the reply | Pass | 343 ms |
| Sequence stop and unplug | Pass | 665 ms |
| Sequence one by one | Pass | 227 ms |
| Sequence is remembered | Pass | 239 ms |
| About window | Pass | 982 ms |
| Sizes of the window | Pass | 1458 ms |

Speed in the flood test: 4068 kB/s received, 228 MB of memory. Changing the view of 100,000 lines took 227 ms.

## Checked in the real .exe

| Check | Version | Result |
| --- | --- | --- |
| Starts, shows the About window, closes cleanly | 1.0.2 | Pass |
| .NET Framework 4.8 missing (simulated): **Yes** opens the page, **No** starts the app | 1.0.1 | Pass |
| Start fails (simulated): a message shows the cause | 1.0.1 | Pass |
| Real USB serial board, 115200 8N1: connect, receive, send, command sequence, board reset | 1.0.0 | Pass |
| Real USB serial board: cable unplugged while connected, **Reconnect** off | 1.0.0 | Pass |
| Real USB serial board: unplugged and plugged in again, **Reconnect** on: reconnects by itself, startup text complete | 1.0.2 | Pass |

## Not tested yet

- Even or odd parity, 7 data bits and 2 stop bits with a real device
- A PC that really has no .NET Framework 4.8
- Windows 10
