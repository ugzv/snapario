# Working on Snapario

This guide covers the Mac app and the website. For the Windows app, see [Building Snapario for Windows](windows/DEVELOPING.md).

## Build and check

On a Mac with macOS 26 and Xcode 27 or later, build and open a local copy.

```bash
git clone https://github.com/ugzv/snapario.git
cd snapario
xcodebuild -project Snapario.xcodeproj -scheme Snapario -derivedDataPath .build/xcode build
open .build/xcode/Build/Products/Debug/Snapario.app
```

Choose a check to run from the same folder.

```bash
swift test --package-path SnaparioCore          # the logic, in a few seconds
Tools/check.sh                                  # the app on a made-up shelf, in ten seconds
Tools/check.sh look [folder]                    # draws every window and export to pictures
Tools/check.sh scroll                           # follows web pages while they scroll
Tools/check.sh clicks                           # clicks through the app
```

`Tools/check.sh` and its `look` and `scroll` modes show nothing and leave the mouse, the keyboard and the clipboard alone. `clicks` takes the screen and the keyboard for half a minute. Two `look` folders from before and after a change differ only where the change shows, and in clock times. With `SNAPARIO_SCROLL_PAGE=<address>`, `scroll` follows that page instead, in flicks of `SNAPARIO_SCROLL_FLICK` points (1500 if not given), and keeps the picture in the folder `SNAPARIO_LOOK` names (`SNAPARIO_SCROLL_COLUMN=<left>,<top>,<width>` follows only that part of the window, down to its bottom); with `SNAPARIO_SCROLL_ITSELF=<folder>` too, Snapario scrolls that page by itself and keeps the picture there. Both then compare the picture with the page at rest, place by place. Where less than 90% is the same, they keep `apart-<points from the top>.png` with the page on the left and the picture on the right: look at it, for a page may have changed by itself. With `SNAPARIO_LOOK_PICTURES=<folder>`, `look` also draws each of your own pictures on Adaptive and on Studio.

A debug build reads another shelf with `SNAPARIO_DATA=<folder>` and other projects with `SNAPARIO_PROJECTS=<folder>`. Add the `mcp` argument to get what an agent would be given.

To install the latest local commit in `/Applications`, run `Tools/install.sh`. A local build is signed to run on your Mac only, and doesn't update itself. To keep macOS permissions from one build to the next, sign with your own team as described in `Config/Signing.xcconfig`.

## Where things are

`SnaparioCore/` is a package with the logic that needs no screen, and its tests. `Snapario/` is the app. Files added to either are picked up without touching the Xcode project.

| In the app | What it does | Its logic in the core |
|---|---|---|
| `App/` | Startup and the setup window, the menu bar, when the shelf leaves | |
| `Capture/` | Freezing the screen, picking on it, marking before copying, following a page as it scrolls | `Selection/`, `Scrolling/` |
| `Record/` | Video and its key frames | `Recording/` |
| `Store/` | What is on the shelf, on disk, and handed to other apps | `Shelf/` |
| `Shelf/` | The floating panel and everything on it | `Shelf/` |
| `Notes/` | The picture editor | `Marks/` |
| `Picture/` | Drawing the copy that is shared | `Looks/`, `Pixels/` |
| `Picture/PrivateDetails`, `Picture/Redactor` | Finding and covering what is private | `Privacy/` |
| `Agent/` | The `Snapario mcp` server | `Shelf/Handout` |
| `Settings/` | The settings pages | |
| `Support/` | Shortcuts, button styles, setting names, screen geometry | `Keys/` |
| `Debug/` | What `Tools/check.sh` runs | |

### From a capture to a paste

1. `AreaCapture` opens a `SelectionPanel` on each screen over `FrozenScreens`. `SelectionView` takes the mouse and keys and writes `SelectionState`, which `SelectionOverlay` draws.
2. What is picked comes out as a `Capture`. `CaptureIntake` gives it to `ShelfStore` and flies it to the shelf.
3. `ShelfStore` holds the items and saves them through `ShelfDisk`. Every change goes through `update` (redraws the shared copy) or `record` (does not).
4. `ShelfExports` makes the shared copy ahead of a drag with `Annotator`: covers first, then marks, then the background and caption. The original file is never changed. A drag holds a small copy of it, which `DragLift` grows out of the thumbnail.
5. `ShelfItem.handout` decides which file may go out, and `Handout.swift` which words.

The agent server is a separate process that reads the saved shelf.

### Where a common change goes

