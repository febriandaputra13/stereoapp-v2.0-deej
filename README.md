# StereoApp V2.0

StereoApp is a Windows audio mixer with per-app stereo balance. If you're in two calls at once, you can put Zoom on the left and Teams on the right using the same stereo headset.

![StereoApp V2.0 showing Zoom on the left and Teams on the right](assets/screenshots/stereo-mixer.jpg)

## Why StereoApp exists

When Zoom and Teams are both playing through the same headset, it can be hard to tell which call someone is speaking on. With StereoApp, you can give each call its own side and set a comfortable volume for each one.

## What it can do

- Adjust volume and left/right balance for each app.
- Snap the balance to center or send an app to one side with **L** or **R**.
- Choose an output device for each app.
- Change the default microphone and speakers in **Master I/O**.
- Control app volume with deej-compatible physical sliders through **Mixer**.
- Run in the tray, start with Windows, and remember window size and text zoom.

## How to run it

[Download StereoApp V2.0](https://github.com/febriandaputra13/stereoapp-v2.0-deej/raw/refs/heads/main/StereoApp.exe) and double-click the EXE to run. It works as a single file on Windows 10 or 11, with no installer or companion files. Use stereo headphones or speakers for left and right balance.

Start playing audio in an app to see it in the mixer. The first slider controls volume. The second adjusts stereo balance and snaps to center. Click **L** or **R** to send the app to one side, or click **↔** to center it.

## Example: Zoom on the left, Teams on the right

1. Connect your stereo headset and select it as the output for both calls.
2. Join the calls or use each app's speaker test so it appears in StereoApp.
3. Click **L** on the Zoom row and **R** on the Teams row.
4. Adjust each app's volume separately. Move the balance slider for a softer split, or click **↔** to center an app.

## Choosing audio devices

- Use an app's output menu to choose a playback device. **Windows default** clears that app's output preference.
- Open **Master I/O** to choose the default microphone and speakers. **Save** reapplies both selections. Apps with their own output preference keep it.
- The **System sounds** output menu changes the Windows default playback device.

Windows mixer changes and saves in Master I/O center the crossfaders. Exiting StereoApp centers the Windows audio sessions. If you minimize the window or hide it in the tray, your current balance stays in place.

## Using a hardware mixer

StereoApp’s hardware mixer was inspired by [deej](https://github.com/omriharel/deej), the open-source hardware volume mixer created by Omri Harel. StereoApp is an independent project that works with deej-compatible controllers.

### Set up the Arduino

1. Follow [deej’s hardware build guide](https://github.com/omriharel/deej#build-your-own) for the parts list and wiring diagram.
2. Open the [original deej Arduino sketch](https://github.com/omriharel/deej/blob/master/arduino/deej-5-sliders-vanilla/deej-5-sliders-vanilla.ino) in Arduino IDE. The stock sketch uses five sliders on pins `A0` through `A4`. If your build uses different pins or a different number of sliders, update `analogInputs` and `NUM_SLIDERS` to match your wiring.
3. Connect the Arduino by USB, select your board and COM port in Arduino IDE, and upload the sketch. Open Serial Monitor at **9600 baud** and move a slider. You should see one number per slider, separated by `|`.
4. Close Serial Monitor so StereoApp can open the COM port. If your Arduino already works with deej, you can keep its existing sketch and go straight to **Mixer**.

### Eight-slider Arduino Leonardo example

My Leonardo build sends eight slider readings at **9600 baud**. In the [deej sketch](https://github.com/omriharel/deej/blob/master/arduino/deej-5-sliders-vanilla/deej-5-sliders-vanilla.ino), use this pin order:

```cpp
const int NUM_SLIDERS = 8;
const int analogInputs[NUM_SLIDERS] = { A0, A1, A2, A3, A6, A7, A8, A9 };
```

| StereoApp slider | Sketch pin | Leonardo header pin |
| --- | --- | --- |
| 1 | `A0` | `A0` |
| 2 | `A1` | `A1` |
| 3 | `A2` | `A2` |
| 4 | `A3` | `A3` |
| 5 | `A6` | `D4` |
| 6 | `A7` | `D6` |
| 7 | `A8` | `D8` |
| 8 | `A9` | `D9` |

The last four entries use digital header pins that also support analog input on the Leonardo. Wire each slider's signal to the matching header pin. [Official Leonardo pinout](https://docs.arduino.cc/resources/pinouts/A000057-full-pinout.pdf)

For another board, check its pinout, set `NUM_SLIDERS` to the number of sliders you wired, and list the analog-capable pins in that order in `analogInputs`. For example, a [Mega 2560](https://docs.arduino.cc/hardware/mega-2560/) can use `A0` through `A7` for eight direct inputs. A standard [Uno R3](https://docs.arduino.cc/hardware/uno-rev3/) has six analog inputs, so use up to six direct inputs or choose a board with more. Keep the serial readings in the range `0` to `1023`. Select your board in Arduino IDE and upload the updated sketch.

![StereoApp hardware Mixer showing eight inputs at 9600 baud with sample assignments](assets/screenshots/hardware-mixer.jpg)

*Mixer screenshot with sample app assignments. Windows may assign a different COM port on your PC.*

### Connect it to StereoApp

Connect an Arduino or other controller that prints deej-style readings over serial. Each line should contain values from `0` to `1023`, separated by `|` and terminated by a newline. The first value controls **Slider 1**, the second controls **Slider 2**, and so on.

1. Close the deej desktop app if it is using the controller's COM port. The Arduino sketch can stay as it is.
2. Open **Mixer** between **Master I/O** and **Settings**. StereoApp shows the detected COM port, baud rate, and number of inputs. Leave the port on **Auto detect**, or pick one from the list to limit detection to that port.
3. Type the app's executable name in **Add an app, then press Enter**. Repeat to add several apps. Click **−** next to a name to remove it. You can also enter `master`, `mic`, `system`, `deej.current`, `deej.unmapped`, or an audio device's full Windows name.
4. Drag a card by **≡** to change which serial position controls its assignments. The cards reorder as you drag. **Remove slider** shifts the rows below it up. Clear the app names to leave a physical position unused.

Mappings apply immediately and are saved locally. **Close** dismisses the dialog while the hardware mixer keeps running. Mixer remembers its own window size. Auto detect prioritizes USB controllers and follows COM port changes when you move a controller to another USB socket. To use a Bluetooth controller while USB serial devices are connected, select its COM port manually. StereoApp still detects the baud rate. Existing deej YAML mappings can be entered in the dialog.

## Closing the window and starting with Windows

Open **Settings** to choose whether the close button exits StereoApp, minimizes it to the taskbar, or hides it in the tray. Use the tray icon or run the EXE again to bring the existing window back.

**Start hidden** opens StereoApp in the tray. **Run when Windows starts** launches it hidden when you sign in. Turn off that option before moving or deleting the EXE. StereoApp also remembers the window size and text zoom. Hold **Ctrl** and scroll over the mixer to change the text size.

## Settings and privacy

StereoApp saves both window sizes, app preferences, balances, and hardware slider mappings in `config\config.xml` beside the EXE. To reset them, exit StereoApp, delete that file, and reopen the app. StereoApp creates a new config. Windows startup and audio routing preferences are stored by Windows separately. Diagnostic errors may appear in `%LOCALAPPDATA%\SoundStage\errors.log`. Settings and logs stay on your PC. StereoApp does not record audio or send telemetry.

See [SECURITY.md](SECURITY.md) for what the app accesses and how to report a security problem.

## Troubleshooting

- **An app is missing.** Start playback or run the app's speaker test so Windows opens an audio session.
- **The output did not switch.** Check the app's own audio settings. An app that selects its own device may need to use its default setting or reopen playback after a switch.
- **The balance controls are unavailable.** Check that the app is playing through a stereo session. The balance slider works by lowering the opposite channel.
- **The window disappeared.** Check the system tray. If you selected **Hide to the system tray**, closing the window keeps StereoApp running there.

## Build from source

Run these commands in PowerShell from the repository folder. The build uses the Windows .NET Framework C# compiler and writes `StereoApp.exe` to the repository root.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Run the audio checks with an active stereo output. They use a silent test session.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
```

