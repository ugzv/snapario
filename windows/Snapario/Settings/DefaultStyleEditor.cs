using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;
using Windows.System;

namespace Snapario.Settings;

/// <summary>Try a default on a sample card. Only Set Default changes what new captures get.</summary>
sealed class DefaultStyleEditor : Grid
{
    readonly ShelfStore store = App.Current!.Store;
    readonly PixelImage sample = Weather();
    readonly Image preview = new() { Stretch = Stretch.Uniform, Margin = new Thickness(14) };
    readonly TextBlock help = Form.Secondary("");
    readonly LookTiles looks;
    readonly StyleControls controls;
    readonly Button save;
    CaptureFrame draft;
    int version;

    public DefaultStyleEditor(StyleLibrary.Slots slot, Action close)
    {
        var library = store.Styles;
        draft = library.DefaultFrame(slot) ?? StyleLibrary.Automatic;
        var thumbnail = sample.Scaled(0.3);
        looks = new LookTiles(() => draft, Update, () => thumbnail);
        controls = new StyleControls(() => draft, Update, isDefault: true);
        save = Chrome.Primary("Use for New Ones", () =>
        {
            library.SetDefault(draft, slot);
            if (library.Error is null) close();
            else _ = NoteViews.ReportLibrary(this, library);
        });
        var cancel = Chrome.Quiet("Cancel", close);
        cancel.MinHeight = save.MinHeight = 34;
        AutomationProperties.SetAutomationId(cancel, "cancelDefault");
        AutomationProperties.SetAutomationId(save, "setDefault");
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, save },
        };

        Padding = new Thickness(20);
        ColumnSpacing = 18;
        RowSpacing = 14;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(308) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock { Text = StyleLibrary.Title(slot), FontSize = 22, FontWeight = FontWeights.Bold };
        var header = new StackPanel { Spacing = 2, Children = { title, help } };
        SetColumnSpan(header, 2);
        Children.Add(header);
        var card = Form.Card();
        card.Child = preview;
        SetRow(card, 1);
        Children.Add(card);
        var settings = Form.Card();
        settings.Margin = new Thickness(-6, 0, -6, 0);
        settings.Child = new ScrollViewer { Content = controls, Padding = new Thickness(9, 10, 19, 10) };
        SetRow(settings, 1);
        SetColumn(settings, 1);
        Children.Add(settings);
        var tiles = Form.Card();
        tiles.HorizontalAlignment = HorizontalAlignment.Center;
        tiles.CornerRadius = new CornerRadius(19);
        tiles.Child = new ScrollViewer
        {
            // The ring round the chosen tile reaches past it, and the scroller cuts off what is outside.
            Content = new Border { Padding = new Thickness(4), Child = looks }, Padding = new Thickness(8, 4, 8, 4),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled,
        };
        SetRow(tiles, 2);
        SetColumnSpan(tiles, 2);
        Children.Add(tiles);
        SetRow(buttons, 3);
        SetColumnSpan(buttons, 2);
        Children.Add(buttons);
        KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            close();
        };
        Unloaded += (_, _) => ++version;
        Update(draft);
    }

    async void Update(CaptureFrame frame)
    {
        draft = frame;
        looks.Update();
        controls.Update();
        save.IsEnabled = false;
        var mine = ++version;
        help.Text = "How new ones will look.";
        // A slider can move many times before the last preview has finished.
        await Task.Delay(65);
        if (mine != version) return;
        var card = new ScreenBox(new Rect(0, 0, 420, 210), ScreenBox.Kinds.Surface) { CornerRadius = 18 };
        var item = new ShelfItem("", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now,
            "Weather", sample.Width, sample.Height) { Title = "Ljubljana", Frame = frame.Applying(CaptureFrame.Selection(card)) };
        var options = await store.Exports.Presentation(item);
        if (mine != version) return;
        var picture = await Task.Run(() => Annotator.Stage(item, options, longSide: 1000, example: sample)?.Image);
        if (mine != version) return;
        preview.Source = NoteViews.ToBitmap(picture);
        save.IsEnabled = picture is not null;
        if (picture is null) help.Text = "Check the canvas size and any imported images.";
        else if (frame.Background == CaptureFrame.Backgrounds.Desktop && options.Wallpaper is null)
            help.Text = "Wallpaper unavailable. Showing Auto instead.";
    }

    // The Mac's sample, drawn here so a preview never needs someone's own screenshot.
    static PixelImage Weather() => PixelImage.Draw(840, 420, canvas =>
    {
        using var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(800, 420),
            [new SKColor(29, 89, 169), new SKColor(59, 116, 200), new SKColor(108, 92, 192)], SKShaderTileMode.Clamp);
        using var backdrop = new SKPaint { Shader = sky };
        canvas.DrawPaint(backdrop);
        using var light = SKShader.CreateRadialGradient(new SKPoint(682, 172), 310,
            [new SKColor(255, 247, 215, 144), new SKColor(213, 230, 255, 0)], SKShaderTileMode.Clamp);
        backdrop.Shader = light;
        canvas.DrawPaint(backdrop);
        using var label = Fonts.Semibold(40);
        using var temperature = Fonts.System(148, SKFontStyleWeight.Light);
        using var forecast = Fonts.System(30);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText("Ljubljana", 48, 85, label, paint);
        canvas.DrawText("21°", 40, 267, temperature, paint);
        canvas.DrawText("Partly cloudy     H 24°    L 14°", 48, 360, forecast, paint);
        using var sun = SKShader.CreateLinearGradient(new SKPoint(682, 107), new SKPoint(682, 237),
            [new SKColor(255, 239, 125), new SKColor(255, 153, 44)], SKShaderTileMode.Clamp);
        paint.Shader = sun;
        canvas.DrawCircle(682, 172, 65, paint);
        using var cloud = SKShader.CreateLinearGradient(new SKPoint(600, 165), new SKPoint(625, 285),
            [SKColors.White, new SKColor(222, 237, 255)], SKShaderTileMode.Clamp);
        paint.Shader = cloud;
        canvas.DrawCircle(617, 220, 56, paint);
        canvas.DrawCircle(668, 231, 39, paint);
        canvas.DrawRoundRect(new SKRect(530, 206, 715, 285), 40, 40, paint);
    });
}
