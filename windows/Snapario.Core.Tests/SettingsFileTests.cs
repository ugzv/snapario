namespace Snapario.Core.Tests;

public class SettingsFileTests
{
    // A file that could not be read counted as no choices, so Never became Smart and used captures were deleted.
    [Theory]
    [InlineData(null, 0)]
    [InlineData("{\"shelfKeepDays\":30}", 30)]
    [InlineData("{\"shelfKeepDays\":", -1)]
    [InlineData("", -1)]
    [InlineData("[]", -1)]
    public void ChoicesThatCannotBeReadNeverStartACleanup(string? text, int keepDays)
    {
        var folder = Directory.CreateTempSubdirectory("settings-").FullName;
        try
        {
            var file = Path.Combine(folder, "settings.json");
            if (text is not null) File.WriteAllText(file, text);
            var settings = new SettingsFile(folder);
            Assert.Equal(keepDays, (int?)settings.Values[SettingKeys.KeepDays] ?? 0);
            Assert.Equal(keepDays == -1, settings.Notice is not null);

            // Still so after the next start, with what could not be read kept beside it.
            settings.Values["other"] = true;
            settings.Save();
            var again = new SettingsFile(folder);
            Assert.Equal(keepDays, (int?)again.Values[SettingKeys.KeepDays] ?? 0);
            Assert.Null(again.Notice);
            var aside = Directory.GetFiles(folder, "settings (unreadable *");
            Assert.Equal(keepDays == -1 ? [text!] : [], aside.Select(File.ReadAllText));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
