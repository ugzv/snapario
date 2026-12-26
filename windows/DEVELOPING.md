# Snapario for Windows

The Windows app is a port of the Mac app in C# and WinUI 3. It behaves the same way. The Mac code
is the reference: when the two disagree, the Mac app is right unless Windows works differently.

## Build and check

Needs the .NET 10 SDK. The core and its tests run on any system, Mac included:

```bash
dotnet test windows/Snapario.Core.Tests
```

The app itself (`Snapario/`) builds only on Windows, in CI or with Visual Studio 2026.

`Snapario.ClickCheck/` uses the built app the way a person would, with real keys and a real
mouse. It captures and records a window of its own, checks saved pixels, drags photos from a restored
shelf, uses every marking tool of the picker, marks a picture in the editor and changes a shortcut
in Settings. It grows a screenshot of a
second window by scrolling it, and has Snapario scroll it to the end. It also checks that a busy
window or clipboard doesn't block capture. CI runs it after every build and
keeps its pictures. It takes the screen for about a minute, so on your own PC run it only when you
can leave the PC alone. It starts the app with `SNAPARIO_DATA` on a new folder and with
`SNAPARIO_CHECK` set, which leaves Snapario's own windows in screen pictures and has the app note
what it does, and where the buttons of the picker's bar are, in `check.log` in that folder:

```bash
dotnet run --project windows/Snapario.ClickCheck -- <path to Snapario.exe> [folder for pictures]
```

The release workflow runs the same checks against the installed, signed x64 app. It sets
`SNAPARIO_REAL_CAPTURE=1` so Windows leaves Snapario's own windows out of screenshots as it does
in normal use. Judge long pictures only from such a run: otherwise the flying card can end up in them. For pictures of the interface, use the Windows build's `look` artifact.

The shelf lives in `%LOCALAPPDATA%\SnaparioData`, outside the installation. Older versions
kept it in `Snapario\Data`. The app and agent move that folder on a normal update. During
a reinstall, handle `--veloapp-install` before loading the UI or update manager. Setup stops
the hook after 30 seconds, deletes the old installation and still returns success. Keep the
directory move first. When changing Velopack, check that argument and the rollback directory
name in `ShelfDisk`. The release test checks the hook log and verifies the settings, shelf
entry, path and original PNG bytes after two reinstalls.

Before publishing, also run the installed build on a clean Windows 11 desktop without Visual
Studio or the Visual C++ redistributable. Developer machines can supply libraries missing
from the installer. Keep the terminal out of the way and leave the desktop alone throughout
the run. Check the exit code and the saved images, including the editor and selected background.
Investigate any failed or incomplete run before making the draft public.

For x64 software emulation on an Arm host, set `SNAPARIO_EMULATED=1` for ClickCheck.
It gives the driver eight times as long to wait and doubles pauses between actions.
The checks and app timeouts stay the same. Keep this variable unset for native timing checks.
To run only some of the steps, name them: `SNAPARIO_ONLY="scroll on,scrolling page"`.
"shelf" counts the pictures that "click", "drag" and "window" take, so name those with it. Run "look
closer" before "editor": opening the editor from a shelf that was away has broken where a fresh one worked.

The Windows workflow also runs ClickCheck with `SNAPARIO_TILE_CHECK=1`. It restores photos and
documents together, checks the rendered previews and icons, and hovers over both photos.
It also checks that a long filename wraps clear of the remove button on hover.
The images in `look/tiles` show the filenames, hover controls and Explorer icon.

Run `gh workflow run windows.yml -f visual=true` to also open five public sites in fresh Edge and Chrome
profiles. The check captures each tab, checks its host, cache file and visible site icon, then drags
a capture to another app. The `look/web` folder includes screenshots and timestamped frames of a
capture landing on the shelf. Run this on a disposable desktop because it records the whole screen.

## Layout

| Folder | What it holds |
|---|---|
| `Snapario.Core/` | Everything that needs no screen, ported from `SnaparioCore` and from the logic in the Mac app's `Store/`, `Picture/` and `Agent/` |
| `Snapario.Core.Tests/` | Its tests, ported from `SnaparioCore/Tests` |
| `Snapario/` | The WinUI 3 app: tray icon, shortcuts, capture, shelf, editor, settings |
| `Snapario.ClickCheck/` | The click-through check, a program that drives the built app |

Core folders mirror `SnaparioCore/Sources/SnaparioCore`, one `.cs` file for each `.swift` file, with the same name.

## Scrolling capture

Matching and stitching are in `Snapario.Core/Scrolling/`, ported from the Mac with its tests. The
app's part is in `Capture/`: `LongCapture` runs it, `ScrollReader` reads the frames off the screen,
`LongCaptureStrip` is what shows beside the page, and `AutoScroll` turns the wheel. Where Windows
differs from the Mac:

