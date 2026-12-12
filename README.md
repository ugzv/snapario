# <img src="site/assets/icon-180.png" width="32" height="32" alt=""> Snapario

A free, native macOS shelf for screenshots, recordings and downloads. It groups them into sets you can drag into any app, one item or the whole set at a time, and your coding agent can read it.

[**Download for Mac**](https://github.com/ugzv/snapario/releases/latest/download/Snapario.dmg) · [snapario.com](https://snapario.com) · macOS 27 or later

<img src="site/assets/shelf.png" width="380" alt="The Snapario shelf: three sets of captures, with a button for each project">

## Install

Download [Snapario.dmg](https://github.com/ugzv/snapario/releases/latest/download/Snapario.dmg), open it and drag Snapario to Applications. It is signed and notarised. On first use macOS asks for Screen Recording access, and, the first time you capture a browser window, to let Snapario read the page's address.

## Using it

Snapario lives in the menu bar. Click its icon to show or hide the shelf; right-click it for capture actions and settings. The shelf has its own buttons for a screenshot, a video and that menu, and a switch along the bottom between what is recent and what is earlier.

Choose **Settings…** from either menu or press ⌘, while a Snapario window is active. Changes save automatically.

| Settings | What you can change |
|---|---|
| General | Open at login, collect pictures from the clipboard, watch screenshot and download folders, and name images on this Mac |
| Capture | Learn from corrections, snap to edges, show the magnifier, feel trackpad feedback, include the pointer in video and choose when to stop recording |
| Shelf | Choose when the shelf opens, how long it stays, where it appears and whether captures fly into it. Manage suggestions and website project rules |
| Sharing | Preview frames and the info strip. Choose whether to shrink screenshots for agents |
| Privacy | Check screen access, control website icon downloads and review automatic hiding rules |
| Shortcuts | Look up shortcuts and see which ones macOS could not register |

Turning off a source leaves existing items alone. Turning it back on picks up new arrivals only. Snapario still adds its own captures and anything dropped on the shelf.

By default, the shelf opens when something arrives. Choose “For Snapario captures only” to collect imports quietly or “Manually” to open the shelf yourself. A dot on the icon means a capture still waits unused.

The shelf hides six seconds after you drop, paste or copy something out of it. If you use nothing, the default wait is 30 seconds for an automatic opening and five minutes when you open it yourself. Pointing at the shelf, dragging from it or editing a picture keeps it open.

Drag a thumbnail to take one item or the row heading to take the whole set. Three captures in 10 seconds form a set of their own, as do two captures from different apps or sites within 10 seconds. The burst includes consecutive shots up to 10 seconds apart and ends at a longer pause. Slower captures from the same project can stay together across apps for up to two minutes between shots. When the project is unknown, the site or app guides grouping. Two shots of the same view get a Before & After label. Using or editing an item closes its set. Downloads stay separate from captures.

⌘-click thumbnails across sets. The strip shows the picks in drag order. Drag a selected thumbnail, copy the picks or choose Group to keep those captures together. Right-click a capture for suggested merges, automatic grouping or Pin Set. Similar pictures can fold together. Expand them to pick one, or drag the row heading to take the whole set.

For related work across apps, Snapario can suggest up to four earlier sets from the last 20 minutes. It checks for a shared project first. When Apple's on-device model is available, it can also compare titles and visible text. Protected, pinned, edited, used and manually grouped captures are excluded. Review a suggestion, adjust the picks, then drag or choose Group. Turn off “Suggest related captures” in Settings → Shelf to stop these suggestions.

Click Compare on a Before & After pair, or ⌘-click pictures and click the split rectangle in the selection bar. With two pictures, drag the divider to compare them or use Changes to see differences in orange. Images align at the top left. The change count is measured on the comparison canvas, up to 3072 pixels on its longest side. Side by Side, Stack and Grid combine pictures with a choice of spacing and background. Save to Shelf keeps the originals and adds a PNG with notes and privacy covers applied. Combined layouts scale down together if they exceed 6144 pixels.

Double-click a picture or choose **Edit Picture**. For Quick Preview, hover over a picture and press Space within three seconds. Press Space again to close the preview.

Choose **Note** to add a numbered note, edit an existing number or drag it to move the mark. With **Arrow**, click where the tip should land or drag from tail to tip. With **Outline** or **Highlight**, click the orange preview or drag around an area. Every mark without words shows a dashed **Add Note** chip beside it: click it, or the number, in any of these four tools to type, move or remove the mark. The selected tool is lit solid orange and named beside its one-line help above the bar. **Hide** and **Blur** leave numbers alone, so a cover can start anywhere. Marks are numbered only when there are several, since a number links a mark to what is said about it elsewhere ("1 is misaligned, 2 is fine"); a lone arrow or box stands bare and a lone note gets a small pin. The **Numbers** menu in the editor's top bar picks Automatic, Always or Never for that picture, and the agent is told whether the picture shows numbers. An arrow is a tapered stroke with a barbed head, an outline is a bold line with a white edge, and a highlight tints what is under it so words stay sharp.

Drag with **Hide** or **Blur** to cover an area. Click the cover with the same tool to reveal it. **Privacy** can hide private details and names automatically. **Crop** saves a separate picture on the shelf. **More** includes **Copy Text** and the option to clear marks. Edits save as you work. **Copy & Close** puts the edited picture on the clipboard.

Use the magnifying glass to search across Recent and Earlier. Snapario reads text from capture images on this Mac while you search. It skips protected images and discards the text when search closes.

For ten seconds after a screenshot, click Undo or swipe left on that button to move the shot to the Trash. A newer clipboard copy stays put. Removing or clearing moves Snapario's own captures to the Trash. Used ones are deleted a day after use, and unused ones go to the Trash after a week. Pinned sets stay in Recent and skip automatic cleanup and Clear Used. You can still remove them explicitly.

## Projects

The shelf has a button for each project with something on it. Click one to see only what is from it, and click it again to see everything.

A project is a folder in `~/Dev`. Each capture is placed in one on this Mac, from the surest sign down:

1. A page served by this Mac: the folder its server runs from, asked as the page is captured. Servers in Docker Compose and git worktrees count.
2. A repository page, such as on GitHub: the project cloned from it.
3. A site you gave to a project, or one named after it (`park.auto`).
4. A window title with the project's name as one of its parts.
5. The text in the picture, when one project clearly leads it.
6. A local page that says none of this: the other captures of the same port within the hour.

A capture none of these decides is left without a project rather than guessed. To fix one, right-click it and choose Project, or "Always for …" to give a whole site to a project. A choice you make is never changed by itself.

| Shortcut | Action |
|---|---|
| ⌘3 | Capture: click what is under the pointer, or drag an area. Hold Space to pick a window instead, or ⌥ to mark what you mean. A bar along the bottom has the same choices, and video or the whole screen. |
| ⌘⇧3 | Capture the whole screen |
| ⌥⌘3 | Capture the same area or window again |
| ⌘4 | Record an area or window; press again to stop |
| ⌘⇧4 | Record the whole screen |
| ⌃⌥A | Add numbered notes to the latest capture |
| ⌃⌥S | Show or hide the shelf: at the pointer, or at the right edge on a small screen |
| ⌃⌥C | Copy the latest set, ready to paste |

## Point and click

Whatever is under the pointer lights up: a button, a paragraph of text, a list entry, a picture, a card, a panel or the whole window. Click to capture it. Scroll, or press ↑ and ↓, for something larger or smaller, down to a single line or word. This is worked out from the picture on this Mac, so it works in any app, terminals included, and needs no extra access.

The orange outline glides between levels as you scroll. A brief ripple and a light tap on supported trackpads signal a settled target. Reduce Motion turns these cues off. The highlight follows the corners of a card, a round button or a pill when Snapario can see the outline. The saved crop stays rectangular. In a feed, point at a thumbnail to take the picture. Press ↑ to include the post when Snapario can see its edges or the dividers between posts. Changes in text colour and vertical separators help it pick out individual links and labels.

During a screenshot drag a magnifier follows the snapped corner. Start just outside a corner of a picture or card and drag towards it. A small orange corner suggests where to stop. Dashed guides turn solid when the margins match. You can also snap directly to an item or window edge. An edge does not cut a word or a line in half when a clean place is close, and runs on to the end of lines you have mostly taken. Hold ⌘ to drag freely, and Space to move the area while you drag it.

## Freeze and mark

The screen freezes the moment you press ⌘3, so a tooltip, a hover state or a moment of motion is still there when you pick it. A video is picked on the live screen.

Shift-click the first item or choose Multiple. Click or drag more areas on the same frozen screen or another display. Click a selected element again to remove it. Backspace undoes the last pick. Return saves the visible areas as separate pictures in one set in pick order and leaves the clipboard alone. Escape discards the batch.

Scroll or use ↑ and ↓ to change what a click captures. After you accept the same correction twice on a similar layout, Snapario can start at that level in that app or on that site. A small target symbol marks a learned pick. Protected captures are skipped. The local history uses hashed source identifiers and shape categories. It holds up to 200 corrections and ignores entries older than 30 days. In Settings → Capture, you can pause learning or forget all saved corrections.

To point at something, hold ⌥ and click it: its window is taken with a box round it. Or hold ⌥ as you let go of a drag, or press Mark in the bar first. Then click a thing to box it, or drag a box, or click a bare spot, and type a note beside its number if words help. Return finishes a note, and with nothing being typed it copies, as does ⌘Return at any time. The picture is copied with the boxes numbered and the notes drawn on, so a message can say "1 is misaligned, 2 is fine". Backspace takes the last mark back and Escape drops the capture. While marking, scroll or use ↑ and ↓ to choose a larger or smaller element before clicking. Choose Outline, Arrow or Highlight to preview the mark in orange. The note editor also offers these tools. Hold ⌘ to draw freely. The exported picture keeps the shape and uses a note color that stands out against the background.

## Record the screen

Click **Video** or press ⌘4. Click the highlighted area, drag your own, or hold Space and click a window. Choose **Screen** or press ⇧⌘4 for the whole screen. A dashed red outline means the selection is ready. Click **Start Recording** in the middle of the selection or press Return. Escape cancels before you start.

The outline turns solid and the timer starts. Click **Stop & Save**, press ⌘4, or click the time in the menu bar to finish. The macOS stop button saves the video too. The trash button discards it. Click a saved video on the shelf to play it. Escape closes the player. Command-click selects it for a group drag.

Snapario records without sound. Recordings stop after 2 minutes by default. In Settings → Capture, choose 30 seconds, 1 minute, 2 minutes or 5 minutes for future recordings. The video is an H.264 MP4 at the screen's own pixels, so text stays sharp: about 2 MB a minute for a still screen, up to about 60 for constant scrolling. It lands on the shelf and on the clipboard. "Copy Key Frames" gives the moments where the screen changed as pictures, which is also what an agent gets.

A recording cannot be covered. One from a site or app set to be hidden is not copied by itself and is not given to agents.

## What goes out with a capture

Snapario keeps each new capture as a full-resolution PNG. Copy and drag include the current sharing style. Windows start with the desktop wallpaper. New smart selections of cards, dialogs and controls start with Adaptive. It samples the covered picture and builds a gradient from its colors and edge brightness. Photos, text and hand-drawn areas start without a background. These defaults also apply when you pick several things from one freeze.

Adaptive uses the amount and position of color in the picture to place soft washes, clouds or fading dots. A website icon can shift the secondary hue by up to six degrees. Browser and app icons stay out of the palette. Under **Style & Export → Background**, set **Pattern** to zero for a plain gradient.

Adaptive keeps detected corners. If all four corners are plain and opaque, it gently rounds a square-edged capture by 1.2% of its shorter side. Set **Frame → Corners** to zero to keep square corners.

On Adaptive backgrounds the source details are centered. When enabled, the Snapario wordmark follows the time in the same line. If it would shorten the source details, the wordmark and its separator disappear. Site icons keep their transparency and get rounded corners.

In **Settings → Sharing**, choose a preset or click **Customize** for windows, cards and controls, or text, photos and areas. Each category has its own default for new captures. Automatic restores the original behavior. The preview uses a sample picture.

Press Space over a thumbnail and choose **Style & Export** to see how the shared copy will look. Star backgrounds you like (the star shows when you point at one), import an image, or pick a solid color or transparency. Studio takes its colors from the covered picture. Desktop uses only the display’s wallpaper layer and falls back to Studio when it’s unavailable. Snapario saves the wallpaper locally with the capture on first successful export. Identical images share a file. Imports are local copies too. Removing one from the gallery leaves existing designs intact. Old captures with a background already in the file keep it.

**Frame** sets padding, corners, shadow, border, tone and the optional device frame. Auto shadow strength follows the brightness around the picture. The shadow fits the space left by the device frame and info strip, and stays small on small controls.

Keep the original proportions or fit the whole picture inside a square, 4:5, 16:9, 9:16 or custom canvas. Custom sizes accept 128 to 6144 pixels per side, including any info strip. **Brand** controls the strip, Snapario logo and a custom watermark. Save a preset to reuse the design. Apply updates the shelf. Undo in the preview leaves privacy covers alone. **Save As** exports a lossless PNG or a compressed JPEG with white behind transparent areas, even before you apply a style.

Click the sparkles on the shelf to **Beautify**. Each click immediately applies a different background and frame to the shared copy. The original file, notes and privacy covers stay intact. To preview changes first, open **Style & Export** and click **Try Next Style**, then **Apply Style** or **Cancel**. The editor can suggest a style using the app and picture shape. If enabled under Sharing, Apple’s on-device model can also suggest one from visible text on unprotected pictures. For a group, right-click a set and choose **Style Set**, or ⌘-click pictures and choose **Style Selection**. Step through the previews and choose **Apply to All**. Each picture keeps its own content, notes and privacy covers.

On framed pictures, the background continues behind the source details and Snapario logo. The lettering changes from light to dark to stay readable. Turn off **Blend info strip into background** in Settings → Sharing for a separate dark strip. Clean and transparent pictures always use a separate strip when one is shown. The automatic info strip skips small crops when it would take up too much space. Two lines show the title and source, with the time and any distinct project when they fit. Browser captures use the site icon when available and fall back to the browser icon. A matching tab title can fill in a clipped window title. Copy Details keeps the date and dimensions. Shared web addresses omit login details, query parameters and fragments. With something hidden, only the app and the site remain, and it says that parts were covered or replaced. Turn off “Show info strip” in Settings → Sharing to hide it by default.

<img src="site/assets/shared.png" width="640" alt="A shared capture: two numbered notes on the page, and the strip below saying which page it shows">

## Hide automatically

Right-click a capture and choose "Always Hide on …" to hide private details, other people's names, or both in everything captured from that site or app. Such a capture is not copied, dragged or handed to an agent until it has been checked, and it goes out under a plain name. Review or remove these rules in Settings → Privacy.

## Let an agent read the shelf

Snapario can hand the newest set straight to an agent, so nothing has to be dragged. Register it once with Claude Code:

```bash
claude mcp add --scope user snapario -- /Applications/Snapario.app/Contents/MacOS/Snapario mcp
```

Then say "look at my last screenshots", or point further back: "the build error from GitHub", "the snapario screenshots". The agent gets each picture's file, where it came from and your notes. The MCP server sends context separately in text and structured fields. Notes include their position as fractions of the image from the top left. Boxes also include their width and height in the same units. Its PNGs keep privacy covers and notes and omit added backgrounds, shadows, branding and footers. Large captures are limited to 2000 pixels on the long side unless you turn off shrinking for agents. For a chat that uses paste, right-click a picture and choose **Copy for Agent** to get the same clean PNG. A picture with something hidden goes out under a plain name and says only which app and site it came from. Fetched items are marked used.

## Privacy

There is no account, no telemetry and no analytics. Pictures are read, named and searched on your Mac, with Apple's own models. To show a website’s icon, Snapario may request its favicon and home page, then follow the icon link. Snapario checks its cache and public icon files in a local project named after the full host before requesting an icon. Turn off “Download website icons” in Settings → Privacy to use only local and cached icons.

## Build from source

Needs macOS 27 or later and Xcode 27 or later.

```bash
git clone https://github.com/ugzv/snapario.git
cd snapario
xcodebuild -project Snapario.xcodeproj -scheme Snapario -derivedDataPath .build/xcode build
open .build/xcode/Build/Products/Debug/Snapario.app
```

As cloned, the app is signed to run on your Mac only, so macOS asks for its permissions again after a rebuild. Sign with your own team to keep them: see `Config/Signing.xcconfig`.

## Tests

```bash
swift test --package-path SnaparioCore
Tools/check.sh
```

The second clicks through a debug build on a made-up shelf. It needs an unlocked screen and takes the keyboard while it runs. To check Undo, frozen picks, markup and comparison without using the display, run the debug executable with `SNAPARIO_CHECK=store`. Both checks use a private clipboard and a disposable shelf. Run them one at a time.

## Layout

`SnaparioCore/` is a package with the rules that need no screen, all tested: grouping into sets, fitting pictures into rows, what may go out with an item, finding private text, telling which project a capture is from, and finding the things on a screen and which one is meant.

`Snapario/` is the app, one folder per part:

| Folder | What is in it |
|---|---|
| `App/` | Setup and commands (`AppDelegate`), the menu bar icon and its menu, when the shelf leaves by itself |
| `Store/` | The shelf's items and what happens to them: taken in, handed out, hidden, named, placed in projects and saved; the watched folders and clipboard |
| `Shelf/` | The floating panel and its views, dragging out and the right-click menu |
| `Capture/` | Picking and taking a picture: the selection overlay, ScreenCaptureKit, finding windows and browser pages |
| `Record/` | Recording video and picking its key frames |
| `Notes/` | The notes window |
| `Picture/` | What is done to pictures: drawing notes, covering hidden parts, finding private details |
| `Agent/` | The `Snapario mcp` server |
| `Support/` | Small shared helpers, and every keyboard shortcut (`Shortcut`) |
| `Debug/` | The click-through check, and ways to drive a debug build from a script |

A capture goes from `AreaCapture` through `CaptureIntake` to `ShelfStore`, which saves it and has `ShelfExports` draw the version that is handed out. The shelf's views read the store. The agent server runs as its own process and reads what the store saved.

## Release and website

`Tools/release.sh --publish` builds, signs and notarises the app and uploads `Snapario.dmg` as a GitHub release. The website is the static folder `site/`, served by Cloudflare Pages, with `functions/` redirecting the other host names to `snapario.com`:

```bash
Tools/deploy-site.py
```

It deploys what is committed with each file's own hash in its address. `snapario.com` lets browsers keep styles, scripts and pictures for hours, so deploying `site/` with `wrangler` directly would leave returning visitors with a new page drawn in old styles.

`Tools/RenderIcon.swift` draws the mark, a leaning capture (on a box in the app icon), and the logo, the name in Fredoka (`Tools/Fonts`) with the same capture as the dot of its i and the hole of each round letter. It writes the app icon, the menu bar glyph, the logo on shared captures and the website's art:

```bash
swift Tools/RenderIcon.swift
```

The website's demo is built in the page (`site/demo.js`, `site/shelf.js`), after the app's own shelf and flight. `Tools/RenderFilm/main.swift` renders a short film of a capture from that flight animation; its first lines say how to run it.

## License

[GPL-3.0](LICENSE)
