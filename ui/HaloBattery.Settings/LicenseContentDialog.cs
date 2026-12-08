using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HaloBattery.Settings;

// Resolve only this ContentDialog's own template name scope. Descendant button
// and scrollbar templates also contain LayoutRoot and must never be selected.
internal sealed partial class LicenseContentDialog : ContentDialog
{
    internal DependencyObject? TemplatePart(string name) => GetTemplateChild(name);
}
