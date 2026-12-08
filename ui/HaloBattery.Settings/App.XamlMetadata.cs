using Microsoft.UI.Xaml.Markup;

namespace HaloBattery.Settings;

// For an EXE the XAML compiler emits this interface on App itself. For a
// library it instead exports a standalone provider. Application.LoadComponent
// still asks Application.Current for that interface, including when App.xaml
// contains only the unchanged XamlControlsResources dictionary. Its types and
// all runtime-loaded templates are built-in WinUI controls, so forward to the
// pinned controls provider. Referencing our own Pass2-generated provider from
// a user partial would create a dependency cycle in Pass1's local assembly.
// No metadata or styles are duplicated here.
public partial class App : IXamlMetadataProvider
{
    private Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider? metadataProvider;
    private IXamlMetadataProvider MetadataProvider => metadataProvider ??= new Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider();

    public IXamlType GetXamlType(Type type) => MetadataProvider.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => MetadataProvider.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => MetadataProvider.GetXmlnsDefinitions();
}
