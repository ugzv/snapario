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
        var work = Task.Run(() => Address(window, includeTitle));
        if (await Task.WhenAny(work, Task.Delay(Wait)) == work) return await work;
        Trail.Note("[browser] Timed out waiting for the browser");
        return null;
    }

    static string? Text(IUIAutomationElement element, int property)
    {
        try { return element.GetCurrentPropertyValue(property) as string; }
        catch (COMException) { return null; }
    }

    static (Uri Url, string? Title)? Address(IntPtr window, bool includeTitle)
    {
        object? automation = null, root = null;
        try
        {
            automation = new CUIAutomation();
            var ui = (IUIAutomation)automation;
            var top = ui.ElementFromHandle(window);
            root = top;
            if (top is null) return null;
            // A document can report the actual URL even when the address bar is hidden or
            // showing a search. Never read an arbitrary page field named "address".
            var visiblePage = ui.CreateAndCondition(
                ui.CreatePropertyCondition(ControlTypeProperty, DocumentControl),
                ui.CreatePropertyCondition(OffscreenProperty, false));
            var document = top.FindFirst(Descendants, visiblePage);
            var title = includeTitle && document is not null ? Text(document, NameProperty) : null;
            if (document is not null)
            {
                foreach (var property in new[] { ValueProperty, LegacyValueProperty })
                {
                    var value = Text(document, property);
                    if (value?.Contains("://") == true && Browser.Address(value) is Uri page)
                        return (page, title);
                }
            }

            var address = ui.CreateOrCondition(
                ui.CreatePropertyCondition(ClassNameProperty, "OmniboxViewViews"),
                ui.CreatePropertyCondition(AutomationIdProperty, "urlbar-input"));
            if (top.FindFirst(Descendants, address) is not { } field) return null;
            var shown = Text(field, ValueProperty) ?? Text(field, LegacyValueProperty);
            if (string.IsNullOrEmpty(shown) && field.GetCurrentPattern(ValuePattern) is IUIAutomationValuePattern pattern)
                shown = pattern.get_CurrentValue();
            return Browser.Address(shown) is Uri url ? (url, title) : null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException)
        {
            Trail.Note($"[browser] Could not read the page ({e.HResult:X8})");
            return null;
        }
        finally
        {
            if (root is not null) Marshal.ReleaseComObject(root);
            if (automation is not null) Marshal.ReleaseComObject(automation);
        }
    }

    const int ClassNameProperty = 30012, AutomationIdProperty = 30011, ControlTypeProperty = 30003, NameProperty = 30005;
    const int ValueProperty = 30045, LegacyValueProperty = 30093, OffscreenProperty = 30022;
    const int DocumentControl = 50030, ValuePattern = 10002, Descendants = 4;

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
        void CreatePropertyConditionEx();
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
        [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValue(int property);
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
