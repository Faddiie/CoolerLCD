<p align="center"><img src="assets/icon.png" width="96" alt="CoolerLCD icon"></p>

# CoolerLCD: LCD software for the ID-COOLING FX360 LCD AIO

A small open-source Windows app for the LCD on the **ID-COOLING FX360 LCD**
liquid CPU cooler, and likely its sister models such as the **FX240 LCD**. Show
CPU and GPU temperatures and load in your own layout, or just a picture or
animated GIF, as a light alternative to the manufacturer's software.

![The CoolerLCD settings window](docs/screenshot.png)

CoolerLCD is an independent project. It is not made, endorsed or supported by
ID-COOLING or any other cooler manufacturer.

## Compatible coolers

CoolerLCD works with a 240x240 screen that appears as USB HID device
`2000:3000`.

| Cooler | Status |
|---|---|
| ID-COOLING FX360 LCD | **Works**, tested on one unit |
| ID-COOLING FX240 LCD | Should work, untested. [Other projects](https://github.com/w1n-ror/fx_lcd_software-for-linux) report the same USB ID |
| ID-COOLING FX360 LCD PE | May work, untested. Same listed screen size; USB ID not confirmed |
| White versions of the models above | May work, untested |
| Other coolers using the same USB ID and protocol | May work, untested |
| ID-COOLING SL360 / SL240 (2.1" screen) and FX360 TD / FX240 TD (temperature display) | Not supported: different screens |

To check yours, open Device Manager, find the cooler under *Human Interface
Devices*, and look for `VID_2000&PID_3000` under *Details > Hardware Ids*.
Please [open an issue](https://github.com/Faddiie/CoolerLCD/issues) to say
whether it worked.

## Other hardware

| Part | Status |
|---|---|
| AMD Ryzen processor and Radeon graphics | Tested (Ryzen 7 9800X3D, RX 9070 XT) |
| Intel processors; NVIDIA and Intel graphics | Read through LibreHardwareMonitor, untested here |

Windows 10 (version 1809 or later) or Windows 11, 64-bit.

**Use at your own risk.** The screen protocol was worked out by others and by
observation, not published by the manufacturer. CoolerLCD only talks to the
screen. It does not control the pump or fans, and does not update firmware.

## Install

1. Download `CoolerLCD-Setup-x.y.z.exe` from the Releases page and run it. The
   download is not code-signed, so Windows may warn you before it runs. Compare
   it with `SHA256SUMS.txt` if you want to be sure it is intact.
2. Leave the driver option ticked to see the CPU temperature.
3. Quit the manufacturer's app and stop it from starting with Windows. Both
   programs draw on the same screen, so CoolerLCD waits while it is running.

## Features

- Layout editor: numbers, arc and bar gauges, text, clock, date and lines. Drag
  them on the preview.
- Ready-made layouts to start from.
- Pictures and animated GIFs, with zoom, position and darkening. "Picture only"
  hides all readings.
- Fonts, colors, temperature limits, Celsius or Fahrenheit.
- Brightness, rotation, update rates, tray icon, start with Windows.

## The PawnIO driver

Reading the CPU temperature needs low-level hardware access. CoolerLCD uses the
[PawnIO](https://pawnio.eu) driver by namazso. It is not included: setup (or the
button in the app) downloads one specific official release from GitHub, checks
its fingerprint and signature, and runs it. Without the driver everything else
still works.

## How it is put together

| Program | Rights | Job |
|---|---|---|
| `CoolerLCD.exe` | Normal user | Settings window, drawing, sending pictures to the screen |
| `CoolerLCD.Service.exe` | System | Reads the CPU temperature and publishes it on a local pipe |

The service accepts no input and opens no network port. The app ignores a pipe
that was not created by the system or an administrator. The service refuses to
install outside `Program Files`.

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet run --project tests/CoolerLcd.Tests -c Release   # tests
./build.ps1 -Package                                    # zip and setup program in dist/
```

`-Package` also needs [Inno Setup](https://jrsoftware.org/isinfo.php) for the setup
program. `./build.ps1` alone makes a smaller build for `installer/install.ps1`.

More test tools: `-- ui` operates the settings window, `-- probe` lists what can
be read on your PC, `-- play <picture> <seconds> <fps>` measures playback on the
real screen (close CoolerLCD first).

## Screen protocol

USB HID, 1025-byte output reports (report ID 0). A picture is a 32-byte header
starting `CRT 00 00 DRA` followed by a baseline JPEG; see
[`LcdProtocol.cs`](src/CoolerLcd.Core/LcdProtocol.cs).

The image and brightness commands follow
[control-fx360lcd](https://github.com/CabraLoca69/control-fx360lcd) (public
domain). The commands, including the one that wakes the screen, were checked
against the behaviour of the manufacturer's Windows software for
interoperability. This repository contains none of its code or artwork.

## License

[MIT](LICENSE). Libraries used are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
