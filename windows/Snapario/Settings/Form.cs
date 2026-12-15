using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Snapario.Settings;

/// <summary>
/// The pieces a settings page is made of, built from plain controls: a section is a card of rows
/// under a small heading, and a row is a title, an optional line of help, and one control. They
/// look like the settings pages of Windows 11, and take their colours from the theme.
/// </summary>
static class Form
{
    const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";

    /// <summary>An element with theme colours, which only XAML can name: a ThemeResource follows light and dark.</summary>
    static T Load<T>(string element, string attributes) where T : class =>
        (T)XamlReader.Load($"<{element} {Ns} {attributes}/>");

    /// <summary>Help text and values: the theme's quieter text colour.</summary>
    public static TextBlock Secondary(string text, double size = 12)
    {
        var block = Load<TextBlock>("TextBlock", "Foreground=\"{ThemeResource TextFillColorSecondaryBrush}\" TextWrapping=\"Wrap\"");
        block.Text = text;
        block.FontSize = size;
        return block;
    }

    /// <summary>The rounded panel a section's rows sit in.</summary>
    public static Border Card() => Load<Border>("Border",
        "Background=\"{ThemeResource CardBackgroundFillColorDefaultBrush}\" BorderBrush=\"{ThemeResource CardStrokeColorDefaultBrush}\" " +
        "BorderThickness=\"1\" CornerRadius=\"8\"");

    public static Border Divider() => Load<Border>("Border", "Height=\"1\" Background=\"{ThemeResource DividerStrokeColorDefaultBrush}\"");

    /// <summary>The app's own icon, for the welcome and the sidebar.</summary>
    public static Image AppIcon(double size)
    {
        var image = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Snapario.ico");
        if (File.Exists(path)) image.Source = new BitmapImage(new Uri(path)) { DecodePixelWidth = (int)(size * 2) };
        AutomationProperties.SetAccessibilityView(image, AccessibilityView.Raw);
        return image;
    }

    /// <summary>Runs <paramref name="on"/> while the element is on screen, and <paramref name="off"/> once it leaves.</summary>
    public static void WhileShown(FrameworkElement element, Action on, Action off)
    {
        element.Loaded += (_, _) => on();
        element.Unloaded += (_, _) => off();
    }

    // Rows

    public static RowView Switch(string title, string? help, bool on, Action<bool> changed)
    {
        var toggle = new ToggleSwitch { IsOn = on, OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, 0, -6, 0) };
        AutomationProperties.SetName(toggle, title);
        var row = new RowView(title, help, toggle) { Toggle = toggle };
        toggle.Toggled += (_, _) =>
        {
            if (!row.Quiet) changed(toggle.IsOn);
        };
        return row;
    }

    /// <summary>A switch for one of the on-by-default settings.</summary>
    public static RowView SettingSwitch(string name, string title, string? help, Action<bool>? also = null) =>
        Switch(title, help, Setting.On(name), on =>
        {
            Setting.Set(name, on);
            also?.Invoke(on);
        });

    /// <summary>A menu of choices. A value that is not among them shows the first.</summary>
    public static RowView Choice<T>(string title, string? help, IReadOnlyList<(string Label, T Value)> options, T current, Action<T> changed)
    {
        var box = new ComboBox { MinWidth = 190 };
        var at = 0;
        for (var index = 0; index < options.Count; index++)
        {
            box.Items.Add(options[index].Label);
            if (EqualityComparer<T>.Default.Equals(options[index].Value, current)) at = index;
        }
        box.SelectedIndex = at;
        AutomationProperties.SetName(box, title);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex < options.Count) changed(options[box.SelectedIndex].Value);
        };
        return new RowView(title, help, box);
    }

    public static Button Push(string label, Action click)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Asks before something that cannot be taken back, and runs <paramref name="run"/> on a yes.</summary>
    public static async void Confirm(FrameworkElement owner, string title, string message, string action, Action run)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = owner.XamlRoot,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) run();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Another dialog is already open: this one is not asked.
        }
    }

    /// <summary>How long ago, in the words the Mac's relative dates use.</summary>
    public static string Ago(DateTimeOffset when)
    {
        var span = DateTimeOffset.Now - when;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalHours < 1) return Plural((int)span.TotalMinutes, "minute") + " ago";
        if (span.TotalDays < 1) return Plural((int)span.TotalHours, "hour") + " ago";
        return Plural((int)span.TotalDays, "day") + " ago";
    }

    static string Plural(int count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";

    /// <summary>A length of time as the Mac writes it: "30 seconds", "1 minute".</summary>
    public static string Duration(int seconds) => seconds < 60 || seconds % 60 != 0 ? Plural(seconds, "second") : Plural(seconds / 60, "minute");
}

