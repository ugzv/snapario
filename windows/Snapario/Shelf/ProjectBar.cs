using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// One button for each project on the shelf, the latest first. Choosing one shows only what is
/// from it; choosing it again shows everything. The one a capture just joined lights up, and its
/// count goes up as it is watched.
/// </summary>
sealed class ProjectBar : Grid
{
    readonly StackPanel chips = new() { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(ShelfLayout.Inset, 0, ShelfLayout.Inset, 0) };
    readonly ScrollViewer scroll;
    string key = "";
    string? joined;
    Dictionary<string, int> counts = [];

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
    /// <param name="joined">The project a capture just joined.</param>
    public void Update(IReadOnlyList<(string Name, int Count)> projects, string? chosen, bool narrow, string? joined)
    {
        Draw(projects, chosen, narrow);
        if (joined == this.joined) return;
        this.joined = joined;
        foreach (var view in chips.Children.OfType<Grid>()) Light(view, Equals(view.Tag, joined));
    }

    void Draw(IReadOnlyList<(string Name, int Count)> projects, string? chosen, bool narrow)
    {
        var next = $"{chosen}|{narrow}|" + string.Join("|", projects.Select(p => $"{p.Name}:{p.Count}"));
        if (next == key) return;
        key = next;
        joined = null;
        chips.Children.Clear();
        foreach (var (name, count) in projects) chips.Children.Add(Chip(name, count, chosen == name, narrow));
        if (chosen is not null && chips.Children.OfType<FrameworkElement>().FirstOrDefault(c => Equals(c.Tag, chosen)) is { } picked)
            picked.StartBringIntoView();
        counts = projects.ToDictionary(p => p.Name, p => p.Count);
    }

    /// <summary>A ring and a glow of orange, and a little hop, or all of that gone again.</summary>
    static void Light(Grid chip, bool on)
    {
        var glow = chip.Children[0];
        if (glow.Opacity == (on ? 1 : 0)) return;
        glow.OpacityTransition = Ui.HoverFade;
        glow.Opacity = on ? 1 : 0;
        // It has no place yet when it was made just now.
        if (on) App.Current!.Queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => chip.StartBringIntoView());
        if (Capture.Calm.On) return;
        ItemCell.Spring(ElementCompositionPreview.GetElementVisual(chip), on ? 1.06f : 1, 350, 0.4f);
    }

    /// <summary>The new count comes up into its place, so it is seen to go up.</summary>
    static void Tick(TextBlock count) => Animator.Run(0.3, t =>
    {
        var u = Ease.Out(t);
        count.Translation = new((float)0, (float)(7 * (1 - u)), 0);
        count.Opacity = 0.55 * u;
    });

    Grid Chip(string name, int count, bool on, bool narrow)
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
            row.Children.Add(Ui.Icon(Glyph.Close, 12));
        }
        else if (!narrow)
        {
            var number = new TextBlock { Text = count.ToString(), Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(number);
            if (counts.TryGetValue(name, out var before) && count > before) Tick(number);
        }
        var chip = Chrome.Pill(row, () => Chose(on ? null : name), lit: () => on);
        ToolTipService.SetToolTip(chip, on ? "Show all projects" : $"Show only {name}");
        AutomationProperties.SetAutomationId(chip, $"project {name}");
        AutomationProperties.SetName(chip, name);
        var glow = new Border
        {
            CornerRadius = new CornerRadius(Chrome.PillHeight / 2), Background = Brand.OrangeBrush(0.22),
            BorderBrush = Brand.OrangeBrush(0.9), BorderThickness = new Thickness(1.5), Opacity = 0, IsHitTestVisible = false,
        };
        var view = new Grid { Tag = name, Height = Chrome.PillHeight, Children = { glow, chip } };
        view.SizeChanged += (_, e) =>
            ElementCompositionPreview.GetElementVisual(view).CenterPoint = new((float)e.NewSize.Width / 2, (float)e.NewSize.Height / 2, 0);
        return view;
    }
}
