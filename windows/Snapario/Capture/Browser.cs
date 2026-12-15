using System.Runtime.InteropServices;
using Snapario.Core;

namespace Snapario.Capture;

/// <summary>
/// The page a browser shows, read from its address bar through UI Automation: Chrome, Edge,
/// Brave, Opera, Vivaldi, Arc and Firefox. Windows has no scripting like the Mac's, but every
/// browser tells its address to the tools that help people who cannot see the screen.
/// </summary>
static class BrowserPage
{
    /// <summary>How long a browser has to answer before the page is left unknown.</summary>
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(1.5);

    /// <summary>True for an app whose pages <see cref="Page"/> can ask about.</summary>
    public static bool IsOne(string? appId) => Snapario.Core.Browser.IsOne(appId);

    /// <summary>
    /// The address, and when asked the title, of the page in a browser window. Only the front
    /// window of a browser is worth asking about. Null when the browser does not say.
    /// </summary>
    public static async Task<(Uri Url, string? Title)?> Page(IntPtr window, string? appId, bool includeTitle)
    {
        if (window == IntPtr.Zero || !IsOne(appId)) return null;
        // Off the UI thread: a browser that is busy can keep UI Automation waiting.
        var work = Task.Run(() => Address(window));
        if (await Task.WhenAny(work, Task.Delay(Wait)) != work) return null;
        if (await work is not Uri url) return null;
        // The window's title is the tab's, which the caller already has.
        _ = includeTitle;
        return (url, null);
    }

    /// <summary>What the address bar says, made into an address. Null when it holds no web page.</summary>
    internal static Uri? Parse(string? text)
    {
        text = text?.Trim();
        // Words typed into the bar are a search that has not been made yet.
        if (string.IsNullOrEmpty(text) || text.Any(char.IsWhiteSpace)) return null;
        // Browsers hide the "https://", and show a page of a dev server the same way. A server on this PC,
        // on a numbered address or on a port of its own is one that has no certificate.
        var shown = text.Contains("://") ? text : "https://" + text;
        if (!Uri.TryCreate(shown, UriKind.Absolute, out var url)) return null;
        if (!text.Contains("://") && (Project.IsLocal(url.HostName()) || System.Net.IPAddress.TryParse(url.HostName(), out _) || !url.IsDefaultPort)
            && Uri.TryCreate("http://" + text, UriKind.Absolute, out var plain)) url = plain;
        return url.Scheme is "http" or "https" && url.SiteName() is not null ? url : null;
    }

    static Uri? Address(IntPtr window)
    {
        object? automation = null, root = null;
        try
        {
            automation = new CUIAutomation();
            var ui = (IUIAutomation)automation;
            var top = ui.ElementFromHandle(window);
            root = top;
            if (top is null) return null;
            // Chromium browsers name their address bar's class, and Firefox its id.
            var named = ui.CreateOrCondition(
                ui.CreatePropertyCondition(ClassNameProperty, "OmniboxViewViews"),
                ui.CreatePropertyCondition(AutomationIdProperty, "urlbar-input"));
            // Any other browser: a text field called "Address…".
            var called = ui.CreateAndCondition(
                ui.CreatePropertyCondition(ControlTypeProperty, EditControl),
                ui.CreatePropertyConditionEx(NameProperty, "address", IgnoreCase | MatchSubstring));
            foreach (var condition in new[] { named, called })
            {
                if (top.FindFirst(Descendants, condition) is not { } field) continue;
                if (field.GetCurrentPattern(ValuePattern) is not IUIAutomationValuePattern value) continue;
                if (Parse(value.get_CurrentValue()) is { } url) return url;
            }
            return null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (root is not null) Marshal.FinalReleaseComObject(root);
            if (automation is not null) Marshal.FinalReleaseComObject(automation);
        }
    }

    const int ClassNameProperty = 30012, AutomationIdProperty = 30011, ControlTypeProperty = 30003, NameProperty = 30005;
    const int EditControl = 50004, ValuePattern = 10002, Descendants = 4, IgnoreCase = 1, MatchSubstring = 2;

    // The few parts of UI Automation that are used. Each method stands at its place in the real
    // interface, which is what a call goes by, so the ones in between are named and never called.

    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    class CUIAutomation { }

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUIAutomationCondition { }

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        [return: MarshalAs(UnmanagedType.Interface)] IUIAutomationElement ElementFromHandle(IntPtr window);
        void ElementFromPoint();
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        void get_ControlViewWalker();
        void get_ContentViewWalker();
        void get_RawViewWalker();
        void get_RawViewCondition();
        void get_ControlViewCondition();
        void get_ContentViewCondition();
        void CreateCacheRequest();
        void CreateTrueCondition();
        void CreateFalseCondition();
        [return: MarshalAs(UnmanagedType.Interface)]
        IUIAutomationCondition CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
        [return: MarshalAs(UnmanagedType.Interface)]
        IUIAutomationCondition CreatePropertyConditionEx(int property, [MarshalAs(UnmanagedType.Struct)] object value, int flags);
        [return: MarshalAs(UnmanagedType.Interface)]
        IUIAutomationCondition CreateAndCondition(IUIAutomationCondition one, IUIAutomationCondition other);
        void CreateAndConditionFromArray();
        void CreateAndConditionFromNativeArray();
        [return: MarshalAs(UnmanagedType.Interface)]
        IUIAutomationCondition CreateOrCondition(IUIAutomationCondition one, IUIAutomationCondition other);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        [return: MarshalAs(UnmanagedType.Interface)] IUIAutomationElement FindFirst(int scope, IUIAutomationCondition condition);
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        void GetCurrentPropertyValue();
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        void GetCurrentPatternAs();
        void GetCachedPatternAs();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetCurrentPattern(int pattern);
    }

    [ComImport, Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUIAutomationValuePattern
    {
        void SetValue([MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)] string get_CurrentValue();
    }
}
