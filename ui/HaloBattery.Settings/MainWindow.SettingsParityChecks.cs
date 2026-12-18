using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // Opt-in semantic QA only. No Window.Activate, pointer movement, keyboard
    // injection or external application launches are used by these operations.
    internal async Task InvokeSettingsParityControlAsync(string labelKey, JsonNode? value, string action)
    {
        RequireFeatureQa();
        if (IsClosingSettings || IsSettingsWindowHidden || pageContentUnloaded)
            throw new InvalidOperationException("Settings must be open for a control check.");
        string label = T(labelKey);
        if (action == "expand")
        {
            var card = cards.Single(item => item.Expandable && item.TitleElement is TextBlock title && title.Text == label);
            card.IsExpanded = value?.GetValue<bool>() != false;
            root.UpdateLayout();
            await Task.Delay(30);
            return;
        }
        root.UpdateLayout();
        var controls = SettingsParityControls();
        if (action == "ring-editor")
        {
            var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot)
                .Select(p => p.Child).OfType<FrameworkElement>()
                .Select(p => SettingsParityControls(p).ToArray())
                .Single(items => items.OfType<ColorSpectrum>().Any());
            if (labelKey == "HEX")
            {
                popup.OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "HEX").Text = value!.GetValue<string>();
                return;
            }
            if (labelKey == "settings.ring_color_pick")
            {
                var wheel = popup.OfType<ColorSpectrum>().Single();
                // Exercise the same live ColorChanged path without injecting pointer input.
                for (int hue = 0; hue < 360; hue++)
                    wheel.HsvColor = new(hue, 1, 1, 1);
                return;
            }
            controls = popup;
        }
        var control = controls.FirstOrDefault(item => AutomationProperties.GetName(item) == label ||
            item is Button { Content: string content } && content == label)
            ?? throw new InvalidOperationException("No current control for " + labelKey);
        if (!IsParityControlVisible(control) || control is Control { IsEnabled: false })
            throw new InvalidOperationException("The selected control is not available: " + labelKey);
        switch (control)
        {
            case ToggleButton toggle:
                bool desired = value?.GetValue<bool>() ?? !(toggle.IsChecked == true);
                if ((toggle.IsChecked == true) != desired)
                {
                    var provider = new ToggleButtonAutomationPeer(toggle).GetPattern(PatternInterface.Toggle) as IToggleProvider
                        ?? throw new InvalidOperationException("Control has no Toggle pattern.");
                    provider.Toggle();
                }
                break;
            case ComboBox combo:
                string target = SettingsJson.Element(value).GetRawText();
                combo.SelectedItem = combo.Items.OfType<Choice>().Single(choice => choice.Value.GetRawText() == target);
                break;
            case Button button:
                var invoke = new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) as IInvokeProvider
                    ?? throw new InvalidOperationException("Control has no Invoke pattern.");
                invoke.Invoke();
                break;
            default: throw new InvalidOperationException("Unsupported parity control.");
        }
        await Task.Delay(50);
        root.UpdateLayout();
    }

    internal void CloseSettingsParityLicenseDialog()
    {
        RequireFeatureQa();
        activeCatalogDialog?.Hide();
    }

    private static bool IsParityControlVisible(FrameworkElement control)
    {
        for (DependencyObject? node = control; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is UIElement { Visibility: Visibility.Collapsed }) return false;
        return true;
    }

    private IEnumerable<FrameworkElement> SettingsParityControls(FrameworkElement? popup = null)
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(popup ?? root);
        int visited = 0;
        while (pending.TryDequeue(out var node) && visited++ < 8192)
        {
            if (node is ComboBox or ToggleButton or Microsoft.UI.Xaml.Controls.Button || popup is not null && node is (TextBox or ColorSpectrum)) yield return (FrameworkElement)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) pending.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

    internal JsonObject SettingsParitySnapshot()
    {
        RequireFeatureQa();
        var controls = new JsonArray();
        foreach (var control in SettingsParityControls())
        {
            string name = AutomationProperties.GetName(control);
            if (name.Length == 0 && control is Button { Content: string label }) name = label;
            if (name.Length == 0) continue;
            var item = new JsonObject
            {
                ["Name"] = name, ["Visible"] = IsParityControlVisible(control),
                ["Enabled"] = control is Control { IsEnabled: true }
            };
            if (control is ToggleButton toggle) { item["Kind"] = "Toggle"; item["Checked"] = toggle.IsChecked; }
            else if (control is ComboBox combo)
            {
                item["Kind"] = "ComboBox"; item["Count"] = combo.Items.Count;
                item["Selected"] = combo.SelectedItem is Choice choice ? JsonNode.Parse(choice.Value.GetRawText()) : null;
            }
            else item["Kind"] = "Button";
            controls.Add((JsonNode)item);
        }
        return new()
        {
            ["Page"] = current, ["PageTitle"] = T(UiState.PageLabel(current)),
            ["Language"] = State.Language, ["Hidden"] = IsSettingsWindowHidden,
            ["Error"] = lastError, ["Controls"] = controls,
            ["PreviewVisible"] = previewImage is not null && IsParityControlVisible(previewImage),
            ["PreviewReady"] = previewImage?.Source is not null,
            ["LicenseDialogOpen"] = iconCatalogDialogOpen,
            ["Animation"] = SettingsAnimationSnapshot(),
            ["LicenseText"] = FeatureVerificationGuard.Allowed ? activeCatalogNoticeText : null,
            ["State"] = JsonSerializer.SerializeToNode(State, SettingsJson.Context.UiState)
        };
    }
}
