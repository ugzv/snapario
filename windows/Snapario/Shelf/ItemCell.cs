using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SkiaSharp;
using Snapario.Core;
using Windows.UI;
using FontWeights = Microsoft.UI.Text.FontWeights;
using IconPath = Microsoft.UI.Xaml.Shapes.Path;

namespace Snapario.Shelf;

/// <summary>
/// Shows the first of its children that fits across the room it is given, as the Mac's
/// ViewThatFits does. The others are drawn nowhere.
/// </summary>
sealed class FirstThatFits : Panel
{
    int chosen;

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        chosen = Children.Count - 1;
        var sizes = new List<Windows.Foundation.Size>();
        foreach (var child in Children)
        {
            // A wrapped name can use the whole row, provided it fits beside the icon.
            if (child is TextBlock { TextWrapping: TextWrapping.Wrap })
                child.Measure(new Windows.Foundation.Size(available.Width, double.PositiveInfinity));
            else
                child.Measure(new Windows.Foundation.Size(double.PositiveInfinity, available.Height));
            sizes.Add(child.DesiredSize);
        }
        for (var i = 0; i < sizes.Count; i++)
            if (sizes[i].Width <= available.Width + 0.5 && sizes[i].Height <= MaxHeight) { chosen = i; break; }
        if (chosen < 0) return new Windows.Foundation.Size(0, 0);
        // Nothing fits whole: the last is measured again at the width there is, so its text can be cut.
        if (sizes[chosen].Width > available.Width + 0.5 && !double.IsInfinity(available.Width))
        {
            Children[chosen].Measure(new Windows.Foundation.Size(available.Width, available.Height));
            return Children[chosen].DesiredSize;
        }
        return sizes[chosen];
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            var shown = i == chosen;
            child.Opacity = shown ? 1 : 0;
            child.IsHitTestVisible = shown;
            child.Clip = shown ? null : new RectangleGeometry();
            child.Arrange(shown
                ? new Windows.Foundation.Rect(0, 0, Math.Max(final.Width, child.DesiredSize.Width), final.Height)
                : new Windows.Foundation.Rect(0, 0, 0, 0));
        }
        return final;
    }
}

/// <summary>One picture on the shelf: its preview in a rounded cell, and what is so about it.</summary>
sealed class ItemCell : Grid
{
    static readonly ThemeShadow ShadowStyle = new();
    readonly ShelfStore store;
    ShelfItem item;
    bool ringed, lifted, showsSource, showsName, used, copied;
    /// <summary>When it was seen to be used, which the mark pops in for.</summary>
    double usedSince = double.NegativeInfinity;
    /// <summary>The preview last made for this cell.</summary>
    Made? made;
    double opacity = 1;
    Animator.Job? fading;
    int generation;
    int previewEpoch = -1;
    string marksKey = "";

    readonly Grid picture = new();
    readonly Image image = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Grid marks = new();
    readonly Canvas dots = new() { IsHitTestVisible = false };
    /// <summary>The picture as it will be sent, while a background just chosen for it is looked at.</summary>
    readonly Grid restyled = new() { Visibility = Visibility.Collapsed };
    readonly Image face = new() { Stretch = Stretch.Fill };
    string? restyledFile;
    readonly Border ring = new() { IsHitTestVisible = false, BorderBrush = Brand.OrangeBrush(), BorderThickness = new Thickness(2), Opacity = 0 };

    public ShelfItem Item => item;
    /// <summary>The preview it shows now.</summary>
    public Made? Shown => made;
    /// <summary>The picture's shape and true size, which the row's layout reads.</summary>
    public CellShape Shape { get; private set; } = new(1);

    public ItemCell(ShelfItem item, ShelfStore store, double corner = 7)
    {
        this.item = item;
        used = item.UsedAt is not null;
        this.store = store;
        IsHitTestVisible = false;
        CornerRadius = new CornerRadius(corner);
        picture.Shadow = ShadowStyle;
        // Shows while the preview is made, and around a picture smaller than its cell.
        picture.Background = Ui.Ink(0.07);
        picture.Children.Add(image);
        Ui.RoundClip(picture, corner);
        ring.CornerRadius = new CornerRadius(corner);
        Children.Add(picture);
        Children.Add(marks);
        Children.Add(dots);
        restyled.Children.Add(face);
        Ui.RoundClip(restyled, corner);
        Children.Add(restyled);
        Children.Add(new Border { BorderBrush = Ui.Ink(0.10), BorderThickness = new Thickness(0.5), CornerRadius = CornerRadius });
        Children.Add(ring);
        SizeChanged += (_, _) => { PlaceImage(); PlaceDots(); CenterLift(); };
        Moves.Glide(this);
        made = Cached();
        Shape = ShapeNow();
        Apply(force: true);
    }

