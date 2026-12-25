using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Snapario.Shelf;

namespace Snapario.Settings;

/// <summary>
/// The first window on a new PC: what Snapario does, the keys that start it, and whether it opens at
/// sign-in. Each choice applies at once. Windows asks nothing of the person that the Mac asks,
/// so there is no screen access to give: the sources it watches are switched on when this closes.
/// </summary>
static class SetupView
{
    public const double Width = 560, Height = 650;

    /// <param name="finish">True when the person asked to take a screenshot now.</param>
    public static FrameworkElement Build(Action<bool> finish)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // The welcome scrolls with the form on short displays. The two ways to finish stay in reach.
        var body = new StackPanel { Padding = new Thickness(28, 8, 28, 12) };
        body.Children.Add(Welcome());
        var keys = new Section();
        keys.Add(new ShortcutRow(ShortcutAction.Capture, "Take a screenshot").Root);
        keys.Add(new ShortcutRow(ShortcutAction.Record, "Record a video").Root);
        var note = keys.AddNote("");
        void Say() => note.Text = new[] { ShortcutAction.Capture, ShortcutAction.Record }.Any(a => HotKeys.Shared.ShortcutFor(a)?.SwitchesTabs == true)
            ? "These keys won’t switch browser tabs any more. Click them to choose others." : "Click keys to change them.";
        Say();
        Form.WhileShown(keys.Root, () => HotKeys.Shared.Changed += Say, () => HotKeys.Shared.Changed -= Say);
        body.Children.Add(keys.Root);

        var startup = new Section();
        startup.Add(SettingsPages.AutoScrollRow());
        SettingsPages.AddLogin(startup);
        startup.AddNote("New screenshots, downloads and images you copy join the shelf. Choose what does in Settings\u00A0→\u00A0Shelf.");
        startup.AddNote("Snapario counts the PCs it runs on, without an ID. You can turn that off in Settings\u00A0→\u00A0Privacy.");
        body.Children.Add(startup.Root);
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(28, 10, 28, 22),
        };
        var done = Chrome.Quiet("Done", () => finish(false));
        var shot = Chrome.Primary("Take a Screenshot", () => finish(true));
        done.MinWidth = 96;
        AutomationProperties.SetAutomationId(done, "setupDone");
        AutomationProperties.SetAutomationId(shot, "setupCapture");
        buttons.Children.Add(done);
        buttons.Children.Add(shot);
        Grid.SetRow(buttons, 1);
        root.Children.Add(buttons);

        ShortcutRow.Attach(root);
        return root;
    }

    static StackPanel Welcome()
    {
        var head = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6) };
        var icon = Brand.AppIcon(72);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(icon);
        var title = new TextBlock
        {
            Text = "Welcome to Snapario",
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        head.Children.Add(title);
        // Windows 11 puts a new tray icon out of sight under ^, so say where to look.
        var about = Form.Secondary("Your screenshots wait on a shelf, ready to drop anywhere.\n" +
            "Snapario lives by the clock. Not there? Click ^ and drag its icon out.", 14);
        about.TextAlignment = TextAlignment.Center;
        head.Children.Add(about);
        return head;
    }

}