| To change | Look at |
|---|---|
| What a click selects | `SmartSelect`, from the boxes `ScreenBoxes` finds and `Reading` corrects by the words |
| Which window is under the pointer | `WindowProbe`. Some apps keep a clear window over the whole screen, and only its picture tells (`DrawnParts`). A picture takes 25 ms and they come one at a time, so only the windows on top are looked at before picking opens, and any other once it is pointed at |
| When the trackpad taps | `Trackpad`, which asks `Feel` while something is picked. Checks write their taps down in `Trackpad.felt` and leave the trackpad still |
| The exact edges of what is picked | `ThingShape` (and `OwnColor`, for a button with a picture on it), which `sharpen`s all found boxes once in the background (too slow for every move of the hand; a click before that looks up its own), so the preview, a click and a drag agree |
| What Vanish covers (`.hide` in the code) | `HideSpot`: always something whole, never half a word. In a photo `HideAim` asks Apple's network for the thing at that point and shows its outline (macOS 27; macOS fetches it, 55 MB, when Vanish is first used). Without it, or where it is not sure, it looks for what stands out, from closer and closer by. Vision answers on the main queue, so never block the main thread waiting for it. `Redactor` draws the covers |
| Vanishing while picking (V) | `SelectionVanish`: what lay over a window gives way to that window's own picture (`isCovered` tells), so it is gone for good. Anything else is erased and goes along as `hidden`, to bring back in the editor. What was painted on the screen goes with it (`PaintedPart`), because the picture taken has too little round it to paint the same again. Not for a long page or a video, which come from the live screen |
| How a hidden thing goes | `Vanishing.swift`: its own colours run round it while the picture is painted, then light from the hand turns it to dust |
| What Vanish puts in its place | `Fill`, made only from the picture round it: flat colours and lines run on. In a photo `PhotoFill` blanks the part, or only the thing's own `ShapeMask`, and has the network in `Erase.mlpackage` paint it (`ErasePainter` runs it, `Tools/make-erase-model.py` makes it). `SoftShadow` gives what lay in the thing's shadow its light back, so wood and cloth stay as they are. Without the network it is filled from patches |
| An icon in the bars or the editor | The SVGs in `Assets.xcassets/Icons`, by name in `Icon`: a square of 24, lines of 2, round corners of 4.5, at most one solid part. Match `window` in size: frames are 19 by 16 with their top at 4, and open shapes get a thicker line (2.3 to 2.8), or they look thin beside it. The website has copies in `site/index.html`, Windows both in `Icons.cs`: the same ones for its bars (`Bold`), and a finer set for menus and small buttons. Draw either at every display scale from 100% to 300% |
| The marking tools | `MarkupModel.Tool.shared` and `MarkPills`, shared by the editor and the bar while capturing |
| How a thing is cut from its page | `Cutout` asks in turn: `FittedBox` (a box measured to a fraction of a pixel, also when the pick was loose, short or cut it off), `SubjectMask` (a soft shadow) and `Card` on a page of one colour, `RoundedOutline` (round corners) and `FillOutline` (a tail, an odd shape) on a wallpaper or a photo |
| The edges of a shared photo | `PhotoEdges`, after none of those found a thing in it |
| Where a drag stops | `SmartSelect+Drag` |
| How a screenshot grows with its page, asked for or by scrolling on | `LongCapture` decides when it starts and ends, `LongCaptureStrip` shows it, `LongPicture` puts the page together from `ScrollFrame`s. `ScrollPilot` decides how to scroll a page by itself, `AutoScroll` sends the scrolling |
| What happens to a very tall picture | `TallPicture`, which reading, sharing, the editor and agents all ask |
| A background | `CaptureFrame.Background`, and `looks` there for the ones on offer. `FramedPicture+Background` draws it |
| The colours of Adaptive and Studio | `AdaptivePalette` reads them from the picture and the site's icon, `Backdrop` turns them into light, folds and shade |
| How a taken picture lifts and flies | `FlightCard`, started by `CaptureFlight` |
| How a mark looks | `MarkViews` on screen, `Annotator` in the shared picture |
| What counts as private | `PrivateText`, and raise `ShelfStore.searchRules` so saved pictures are searched again |
| What an item remembers | An optional property on `ShelfItem`, so shelves saved earlier still load |
| What an agent or the caption is told | `Handout.swift` |
| A setting | Its name in `Support/Settings.swift` and a control in `Settings/` |
| A shortcut | Its standard keys in `ShortcutAction`, its title in `Support/Shortcut.swift`, what it does in `AppDelegate`'s `HotKeys.shared.start`, and a row in `ShortcutSettings` |
| How captures form sets | `Grouper` |
| Which project a capture is from | `ShelfStore+Projects` has the clues and their order, `Projects.swift` matches them to folders |
| What a capture is called, and the file it goes out as | `Naming` cleans titles and makes file names, `ShelfStore+Naming` asks the model when a title says little. Files on disk are never renamed once a paste may point at them |