    /// <summary>Takes in how the item is now, and how it is to be drawn.</summary>
    public void Update(ShelfItem next, bool ringed, bool lifted, bool showsSource, bool showName = false)
    {
        var changed = !item.Equals(next);
        var file = item.Url != next.Url || item.AwaitingCheck != next.AwaitingCheck || !item.Covered.SequenceEqual(next.Covered);
        item = next;
        var liftChanged = this.lifted != lifted;
        var states = this.ringed != ringed || liftChanged || this.showsSource != showsSource || showsName != showName;
        showsName = showName;
        (this.ringed, this.lifted, this.showsSource) = (ringed, lifted, showsSource);
        if (file)
        {
            // Never leave an uncovered image on screen while the covered one is being made.
            made = Cached();
            Shape = ShapeNow();
            PlaceImage();
            (Parent as UIElement)?.InvalidateMeasure();
            previewEpoch = -1;
        }
        if (changed || states || file) Apply(force: changed || file);
        else Refresh();
        if (liftChanged) Lift();
    }

    /// <summary>Checks the preview when the shelf reopens, dims items in flight, and says whether it is the one on the clipboard.</summary>
    public void Refresh()
    {
        if (copied != (store.Clipboard.Item == item.Id && store.Clipboard.Waits))
        {
            copied = !copied;
            BuildMarks();
        }
        ShowRestyled(lifted && store.Restyled is { } next && next.Id == item.Id ? next.File : null);
        // WinUI can deliver Unloaded after a restored row has already rejoined the list.
        // Only a different file, privacy cover or shelf opening invalidates a preview.
        if (previewEpoch != ThumbnailCache.Shared.Epoch)
        {
            previewEpoch = ThumbnailCache.Shared.Epoch;
            var run = ++generation;
            if (item.AwaitingCheck != true) _ = Load(run);
        }
        var shown = store.Arriving.Contains(item.Id) ? 0 : store.Dragging.Contains(item.Id) ? 0.25 : item.UsedAt is null ? 1 : 0.75;
        if (shown == opacity) return;
        opacity = shown;
        fading?.Cancel();
        // At once under a card that lands on it, and softly as it is dragged off. Not with an
        // OpacityTransition: WinUI throws when a view has one and is also moved by its visual.
        var from = Opacity;
        if (shown == 0 || from == 0) Opacity = shown;
        else fading = Animator.Run(0.12, t => Opacity = from + (shown - from) * Ease.Out(t));
    }

    CellShape ShapeNow()
    {
        var trueSize = item.TrueSize(Ui.Scale);
        if (made is not null) return new CellShape(made.IsIcon ? 1 : made.Aspect, made.IsIcon ? null : trueSize);
        return new CellShape(trueSize is Size s ? s.Width / s.Height : 1, trueSize);
    }

    int Pixels()
    {
        var size = item.TrueSize(1);
        return Cells.PixelSide(size is Size s ? s.Width / s.Height : null, ShelfLayout.LargestCell, Ui.Scale);
    }

    Made? Cached() => item.AwaitingCheck == true ? null : ThumbnailCache.Shared.Cached(item.Url, item.Covered);

    async Task Load(int run)
    {
        var cache = ThumbnailCache.Shared;
        var request = ThumbnailCache.Request(item, Pixels());
        var latest = await cache.Preview(request);
        if (run != generation) return;
        Set(latest);
        // A file that just landed may not be whole yet: look again until it settles.
        foreach (var wait in ThumbnailCache.Rechecks)
        {
            if (!cache.IsUnsettled(latest, request)) break;
            await Task.Delay(wait);
            if (run != generation) return;
            latest = await cache.Preview(request);
            if (run != generation) return;
            Set(latest);
        }
    }

