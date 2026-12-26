using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Microsoft.UI.Xaml.Media.Imaging;
using Snapario.Core;
using Windows.System;
using Field = Microsoft.UI.Xaml.Controls.TextBox;
using Layer = Microsoft.UI.Xaml.Controls.Canvas;

namespace Snapario.Notes;

/// <summary>The picture as it will be shared, background and all, and where the original lies in it.</summary>
sealed class Stage : IDisposable
{
    public readonly Guid Id = Guid.NewGuid();
    /// <summary>The picture, ready to draw. It is made where the stage is, which is off the UI thread.</summary>
    public readonly SKImage Drawable;
    public readonly Size Size;
    /// <summary>In shares of the image, from its top left.</summary>
    public readonly Rect Place;
    /// <summary>The hidden parts this already covers.</summary>
    public readonly HiddenArea[] Covered;
    /// <summary>What it lies on. A new one fades in over the old.</summary>
    public readonly CaptureFrame.Backgrounds? Background;

    public Stage(PixelImage image, HiddenArea[] covered, CaptureFrame.Backgrounds? background, Rect? place = null)
    {
        Background = background;
        Drawable = image.ToSkImage();
        Size = new Size(image.Width, image.Height);
        Covered = covered;
        Place = place ?? new Rect(0, 0, 1, 1);
    }

    public void Dispose() => Drawable.Dispose();
}

/// <summary>
/// The picture in the editor, as it will be sent, with what is marked on it. It is drawn with Skia:
/// the picture, then the marks, numbers and notes on top, and the pointer works on what it draws.
/// The note being typed is a text field laid over its own label.
/// </summary>
sealed class EditorPicture : UserControl
{
    /// <summary>The room round the picture inside this view, in points.</summary>
    const double SideRoom = 24, TopRoom = 8, BottomRoom = 16;
    const double Corner = 10;
    /// <summary>Half a number's size, which the rest is measured from.</summary>
    const double Radius = MarkViews.Radius;
    const double NoteMargin = 5;
    static readonly SKColor Orange = new(Brand.Orange.R, Brand.Orange.G, Brand.Orange.B);

    readonly MarkupModel model;
    readonly PictureZoom zoom;
    readonly ImageBrush canvas = new() { Stretch = Stretch.Fill };
    SKBitmap? backdrop;
    (Guid Stage, double Scale, Rect Room, Rect Picture, bool Clipped, double Fade)? drawnBackdrop;
    bool paintPending;
    XamlRoot? display;
    readonly Layer overlay = new();
    readonly Grid surface = new();
    Stage? stage;
    /// <summary>The picture on its last background, while the new one fades in over it.</summary>
    Stage? before;
    double fadeStart;

    // The box or arrow being drawn, in the picture's own points.
    Rect? draft;
    Marker? drawn;
    /// <summary>The box under the hand, its way to what it catches on, and its wait for the hand to stop.</summary>
    SmartSelect.BoxDrag box;
    readonly Capture.EasedRect drafted = new();
    readonly Capture.Pause resting = new();
    readonly PencilLine pencil = new();
    /// <summary>The mark taken hold of by its line, as it was, and by what.</summary>
    (Marker Mark, MarkerGrip Grip)? held;
    /// <summary>What a click would do where the pointer is.</summary>
    MarkupModel.Click click = new MarkupModel.Click.Nothing();
    /// <summary>True while a mark is picked up, so its note goes where the mark leaves it room.</summary>
    bool grabbed;
    /// <summary>The colour and side of each note, chosen from the picture as they will be when sent.</summary>
    NoteLayout? layout;
    Marker[]? layoutMarkers;
    bool layoutNumbered;
    PixelImage? layoutSmall;
    int layoutVersion;

    // The note being typed.
    Grid? host;
    Field? field;
    Microsoft.UI.Xaml.Controls.TextBlock? prompt;
    Guid fieldFor;

    enum Gestures { None, Pan, Pinch, Carry, Pull, Aim, Draw }
    Gestures gesture;
    Guid target;
    Point start;
    Point grabFrom;
    /// <summary>How far a drag goes before it moves what it began on.</summary>
    double minimum;
    bool moved;
    /// <summary>Whether the pointer went down on the picture, and not beside it.</summary>
    bool onPicture;
    readonly Dictionary<uint, Point> touches = [];
    double pinchDistance;
    Point pinchMiddle;

    static readonly InputCursor Arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    static readonly InputCursor Cross = InputSystemCursor.Create(InputSystemCursorShape.Cross);
    static readonly InputCursor Hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    static readonly InputCursor Moving = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
    string? tip;

