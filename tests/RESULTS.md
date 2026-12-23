# Test results

**Version 1.1.0, 23-12-2026, Windows 11: 48 tests, 0 failed.**

Run them yourself with `build.bat test`. The code is in [Tests.cs](Tests.cs) and [TransferTests.cs](TransferTests.cs).

Tested file: `release/Sastry_Labs_Serial_Monitor.exe`, SHA-256 `83e058e6d5ea90f99fb97d686862a18ce420b2771acbee847f01abec8bb97ab2`

## Automatic tests

The window and connection tests use a simulated device, not a real COM port.

| Test | Result | Time |
| --- | --- | --- |
| Lines end at cr lf or both | Pass | 4 ms |
| Lines do not depend on the chunks | Pass | 1 ms |
| Line time is the first byte | Pass | 0 ms |
| Lines without end are cut | Pass | 0 ms |
| Lines in hex view end at a pause | Pass | 0 ms |
| Text timestamps and arrows | Pass | 6 ms |
| Text special characters | Pass | 150 ms |
| Hex input | Pass | 2 ms |
| Encode line endings | Pass | 1 ms |
| Log files are never overwritten | Pass | 4 ms |
| Settings survive a damaged file | Pass | 91 ms |
| Sequence files | Pass | 12 ms |
| Real port list | Pass | 7 ms |
| Real port that does not exist | Pass | 1 ms |
| Link sends receives and closes | Pass | 106 ms |
| Link reports a missing port | Pass | 12 ms |
| Link reconnects | Pass | 185 ms |
| Link survives a device that does not listen | Pass | 27 ms |
| Window starts clean | Pass | 622 ms |
| Window send receive and view | Pass | 198 ms |
| Window unfinished line shows at once | Pass | 568 ms |
| Window messages for mistakes | Pass | 225 ms |
| Window pins | Pass | 183 ms |
| Window unplug and reconnect | Pass | 787 ms |
| Window port list keeps the choice | Pass | 1175 ms |
| Window command history | Pass | 169 ms |
| Window logs | Pass | 221 ms |
| Flood | Pass | 2104 ms |
| Framework is found | Pass | 0 ms |
| Window autoscroll | Pass | 333 ms |
| Window select and copy | Pass | 171 ms |
| Sequence all and repeat | Pass | 254 ms |
| Sequence delay | Pass | 603 ms |
| Sequence waits for the reply | Pass | 344 ms |
| Sequence stop and unplug | Pass | 636 ms |
| Sequence one by one | Pass | 243 ms |
| Sequence is remembered | Pass | 438 ms |
| About window | Pass | 1245 ms |
| Sizes of the window | Pass | 2620 ms |
| Transfer crc of the standard | Pass | 0 ms |
| Transfer exact bytes | Pass | 97 ms |
| Transfer to a standard receiver | Pass | 5639 ms |
| Transfer both ways over a bad cable | Pass | 8606 ms |
| Transfer starts only when asked | Pass | 96 ms |
| Transfer ends when it must | Pass | 1425 ms |
| Transfer names stay in the folder | Pass | 223 ms |
| Window file transfer | Pass | 2962 ms |
| Window side bar | Pass | 1038 ms |

Speed in the flood test: 4591 kB/s received, 214 MB of memory. Changing the view of 100,000 lines took 165 ms.

## Checked in the real .exe

| Check | Version | Result |
| --- | --- | --- |
| Starts, shows the About window, closes cleanly | 1.1.0 | Pass |
| .NET Framework 4.8 missing (simulated): **Yes** opens the page, **No** starts the app | 1.0.1 | Pass |
| Start fails (simulated): a message shows the cause | 1.0.1 | Pass |
| Real USB serial board, 115200 8N1: connect, receive, send, command sequence, board reset | 1.0.0 | Pass |
| Real USB serial board: cable unplugged while connected, **Reconnect** off | 1.0.0 | Pass |
| Real USB serial board: unplugged and plugged in again, **Reconnect** on: reconnects by itself, startup text complete | 1.0.2 | Pass |

## Not tested yet

- **File transfer (XMODEM, YMODEM, raw) with a real device.** New in 1.1.0, so far only tested with a simulated receiver and sender
- Even or odd parity, 7 data bits and 2 stop bits with a real device
- A PC that really has no .NET Framework 4.8
- Windows 10
