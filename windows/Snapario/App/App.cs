using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace Snapario;

/// <summary>
/// The app lives in the notification area, as the Mac app lives in the menu bar. It has no
/// main window: the shelf, the editor and the settings open when asked for.
///
/// It is written without XAML, so it compiles on a Mac too. Without XAML nothing generates the
/// type lookup WinUI needs for its own controls, so the app hands it over itself.
/// </summary>
public partial class App : Application, IXamlMetadataProvider
{
    public static new App? Current { get; private set; }

    readonly XamlControlsXamlMetaDataProvider controls = new();
    Tray? tray;

    public App()
    {
        Current = this;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        tray = new Tray(this);
    }

    public void ShowShelf()
    {
        // The shelf comes in a later step of the port.
    }

    public void ShowSettings()
    {
        // The settings come in a later step of the port.
    }

    public void Quit()
    {
        tray?.Dispose();
        Exit();
    }

    public IXamlType GetXamlType(Type type) => controls.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => controls.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => controls.GetXmlnsDefinitions();
}
