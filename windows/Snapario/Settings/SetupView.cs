using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;

namespace Snapario.Settings;

/// <summary>
/// The first window on a new PC: what Snapario does, the keys that start it, and whether it opens at
/// sign-in. Each choice applies at once. Windows asks nothing of the person that the Mac asks,
/// so there is no screen access to give: the sources it watches are switched on when this closes.
/// </summary>
static class SetupView
{
    public const double Width = 540, Height = 680;

    /// <param name="finish">True when the person asked to take a screenshot now.</param>
    public static FrameworkElement Build(Action<bool> finish)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 26, 24, 8) };
        var icon = Form.AppIcon(72);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(icon);
        var title = new TextBlock
        {
            Text = "Welcome to Snapario",
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        head.Children.Add(title);
        var about = Form.Secondary("Screenshots wait on a shelf, ready to drop anywhere.\n" +
            "It lives in the notification area by the clock. If you don’t see it, look under the ^ arrow.", 14);
        about.TextAlignment = TextAlignment.Center;
        head.Children.Add(about);
        root.Children.Add(head);

        var body = new StackPanel { Padding = new Thickness(24, 0, 24, 12) };
        var keys = new Section("Shortcuts");
        keys.Add(new ShortcutRow(ShortcutAction.Capture, "Take a screenshot").Root);
        keys.Add(new ShortcutRow(ShortcutAction.Record, "Record a video").Root);
        keys.Add(new ShortcutRow(ShortcutAction.ToggleShelf, "Show the shelf").Root);
        keys.AddNote("Click one to type other keys. Settings has the rest.");
        body.Children.Add(keys.Root);

        var startup = new Section("Startup");
        startup.Add(SettingsPages.LoginRow());
        startup.AddNote("Your Windows screenshots, copied images and downloads come onto the shelf too. " +
            "You can turn each off in Settings.");
        body.Children.Add(startup.Root);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(20, 8, 20, 20),
        };
        var done = Chrome.Quiet("Done", () => finish(false));
        var shot = Chrome.Primary("Take a Screenshot", () => finish(true));
        done.MinHeight = shot.MinHeight = 34;
        AutomationProperties.SetAutomationId(done, "setupDone");
        AutomationProperties.SetAutomationId(shot, "setupCapture");
        buttons.Children.Add(done);
        buttons.Children.Add(shot);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        ShortcutRow.Attach(root);
        return root;
    }
}
