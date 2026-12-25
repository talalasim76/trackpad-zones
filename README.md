# Trackpad Zones

Turns areas of your trackpad into controls. Everything runs on this computer; nothing goes online.

**You need:** 64-bit Windows 10 or later, and a Synaptics trackpad that uses the Synaptics driver (not a Precision Touchpad).
Built and tested on one laptop, a ThinkPad L440 with Windows 10.

**Get it:** [download TrackpadZones.exe](https://github.com/talalasim76/trackpad-zones/releases/latest/download/TrackpadZones.exe),
put it anywhere you like, and double-click it. Nothing to install. It lives in the system tray (near the clock).

The program isn't code-signed, so Windows may say "Windows protected your PC" the first time. If you're happy to
trust it, choose **More info > Run anyway**. Or build it yourself from this code: see the end of this page.

| Do this | To get |
|---|---|
| Slide up/down the left edge | Brightness |
| Slide up/down the right edge | Volume |
| Tap the top edge: left / centre / right | Previous / play-pause / next |
| **Ctrl+Alt+T**, or click the tray icon | Turn it all on or off |
| Right-click the tray icon | Settings, Exit |

In Settings you can drag, resize, add and delete zones, and choose what sliding and tapping do in each one.

## Opening apps
In Settings, pick a zone (or **Add zone**), set **Tap does** to **Open an app…**, and choose from the list.
You can also type a web address, or browse for any file or shortcut.

## Seeking in songs and videos
Set **Slide controls** to **Seek in song or video**. It works on background players (Spotify, browser videos)
that let Windows control their position. Slide to pick a spot, then lift to jump there. The length of the zone
is the length of the song. For a player that doesn't support this, use **Arrow keys (active window)** instead.

## Different taps at each end
Any zone can have its own action for a tap on its first and last quarter: **Tap left end** and **Tap right end**
(bottom and top for up/down zones). New seek zones start with back 5 s and forward 5 s. "Same" means the
end does whatever the middle does.

## Muting the microphone
Set a tap to **Mute microphone**. It mutes every recording device, because an app may be using one that isn't
the default. Tapping again turns back on the ones it muted.

## Fingerprint swipe
Swiping any finger across the fingerprint sensor plays or pauses. Change it in Settings: click an empty spot on
the trackpad picture and use **Fingerprint swipe does**. Fingers don't need to be enrolled, so anyone's works.
Windows sign-in always gets the sensor first, and swipes do nothing here while the PC is locked. The app only
learns that a swipe happened, never anything about the fingerprint.

## Press harder to go faster (experimental)
Tick this on a zone that slides. A normal touch moves at the set speed; a firm press speeds up to 3x.
For fine control as well, lower **Slide speed**. The trackpad can't tell a light touch from a normal one,
and some normal slides near the edge may read as firm. The levels were tuned on one person's touches: see
`FirmStart` and `FirmFull` in `src/Engine.cs`.

## Good to know
- Only the place where your finger **first lands** counts, so normal cursor movement into an edge does nothing.
- Two fingers, or physically pressing the pad, always work as usual.
- Settings are saved in `%APPDATA%\TrackpadZones\settings.xml`. Delete that file to start fresh. To keep them with
  the program instead, put a `settings.xml` next to it.
- Needs a Synaptics trackpad with the Synaptics driver (built and tested on a ThinkPad L440). If Windows
  replaces that driver, the app will say it can't find the trackpad.
- To remove it: untick "Start with Windows", exit, then delete the program and `%APPDATA%\TrackpadZones`.

## Changing the code
Download the code, exit the app if it is running, then run `build.cmd`. It uses the C# compiler already in Windows. `src/Engine.cs` holds the gesture rules.

## License
MIT. See [LICENSE](LICENSE).
