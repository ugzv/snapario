using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Snapario.Platform;
using Windows.System;

namespace Snapario.Shelf;

/// <summary>
/// A small window that asks for one line of text, and optionally one yes or no. It takes the
/// keyboard, which the shelf itself never does.
/// </summary>
static class AskWindow
{
    static Window? open;

    /// <summary>Asks for a name. <paramref name="done"/> is called with it, and the check box, when Create is chosen.</summary>
    public static void Show(string title, string placeholder, string create, string? option, Action<string, bool> done)
    {
        open?.Close();
        var field = new TextBox { PlaceholderText = placeholder, MinWidth = 250 };
        var always = option is null ? null : new CheckBox { Content = option, Margin = new Thickness(0, 10, 0, 0) };
        var window = new Window { Title = title };
        open = window;
        void Finish(bool accepted)
        {
            var text = field.Text;
            var checkedOn = always?.IsChecked == true;
            window.Close();
            if (accepted) done(text, checkedOn);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(Chrome.Quiet("Cancel", () => Finish(false)));
        buttons.Children.Add(Chrome.Primary(create, () => Finish(true)));
        var form = new StackPanel { Padding = new Thickness(20) };
        form.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        form.Children.Add(field);
        if (always is not null) form.Children.Add(always);
        form.Children.Add(buttons);
        form.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == VirtualKey.Escape) { Finish(false); e.Handled = true; }
        };
        window.Content = new Grid { Children = { form, Fluent.Outline(Ui.Dark) } };
        window.SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        window.MakeFloating(onTop: true);
        window.Round(Fluent.Corner);
        window.Closed += (_, _) => { if (open == window) open = null; };
        var screen = Screen.UnderPointer() ?? Screen.All()[0];
        var scale = screen.Scale;
        var size = new Core.Size(330 * scale, (option is null ? 170 : 205) * scale);
        window.Place(new Core.Rect(screen.WorkArea.MidX - size.Width / 2, screen.WorkArea.MidY - size.Height / 2, size.Width, size.Height));
        window.HideUntilDrawn();
        window.Activate();
        field.Focus(FocusState.Programmatic);
    }
}