- The person's scrolling is seen with raw input (`Platform/RawInput.cs`), not a hook: a precision
  touchpad scrolls many apps without any wheel message a hook would get.
- Frames come from Windows Graphics Capture. What it needs is loaded while the first selection is
  open. It reads from right after each screenshot, for the page may be a screen further by the time
  the app hears of the wheel. Where Windows cannot leave out its capture border, it starts with the
  first scroll, so other screenshots draw none.
- Windows has no scrolling by points. `WheelPacer` turns notches and learns from the frames how far
  one goes in this app.
- Its own turns are marked `0x534E4150` in `dwExtraInfo`, which raw input hands back, so they are
  not taken for the person's.
- The wheel goes to the window under the pointer, which only the strip's button moves, onto the
  page. Off the page, scrolling waits and says so. A page of an app run as administrator does not take the turns,
  and the strip says it has to be scrolled by hand.
- Enter and Escape are system hotkeys only while the strip is up.
- Scrolling by itself is off until **Scroll long pages for me** is turned on. Nothing about it shows
  before that but the switch in Settings and the welcome, and a **Scroll for me** button in the
  strip after three screens scrolled by hand, three times at most.
- A hard flick is not slowed down, as it is on the Mac. The page says which way to scroll back.

Under `SNAPARIO_CHECK`, `check.log` has a `[scroll]` line with the frames taken in and how long each
took. Stitching on an Apple M5 Max (not yet measured on a PC): 3 ms a frame at 1920×1000 and 9 ms
at 3840×1900, against 33 ms for 30 a second. Packing an 11,000-row picture takes 0.25 to 0.9 s,
which is why it is done while the page rests, before Done is pressed.

## Porting from Swift

- Namespace `Snapario.Core` everywhere in the core. Names in PascalCase, otherwise as in Swift.
- `CGRect`, `CGPoint`, `CGSize` become `Rect`, `Point`, `Size` from `Geometry/Geometry.cs`. They keep
  CoreGraphics' rules for null boxes, touching edges and far edges, so tuned rules give the same answers.
- `CGFloat` becomes `double`. Swift's `.rounded()` rounds halves away from zero: use `.Rounded()`, never
  `Math.Round(x)`. `.rounded(.down)` is `Math.Floor`, `.rounded(.up)` is `Math.Ceiling`, `Int(x)` is `(int)x`.
- `CGImage` becomes `PixelImage`: premultiplied RGBA bytes, rows from the top. `CGContext` drawing
  becomes SkiaSharp through `PixelImage.Draw`, which counts from the top left. CoreGraphics counts
  from the bottom left unless the Swift code flipped it, so flip y where it didn't.
- A Swift `struct` becomes a `record struct`, so copies stay copies. An `enum` with associated values
  becomes an abstract `record` with one subclass for each case.
- Optional becomes nullable. `UUID` becomes `Guid`, `Date` becomes `DateTimeOffset`, a file `URL` becomes a
  `string` path, a web `URL` becomes `Uri`.
- `Codable` becomes System.Text.Json with `Json.Options`: the same property names in camelCase, enums by
  name, and nulls left out. A private saved property gets `[JsonInclude]` and its Swift name.
- Apple's text reader and face finder (Vision), spell checker and on-device model (FoundationModels)
  stay outside the core, behind interfaces. The Windows app fills the first three with what Windows
  has built in (`Services/`). `Namer.Model` stays empty: the Windows AI APIs answer only an app with
  a package identity, which Velopack's installer does not give. So Windows names no pictures, and
  finds other people's names only beside a profile picture.
- The network behind Vanish in photos is `Snapario/Assets/Erase.onnx`, made by `Tools/make-erase-model.py`.
  `PhotoFill` in the core takes it as a function; `Services/ErasePainter.cs`, built into the app and the
  agent server, runs it with the ONNX Runtime the Windows App SDK already brings.
- Keep the doc comments, in the same plain words.
- Tests use xUnit: one class for each Swift test file, with the same test names in PascalCase. Draw
  test pictures with SkiaSharp, antialiased and on whole pixels as CoreGraphics would. If a tuned
  test fails only because Skia draws edges a little differently, fix the drawing, not the rule.

## Porting the app

The app is WinUI 3 written in C# alone, with no XAML files: views are built in code, and a
control template that must be XAML is loaded from a string with `XamlReader.Load` (see
`Support/Chrome.cs`). `./check.sh app` compiles it on a Mac; only Windows' packaging steps fail
there, and the script ignores them. Nothing runs on a Mac, so read each WinUI and Win32 call
with care: the UI thread (`App.Current.Queue`), desktop pixels against view points
(`Window.Scale()`, `Screen.Scale`), and releasing what Win32 hands out.

What is there to build on:

