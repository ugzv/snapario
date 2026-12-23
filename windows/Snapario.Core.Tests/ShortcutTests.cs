namespace Snapario.Core.Tests;

public class ShortcutTests
{
    const Shortcut.ModifierKeys Ctrl = Shortcut.ModifierKeys.Control;
    const Shortcut.ModifierKeys Alt = Shortcut.ModifierKeys.Alt;
    const Shortcut.ModifierKeys Shift = Shortcut.ModifierKeys.Shift;
    const Shortcut.ModifierKeys Win = Shortcut.ModifierKeys.Windows;

    /// The Mac's standard key for capture is its Command and 3. Here that is Ctrl and 3 held
    /// by hand, since the standard keys are not that.
    static readonly Shortcut Ctrl3 = new('3', "3", Ctrl);
    static readonly Shortcut Standard3 = ShortcutAction.Capture.Standard();

    // Prevents: a function key or arrow showing as an unreadable private character in menus and Settings.
    [Fact]
    public void LabelsNameKeysThatTypeNothing()
    {
        Assert.Equal("Alt+F5", new Shortcut(0x74, "", (uint)Alt).Label);
        Assert.Equal("Ctrl+Space", new Shortcut(0x20, " ", (uint)Ctrl).Label);
        Assert.Equal("Ctrl+Alt+Shift+3", ShortcutAction.CaptureScreen.Standard().Label);
    }

    // Prevents: repeat or a stray bit making a shortcut that never matches again.
    [Fact]
    public void KeyPressKeepsOnlyTheFourModifiers()
    {
        const uint noRepeatAndOthers = 0x4000 | 1u << 16 | 1u << 23;
        var pressed = new Shortcut('3', "3", (uint)(Ctrl | Shift) | noRepeatAndOthers);
        Assert.Equal(Ctrl | Shift, pressed.Modifiers);
        Assert.Equal(Standard3, pressed);
    }

    // Prevents: a plain letter taken system-wide, so that typing it anywhere starts a capture.
    [Fact]
    public void OnlyModifiedKeysAndFunctionKeysWorkEverywhere()
    {
        Assert.True(Standard3.WorksEverywhere);
        Assert.False(new Shortcut('A', "a", 0u).WorksEverywhere);
        Assert.False(new Shortcut('A', "a", (uint)Shift).WorksEverywhere);
        Assert.True(new Shortcut(0x74, "", 0u).WorksEverywhere);
        Assert.True(new Shortcut('A', "a", (uint)Win).WorksEverywhere);
    }

    [Theory]
    [InlineData(Shortcut.ModifierKeys.None, "Print Screen")]
    [InlineData(Ctrl, "Ctrl+Print Screen")]
    [InlineData(Shift, "Shift+Print Screen")]
    [InlineData(Ctrl | Shift, "Ctrl+Shift+Print Screen")]
    public void PrintScreenCanBeAssigned(Shortcut.ModifierKeys modifiers, string label)
    {
        var shortcut = new Shortcut(0x2C, "", modifiers);
        Assert.True(shortcut.WorksEverywhere);
        Assert.Equal(label, shortcut.Label);
        Assert.DoesNotContain(shortcut, ShortcutExtensions.SystemScreenshots);
    }

    // Prevents: a chosen Print Screen that never arrives, because Windows gives it to the Snipping
    // Tool without having saved that anywhere.
    [Theory]
    [InlineData(null, 26100, true)]
    [InlineData(null, 19045, false)]
    [InlineData(1, 19045, true)]
    [InlineData(0, 26100, false)]
    public void KnowsWhenPrintScreenOpensTheSnippingTool(int? setting, int windowsBuild, bool opens) =>
        Assert.Equal(opens, Shortcut.PrintScreenOpensSnippingTool(setting, windowsBuild));

    [Fact]
    public void ControlAndADigitSwitchTabs()
    {
        Assert.True(Ctrl3.SwitchesTabs);
        Assert.False(Standard3.SwitchesTabs);
        Assert.False(ShortcutAction.CaptureAgain.Standard().SwitchesTabs);
        Assert.False(new Shortcut('0', "0", (uint)Ctrl).SwitchesTabs);
    }

    // Prevents: a chosen shortcut, or one turned off, coming back as the standard keys after a restart.
    [Fact]
    public void SavedChoicesRoundTrip()
    {
        var f5 = new Shortcut(0x74, "", 0u);
        var saved = ShortcutAction.Capture.Saving(f5, new Dictionary<string, string>());
        saved = ShortcutAction.Record.Saving(null, saved);
        Assert.Equal(f5, ShortcutAction.Capture.ShortcutIn(saved));
        Assert.Equal("F5", ShortcutAction.Capture.ShortcutIn(saved)?.Label);
        Assert.Null(ShortcutAction.Record.ShortcutIn(saved));
        Assert.Equal(ShortcutAction.ToggleShelf.Standard(), ShortcutAction.ToggleShelf.ShortcutIn(saved));
        // Going back to the standard keys leaves no entry, so the standard can change later.
        Assert.False(ShortcutAction.Capture.Saving(Standard3, saved).ContainsKey("capture"));
    }

    // Prevents: an entry that cannot be read leaving the action with no shortcut at all.
    [Fact]
    public void UnreadableEntryFallsBackToStandard()
    {
        Assert.Equal(Standard3, ShortcutAction.Capture.ShortcutIn(new Dictionary<string, string> { ["capture"] = "{broken" }));
        // An entry with a part missing is no better than a broken one.
        Assert.Equal(Standard3, ShortcutAction.Capture.ShortcutIn(new Dictionary<string, string> { ["capture"] = """{"keyCode":116}""" }));
    }

    // Prevents: two actions registered on the same keys, so one of them never runs.
    [Fact]
    public void FindsTheOtherActionUsingTheKeys()
    {
        var none = new Dictionary<string, string>();
        Assert.Equal(ShortcutAction.Capture, ShortcutAction.Record.Other(Standard3, none));
        Assert.Null(ShortcutAction.Capture.Other(Standard3, none));
        var freed = ShortcutAction.Capture.Saving(null, none);
        Assert.Null(ShortcutAction.Record.Other(Standard3, freed));
    }

    // Prevents: a standard shortcut that Windows keeps for itself, so that it never reaches the app.
    [Fact]
    public void NoStandardShortcutIsOneOfWindowsOwnScreenshotKeys()
    {
        foreach (var action in Enum.GetValues<ShortcutAction>())
            Assert.DoesNotContain(action.Standard(), ShortcutExtensions.SystemScreenshots);
        Assert.Contains(new Shortcut(0x53, "", Win | Shift), ShortcutExtensions.SystemScreenshots);
        Assert.Contains(new Shortcut(0x2C, "", Alt), ShortcutExtensions.SystemScreenshots);
    }

    // Prevents: the standard keys clashing, so that one action is never reached.
    [Fact]
    public void EveryStandardShortcutIsOnItsOwn()
    {
        var all = Enum.GetValues<ShortcutAction>().Select(a => a.Standard()).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, shortcut => Assert.True(shortcut.WorksEverywhere && !shortcut.SwitchesTabs));
    }
}
