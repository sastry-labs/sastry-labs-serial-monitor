# Test results

**Version 1.0.1, 23-12-2026, Windows 11: 39 tests, 0 failed.**

Run them yourself with `build.bat test`. The code is in [Tests.cs](Tests.cs).

Tested file: `release/Sastry_Labs_Serial_Monitor.exe`, SHA-256 `1af69325ab70f309d66b9a0a8459cc41b0f9fed9159737d468f536a12e040edf`

## Automatic tests

The window and connection tests use a simulated device, not a real COM port.

| Test | Result | Time |
| --- | --- | --- |
| Lines end at cr lf or both | Pass | 9 ms |
| Lines do not depend on the chunks | Pass | 1 ms |
| Line time is the first byte | Pass | 0 ms |
| Lines without end are cut | Pass | 0 ms |
| Lines in hex view end at a pause | Pass | 0 ms |
| Text timestamps and arrows | Pass | 6 ms |
| Text special characters | Pass | 127 ms |
| Hex input | Pass | 3 ms |
| Encode line endings | Pass | 0 ms |
| Log files are never overwritten | Pass | 11 ms |
| Settings survive a damaged file | Pass | 150 ms |
| Sequence files | Pass | 26 ms |
| Real port list | Pass | 10 ms |
| Real port that does not exist | Pass | 1 ms |
| Link sends receives and closes | Pass | 119 ms |
| Link reports a missing port | Pass | 12 ms |
| Link reconnects | Pass | 185 ms |
| Link survives a device that does not listen | Pass | 26 ms |
| Window starts clean | Pass | 686 ms |
| Window send receive and view | Pass | 155 ms |
| Window unfinished line shows at once | Pass | 230 ms |
| Window messages for mistakes | Pass | 180 ms |
| Window pins | Pass | 160 ms |
| Window unplug and reconnect | Pass | 775 ms |
| Window port list keeps the choice | Pass | 1215 ms |
| Window command history | Pass | 137 ms |
| Window logs | Pass | 226 ms |
| Flood | Pass | 1958 ms |
| Framework is found | Pass | 0 ms |
| Window autoscroll | Pass | 358 ms |
| Window select and copy | Pass | 159 ms |
| Sequence all and repeat | Pass | 263 ms |
| Sequence delay | Pass | 599 ms |
| Sequence waits for the reply | Pass | 333 ms |
| Sequence stop and unplug | Pass | 485 ms |
| Sequence one by one | Pass | 243 ms |
| Sequence is remembered | Pass | 280 ms |
| About window | Pass | 1014 ms |
| Sizes of the window | Pass | 1527 ms |

Speed in the flood test: 4403 kB/s received, 224 MB of memory. Changing the view of 100,000 lines took 224 ms.

## Checked in the real .exe

| Check | Version | Result |
| --- | --- | --- |
| Starts, shows the About window, closes cleanly | 1.0.1 | Pass |
| .NET Framework 4.8 missing (simulated): **Yes** opens the page, **No** starts the app | 1.0.1 | Pass |
| Start fails (simulated): a message shows the cause | 1.0.1 | Pass |
| Real USB serial board, 115200 8N1: connect, receive, send, command sequence, board reset | 1.0.0 | Pass |
| Real USB serial board: cable unplugged while connected, **Reconnect** off | 1.0.0 | Pass |

## Not tested yet

- Reconnecting by itself after a real board is plugged in again, with **Reconnect** on
- Even or odd parity, 7 data bits and 2 stop bits with a real device
- A PC that really has no .NET Framework 4.8
- Windows 10
