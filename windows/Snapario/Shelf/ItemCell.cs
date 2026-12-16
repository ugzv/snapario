using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Snapario.Core;
using Windows.UI;
using FontWeights = Microsoft.UI.Text.FontWeights;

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
            child.Measure(new Windows.Foundation.Size(double.PositiveInfinity, available.Height));
            sizes.Add(child.DesiredSize);
        }
        for (var i = 0; i < sizes.Count; i++)
            if (sizes[i].Width <= available.Width + 0.5) { chosen = i; break; }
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
    static readonly Windows.UI.ViewManagement.UISettings Preferences = new();
    readonly ShelfStore store;
    ShelfItem item;
    bool ringed, lifted, showsSource;
    /// <summary>The preview last made for this cell.</summary>
    Made? made;
    int generation;
    bool attached;
    string marksKey = "";

    readonly Grid picture = new();
    readonly Image image = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Grid marks = new();
    readonly Canvas dots = new() { IsHitTestVisible = false };
    readonly Border ring = new() { IsHitTestVisible = false };

    public ShelfItem Item => item;
    /// <summary>The picture's shape and true size, which the row's layout reads.</summary>
    public CellShape Shape { get; private set; } = new(1);

    public ItemCell(ShelfItem item, ShelfStore store, double corner = 7)
    {
        this.item = item;
        this.store = store;
        IsHitTestVisible = false;
        CornerRadius = new CornerRadius(corner);
        Shadow = ShadowStyle;
        // Shows while the preview is made, and around a picture smaller than its cell.
        picture.Background = Ui.Ink(0.07);
        picture.Children.Add(image);
        Ui.RoundClip(picture, corner);
        ring.CornerRadius = new CornerRadius(corner);
        Children.Add(picture);
        Children.Add(marks);
        Children.Add(dots);
        Children.Add(ring);
        SizeChanged += (_, _) => { Attach(true); PlaceImage(); PlaceDots(); CenterLift(); };
        Loaded += (_, _) => Attach(true);
        Unloaded += (_, _) => Attach(false);
        made = Cached();
        Shape = ShapeNow();
        Apply(force: true);
    }

    void Attach(bool on)
    {
        if (on == attached) return;
        attached = on;
        if (on)
        {
            ThumbnailCache.Shared.EpochChanged += Reload;
            Reload();
        }
        else
        {
            ThumbnailCache.Shared.EpochChanged -= Reload;
            generation++;
        }
    }

    /// <summary>Takes in how the item is now, and how it is to be drawn.</summary>
    public void Update(ShelfItem next, bool ringed, bool lifted, bool showsSource)
    {
        var changed = !item.Equals(next);
        var file = item.Url != next.Url || item.AwaitingCheck != next.AwaitingCheck || !item.Covered.SequenceEqual(next.Covered);
        item = next;
        var states = this.ringed != ringed || this.lifted != lifted || this.showsSource != showsSource;
        (this.ringed, this.lifted, this.showsSource) = (ringed, lifted, showsSource);
        if (file)
        {
            // Never leave an uncovered image on screen while the covered one is being made.
            made = Cached();
            Shape = ShapeNow();
            PlaceImage();
            (Parent as UIElement)?.InvalidateMeasure();
            if (attached) Reload();
        }
        if (changed || states || file) Apply(force: changed || file);
        else Dim();
    }

    /// <summary>Called when the dragging or arriving items changed.</summary>
    public void Dim()
    {
        Opacity = store.Arriving.Contains(item.Id) ? 0 : store.Dragging.Contains(item.Id) ? 0.25 : item.UsedAt is null ? 1 : 0.75;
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

    void Reload()
    {
        var run = ++generation;
        if (item.AwaitingCheck != true) _ = Load(run);
    }

    async Task Load(int run)
    {
        var cache = ThumbnailCache.Shared;
        var request = ThumbnailCache.Request(item, Pixels());
        Trail.Note($"[shelf] Loading {request.Kind} preview at {request.Pixels}px");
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

    // MARK: What is so about the picture

    /// <summary>A small dot for each marked spot, so a picture with notes shows it. One on a part the cell cuts off is left out.</summary>
    void PlaceDots()
    {
        dots.Children.Clear();
        if (item.Markers is not { Length: > 0 } markers || ActualWidth <= 0 || ActualHeight <= 0) return;
        var cell = new Rect(0, 0, ActualWidth, ActualHeight);
        var picture = Cells.Frame(Shape, cell.Size);
        var color = Annotator.MarkerColor;
        var paint = Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
        foreach (var marker in markers)
        {
            var at = marker.Tip.ScaledTo(picture.Size);
            var spot = new Point(picture.X + at.X, picture.Y + at.Y);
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
            CornerRadius = new CornerRadius(100),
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
        var icon = Ui.Glyph(glyph, 10, Ui.White());
        icon.FontWeight = FontWeights.Bold;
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
                Background = Ui.Ink(0.12), CornerRadius = new CornerRadius(100), Padding = new Thickness(5),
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
            marks.Children.Add(new SourceIcon(item)
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3),
            });
        }
        if (item.UsedAt is not null && !lifted)
        {
            // The word goes on a picture too small to spare the room.
            var fits = new FirstThatFits { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var word = Mark(ShelfGlyphs.Check, "Used", round: false);
            word.HorizontalAlignment = HorizontalAlignment.Right;
            fits.Children.Add(new Grid { MinWidth = 110, Children = { word } });
            fits.Children.Add(Mark(ShelfGlyphs.Check, null, round: true));
            ToolTipService.SetToolTip(fits, "Used in a copy, paste, drag or agent request");
            marks.Children.Add(fits);
        }
    }

    void Apply(bool force)
    {
        var key = $"{lifted}|{showsSource}|{item.Covered.Length}|{item.AwaitingCheck}|{item.Kind}|{item.Duration}|{item.UsedAt is not null}|{item.SourceHost}|{item.SourceBundleID}";
        if (force || key != marksKey)
        {
            marksKey = key;
            BuildMarks();
            PlaceDots();
        }
        ring.BorderBrush = ringed ? Brand.OrangeBrush() : Ui.Ink(0.10);
        ring.BorderThickness = new Thickness(ringed ? 2 : 0.5);
        // What a screen reader says for it, and what the click-through check finds it by.
        AutomationProperties.SetAutomationId(image, "item");
        AutomationProperties.SetName(image, item.Title ?? System.IO.Path.GetFileName(item.Url));
        Dim();
        Canvas.SetZIndex(this, lifted ? 1 : 0);
        Translation = new Vector3(0, 0, lifted ? 12 : 4);
        Lift();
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
        var scale = lifted ? (float)Cells.Lift : 1f;
        if (!Preferences.AnimationsEnabled)
        {
            visual.Scale = new Vector3(scale, scale, 1);
            return;
        }
        var spring = visual.Compositor.CreateSpringVector3Animation();
        spring.FinalValue = new Vector3(scale, scale, 1);
        spring.DampingRatio = 0.7f;
        spring.Period = TimeSpan.FromMilliseconds(55);
        visual.StartAnimation("Scale", spring);
    }
}
