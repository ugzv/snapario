using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Snapario.Shelf;

/// <summary>
/// One button for each project on the shelf, the latest first. Choosing one shows only what is
/// from it; choosing it again shows everything.
/// </summary>
sealed class ProjectBar : Grid
{
    readonly StackPanel chips = new() { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(ShelfLayout.Inset, 0, ShelfLayout.Inset, 0) };
    readonly ScrollViewer scroll;
    string key = "";

    /// <summary>Called with the project chosen, or null when it is chosen again.</summary>
    public Action<string?> Chose { get; set; } = _ => { };

    public ProjectBar()
    {
        Height = 24;
        Margin = new Thickness(0, 0, 0, 6);
        scroll = new ScrollViewer
        {
            Content = chips,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Children.Add(scroll);
    }

    /// <param name="narrow">A narrow shelf has room for the names and not the counts.</param>
    public void Update(IReadOnlyList<(string Name, int Count)> projects, string? chosen, bool narrow)
    {
        var next = $"{chosen}|{narrow}|" + string.Join("|", projects.Select(p => $"{p.Name}:{p.Count}"));
        if (next == key) return;
        key = next;
        chips.Children.Clear();
        foreach (var (name, count) in projects) chips.Children.Add(Chip(name, count, chosen == name, narrow));
        if (chosen is not null && chips.Children.OfType<FrameworkElement>().FirstOrDefault(c => Equals(c.Tag, chosen)) is { } picked)
            picked.StartBringIntoView();
    }

    Button Chip(string name, int count, bool on, bool narrow)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var label = new TextBlock
        {
            Text = name, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(label);
        if (on)
        {
            // Says that choosing it again lets everything back.
            row.Children.Add(Ui.Inheriting(ShelfGlyphs.Close, 8));
        }
        else if (!narrow)
        {
            row.Children.Add(new TextBlock { Text = count.ToString(), Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center });
        }
        var chip = Chrome.Pill(row, () => Chose(on ? null : name), lit: () => on);
        chip.Tag = name;
        ToolTipService.SetToolTip(chip, on ? "Show all projects" : $"Show only {name}");
        AutomationProperties.SetAutomationId(chip, $"project {name}");
        AutomationProperties.SetName(chip, name);
        return chip;
    }
}