/// <summary>One row of a card: what it is for, a line of help, and its control on the right.</summary>
sealed class RowView
{
    public Grid Root { get; }
    public ToggleSwitch? Toggle { get; init; }
    /// <summary>True while the row changes its own switch, so that this is not taken for a choice.</summary>
    public bool Quiet { get; private set; }
    readonly TextBlock help;

    /// <param name="glyph">A Segoe Fluent icon to the left, in the brand colour unless <paramref name="plain"/>.</param>
    public RowView(string title, string? text, FrameworkElement? trailing = null, string? glyph = null, bool plain = false)
    {
        Root = new Grid { Padding = new Thickness(16, 10, 16, 10), MinHeight = 52, ColumnSpacing = 16 };
        Root.ColumnDefinitions.Add(new ColumnDefinition());
        Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new Grid { VerticalAlignment = VerticalAlignment.Center };
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.ColumnDefinitions.Add(new ColumnDefinition());
        if (glyph is not null)
        {
            left.ColumnSpacing = 14;
            var icon = new FontIcon { Glyph = glyph, FontSize = 18, Width = 24 };
            if (!plain) icon.Foreground = Brand.OrangeBrush();
            AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
            left.Children.Add(icon);
        }
        else
        {
            left.ColumnDefinitions[0].Width = new GridLength(0);
        }
        var stack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        help = Form.Secondary("");
        stack.Children.Add(help);
        Grid.SetColumn(stack, 1);
        left.Children.Add(stack);
        Root.Children.Add(left);
        SetHelp(text);

        if (trailing is not null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(trailing, 1);
            Root.Children.Add(trailing);
        }
    }

    public void SetHelp(string? text)
    {
        help.Text = text ?? "";
        help.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Moves the switch without calling for a change.</summary>
    public void SetOn(bool on)
    {
        if (Toggle is null) return;
        Quiet = true;
        Toggle.IsOn = on;
        Quiet = false;
    }

    public static implicit operator UIElement(RowView row) => row.Root;
}

/// <summary>A small heading, a card of rows, and a note under it.</summary>
sealed class Section
{
    readonly StackPanel root = new() { Spacing = 6, Margin = new Thickness(0, 10, 0, 0) };
    readonly StackPanel rows = new();

    public Section(string? header = null, string? footer = null)
    {
        if (header is not null)
        {
            var heading = new TextBlock { Text = header, FontWeight = FontWeights.SemiBold, Margin = new Thickness(1, 4, 0, 2) };
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            root.Children.Add(heading);
        }
        var card = Form.Card();
        card.Child = rows;
        root.Children.Add(card);
        if (footer is not null) AddNote(footer);
    }

    public FrameworkElement Root => root;

    /// <summary>Adds a row, below a thin line when it is not the first. The returned element hides row and line together.</summary>
    public FrameworkElement Add(UIElement row)
    {
        var entry = new StackPanel();
        if (rows.Children.Count > 0) entry.Children.Add(Form.Divider());
        entry.Children.Add(row);
        rows.Children.Add(entry);
        return entry;
    }

    public void Clear() => rows.Children.Clear();

    public bool IsEmpty => rows.Children.Count == 0;

    /// <summary>A line of explanation under the card.</summary>
    public TextBlock AddNote(string text)
    {
        var note = Form.Secondary(text);
        note.Margin = new Thickness(1, 0, 0, 0);
        root.Children.Add(note);
        return note;
    }

    /// <summary>Anything else under the card, such as a button.</summary>
    public void AddBelow(UIElement element) => root.Children.Add(element);

}

/// <summary>A page: its title, and below it a scrolling column of sections.</summary>
sealed class PageView
{
    public Grid Root { get; } = new();
    readonly StackPanel body = new() { MaxWidth = 800, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(36, 0, 24, 32) };

    public PageView(string title)
    {
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition());
        var heading = new TextBlock
        {
            Text = title,
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(36, 14, 36, 4),
        };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        Root.Children.Add(heading);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        Root.Children.Add(scroll);
    }

    public PageView Add(UIElement element)
    {
        body.Children.Add(element);
        return this;
    }

    public static implicit operator UIElement(PageView page) => page.Root;
}
