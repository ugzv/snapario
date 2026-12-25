using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Snapario.Core;
using Windows.UI;
using static Snapario.Platform.Native;

namespace Snapario.Notes;

/// <summary>Things the looks and the editor's windows share: pictures for XAML, a picker, an alert.</summary>
static class NoteViews
{
    /// <summary>A picture XAML can show, or null for none.</summary>
    /// <summary>A background that eases as it is pointed at.</summary>
    public static BrushTransition? HoverFade => Capture.Calm.On ? null : new() { Duration = TimeSpan.FromMilliseconds(120) };

    public static WriteableBitmap? ToBitmap(PixelImage? image) => image is null ? null : Shelf.Bitmaps.From(image);

    /// <summary>Asks for a picture file. Null when none was chosen or Windows cannot ask. The window in front is its owner.</summary>
    public static async Task<string?> PickPicture()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary };
        foreach (var type in new[] { ".png", ".jpg", ".jpeg", ".heic", ".gif", ".bmp", ".tif", ".tiff", ".webp" }) picker.FileTypeFilter.Add(type);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, GetForegroundWindow());
        try { return (await picker.PickSingleFileAsync())?.Path; }
        catch (System.Runtime.InteropServices.COMException)
        {
            App.Beep();
            return null;
        }
    }

    /// <summary>Shows a dialog and waits for the answer. While another is open this one is not asked, and the answer is none.</summary>
    public static async Task<ContentDialogResult> Ask(ContentDialog dialog)
    {
        try { return await dialog.ShowAsync(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { return ContentDialogResult.None; }
    }

    /// <summary>Tells the person something, with one OK.</summary>
    public static async Task Alert(FrameworkElement on, string title, string message)
    {
        if (on.XamlRoot is null) return;
        await Ask(new ContentDialog { XamlRoot = on.XamlRoot, Title = title, Content = message, CloseButtonText = "OK" });
    }

    /// <summary>Tells the person what went wrong with the style library, once.</summary>
    public static async Task ReportLibrary(FrameworkElement on, StyleLibrary library)
    {
        if (library.Error is not { } message) return;
        library.Error = null;
        await Alert(on, "Backgrounds", message);
    }

    public static string Title(this CaptureFrame.Backgrounds background) => ShelfStore.BackgroundTitle(background);

    public static SolidColorBrush Brush(Color color) => new(color);

    public static Microsoft.UI.Xaml.Controls.FontIcon Icon(string glyph, double size = 16) => new()
    {
        Glyph = glyph,
        FontSize = size,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
    };

    /// <summary>A button with no look of its own: what is inside it is all there is.</summary>
    public static readonly Lazy<ControlTemplate> Plain = new(() => (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <ContentPresenter Background="{TemplateBinding Background}" Foreground="{TemplateBinding Foreground}"
            Padding="{TemplateBinding Padding}" Content="{TemplateBinding Content}"
            HorizontalContentAlignment="Center" VerticalContentAlignment="Center" />
        </ControlTemplate>
        """));

    /// <summary>The look of the controls that are on: the persimmon, not Windows' accent.</summary>
    public static void Persimmon(FrameworkElement on)
    {
        var orange = new SolidColorBrush(Brand.Orange);
        foreach (var key in new[]
        {
            "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed",
            "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchStrokeOnPressed",
            "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed",
            "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed",
        }) on.Resources[key] = orange;
    }
}

/// <summary>
/// A background in miniature, in the picture's own colours, with the picture on it. It is drawn off
/// the UI thread, and again only when what it shows changed.
/// </summary>
sealed class LookSwatch : Grid
{
    readonly bool showsPicture;
    readonly int pixelWidth, pixelHeight;
    readonly ImageBrush picture = new() { Stretch = Stretch.Fill };
    (CaptureFrame.Backgrounds Background, uint? Color, Guid? Image, double? Flow, PixelImage? Thumbnail)? shown;
    int version;

    /// <param name="width">The swatch's size in points. It is drawn at twice that, to stay sharp.</param>
    public LookSwatch(double width, double height, double radius, bool showsPicture = false)
    {
        this.showsPicture = showsPicture;
        (Width, Height) = (width, height);
        pixelWidth = (int)(width * 2);
        pixelHeight = (int)(height * 2);
        CornerRadius = new CornerRadius(radius);
        Background = Chrome.Ink(this, 0.07);
        // The picture is a brush, which follows the rounded corners; a child would not.
        Children.Add(new Border { CornerRadius = new CornerRadius(radius), Background = picture, IsHitTestVisible = false });
        ActualThemeChanged += (_, _) => Background = Chrome.Ink(this, 0.07);
        Loaded += (_, _) => Background = Chrome.Ink(this, 0.07);
    }

    /// <summary>Shows a frame on a small copy of the picture.</summary>
    public void Update(CaptureFrame frame, PixelImage? thumbnail)
    {
        var key = (frame.Background, frame.Color, frame.Wallpaper, frame.PatternStrength, thumbnail);
        if (shown is { } was && was == key) return;
        shown = key;
        var mine = ++version;
        var wallpaper = Wallpaper(frame);
        _ = Draw();

        async Task Draw()
        {
            var made = await Task.Run(() => Render(frame, thumbnail, showsPicture, pixelWidth, pixelHeight, wallpaper));
            if (mine == version) picture.ImageSource = NoteViews.ToBitmap(made);
        }
    }

    static string? Wallpaper(CaptureFrame frame) => frame.Background switch
    {
        CaptureFrame.Backgrounds.Custom => frame.Wallpaper is Guid id ? App.Current!.Store.Styles.Url(id) : null,
        CaptureFrame.Backgrounds.Desktop => new Services.Wallpaper().Display(null),
        _ => null,
    };

    /// <summary>A small square of the background, for its line in a menu. It fills in once it is drawn.</summary>
    public static Microsoft.UI.Xaml.Controls.ImageIcon Sample(CaptureFrame frame)
    {
        const int side = 48;
        var icon = new Microsoft.UI.Xaml.Controls.ImageIcon();
        var wallpaper = Wallpaper(frame);
        _ = Draw();
        return icon;

        async Task Draw()
        {
            var made = await Task.Run(() => Render(frame, null, false, side, side, wallpaper) is not { } flat ? null : PixelImage.Draw(side, side, c =>
            {
                using var round = new SKRoundRect(new SKRect(0, 0, side, side), side / 4f);
                c.ClipRoundRect(round, SKClipOperation.Intersect, true);
                using var source = flat.ToSkImage();
                c.DrawImage(source, 0, 0);
            }));
            icon.Source = NoteViews.ToBitmap(made);
        }
    }

    static readonly SKSamplingOptions Sharp = new(SKCubicResampler.Mitchell);

    static PixelImage? Render(CaptureFrame frame, PixelImage? thumbnail, bool showsPicture, int width, int height, string? wallpaperPath)
    {
        PixelImage? backdrop = null;
        var scale = width / 62.0;
        if (frame.Background is not (CaptureFrame.Backgrounds.Clean or CaptureFrame.Backgrounds.Transparent))
        {
            var wallpaper = wallpaperPath is null ? null : Upright.Image(wallpaperPath, 240);
            backdrop = PixelImage.Draw(192, 130, c =>
                FramedPicture.Background(frame, c, new Rect(0, 0, 192, 130), wallpaper, thumbnail, swatch: true));
        }
        var checker = frame.Background == CaptureFrame.Backgrounds.Transparent;
        var thumb = showsPicture ? thumbnail : null;
        if (backdrop is null && !checker && thumb is null) return null;
        return PixelImage.Draw(width, height, c =>
        {
            if (backdrop is not null)
            {
                // Fills the tile, as a picture scaled to fill does.
                var fill = Math.Max(width / 192.0, height / 130.0);
                double w = 192 * fill, h = 130 * fill;
                using var source = backdrop.ToSkImage();
                using var paint = new SKPaint { IsAntialias = true };
                c.DrawImage(source, new SKRect((float)((width - w) / 2), (float)((height - h) / 2), (float)((width + w) / 2), (float)((height + h) / 2)),
                    Sharp, paint);
            }
            if (checker)
            {
                var square = 6 * (float)scale;
                using var grey = new SKPaint { Color = new SKColor(128, 128, 128, 46) };
                for (var y = 0; y * square < height; y++)
                    for (var x = 0; x * square < width; x++)
                        if ((x + y) % 2 == 0) c.DrawRect(new SKRect(x * square, y * square, (x + 1) * square, (y + 1) * square), grey);
            }
            if (thumb is not null) DrawThumbnail(c, thumb, width, height, scale);
        });
    }

    /// <summary>The picture, scaled to fit with room round it, on soft corners and a shadow.</summary>
    static void DrawThumbnail(SKCanvas c, PixelImage thumb, int width, int height, double scale)
    {
        double roomW = width - 20 * scale, roomH = height - 14 * scale;
        var fit = Math.Min(roomW / thumb.Width, roomH / thumb.Height);
        double w = thumb.Width * fit, h = thumb.Height * fit;
        var box = new SKRect((float)((width - w) / 2), (float)((height - h) / 2), (float)((width + w) / 2), (float)((height + h) / 2));
        var corner = (float)(2.5 * scale);
        using var round = new SKRoundRect(box, corner, corner);
        using (var shadow = SKImageFilter.CreateDropShadowOnly(0, (float)scale, (float)scale, (float)scale, new SKColor(0, 0, 0, 64)))
        using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true, ImageFilter = shadow })
            c.DrawRoundRect(round, paint);
        c.Save();
        c.ClipRoundRect(round, SKClipOperation.Intersect, true);
        using var source = thumb.ToSkImage();
        using var draw = new SKPaint { IsAntialias = true };
        c.DrawImage(source, box, Sharp, draw);
        c.Restore();
    }
}

/// <summary>A tile that does something else than pick a background: More and Adjust.</summary>
sealed class TileLabel : Button
{
    readonly Border box;
    readonly Microsoft.UI.Xaml.Controls.TextBlock title;
    bool hovering;

    public TileLabel(string name, string glyph)
    {
        title = new Microsoft.UI.Xaml.Controls.TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        var icon = NoteViews.Icon(glyph, 15);
        box = new Border
        {
            Width = 46,
            Height = LookTile.Size.Height,
            CornerRadius = new CornerRadius(9),
            BackgroundTransition = NoteViews.HoverFade,
            Child = icon,
        };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        Content = new StackPanel { Spacing = 5, Children = { box, title } };
        Template = NoteViews.Plain.Value;
        Padding = new Thickness(0);
        Background = new SolidColorBrush(Colors.Transparent);
        BorderThickness = new Thickness(0);
        AutomationProperties.SetName(this, name);
        PointerEntered += (_, _) => { hovering = true; Apply(); };
        PointerExited += (_, _) => { hovering = false; Apply(); };
        ActualThemeChanged += (_, _) => Apply();
        Loaded += (_, _) => Apply();
        Apply();
    }

    void Apply()
    {
        box.Background = Chrome.Ink(this, hovering ? 0.1 : 0.05);
        Foreground = Chrome.Ink(this, 0.72);
    }

    /// <summary>The words under the tile.</summary>
    public string Title => title.Text;
}

/// <summary>One background to pick: its look in miniature, and its name under it.</summary>
sealed class LookTile : Button
{
    public static readonly Size Size = new(62, 42);
    readonly LookSwatch swatch = new(Size.Width, Size.Height, 9, showsPicture: true);
    readonly Border edge = new() { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), IsHitTestVisible = false };
    readonly Border ring = new()
    {
        CornerRadius = new CornerRadius(11.5),
        BorderThickness = new Thickness(2),
        Margin = new Thickness(-3.5),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    readonly Microsoft.UI.Xaml.Controls.TextBlock title = new()
    {
        FontSize = 12,
        MaxWidth = Size.Width + 6,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Center,
    };
    readonly Grid picture = new() { Width = Size.Width, Height = Size.Height, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5) };
    bool selected, hovering;

    public LookTile()
    {
        picture.Children.Add(swatch);
        picture.Children.Add(edge);
        picture.Children.Add(ring);
        picture.RenderTransform = new ScaleTransform();
        Content = new StackPanel { Spacing = 5, Children = { picture, title } };
        Template = NoteViews.Plain.Value;
        Padding = new Thickness(0);
        Background = new SolidColorBrush(Colors.Transparent);
        BorderThickness = new Thickness(0);
        PointerEntered += (_, _) => { hovering = true; Apply(); };
        PointerExited += (_, _) => { hovering = false; Apply(); };
        ActualThemeChanged += (_, _) => Apply();
        Loaded += (_, _) => Apply();
    }

    /// <summary>What picking this tile does.</summary>
    public Action Choose { get; set; } = () => { };

    public LookTile Show(string name, CaptureFrame frame, PixelImage? thumbnail, bool selected)
    {
        title.Text = name;
        this.selected = selected;
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetItemStatus(this, selected ? "Selected" : "");
        swatch.Update(frame, thumbnail);
        Click -= Picked;
        Click += Picked;
        Apply();
        return this;
    }

    void Picked(object sender, RoutedEventArgs e) => Choose();

    void Apply()
    {
        edge.BorderBrush = Chrome.Rim(this);
        ring.BorderBrush = new SolidColorBrush(Brand.Orange);
        ring.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        var grow = hovering && !selected ? 1.05 : 1;
        var scale = (ScaleTransform)picture.RenderTransform;
        (scale.ScaleX, scale.ScaleY) = (grow, grow);
        title.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        title.Foreground = Chrome.Ink(this, selected ? 1 : 0.72);
    }
}

/// <summary>
/// One tile for each background on offer: Snapario's own, then saved presets and imported pictures,
/// then a way to add more. It reads and writes the frame through <paramref name="get"/> and
/// <paramref name="set"/>; call <see cref="Update"/> when the frame or the thumbnail changed.
/// </summary>
sealed class LookTiles : StackPanel
{
    readonly Func<CaptureFrame> get;
    readonly Action<CaptureFrame> set;
    readonly Func<PixelImage?> thumbnail;
    readonly StyleLibrary library = App.Current!.Store.Styles;
    readonly Dictionary<string, LookTile> tiles = [];
    readonly TileLabel more;

    public LookTiles(Func<CaptureFrame> get, Action<CaptureFrame> set, Func<PixelImage?> thumbnail)
    {
        (this.get, this.set, this.thumbnail) = (get, set, thumbnail);
        Orientation = Orientation.Horizontal;
        Spacing = 8;
        more = new TileLabel("More", "");
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Import Picture…", Import));
        menu.Items.Add(Item("Solid Color", () => set(get().On(CaptureFrame.Backgrounds.Solid))));
        menu.Items.Add(Item("Transparent", () =>
        {
            var frame = get().On(CaptureFrame.Backgrounds.Transparent);
            frame.Footer = false;
            set(frame);
        }));
        more.Flyout = menu;
        ToolTipService.SetToolTip(more, "Your own picture, a color or nothing");
        // The library can change from another thread, as an import finishes.
        void Changed() => DispatcherQueue.TryEnqueue(Update);
        Loaded += (_, _) => { library.Changed += Changed; Update(); };
        Unloaded += (_, _) => library.Changed -= Changed;
        Update();
    }

    static MenuFlyoutItem Item(string text, Action click)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => click();
        return item;
    }

    async void Import()
    {
        if (await NoteViews.PickPicture() is not { } path) return;
        if (await library.Load(path, logo: false) is Guid id) set(get().On(CaptureFrame.Backgrounds.Custom, id));
        else await NoteViews.ReportLibrary(this, library);
    }

    /// <summary>The short list, and the one in use when that is not on it.</summary>
    IEnumerable<CaptureFrame.Backgrounds> Offered(CaptureFrame frame)
    {
        var current = frame.Background;
        return CaptureFrame.Looks.Concat(CaptureFrame.Looks.Contains(current) || current == CaptureFrame.Backgrounds.Custom ? [] : [current]);
    }

    LookTile Tile(string key) => tiles.TryGetValue(key, out var known) ? known : tiles[key] = new LookTile();

    /// <summary>Shows the frame as it is now: which tile is picked, and what each would look like.</summary>
    public void Update()
    {
        var frame = get();
        var small = thumbnail();
        var shown = new List<UIElement>();
        var preset = library.Presets.FirstOrDefault(p => p.Frame.Applying(frame) == frame);
        foreach (var look in Offered(frame))
        {
            var dressed = look == frame.Background ? frame : frame.On(look);
            var tile = Tile("look " + look).Show(look.Title(), dressed, small, frame.Background == look && preset is null);
            tile.Choose = () => set(get().On(look));
            tile.ContextFlyout = null;
            shown.Add(tile);
        }
        foreach (var saved in library.Presets)
        {
            var dressed = saved.Frame.Applying(frame);
            var tile = Tile("preset " + saved.Id).Show(saved.Name, dressed, small, preset?.Id == saved.Id);
            tile.Choose = () => set(saved.Frame.Applying(get()));
            tile.ContextFlyout = Remover("Remove Preset", () => library.RemovePreset(saved.Id));
            shown.Add(tile);
        }
        foreach (var asset in library.Assets.Where(a => !a.Logo))
        {
            var dressed = frame.On(CaptureFrame.Backgrounds.Custom, asset.Id);
            var tile = Tile("asset " + asset.Id).Show(asset.Name, dressed, small,
                frame.Background == CaptureFrame.Backgrounds.Custom && frame.Wallpaper == asset.Id && preset is null);
            tile.Choose = () => set(get().On(CaptureFrame.Backgrounds.Custom, asset.Id));
            tile.ContextFlyout = Remover("Remove Background", () => library.RemoveAsset(asset));
            shown.Add(tile);
        }
        shown.Add(more);
        if (!Children.SequenceEqual(shown))
        {
            Children.Clear();
            foreach (var tile in shown) Children.Add(tile);
        }
        // Tiles for what is gone are let go.
        var keep = shown.OfType<LookTile>().ToHashSet();
        foreach (var gone in tiles.Where(t => !keep.Contains(t.Value)).Select(t => t.Key).ToList()) tiles.Remove(gone);
    }

    static MenuFlyout Remover(string text, Action remove)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item(text, remove));
        return menu;
    }
}

/// <summary>
/// The backgrounds to pick from, each in this picture's own colours. A click applies one. Adjust
/// opens the finer choices. Call <see cref="Update"/> when the frame or the thumbnail changed.
/// </summary>
sealed class LookRow : Grid
{
    readonly LookTiles tiles;
    readonly StyleControls controls;
    readonly Border divider = new() { Width = 1, Height = 42, VerticalAlignment = VerticalAlignment.Center };

    public LookRow(Func<CaptureFrame> get, Action<CaptureFrame> set, Func<PixelImage?> thumbnail)
    {
        tiles = new LookTiles(get, set, thumbnail);
        controls = new StyleControls(get, set);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnSpacing = 10;
        HorizontalAlignment = HorizontalAlignment.Center;
        // Scrolls sideways when the tiles do not fit, with no bar.
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = new Border { Padding = new Thickness(4), Child = tiles },
        };
        SetColumn(scroll, 0);
        SetColumn(divider, 1);
        var adjust = new TileLabel("Adjust", "");
        SetColumn(adjust, 2);
        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(16)));
        presenter.Setters.Add(new Setter(Control.MinWidthProperty, 0.0));
        presenter.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 400.0));
        adjust.Flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Top,
            FlyoutPresenterStyle = presenter,
            Content = new Grid { Width = 290, Children = { controls } },
        };
        ToolTipService.SetToolTip(adjust, "Shape, padding, caption and watermark");
        Children.Add(scroll);
        Children.Add(divider);
        Children.Add(adjust);
        divider.Background = Chrome.Ink(this, 0.12);
        ActualThemeChanged += (_, _) => divider.Background = Chrome.Ink(this, 0.12);
        Loaded += (_, _) => divider.Background = Chrome.Ink(this, 0.12);
    }

    public void Update()
    {
        tiles.Update();
        controls.Update();
    }
}
