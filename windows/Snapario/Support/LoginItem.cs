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

    /// <summary>
    /// True when it is switched off in Windows' own list of startup apps, which wins over the Run
    /// key. Task Manager and Settings write it: an odd first byte is off.
    /// </summary>
    public static bool IsBlocked
    {
        get
        {
            using var approved = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            return IsOn && approved?.GetValue(Name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
        }
    }
}
