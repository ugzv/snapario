# Snapario for Windows

The Windows app is a port of the Mac app in C# and WinUI 3. It behaves the same way. The Mac code
is the reference: when the two disagree, the Mac app is right unless Windows works differently.

## Build and check

Needs the .NET 9 SDK. The core and its tests run on any system, Mac included:

```bash
dotnet test windows/Snapario.Core.Tests
```

The app itself (`Snapario/`) builds only on Windows, in CI or with Visual Studio 2022.

## Layout

| Folder | What it holds |
|---|---|
| `Snapario.Core/` | Everything that needs no screen, ported from `SnaparioCore` and from the logic in the Mac app's `Store/`, `Picture/` and `Agent/` |
| `Snapario.Core.Tests/` | Its tests, ported from `SnaparioCore/Tests` |
| `Snapario/` | The WinUI 3 app: tray icon, shortcuts, capture, shelf, editor, settings |

Core folders mirror `SnaparioCore/Sources/SnaparioCore`, one `.cs` file for each `.swift` file, with the same name.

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
- Apple's text reader (Vision) and on-device model (FoundationModels) stay outside the core, behind an
  interface. The Windows app fills it with `Windows.Media.Ocr` and the Windows AI APIs.
- Keep the doc comments, in the same plain words.
- Tests use xUnit: one class for each Swift test file, with the same test names in PascalCase. Draw
  test pictures with SkiaSharp, antialiased and on whole pixels as CoreGraphics would. If a tuned
  test fails only because Skia draws edges a little differently, fix the drawing, not the rule.
