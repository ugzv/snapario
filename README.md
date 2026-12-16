# <img src="site/assets/icon-180.png" width="32" height="32" alt=""> Snapario

**Screenshots, ready to go.** Snapario adds a small shelf to your Mac or Windows PC. Every screenshot lands there, ready to drop into a chat, an email or a document.

[**Mac**](https://github.com/ugzv/snapario/releases/latest/download/Snapario.dmg) · [**Windows x64**](https://github.com/ugzv/snapario/releases/latest/download/Snapario-win-x64-Setup.exe) · [**Windows ARM64**](https://github.com/ugzv/snapario/releases/latest/download/Snapario-win-arm64-Setup.exe) · [Release notes](https://snapario.com/release-notes) · [snapario.com](https://snapario.com)

Mac requires Apple silicon and macOS 26 or later. On Windows, choose x64 for Intel or AMD and ARM64 for Arm PCs. Both Windows installers are signed by **Futuristica d.o.o.**

<img src="site/assets/shelf.png" width="330" alt="The Snapario shelf while planning a trip to Lisbon: a loft on airbnb.com, stills from a YouTube video and a walk in Maps">

## Click what you want

Press **⌘3** on Mac or **Ctrl+Shift+3** on Windows and the screen holds still, even a video, an open menu or a tooltip. Point at a button, a photo or a paragraph, and Snapario finds its edges. Click, and it's on the shelf.

- **Scroll** to take more or less: a line, the paragraph, the whole card.
- **Drag roughly** and the frame glides to a clean fit. Hold ⌘ on Mac or Ctrl on Windows to drag freely.
- **Shift-click** several things, even on two displays. They arrive together, in order.

It learns too: correct its pick the same way twice, and it starts there next time.

## The shelf

Shots you take together stay together, named after the page or window they came from. Drag one picture out, or grab the heading and take the whole set. Recordings, downloads, screenshots from other apps and copied images can land here as well.

Pin what you want to keep. The rest tidies itself up: used shots go a day later, unused ones go to the Trash after a week. Files in your own folders are never touched.

## Mark it, then send it

Double-click a picture to edit it. Click something to box it and type a note right there, point an arrow at it, or cover a name or a card number. The picture sits on a background made from its own colors, with a small strip that says where it came from. Logins and tracking codes in the address are left out.

<img src="site/assets/made/edit-mark.webp" width="640" alt="A loft listing with two numbered notes, on a soft orange background, with a strip below naming the page, site and time">

## Shortcuts

| Mac | Windows | Action |
|---|---|---|
| ⌘3 | Ctrl+Shift+3 | Take a screenshot. Click, drag, or hold Space for a window |
| ⇧⌘3 | Ctrl+Alt+Shift+3 | Whole screen |
| ⌥⌘3 | Ctrl+Shift+2 | Same area again |
| ⌘4 | Ctrl+Shift+4 | Record the screen. Press again to stop |
| ⌃⌥C | Ctrl+Alt+Shift+C | Copy the newest set you haven't used |
| ⌃⌥S | Ctrl+Alt+Shift+S | Show or hide the shelf |

To change one, open **Settings → Shortcuts**, click it and type the new keys. While Snapario holds ⌘3 and ⌘4, those keys won't switch browser tabs, so pick others there if you use them.

## For coding agents

Snapario can hand your screenshots to Claude Code, Codex or any agent that speaks MCP. It knows which project a shot belongs to, from the terminal you were in or the local site you were testing. Connect it once, then ask "look at my last screenshot." On Mac, run this command in Terminal.

```bash
claude mcp add --scope user snapario -- /Applications/Snapario.app/Contents/MacOS/Snapario mcp
```

**Settings → Advanced** copies the command for your computer. On Windows it points to `snapario-mcp.exe`.

## Privacy

No account, no tracking. Pictures are read and named on your computer. The only requests it makes are for website icons and a daily update check, and both can be turned off in Settings.

## Build from source

For Windows, see [Building Snapario for Windows](windows/DEVELOPING.md). On Mac, use Xcode 27 or later.

```bash
git clone https://github.com/ugzv/snapario.git
cd snapario
xcodebuild -project Snapario.xcodeproj -scheme Snapario -derivedDataPath .build/xcode build
open .build/xcode/Build/Products/Debug/Snapario.app
```

[DEVELOPING.md](DEVELOPING.md) covers the checks, the layout of the code and how a release is made.

## License

[GPL-3.0](LICENSE)