    void Set(Made next)
    {
        if (ReferenceEquals(made, next)) return;
        made = next;
        var shape = ShapeNow();
        var reshaped = shape != Shape;
        Shape = shape;
        PlaceImage();
        PlaceDots();
        if (reshaped) (Parent as UIElement)?.InvalidateMeasure();
    }

    /// <summary>
    /// Where the preview is drawn in the cell: a picture covers the cell without being stretched
    /// past its true size, and a file icon is shown whole.
    /// </summary>
    void PlaceImage()
    {
        if (made is null || ActualWidth <= 0 || ActualHeight <= 0)
        {
            image.Source = null;
            AutomationProperties.SetItemStatus(image, "");
            return;
        }
        var cell = new Size(ActualWidth, ActualHeight);
        var frame = made.IsIcon ? Cells.IconFrame(cell) : Cells.Frame(Shape, cell);
        image.Source = made.Image;
        AutomationProperties.SetItemStatus(image, made.IsIcon ? "Icon" : "Preview");
        image.Width = frame.Width;
        image.Height = frame.Height;
        image.Margin = new Thickness(frame.X, frame.Y, 0, 0);
    }

    /// <summary>
    /// The shelf shows pictures bare. One whose background was just changed is shown as it will be
    /// sent, for as long as the pointer stays.
    /// </summary>
    async void ShowRestyled(string? file)
    {
        if (file == restyledFile) return;
        restyledFile = file;
        if (file is null)
        {
            restyled.Visibility = Visibility.Collapsed;
            face.Source = null;
            return;
        }
        var scale = Ui.Scale;
        int width = Math.Max((int)(ActualWidth * scale).Rounded(), 1), height = Math.Max((int)(ActualHeight * scale).Rounded(), 1);
        var drawn = await Task.Run(() => Fitted(file, width, height, 10 * scale));
        if (drawn is null || restyledFile != file) return;
        face.Source = Bitmaps.From(drawn);
        restyled.Visibility = Visibility.Visible;
    }

    /// <summary>All of a picture in this size, over a blurred copy that fills the rest.</summary>
    static PixelImage? Fitted(string file, int width, int height, double blur)
    {
        if (Upright.Image(file, 2 * Math.Max(width, height)) is not PixelImage picture) return null;
        using var image = picture.ToSkImage();
        return PixelImage.Draw(width, height, canvas =>
        {
            void Draw(double scale, SKPaint? paint)
            {
                float w = (float)(picture.Width * scale), h = (float)(picture.Height * scale);
                canvas.DrawImage(image, SKRect.Create((width - w) / 2, (height - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            }
            using var filter = SKImageFilter.CreateBlur((float)blur, (float)blur);
            using var soft = new SKPaint { ImageFilter = filter };
            // Drawn past the edges, where a blur fades out.
            var past = 6 * blur;
            Draw(Math.Max((width + past) / picture.Width, (height + past) / picture.Height), soft);
            Draw(Math.Min((double)width / picture.Width, (double)height / picture.Height), null);
        });
    }

    // MARK: What is so about the picture

    /// <summary>A small dot for each marked spot, so a picture with notes shows it. One on a part the cell cuts off is left out.</summary>
    void PlaceDots()
    {
        dots.Children.Clear();
        if (item.Markers is not { Length: > 0 } markers || ActualWidth <= 0 || ActualHeight <= 0) return;
        var cell = new Rect(0, 0, ActualWidth, ActualHeight);
        var picture = Cells.Frame(Shape, cell.Size);
        foreach (var marker in markers)
        {
            var color = marker.Color is int own ? NoteLayout.ColorOf(own) : Annotator.MarkerColor;
            var paint = Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
            var at = marker.Tip.ScaledTo(picture.Size);
            var spot = new Point(picture.X + at.X, picture.Y + at.Y);
            if ((marker.StrokePath(picture.Size) ?? marker.ArrowPath(picture.Size, 5)) is { } line)
            {
                using (line)
                {
                    line.Offset((float)picture.X, (float)picture.Y);
                    dots.Children.Add(new IconPath
                    {
                        Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), line.ToSvgPathData()),
                        Stroke = new SolidColorBrush(paint), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round,
                        Clip = new RectangleGeometry { Rect = Ui.ToXaml(cell) },
                    });
                }
                continue;
            }
            if (marker.Box is Rect shares)
            {
                var box = shares.ScaledTo(picture.Size).Offset(picture.X, picture.Y).Intersection(cell);
                if (!box.IsEmpty)
                {
                    var outline = new Rectangle { Width = box.Width, Height = box.Height, Stroke = new SolidColorBrush(paint), StrokeThickness = 1.5 };
                    Canvas.SetLeft(outline, box.X);
                    Canvas.SetTop(outline, box.Y);
                    dots.Children.Add(outline);
                }
            }
            if (!cell.Contains(spot)) continue;
            var dot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(paint), Stroke = Ui.White(), StrokeThickness = 1 };
            Canvas.SetLeft(dot, spot.X - 4);
            Canvas.SetTop(dot, spot.Y - 4);
            dots.Children.Add(dot);
        }
    }