| Need | Use |
|---|---|
| The shelf's items and what to do with them | `App.Current.Store` (`ShelfStore` in the core) |
| A floating window: no frame, no taskbar button, on top, out of captures | `window.MakeFloating()`, `Place(rect)`, `ShowQuietly()` in `Support/Floating.cs` |
| A see-through layer over everything, clicks pass through | `Platform/LayeredWindow.cs`, drawn with SkiaSharp into a `PixelImage` |
| Drawing in the editor | Draw into an `SKBitmap` and copy its pixels to a WinUI `WriteableBitmap` as in `Notes/EditorPicture.cs`. The old `SKXamlCanvas` needs native libraries missing on clean PCs. |
| Pointer events in any window | When the shelf draws anew, WinUI repeats the last place it knew there, even in another window that is being dragged in. Trust such a place only with `ShelfPanel.HasPointer` in the shelf, and with `IsInContact` during a drag elsewhere. |
| Displays and their scales | `Platform/Screen.cs` |
| Pictures of the screen and of windows; the window list | `Capture/ScreenShooter.cs`, `Capture/WindowProbe.cs` |
| An ordinary window | Set its content, then `Chrome.ApplyTheme(window)`, then show it: title bar, Mica, Ctrl+W, theme, and no black box before the first frame |
| Buttons and the brand colour | `Support/Chrome.cs` (`Quiet`, `Primary`, `Pill`, `Subtle`), `Brand.Orange` |
| Cards, edges and corners | `Fluent` in `Support/Chrome.cs`: Windows 11's own colours for both themes and the contrast themes. A window without a frame gets `Fluent.Outline` |
| An icon | `Ui.Icon(Glyph.Camera)` in a window, `Icons.Draw` in the picker. 16 points beside words, 20 above them, 12 on a picture. Never a font's |
| A new icon | Add it to `Glyph` and to `Drawings` in `Snapario.Core/Icons.cs`, on 16 points with straight lines through the middle of a point (.5). They are moved onto whole pixels when shown |
| What is on: switches, sliders, tabs, links | Nothing to do. `Brand.Accent` makes orange the accent of every WinUI control. A style of your own needs `BasedOn` the default one, or it loses its round corners |
| Settings | `Setting` in `Support/Settings.cs`, same names as the Mac |
| Shortcuts and their labels | `HotKeys.Shared`, `ShortcutAction.Title()` |
| A menu at the pointer | `MenuFlyout`. The tray has no window to open one from, so `App/AppMenu.cs` lends it an unseen one |
| Win32 calls | `Platform/Native.cs`; add what is missing in your own file |

Rules:

- Behave as the Mac app does, and look like a Windows 11 app: Segoe UI Variable, Fluent
  controls, Mica behind windows and acrylic behind the shelf, flat cards, 8-point corners. No
  gradients, glow or glass of our own, no icon where the words are enough, and orange only for the
  main button and what is on. Keep the Mac's layout, words and order. Shortcut labels come from
  `Shortcut.Label` ("Ctrl+Shift+3"), never ⌘.
- Pictures come first on the shelf: they never shrink, turn to text or move on a timer.
  Actions on an item go on the item. A timed action shows its start, its running state, one
  Stop, and proof it landed.
- Each `.checkpoint("name")` in the Mac's views becomes `AutomationProperties.AutomationId` with
  the same name, which the click-through check finds it by.
- Mac things with no Windows counterpart, such as trackpad taps, are left out with a one-line
  comment that says so.

## Signing a release

`windows-release.yml` signs in its `sign` job, the only job that sees the signing account. That
job runs on Linux in the `release` environment, which GitHub allows only from `main`. Its secrets
are the Azure app's tenant, client ID and client secret, and the Artifact Signing endpoint,
account and certificate profile (Futuristica d.o.o.). The client secret expires on 8 November
2028. Before then, make a new one in Azure, save it in Bitwarden and set `AZURE_CLIENT_SECRET`
again. A federated credential for this repository's `release` environment would remove the
secret altogether.

`vpk [win] pack --signTemplate` calls `windows/sign.py` once for every binary in the package.
It signs Snapario's own files, the updater and Setup with [Jsign](https://ebourg.github.io/jsign/),
SHA-256 and a Microsoft RFC 3161 timestamp, and leaves third-party signatures as they are. The
job stops unless exactly eight files were signed per architecture, so a new program of ours must
be added to `sign.py`. Signing during packaging puts the same signed files in Setup, the portable
ZIP and the update packages. The delta is made from the last public release.

Each architecture is then checked once, signed, on a fresh desktop: the last public release
applies the new package with its own updater, Setup reinstalls twice and keeps the shelf
(`Test-InstallerData.ps1`), every one of our files is signed (`Test-WindowsSignature.ps1`), and
the app and agent server start. x64 also runs the click-through; ARM64 skips it, as every Windows
push runs it in `windows.yml`. Only then are the files added to the draft.