    public EditorPicture(MarkupModel model, PictureZoom zoom)
    {
        this.model = model;
        this.zoom = zoom;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, model.Item.Title ?? "Picture");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationControlType(this, Microsoft.UI.Xaml.Automation.Peers.AutomationControlType.Image);
        surface.Background = canvas;
        Loaded += (_, _) =>
        {
            display = XamlRoot;
            display.Changed += DisplayChanged;
            Invalidate();
        };
        Unloaded += (_, _) => StopDrawing();
        surface.Children.Add(overlay);
        Content = surface;
        surface.SizeChanged += (_, e) =>
        {
            zoom.Fit(new Size(Math.Max(e.NewSize.Width - SideRoom * 2, 0), Math.Max(e.NewSize.Height - TopRoom - BottomRoom, 0)));
            Invalidate();
        };
        surface.PointerPressed += Pressed;
        surface.PointerMoved += Moved;
        surface.PointerReleased += Released;
        surface.PointerCanceled += Canceled;
        surface.PointerCaptureLost += Canceled;
        surface.PointerExited += (_, e) =>
        {
            touches.Remove(e.Pointer.PointerId);
            if (gesture != Gestures.None) return;
            zoom.Pointer = null;
            Forget();
        };
        surface.PointerWheelChanged += Wheeled;
    }

    // What is shown

    /// <summary>The picture to show, or null before the first is made. The one it replaces is let go.</summary>
    public Stage? Stage
    {
        get => stage;
        set
        {
            var old = stage;
            stage = value;
            zoom.Picture = value?.Size ?? Size.Zero;
            before?.Dispose();
            var fades = old is not null && value is not null && old.Background != value.Background && !Capture.Calm.On;
            before = fades ? old : null;
            fadeStart = Capture.Clock.Now;
            Refresh();
            if (!fades) old?.Dispose();
        }
    }

    /// <summary>Shows the model as it is now.</summary>
    public void Refresh()
    {
        Layout();
        SyncField();
        PlaceField();
        UpdateCursor();
        Invalidate();
    }

    /// <summary>A mark's colour: its own, or what the picture sent will use.</summary>
    SKColor NoteColor(Marker marker) => marker.Color is int own ? NoteLayout.ColorOf(own) : layout?.Color ?? Annotator.MarkerColor;

    /// <summary>Works out the colour and side of each note on a small copy of the picture, off the UI thread.</summary>
    void Layout()
    {
        if (model.Small is not { } small) return;
        var markers = model.Markers.ToArray();
        var numbered = model.ShowsNumbers;
        if (layoutMarkers is not null && layoutNumbered == numbered && ReferenceEquals(layoutSmall, small) && layoutMarkers.SequenceEqual(markers)) return;
        (layoutMarkers, layoutNumbered, layoutSmall) = (markers, numbered, small);
        var version = ++layoutVersion;
        var (item, options) = (model.Item, model.Store.Exports.Options);
        _ = Compute();

        async Task Compute()
        {
            var made = await Task.Run(() => Annotator.NoteLayout(markers, numbered, item, small, options));
            if (version != layoutVersion) return;
            layout = made;
            if (made is not null) model.Clearest = made.Color;
            Refresh();
        }
    }

    // Where things are

    /// <summary>
    /// The room the picture has, the picture in it and the part of it that the original fills, which
    /// the marks are drawn on, all in points from this view's top left.
    /// </summary>
    (Rect Room, Rect Picture, Rect Marks) Frames()
    {
        var room = new Rect(SideRoom, TopRoom, Math.Max(ActualWidth - SideRoom * 2, 0), Math.Max(ActualHeight - TopRoom - BottomRoom, 0));
        var fit = zoom.FitSize(room.Size);
        double width = fit.Width * zoom.ShownScale, height = fit.Height * zoom.ShownScale;
        var picture = new Rect(room.MidX + zoom.ShownPan.Width - width / 2, room.MidY + zoom.ShownPan.Height - height / 2, width, height);
        var place = stage?.Place ?? new Rect(0, 0, 1, 1);
        var marks = new Rect(picture.X + place.X * width, picture.Y + place.Y * height, place.Width * width, place.Height * height);
        return (room, picture, marks);
    }

    NoteSpot Spot(Marker marker, Size size) => new(marker, size, Radius, model.ShowsNumbers);

    /// <summary>How wide a note runs before its words wrap.</summary>
    double Widest => layout is { } l ? l.Widest / l.Radius * Radius : MarkViews.NoteWidest;

    /// <summary>
    /// The side it was typed on or dragged to, or else the one the picture sent uses. Null for an
    /// arrow being typed or moved, whose note goes wherever the arrow leaves it room.
    /// </summary>
    Marker.Sides? SideOf(Marker marker, int index)
    {
        if ((marker.Side ?? (model.Editing == marker.Id ? model.OpenSide : null)) is { } side) return side;
        if (marker.ArrowTail is not null && (model.Editing == marker.Id || grabbed)) return null;
        if (layout is not null && index < layout.Notes.Count && layout.Notes[index].Label is not null) return layout.Notes[index].Side;
        return null;
    }

    /// <summary>
    /// A marker's note, where the picture sent has it, in points on the marks. It is typed in the very
    /// label it will be, so nothing moves when it opens, grows or is done. Null for a mark without one.
    /// </summary>
    Rect? Bubble(int index, Size size)
    {
        var marker = model.Markers[index];
        var typing = model.Editing == marker.Id;
        if (!typing && marker.Note.Length == 0) return null;
        var spot = Spot(marker, size);
        var bubble = typing && host is not null && fieldFor == marker.Id
            ? new Size(FieldWidth(marker) + MarkViews.NoteInsetX * 2, Math.Max(host.ActualHeight, FieldHeight(marker)) + MarkViews.NoteInsetY * 2)
            : MarkViews.NoteSize(marker.Note, Widest);
        return spot.Place(bubble, SideOf(marker, index) ?? spot.SideFor(bubble, NoteMargin), NoteMargin);
    }

    /// <summary>The words of a note, or the prompt, as far across as the label needs.</summary>
    double FieldWidth(Marker marker) =>
        MarkViews.NoteSize(marker.Note.Length == 0 ? MarkupModel.Prompt : marker.Note, Widest).Width - MarkViews.NoteInsetX * 2;

    double FieldHeight(Marker marker) =>
        MarkViews.NoteSize(marker.Note.Length == 0 ? MarkupModel.Prompt : marker.Note, Widest).Height - MarkViews.NoteInsetY * 2;

    // Drawing

    void DisplayChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Invalidate();

    // Pointer moves and model updates can both arrive during one frame.
    void Invalidate()
    {
        if (paintPending || display is null) return;
        paintPending = true;
        CompositionTarget.Rendering += Paint;
    }

    void StopDrawing()
    {
        if (display is not null) display.Changed -= DisplayChanged;
        display = null;
        if (paintPending) CompositionTarget.Rendering -= Paint;
        paintPending = false;
        backdrop?.Dispose();
        backdrop = null;
        drawnBackdrop = null;
        canvas.ImageSource = null;
    }

    // Marks change with the pointer. The image and its blurred shadow usually stay still.
    void Paint(object? sender, object args)
    {
        CompositionTarget.Rendering -= Paint;
        paintPending = false;
        if (display is null || ActualWidth <= 0 || ActualHeight <= 0 || stage is null)
        {
            canvas.ImageSource = null;
            return;
        }
        var scale = display.RasterizationScale;
        var width = Math.Max(1, (int)Math.Round(ActualWidth * scale));
        var height = Math.Max(1, (int)Math.Round(ActualHeight * scale));
        if (backdrop is null || backdrop.Width != width || backdrop.Height != height || canvas.ImageSource is not WriteableBitmap bitmap)
        {
            backdrop?.Dispose();
            backdrop = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            drawnBackdrop = null;
            canvas.ImageSource = bitmap = new WriteableBitmap(width, height);
        }
        var (room, picture, marks) = Frames();
        var clipped = zoom.ShownScale > 1;
        var now = Capture.Clock.Now;
        var fade = before is null ? 1 : Capture.Easing.Out((now - fadeStart) / 0.22);
        if (fade >= 1)
        {
            before?.Dispose();
            before = null;
        }
        var key = (stage.Id, scale, room, picture, clipped, fade);
        if (drawnBackdrop != key)
        {
            using var background = new SKCanvas(backdrop);
            background.Clear(SKColors.Transparent);
            Prepare(background);
            if (before is not null)
            {
                var fit = Math.Min(room.Width / before.Size.Width, room.Height / before.Size.Height) * zoom.ShownScale;
                double wide = before.Size.Width * fit, tall = before.Size.Height * fit;
                DrawPicture(background, before, new Rect(picture.MidX - wide / 2, picture.MidY - tall / 2, wide, tall));
            }
            DrawPicture(background, stage, picture, fade);
            background.Flush();
            drawnBackdrop = key;
        }

        Shelf.Bitmaps.Update(bitmap, PaintMarks);
        if (before is not null || draft is not null && drafted.Active(now)) Invalidate();

        void Prepare(SKCanvas sk)
        {
            sk.Scale((float)scale);
            // Only clip when zoomed in. Notes can extend beyond a picture at full view.
            if (clipped) sk.ClipRect(new SKRect((float)room.MinX, (float)room.MinY, (float)room.MaxX, (float)room.MaxY));
        }

        unsafe void PaintMarks(Span<byte> destination)
        {
            backdrop.GetPixelSpan().CopyTo(destination);
            fixed (byte* address = destination)
            {
                using var layer = SKSurface.Create(backdrop.Info, (IntPtr)address, width * 4);
                var sk = layer.Canvas;
                Prepare(sk);
                sk.Translate((float)marks.X, (float)marks.Y);
                DrawMarks(sk, marks.Size);
                sk.Flush();
            }
        }
    }

    static void DrawPicture(SKCanvas sk, Stage stage, Rect picture, double opacity = 1)
    {
        if (picture.IsEmpty) return;
        var box = new SKRect((float)picture.MinX, (float)picture.MinY, (float)picture.MaxX, (float)picture.MaxY);
        using var round = new SKRoundRect(box, (float)Corner, (float)Corner);
        using (var shadow = SKImageFilter.CreateDropShadowOnly(0, 3, 5, 5, new SKColor(0, 0, 0, (byte)(46 * opacity))))
        using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true, ImageFilter = shadow })
            sk.DrawRoundRect(round, paint);
        sk.Save();
        sk.ClipRoundRect(round, SKClipOperation.Intersect, true);
        using var draw = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * opacity)) };
        sk.DrawImage(stage.Drawable, box, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), draw);
        sk.Restore();
    }

    /// <summary>Everything on top of the picture, which is <paramref name="size"/> on screen.</summary>
    void DrawMarks(SKCanvas sk, Size size)
    {
        var bounds = new Rect(Point.Zero, size);
        foreach (var area in model.Hidden) DrawHidden(sk, area, size);
        DrawPreview(sk, size);
        foreach (var marker in model.Markers)
        {
            if (marker.StrokePath(size) is { } line)
            {
                using (line) MarkViews.Pencil(sk, line, NoteColor(marker), Radius);
                continue;
            }
            if (marker.Box?.ScaledTo(size) is not { } box) continue;
            MarkViews.Shape(sk, box, bounds, marker.Style ?? Marker.Styles.Outline, NoteColor(marker), Radius, marker.CornerRadius(box.Size) ?? 4);
        }
        // Numbers and notes answer to both marking tools, so any mark can get a note, be moved or
        // be removed. Hiding leaves them alone, so a cover can start anywhere.
        for (var i = 0; i < model.Markers.Count; i++)
        {
            var marker = model.Markers[i];
            var color = NoteColor(marker);
            if (marker.ArrowPath(size, Radius) is { } shaft)
            {
                using (shaft) MarkViews.Arrow(sk, shaft, color);
            }
            var center = Spot(marker, size).Center;
            if (model.ShowsNumbers) MarkViews.Number(sk, center, i + 1, color, Radius);
            else
            {
                var pin = marker.Width == null && marker.ArrowTail == null;
                MarkViews.Handle(sk, center, color, Radius, pin, marker.Note.Length == 0 && model.Editing != marker.Id);
            }
        }
        // On top of every mark, so no arrow crosses the words. The open one is last.
        foreach (var index in NoteOrder())
        {
            if (Bubble(index, size) is not { } bubble) continue;
            var marker = model.Markers[index];
            // The words of the note being typed are the field's to show.
            MarkViews.Note(sk, bubble, model.Editing == marker.Id ? "" : marker.Note, NoteColor(marker));
        }
        if (model.Open is { ArrowTail: not null } open) MarkViews.Tip(sk, open.Tip.ScaledTo(size), NoteColor(open));
    }

    /// <summary>The marks' indexes, drawn first to last. The open note goes last.</summary>
    IEnumerable<int> NoteOrder() =>
        Enumerable.Range(0, model.Markers.Count).OrderBy(i => model.Editing == model.Markers[i].Id ? 1 : 0);

    void DrawHidden(SKCanvas sk, HiddenArea area, Size size)
    {
        var box = area.Rect.ScaledTo(size);
        var rect = new SKRect((float)box.MinX, (float)box.MinY, (float)box.MaxX, (float)box.MaxY);
        if (area.Off == true)
        {
            // Private details found but not hidden: one click away while hiding, and no business of
            // any other tool.
            if (model.Tool != MarkupModel.Tools.Hide) return;
            rect.Inflate(-0.5f, -0.5f);
            using var dashes = SKPathEffect.CreateDash([3, 2], 0);
            using var dotted = new SKPaint
            {
                Color = Orange.WithAlpha(178), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = dashes,
            };
            sk.DrawRoundRect(rect, 3, 3, dotted);
            return;
        }
        // Grey until the picture with this part hidden is ready, so a new box never looks as if it did nothing.
        if (stage?.Covered.Contains(area) != true)
        {
            using var grey = new SKPaint { Color = new SKColor(128, 128, 128, 140), IsAntialias = true };
            sk.DrawRoundRect(rect, 3, 3, grey);
        }
        // Nothing is left to see of what was erased, so while hiding it says where it was.
        if (area.Erased != true || model.Tool != MarkupModel.Tools.Hide) return;
        rect.Inflate(-0.5f, -0.5f);
        using var dash = SKPathEffect.CreateDash([2, 3], 0);
        using var line = new SKPaint
        {
            Color = new SKColor(128, 128, 128, 160), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = dash,
        };
        sk.DrawRoundRect(rect, 3, 3, line);
    }

    /// <summary>What a click or the drag under way would leave behind.</summary>
    void DrawPreview(SKCanvas sk, Size size)
    {
        var frame = new Rect(Point.Zero, size);
        ScreenBox? hover = click switch
        {
            MarkupModel.Click.Box b => b.Target,
            MarkupModel.Click.Hide h => new ScreenBox(h.Area, ScreenBox.Kinds.Surface),
            MarkupModel.Click.Keep k => k.Target,
            _ => null,
        };
        Rect? rect = draft is null ? hover?.Rect : drafted.At(Capture.Clock.Now).Rect;
        var corner = draft is null ? hover?.CornerRadius ?? 4 : 4;
        var color = NextColor;
        switch (model.Tool)
        {
            case MarkupModel.Tools.Mark:
                if (rect is { } box)
                {
                    MarkViews.Shape(sk, box, frame, model.BoxStyle, color, Radius, corner);
                    GhostNumber(sk, new Marker(box, frame), size);
                }
                break;
            case MarkupModel.Tools.Arrow:
                if ((drawn ?? (click as MarkupModel.Click.Arrow)?.Mark) is { } arrow)
                {
                    if (arrow.ArrowPath(size, Radius) is { } shaft)
                    {
                        using (shaft) MarkViews.Arrow(sk, shaft, color);
                    }
                    GhostNumber(sk, arrow, size);
                }
                break;
            case MarkupModel.Tools.Pencil:
                if ((drawn ?? (click as MarkupModel.Click.Line)?.Mark) is { } traced && traced.StrokePath(size) is { } path)
                {
                    using var faint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(drawn is null ? 140 : 255)) };
                    sk.SaveLayer(faint);
                    using (path) MarkViews.Pencil(sk, path, color, Radius);
                    sk.Restore();
                }
                break;
            case MarkupModel.Tools.Hide:
                if (rect is { } cover)
                {
                    var r = new SKRect((float)cover.MinX, (float)cover.MinY, (float)cover.MaxX, (float)cover.MaxY);
                    using (var fill = new SKPaint { Color = Orange.WithAlpha((byte)((draft is null ? 0.16 : 0.24) * 255)), IsAntialias = true })
                        sk.DrawRoundRect(r, 4, 4, fill);
                    r.Inflate(-0.75f, -0.75f);
                    using var line = new SKPaint { Color = Orange, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
                    sk.DrawRoundRect(r, 3.25f, 3.25f, line);
                }
                break;
            case MarkupModel.Tools.Crop:
                var kept = draft is null ? model.Crop?.ScaledTo(size) : rect;
                if (kept is { } part)
                {
                    sk.Save();
                    using (var round = new SKRoundRect(new SKRect(0, 0, (float)size.Width, (float)size.Height), (float)Corner, (float)Corner))
                        sk.ClipRoundRect(round, SKClipOperation.Intersect, true);
                    MarkViews.Dim(sk, frame, part, 0.55);
                    sk.Restore();
                }
                if ((rect ?? kept) is { } edge)
                {
                    using var line = new SKPaint { Color = Orange, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 };
                    sk.DrawRect(new SKRect((float)edge.MinX + 1, (float)edge.MinY + 1, (float)edge.MaxX - 1, (float)edge.MaxY - 1), line);
                }
                break;
        }
    }

    /// <summary>What the next mark is previewed in.</summary>
    SKColor NextColor => model.Color is int own ? NoteLayout.ColorOf(own) : Orange;

    /// <summary>The number the next mark would get.</summary>
    void GhostNumber(SKCanvas sk, Marker marker, Size size)
    {
        var count = model.Markers.Count + 1;
        if (!NumberingRules.Shows(model.Numbering, count)) return;
        MarkViews.Number(sk, new NoteSpot(marker, size, Radius, true).Center, count, NextColor, Radius);
    }

    // The note being typed

    /// <summary>Opens the text field for the open note, or takes it away.</summary>
    void SyncField()
    {
        if (model.Open is not { } open)
        {
            RemoveField();
            return;
        }
        if (field is null || fieldFor != open.Id)
        {
            RemoveField();
            AddField(open);
        }
        var width = FieldWidth(open);
        if (host is not null && Math.Abs(host.Width - width) > 0.5) host.Width = width;
        if (prompt is not null) prompt.Visibility = open.Note.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // A screen reader passes over a UserControl that has none.
    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer(this);

    static readonly Lazy<ControlTemplate> Bare = new(() => (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
          <ScrollViewer x:Name="ContentElement" Padding="{TemplateBinding Padding}" IsTabStop="False" ZoomMode="Disabled"
            HorizontalScrollMode="Disabled" HorizontalScrollBarVisibility="Disabled"
            VerticalScrollMode="Disabled" VerticalScrollBarVisibility="Disabled" />
        </ControlTemplate>
        """));

    void AddField(Marker marker)
    {
        var white = new SolidColorBrush(Colors.White);
        var text = new Field
        {
            Text = marker.Note,
            Template = Bare.Value,
            Foreground = white,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = MarkViews.NoteFontSize,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            IsSpellCheckEnabled = false,
            SelectionHighlightColor = new SolidColorBrush(Windows.UI.Color.FromArgb(110, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Top,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(text, MarkupModel.Prompt);
        var hint = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = MarkupModel.Prompt,
            FontFamily = text.FontFamily,
            FontSize = MarkViews.NoteFontSize,
            FontWeight = text.FontWeight,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(166, 255, 255, 255)),
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = marker.Note.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        var container = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Width = FieldWidth(marker) };
        container.Children.Add(hint);
        container.Children.Add(text);
        var id = marker.Id;
        text.TextChanged += (_, _) =>
        {
            if (model.Editing == id) model.SetText(id, text.Text);
        };
        // Enter ends the note. Shift+Enter breaks the line.
        text.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || Shifted) return;
            e.Handled = true;
            model.Editing = null;
        };
        container.SizeChanged += (_, _) => Refresh();
        (host, field, prompt, fieldFor) = (container, text, hint, id);
        overlay.Children.Add(container);
        // The field only exists after this update, so it gets the keyboard on the next turn, with its
        // words not selected: the next key would replace them all.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (field != text) return;
            text.Focus(FocusState.Programmatic);
            text.SelectionStart = text.Text.Length;
        });
    }

    static bool Shifted => InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    void RemoveField()
    {
        if (host is null) return;
        overlay.Children.Remove(host);
        (host, field, prompt, fieldFor) = (null, null, null, Guid.Empty);
        // The keyboard stays with the editor, so its shortcuts keep working.
        if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is null or Field) Focus(FocusState.Programmatic);
    }

    void PlaceField()
    {
        if (host is null) return;
        var index = model.Markers.FindIndex(m => m.Id == fieldFor);
        if (index < 0) return;
        var (_, _, marks) = Frames();
        if (Bubble(index, marks.Size) is not { } bubble) return;
        Layer.SetLeft(host, marks.X + bubble.X + MarkViews.NoteInsetX);
        Layer.SetTop(host, marks.Y + bubble.Y + MarkViews.NoteInsetY);
    }

    /// <summary>Gives the keyboard back to the open note, after something else took it.</summary>
    public void FocusNote()
    {
        if (field is { } text) DispatcherQueue.TryEnqueue(() => text.Focus(FocusState.Programmatic));
    }

    // The pointer

    Point Local(Windows.Foundation.Point at) => new(at.X, at.Y);

    /// <summary>Forgets what the pointer was about to do.</summary>
    void Forget()
    {
        var had = draft is not null || drawn is not null || click is not MarkupModel.Click.Nothing;
        resting.Cancel();
        pencil.Stop();
        drafted.Clear();
        (draft, drawn, held, click) = (null, null, null, new MarkupModel.Click.Nothing());
        if (had) Invalidate();
        UpdateCursor();
    }

    /// <summary>The note or number under a point, topmost first, as the mark it belongs to.</summary>
    (Marker Mark, int Index, bool Note)? MarkAt(Point point, Size size)
    {
        if (!model.Marks) return null;
        // Notes lie above numbers, and the open note above the rest.
        foreach (var index in NoteOrder().Reverse())
        {
            if (Bubble(index, size) is { } bubble && bubble.Contains(point)) return (model.Markers[index], index, true);
        }
        for (var i = model.Markers.Count - 1; i >= 0; i--)
        {
            if (Spot(model.Markers[i], size).Center.DistanceTo(point) <= Radius) return (model.Markers[i], i, false);
        }
        return null;
    }

    bool OverTip(Point point, Size size) =>
        model.Marks && model.Open is { ArrowTail: not null } open && open.Tip.ScaledTo(size).DistanceTo(point) <= 12;

    HiddenArea? CoverAt(Point point, Size size)
    {
        if (model.Tool != MarkupModel.Tools.Hide) return null;
        var spot = point.SharesOf(size);
        for (var i = model.Hidden.Count - 1; i >= 0; i--)
            if (model.Hidden[i].Off != true && model.Hidden[i].Rect.Contains(spot)) return model.Hidden[i];
        return null;
    }

    void Pressed(object sender, PointerRoutedEventArgs e)
    {
        var current = e.GetCurrentPoint(surface);
        var at = Local(current.Position);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            touches[e.Pointer.PointerId] = at;
            if (touches.Count == 2)
            {
                // A second finger turns whatever the first began into moving and zooming.
                CancelGesture();
                gesture = Gestures.Pinch;
                (pinchDistance, pinchMiddle) = Pinched();
                surface.CapturePointer(e.Pointer);
                e.Handled = true;
                return;
            }
            if (touches.Count > 2) return;
        }
        var kind = current.Properties.PointerUpdateKind;
        Focus(FocusState.Pointer);
        if (kind == PointerUpdateKind.MiddleButtonPressed)
        {
            CancelGesture();
            gesture = Gestures.Pan;
            start = at;
            zoom.Grab(true);
            surface.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }
        if (kind != PointerUpdateKind.LeftButtonPressed || gesture == Gestures.Pinch) return;
        surface.CapturePointer(e.Pointer);
        e.Handled = true;
        (start, moved) = (at, false);
        if (zoom.SpaceDown)
        {
            gesture = Gestures.Pan;
            return;
        }
        var (_, _, marks) = Frames();
        var spot = new Point(at.X - marks.X, at.Y - marks.Y);
        gesture = Gestures.Draw;
        onPicture = marks.Contains(at);
        if (OverTip(spot, marks.Size) && model.Open is { } open)
        {
            (gesture, target) = (Gestures.Aim, open.Id);
        }
        else if (MarkAt(spot, marks.Size) is { } hit)
        {
            target = hit.Mark.Id;
            // An arrow's note takes the tail with it. Any other goes to the side it is dragged to.
            gesture = hit.Note && hit.Mark.ArrowTail is null ? Gestures.Pull : Gestures.Carry;
            minimum = hit.Note ? 4 : 2;
            grabFrom = hit.Mark.Anchor.ScaledTo(marks.Size);
        }
    }

    void Moved(object sender, PointerRoutedEventArgs e)
    {
        var current = e.GetCurrentPoint(surface);
        var at = Local(current.Position);
        var (room, _, marks) = Frames();
        var touch = e.Pointer.PointerDeviceType == PointerDeviceType.Touch;
        if (gesture != Gestures.None && !touch)
        {
            if (!current.IsInContact)
            {
                // With a button down this is an old place in the shelf, which WinUI repeats here.
                if (!ButtonDown) CancelGesture();
                return;
            }
            // Taken away by such a place: see Canceled.
            if (surface.PointerCaptures is not { Count: > 0 }) surface.CapturePointer(e.Pointer);
        }
        if (touch && touches.ContainsKey(e.Pointer.PointerId)) touches[e.Pointer.PointerId] = at;
        if (!touch || gesture == Gestures.None) zoom.Pointer = new Point(at.X - room.X, at.Y - room.Y);
        var spot = new Point(at.X - marks.X, at.Y - marks.Y);
        var size = marks.Size;
        var (dx, dy) = (at.X - start.X, at.Y - start.Y);
        var far = Math.Sqrt(dx * dx + dy * dy);
        switch (gesture)
        {
            case Gestures.Pinch:
                if (touches.Count < 2) return;
                var (distance, middle) = Pinched();
                if (pinchDistance > 0 && distance > 0)
                {
                    zoom.Pinch(distance / pinchDistance, new Point(middle.X - room.X, middle.Y - room.Y),
                        new Size(middle.X - pinchMiddle.X, middle.Y - pinchMiddle.Y));
                }
                (pinchDistance, pinchMiddle) = (distance, middle);
                break;
            case Gestures.Pan:
                zoom.Drag(new Size(dx, dy));
                break;
            case Gestures.Carry:
                if (!moved && far < minimum) break;
                moved = grabbed = true;
                model.Move(target, new Point(grabFrom.X + dx, grabFrom.Y + dy), size);
                break;
            case Gestures.Pull:
                if (!moved && far < 4) break;
                moved = true;
                var index = model.Markers.FindIndex(m => m.Id == target);
                if (index >= 0) model.Pull(target, Spot(model.Markers[index], size).SideToward(spot));
                break;
            case Gestures.Aim:
                if (!moved && far < 1) break;
                moved = true;
                model.Aim(target, spot, size);
                break;
            case Gestures.Draw:
                DrawTo(at, spot, marks);
                break;
            default:
                Hover(at, spot, marks);
                break;
        }
    }

    /// <summary>The box or arrow a drag has made so far.</summary>
    void DrawTo(Point at, Point to, Rect marks)
    {
        // A shorter drag is a click with an unsteady hand.
        if (!onPicture || !moved && double.Hypot(at.X - start.X, at.Y - start.Y) < MarkupModel.ShortestDrag) return;
        var from = new Point(start.X - marks.X, start.Y - marks.Y);
        var size = marks.Size;
        if (!moved)
        {
            moved = true;
            held = model.GripAt(from, size);
            box = new SmartSelect.BoxDrag(from, Capture.Clock.Now);
            pencil.Begin(from);
        }
        if (held is { } grip)
        {
            model.Drag(grip.Mark, grip.Grip, from, to, size);
            return;
        }
        switch (model.Tool)
        {
            case MarkupModel.Tools.Arrow:
                drawn = model.ArrowFrom(from, to, size);
                break;
            case MarkupModel.Tools.Pencil:
                var frame = new Rect(Point.Zero, size);
                void Show() => drawn = pencil.IsLine ? Marker.Drawn(pencil.Line, frame) : null;
                pencil.Move(to, frame, tidying: !MarkupModel.FreeHand, () =>
                {
                    Show();
                    Invalidate();
                });
                Show();
                break;
            case MarkupModel.Tools.Mark or MarkupModel.Tools.Crop:
                // The box under the hand, which goes to the thing it is drawn round once the hand
                // slows down there or stops. Ctrl leaves it as drawn.
                var was = box.Held;
                box.Move(to, Capture.Clock.Now, model.TargetsAt(size), new Rect(Point.Zero, size), !MarkupModel.FreeHand);
                ShowBox(was);
                resting.Then(140, () => Settle(to, size));
                break;
            // Never fitted to what is there: a cover must reach as far as it was drawn.
            case MarkupModel.Tools.Hide:
                draft = Rect.FromCorners(from, to);
                break;
        }
        Invalidate();
        UpdateCursor();
    }

    /// <summary>The hand has stopped, or let go: the box shows what is taken.</summary>
    void Settle(Point at, Size size)
    {
        resting.Cancel();
        var was = box.Held;
        box.Rest(at, model.TargetsAt(size), new Rect(Point.Zero, size), !MarkupModel.FreeHand);
        ShowBox(was);
        Invalidate();
    }

    void ShowBox(Rect? was)
    {
        draft = box.Rect;
        drafted.To(box.Rect, 4, Capture.Clock.Now, box.Held == was || Capture.Calm.On ? 0 : 0.16);
    }

    void Hover(Point at, Point spot, Rect marks)
    {
        string? words = null;
        if (draft is null && drawn is null)
        {
            var next = marks.Contains(at) && model.Tool != MarkupModel.Tools.Background
                ? model.Meaning(spot, marks.Size) : new MarkupModel.Click.Nothing();
            if (OverTip(spot, marks.Size)) words = "Drag to point at something else";
            else if (MarkAt(spot, marks.Size) is { } over)
            {
                next = new MarkupModel.Click.Nothing();
                words = over.Note
                    ? (model.Editing == over.Mark.Id ? null : over.Mark.ArrowTail is not null ? "Click to edit. Drag to move." : "Click to edit. Drag to another side.")
                    : over.Mark.Note.Length == 0 ? "Click to add a note. Drag to move." : "Drag to move.";
            }
            else if (CoverAt(spot, marks.Size) is not null) words = "Click to show this again";
            if (!next.Equals(click))
            {
                click = next;
                Invalidate();
            }
        }
        if (words != tip) Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(surface, tip = words);
        UpdateCursor(spot, marks.Size);
    }

    void Released(object sender, PointerRoutedEventArgs e)
    {
        var at = Local(e.GetCurrentPoint(surface).Position);
        touches.Remove(e.Pointer.PointerId);
        var done = gesture;
        if (done == Gestures.Pinch)
        {
            surface.ReleasePointerCapture(e.Pointer);
            // The fingers that are left do nothing until all of them are up.
            if (touches.Count == 0) gesture = Gestures.None;
            return;
        }
        // Before the capture goes: losing it ends whatever is still going on.
        gesture = Gestures.None;
        var (_, _, marks) = Frames();
        var size = marks.Size;
        var spot = new Point(at.X - marks.X, at.Y - marks.Y);
        switch (done)
        {
            case Gestures.Pan:
                zoom.EndDrag();
                break;
            case Gestures.Carry or Gestures.Pull:
                grabbed = false;
                if (moved) model.Save(); else model.Editing = target;
                break;
            case Gestures.Aim:
                if (moved) model.Save();
                break;
            case Gestures.Draw:
                // Windows can coalesce pointer moves while the editor is opening. Use
                // the release location even if the last move hasn't reached us.
                DrawTo(at, spot, marks);
                Trail.Note($"[editor] A {(moved ? "drag" : "click")} with {model.Tool}{(onPicture ? "" : " beside the picture")}: {(moved ? draft?.ToString() ?? "no box" : "")}");
                if (moved) Finish(spot, size);
                else Tap(spot, size, onPicture);
                break;
        }
        // Only now: losing the capture forgets the box being drawn, which the drag has just made into a mark.
        surface.ReleasePointerCapture(e.Pointer);
        Forget();
        Invalidate();
        // The click may have taken the keyboard from the note that is open.
        FocusNote();
    }

    /// <summary>What a drag that was let go made.</summary>
    void Finish(Point to, Size size)
    {
        var (_, _, marks) = Frames();
        var from = new Point(start.X - marks.X, start.Y - marks.Y);
        if (held is not null)
        {
            model.Save();
            return;
        }
        if (model.Tool is MarkupModel.Tools.Mark or MarkupModel.Tools.Crop) Settle(to, size);
        switch (model.Tool)
        {
            case MarkupModel.Tools.Arrow:
                model.AddArrow(to, from, size);
                break;
            case MarkupModel.Tools.Pencil:
                if (pencil.IsLine) model.AddLine(pencil.Line, size); else model.ClickAt(from, size);
                break;
            case MarkupModel.Tools.Mark:
                // Too thin to be a box: the click it started as.
                if (draft is not { Width: > 4, Height: > 4 } meant) model.ClickAt(from, size);
                else model.AddBox(meant, model.TargetsAt(size).Boxes.Where(b => b.Rect.IsClose(meant, 2)).Select(b => b.CornerRadius).FirstOrDefault(), size);
                break;
            case MarkupModel.Tools.Crop:
                if (draft is { } part) model.KeepPart(part, size);
                break;
            case MarkupModel.Tools.Hide:
                if (draft is { } cover) model.Hide(cover, size);
                break;
        }
    }

    /// <summary>A click: on a hidden part, on the picture, or beside it, which closes the open note.</summary>
    void Tap(Point spot, Size size, bool onPicture)
    {
        if (!onPicture || model.Tool == MarkupModel.Tools.Background)
        {
            model.Editing = null;
            return;
        }
        if (CoverAt(spot, size) is { } cover) model.Show(cover);
        else model.ClickAt(spot, size);
    }

    /// <summary>True while a mouse button is down, by what this window has been told so far.</summary>
    static bool ButtonDown => Capture.CaptureNative.WasDown(1) || Capture.CaptureNative.WasDown(2) || Capture.CaptureNative.WasDown(4);

    void Canceled(object sender, PointerRoutedEventArgs e)
    {
        // WinUI takes the pointer away when the shelf draws anew in the middle of a drag. The hand goes on.
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && gesture != Gestures.None && ButtonDown) return;
        touches.Remove(e.Pointer.PointerId);
        if (touches.Count == 0) CancelGesture();
    }

    /// <summary>Lets go of whatever the pointer was doing, as it was done so far.</summary>
    void CancelGesture()
    {
        if (gesture is Gestures.Pan) zoom.EndDrag();
        grabbed = false;
        if ((gesture is Gestures.Carry or Gestures.Pull or Gestures.Aim || held is not null) && moved) model.Save();
        gesture = Gestures.None;
        Forget();
    }

    (double Distance, Point Middle) Pinched()
    {
        var two = touches.Values.Take(2).ToArray();
        return (two.Length < 2 ? 0 : two[0].DistanceTo(two[1]), two.Length < 2 ? default : new Point((two[0].X + two[1].X) / 2, (two[0].Y + two[1].Y) / 2));
    }

    void Wheeled(object sender, PointerRoutedEventArgs e)
    {
        var current = e.GetCurrentPoint(surface);
        var (room, _, _) = Frames();
        var at = Local(current.Position);
        zoom.Pointer = new Point(at.X - room.X, at.Y - room.Y);
        var ctrl = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) || current.Properties.IsHorizontalMouseWheel;
        if (zoom.Wheel(current.Properties.MouseWheelDelta, ctrl, shift)) e.Handled = true;
    }

    // The cursor

    void UpdateCursor(Point? spot = null, Size? size = null)
    {
        InputCursor cursor;
        if (zoom.Grabbing || gesture == Gestures.Pan) cursor = Moving;
        else if (zoom.SpaceDown) cursor = Hand;
        else if (spot is { } at && size is { } room && (OverTip(at, room) || CoverAt(at, room) is not null)) cursor = Hand;
        else if (click is MarkupModel.Click.Write) cursor = Hand;
        else if (model.Tool == MarkupModel.Tools.Background) cursor = Arrow;
        else cursor = Cross;
        ProtectedCursor = cursor;
    }

    public void Detach()
    {
        layoutVersion++;
        StopDrawing();
        RemoveField();
        resting.Cancel();
        stage?.Dispose();
        before?.Dispose();
        (stage, before) = (null, null);
    }
}