### Good to know

- The app target runs on the main actor unless code says `nonisolated`. The core does not.
- Windows, captures and the drawn overlay count points from the top left, AppKit from the bottom left. `Support/Geometry.swift` converts. Marks and covers are saved in shares of the picture, and `Shares.swift` turns them into points.
- The rules in `Selection/` were tuned on real pages. The same picture must give the same boxes after a clean-up. Page scores hide faults in terminals, so look at the picks on a terminal window too.
- The macOS text reader hangs when Swift tasks wait for it. Call `ScreenBoxes.read`, which has a queue of its own, and never `Reading.refine`.
- `clicks` finds controls by `.checkpoint("name")`. Keep the names when you move a view.
- The demo on the website copies how captures behave, in `site/capture.js` (pointing and taking), `site/shelf.js` (the shelf), `site/editor.js` (the editor) and `site/vanish.js` (the messy room). The room's outlines and what is behind each thing come from the app's own Vanish: make them again when it finds or paints better.

## Release and website

`Tools/release.sh` builds, signs and notarizes the Mac app and writes `Snapario.dmg`, the same image as `Snapario-update.dmg` for installed copies, and `appcast.xml`. `Tools/dmg.sh` lays out the disk image's window with Finder, so the first release from a terminal asks to let it control Finder. The installer pictures for both platforms come from `Tools/RenderIcon.swift`. Installed copies download it with [Sparkle](https://sparkle-project.org), check that it is signed with our key, and install it when the Mac locks, its screen turns off or Snapario quits. The shelf then offers the notes once, if the release has any for the Mac. The private key is in the Keychain.

`Tools/ship.sh` releases both platforms from a clean, pushed `main`. It tags `HEAD` as `v0.1.<commit count>`, creates a draft release and starts **Windows release**, which builds, signs and checks the Windows app in GitHub Actions while this Mac runs `Tools/release.sh`. It ends when the draft holds the disk image, the appcast and both Windows channels, about ten minutes later. Don't run `Tools/release.sh --publish`: it publishes the Mac files alone, and the website's Windows downloads then lead nowhere.

Write the [release notes](site/release-notes.html) once, on the website. Add the newest entry first, using the draft tag as the article ID (for example, `v0.1.233`). Give the date and the platforms that changed. For a shared release, mark platform-specific paragraphs with `data-platform`. Lead with what someone can do or what problem went away. Include a shortcut or an upgrade step when it helps. A feature worth seeing gets a `<figure>` with the real app in it, which `Tools/notes.py` leaves out of the update feeds. Push the notes, then run `Tools/ship.sh publish`: it copies each platform’s notes into its update feed with `Tools/notes.py`, deploys the website, publishes the draft as the latest release, checks that both update feeds offer it and has the previous Windows release update itself to it through the real feed (**Windows live update**). Keep GitHub release descriptions to the one link to the notes. Sparkle uses the same link for new Mac builds.

`Tools/install.sh` gives the build a number that counts as newer than the released copy, so it isn't replaced by an update.

Cloudflare Pages serves `site/`. The redirects in `functions/` send visitors to `snapario.com`. `wrangler.toml` holds the project’s settings. Deploy the committed website with `Tools/deploy-site.py`. It adds a content hash to each asset URL: deploying with Wrangler alone can leave returning visitors with old styles and scripts.

The browser picks the installer in `site/downloads.js`. Run `node --test Tools/downloads.test.mjs` to check the choices. The version shown on the page comes from `functions/release.js`, which caches the latest GitHub tag for five minutes. Downloads always go straight to GitHub’s latest release.

Copies in use are counted without an ID. Once a day `UsageCount` in each app posts what `DailyCount` works out to `functions/count.js`, which adds it to a total in the D1 database of `Tools/usage.sql`. `Tools/usage.py` shows the totals. A copy sends nothing before it has said so on screen, and a new one is counted a minute after its setup window closes. What is sent must match [the privacy page](site/privacy.html).

GitHub only gives download totals, so each run of `Tools/usage.py` also saves today's and shows what came since the last saved day. On the Mac, updates download `Snapario-update.dmg`, the same disk image under another name, which keeps them apart from new people.

`swift Tools/RenderIcon.swift` draws the app icon, menu bar glyph, logo and site artwork again, with Fredoka from `Tools/Fonts`.