    /// <summary>A dark chip in a picture's corner, so it reads on any picture.</summary>
    static Border Chip(UIElement content, bool round)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(content);
        var chip = new Border
        {
            Background = Ui.Black(0.66),
            BorderBrush = Ui.White(0.16),
            BorderThickness = new Thickness(0.5),
            CornerRadius = new CornerRadius(9),
            Padding = round ? new Thickness(0) : new Thickness(5.5, 0, 5.5, 0),
            MinWidth = 18,
            MinHeight = 18,
            Margin = new Thickness(3),
            Child = row,
        };
        chip.Tag = row;
        return chip;
    }

    static Border Mark(string glyph, string? word, bool round)
    {
        var icon = Ui.Art(glyph, 12, Ui.White());
        var chip = Chip(icon, round);
        if (word is not null)
        {
            var row = (StackPanel)chip.Tag;
            row.Children.Add(Ui.Text(word, 10, FontWeights.SemiBold, Ui.White()));
        }
        return chip;
    }

    /// <summary>The corner marks and the progress ring: rebuilt only when something they say has changed.</summary>
    void BuildMarks()
    {
        marks.Children.Clear();
        if (showsName && !lifted && item.Kind != ShelfItem.Kinds.Video && item.Covered.Length == 0 && item.AwaitingCheck != true)
        {
            marks.Children.Add(new Border
            {
                Background = Ui.Black(0.66), VerticalAlignment = VerticalAlignment.Bottom,
                Padding = new Thickness(5, 2, 5, 3), CornerRadius = new CornerRadius(0, 0, 7, 7),
                Child = new FileLabel(item.DisplayName, 11, ink: Ui.White()),
            });
        }
        // Only a changed picture is marked: one that hides nothing needs no sign.
        if (item.Covered.Length != 0 && !lifted)
        {
            var hidden = Mark(ShelfGlyphs.EyeHidden, null, round: true);
            hidden.HorizontalAlignment = HorizontalAlignment.Left;
            hidden.VerticalAlignment = VerticalAlignment.Bottom;
            ToolTipService.SetToolTip(hidden, "Hidden areas stay covered when you share this picture");
            marks.Children.Add(hidden);
        }
        // Held until it has been checked for what a rule says to hide.
        if (item.AwaitingCheck == true)
        {
            var ring = new ProgressRing { Width = 16, Height = 16, IsActive = true, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            marks.Children.Add(new Border
            {
                Background = Ui.Ink(0.12), CornerRadius = new CornerRadius(13), Padding = new Thickness(5),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = ring,
            });
            ToolTipService.SetToolTip(marks, "Checking for private details");
        }
        if (item.Kind == ShelfItem.Kinds.Video && !lifted)
        {
            // On a picture too small to spare the room, the play icon stands alone.
            var fits = new FirstThatFits { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            var word = Mark(ShelfGlyphs.Play, item.Duration is double d ? Ui.Clock(Math.Round(d)) : null, round: false);
            fits.Children.Add(new Grid { MinWidth = 80, Children = { word } });
            word.HorizontalAlignment = HorizontalAlignment.Left;
            fits.Children.Add(Mark(ShelfGlyphs.Play, null, round: true));
            marks.Children.Add(fits);
        }
        if (showsSource && !lifted && (item.SourceBundleID is not null || item.SourceHost is not null))
        {
            marks.Children.Add(new SourceIcon(item, onPicture: true)
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3),
            });
        }
        if (item.UsedAt is not null && !used) usedSince = Capture.Clock.Now;
        if (item.UsedAt is not null && !copied && !lifted)
        {
            // Where it went, when a drop or a paste told.
            var app = item.UsedIn is string id ? ProgramIcons.Shared.Known(id, BuildMarks) : null;
            Image? Icon() => app?.Icon is { } icon ? new Image { Source = icon, Width = 12, Height = 12 } : null;
            // The word goes on a picture too small to spare the room.
            var fits = new FirstThatFits { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var word = Mark(ShelfGlyphs.Check, app?.Name ?? "Used", round: false);
            if (Icon() is { } small) ((StackPanel)word.Tag).Children.Insert(1, small);
            word.HorizontalAlignment = HorizontalAlignment.Right;
            fits.Children.Add(new Grid { MinWidth = 110, Children = { word } });
            fits.Children.Add(Icon() is { } alone ? Chip(alone, round: true) : Mark(ShelfGlyphs.Check, null, round: true));
            ToolTipService.SetToolTip(fits, app?.Name is string name ? $"Used in {name}" : "Already used");
            marks.Children.Add(fits);
            // The app's icon can come a moment after the mark, which then pops in with it.
            if (Capture.Clock.Now - usedSince < 0.5 && !Capture.Calm.On)
            {
                var visual = ElementCompositionPreview.GetElementVisual(fits);
                fits.SizeChanged += (_, e) => visual.CenterPoint = new Vector3((float)e.NewSize.Width, 0, 0);
                visual.Scale = new Vector3(0.4f, 0.4f, 1);
                Spring(visual, 1, 280, 0.25f);
            }
        }
        else if (copied && !lifted)
        {
            var fits = new FirstThatFits { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var word = Mark(ShelfGlyphs.Copy, "Copied", round: false);
            word.HorizontalAlignment = HorizontalAlignment.Right;
            fits.Children.Add(new Grid { MinWidth = 110, Children = { word } });
            fits.Children.Add(Mark(ShelfGlyphs.Copy, null, round: true));
            marks.Children.Add(fits);
        }
        used = item.UsedAt is not null;
    }

    void Apply(bool force)
    {
        var key = $"{lifted}|{showsSource}|{showsName}|{item.Covered.Length}|{item.AwaitingCheck}|{item.Kind}|{item.Duration}|{item.UsedAt is not null}|{item.UsedIn}|{item.SourceHost}|{item.SourceBundleID}";
        if (force || key != marksKey)
        {
            marksKey = key;
            BuildMarks();
            PlaceDots();
        }
        if (ring.Opacity != (ringed ? 1 : 0))
        {
            ring.OpacityTransition = Capture.Calm.On ? null : new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) };
            ring.Opacity = ringed ? 1 : 0;
        }
        // What a screen reader says for it, and what the click-through check finds it by.
        AutomationProperties.SetAutomationId(image, "item");
        AutomationProperties.SetName(image, item.Title ?? System.IO.Path.GetFileName(item.Url));
        Refresh();
        Canvas.SetZIndex(this, lifted ? 1 : 0);
        picture.Translation = new Vector3(0, 0, lifted ? 12 : 4);
    }

    // The pointer is on this thumbnail, so it rises a little.
    void CenterLift()
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        visual.CenterPoint = new Vector3((float)ActualWidth / 2, (float)ActualHeight / 2, 0);
    }

    void Lift()
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        CenterLift();
        if (Capture.Calm.On)
        {
            visual.StopAnimation("Scale");
            visual.Scale = Vector3.One;
            return;
        }
        Spring(visual, lifted ? (float)Cells.Lift : 1f, 180, 0.15f);
    }

    internal static void Spring(Microsoft.UI.Composition.Visual visual, float scale, int milliseconds, float bounce)
    {
        var spring = visual.Compositor.CreateSpringVector3Animation();
        spring.FinalValue = new Vector3(scale, scale, 1);
        spring.DampingRatio = 1 - bounce;
        spring.Period = TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Scale", spring);
    }
}
