using Microsoft.Win32;

namespace Snapario;

/// <summary>Starts Snapario when the person signs in to Windows, through the Run key of their account.</summary>
static class LoginItem
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Snapario";

    public static bool IsOn
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(Key);
            return run?.GetValue(Name) is string;
        }
        set
        {
            using var run = Registry.CurrentUser.CreateSubKey(Key);
            if (value && Environment.ProcessPath is string path) run.SetValue(Name, $"\"{path}\"");
            else run.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
