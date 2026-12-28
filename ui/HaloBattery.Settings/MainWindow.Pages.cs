using System.Text.Json;
using HaloBattery.Core.Config;
using HaloBattery.Core.Rendering;
using HaloBattery.Settings.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private bool applyingState, pagesInitialized, previewPending, previewDirty = true;
    private readonly List<Action> pageBindings = new();
    private DispatcherTimer? previewTimer;
    private Image? previewImage;
    private DevicePreview? previewPresenter;
    private CardView? previewCard;
    private string? previewPage;
    private long previewRequestGeneration;
    private InfoBar? pageError;
    private string? previewDeviceKey;
    private string lastError = "";
    private long previewGeneration;
    private Action? pendingEditorCommit;

    private bool BoolCfg(string key, bool fallback = false) => State.Settings.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
    private int IntCfg(string key, int fallback = 0) => State.Settings.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : fallback;
    private string StrCfg(string key, string fallback = "") => State.Settings.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
    private string ContentMode => BoolCfg("percent_in_icon") ? "percent" : BoolCfg("badges") ? "pictogram" : "ring";
    private DeviceState? SelectedDevice => State.Devices.FirstOrDefault(d => d.Key == selectedDeviceKey);
    private string F(string key, params (string key, object? value)[] values)
    {
        var text = T(key);
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", Convert.ToString(value, System.Globalization.CultureInfo.CurrentCulture) ?? "");
        return text;
    }
    private void SetGlobal(string key, object? value) => Bridge.SendCommand("setGlobal", SettingsJson.Object(("key", key), ("value", value)));
    public void ApplyState(UiState state)
    {
        if (IsClosingSettings) return;
        var old = State;
        var oldSelection = selectedDeviceKey;
        bool wasWidget = WidgetSelected;
        State = state;
        foreach (var edit in appearanceEdits)
            if (StrCfg(edit.Key) == edit.Value) appearanceEdits.Remove(edit.Key);
        // Native navigation survives a fresh process. An actual backend device
        // selection change still takes precedence over that retained selection.
        if (state.SelectedDeviceKey != old.SelectedDeviceKey || !state.Devices.Any(d => d.Key == selectedDeviceKey))
            selectedDeviceKey = state.SelectedDeviceKey ?? state.Devices.FirstOrDefault()?.Key;
        previewDirty = true;
        if (pageContentUnloaded) return;
        if (pagesInitializing && !buildingStartupContent && !pagesInitialized) return;
        if (!pagesInitialized)
        {
            pagesInitialized = true;
            Closed += (_, _) => { previewTimer?.Stop(); previewGeneration++; previewPresenter?.Dispose(); pageBindings.Clear(); };
            Navigate(InitialSettingsPage(pendingStartupPage,pendingStartupDeviceKey), false);
            return;
        }
        // Status/charging/progress updates refresh the existing controls. A
        // display-mode change also changes the device visibility action's label.
        var rebuild = old.Language != state.Language ||
            current == "devices" && (oldSelection != selectedDeviceKey || wasWidget != WidgetSelected) ||
            current == "advanced" && !old.Providers.Select(p => p.Name).SequenceEqual(state.Providers.Select(p => p.Name));
        if (rebuild) Navigate(current, false);
        else RefreshBindings();
    }

    public void NavigateFromBackend(string page, string? deviceKey)
    {
        ShowSettingsWindow(page,deviceKey);
    }

    public void ShowError(string message)
    {
        previewPending = false;
        previewDirty = true;
        appearanceEdits.Clear();
        lastError = F("settings.error", ("error", message));
        if (pageError is not null) { pageError.Message = lastError; pageError.Visibility = Visibility.Visible; pageError.IsOpen = true; }
        RefreshBindings();
    }

    private void RefreshBindings()
    {
        applyingState = true;
        try { foreach (var refresh in pageBindings) refresh(); }
        finally { applyingState = false; }
    }

    private Page BuildPage(string page)
    {
        StopIconCatalog();
        pageBindings.Clear();
        generalExitPage=null;generalExitButton=null;
        previewCard?.DetachAction();
        previewCard = null;
        if (previewPage != page)
        {
            previewPresenter?.Dispose();
            previewPresenter = null;
        }
        previewImage = null;
        previewDirty = true;
        previewGeneration++;
        previewPending = false; // The retired page no longer owns the next request.
        previewTimer?.Stop();
        var content = PageContent(T(UiState.PageLabel(page)));
        pageError = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = true, Message = lastError, IsOpen = lastError.Length > 0, Visibility = lastError.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        pageError.Closed += (_, _) => { lastError = ""; if (pageError is not null) pageError.Visibility = Visibility.Collapsed; };
        content.Children.Add(pageError);
        switch (page)
        {
            case "devices": BuildDevices(content); break;
            case "icons": BuildAppearance(content); break;
            case "notifications": BuildNotifications(content); break;
            case "advanced": BuildAdvanced(content); break;
            case "about": BuildAbout(content); break;
            default: BuildGeneral(content); break;
        }
        RefreshBindings();
        if (previewImage is not null) StartPreview();
        return new Page { Content = Scroll(content), Background = Brush("#00000000") };
    }

    private sealed partial record Choice(JsonElement Value, string Label)
    {
        public override string ToString() => Label;
    }
    private static Choice Pick(object? value, string label) => new(SettingsJson.Element(value), label);
    private static List<Choice> Picks(IEnumerable<UiOption> options) => options.Select(o => new Choice(o.Value, o.Label)).ToList();
    private ComboBox ChoiceBox(string name, Func<List<Choice>> options, Func<object?> value, Action<object?> changed,
        Func<bool>? enabled = null)
    {
        var combo = PillComboBox();
        AutomationProperties.SetName(combo, name);
        SetControlToolTip(combo, name);
        string signature = "";
        pageBindings.Add(() =>
        {
            // An open native flyout owns its selection until it closes.
            if (combo.IsDropDownOpen) return;
            var choices = options();
            var next = SettingsJson.Choices(choices.Select(c => (c.Value, c.Label)));
            if (next != signature)
            {
                combo.Items.Clear();
                foreach (var item in choices) combo.Items.Add(item);
                signature = next;
                FitComboBox(combo);
            }
            var selected = SettingsJson.Element(value()).GetRawText();
            combo.SelectedItem = combo.Items.Cast<Choice>().FirstOrDefault(c => c.Value.GetRawText() == selected);
            combo.IsEnabled = combo.Items.Count > 0 && (enabled?.Invoke() ?? true);
        });
        combo.SelectionChanged += (_, _) =>
        {
            if (!applyingState && combo.SelectedItem is Choice pick) changed(pick.Value);
        };
        combo.DropDownClosed += (_, _) => RefreshBindings();
        return combo;
    }
    private UIElement ToggleControl(string label, Func<bool> value, Action<bool> changed, bool familyRow = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        var text = Text("", 13, true);
        var toggle = new SettingToggle(this, familyRow ? label : null);
        AutomationProperties.SetName(toggle, label);
        if (!familyRow) SetControlToolTip(toggle, label);
        void Changed() { if (!applyingState) changed(toggle.IsChecked == true); }
        toggle.Checked += (_, _) => Changed();
        toggle.Unchecked += (_, _) => Changed();
        pageBindings.Add(() => { toggle.IsChecked = value(); text.Text = T(value() ? "settings.on" : "settings.off"); });
        row.Children.Add(text);
        row.Children.Add(toggle);
        return row;
    }
    private CardView GlobalToggle(StackPanel parent, string key, string? label = null, string hint = "", string icon = "sliders-horizontal", bool fallback = false)
    {
        var title = T(label ?? "preferences." + key);
        var c = Card(title, hint.Length == 0 ? "" : T(hint), ToggleControl(title, () => BoolCfg(key, fallback), v => SetGlobal(key, v)), icon);
        parent.Children.Add(c);
        return c;
    }
    private void GlobalChoice(StackPanel parent, string key, string label, Func<List<Choice>> options, Func<object?> value, string hint = "", string icon = "palette")
        => parent.Children.Add(Card(T(label), hint.Length == 0 ? "" : T(hint), ChoiceBox(T(label), options, value, v => SetGlobal(key, v)), icon));
    private Button ActionButton(string label, string command)
    {
        var button = Button(T(label), true);
        button.Click += async (_, _) => await SendUiCommandAsync(command);
        return button;
    }
    private void ActionCard(StackPanel parent, string title, string button, string command, string hint = "", string icon = "external-link")
        => parent.Children.Add(Card(T(title), hint, ActionButton(button, command), icon));
    private List<Choice> Thresholds(int? extra = null)
    {
        var result = Picks(State.Options.Thresholds);
        if (extra is { } custom && !result.Any(c => c.Value.ValueKind == JsonValueKind.Number && c.Value.TryGetInt32(out var n) && n == custom))
            result.Add(Pick(custom, custom == 0 ? T("choice.off") : custom + "%"));
        return result;
    }

    private void BuildGeneral(StackPanel p)
    {
        Section(p, T("settings.application"));
        GlobalChoice(p, "language", "preferences.language", () => Picks(State.Options.Languages), () => State.Language, icon: "languages");
        p.Children.Add(Card(T("preferences.autostart"), "", ToggleControl(T("preferences.autostart"), () => State.Autostart, v => SetGlobal("autostart", v)), "circle-arrow-up"));
        Section(p, T("settings.polling"));
        GlobalChoice(p, "interval", "preferences.interval", () => Picks(State.Options.Intervals), () => IntCfg("interval", HaloBattery.Core.Config.ConfigStore.DefaultPollIntervalSeconds), "settings.polling_hint", "refresh-cw");
        BuildUpdates(p);
    }

    private void BuildDevices(StackPanel p)
    {
        var selector = ChoiceBox(T("settings.select_device"), () => State.Devices.Select(d => Pick(d.Key, d.Name + (d.Hidden ? " - " + T("settings.hidden") : ""))).ToList(), () => selectedDeviceKey,
            value => Bridge.SendCommand("selectDevice", SettingsJson.Object(("deviceKey", value))));
        p.Children.Add(Card(T("settings.select_device"), "", selector, "smartphone-nfc"));
        if (SelectedDevice is { } device)
        {
            // Detached controls can lose focus after a backend selection change.
            // Every callback on this page therefore keeps its original stable key.
            var deviceKey = device.Key;
            void ChangeDevice(string field, object? value) => Bridge.SendCommand("setDevice", SettingsJson.Object(("deviceKey", deviceKey), ("field", field), ("value", value)));
            AddPreview(p, true);
            // The native editor is top-aligned inside its ScrollViewer; leave
            // balanced space around its single line in the 30-DIP field.
            var name = new TextBox { Text = device.Name, MaxLength = 60, Height = 30, MinHeight = 30, Width = 240, MinWidth = 0, FontSize = 13, Padding = new(14, 6, 14, 6), CornerRadius = new(15), BorderThickness = new(0), Background = Brush(dark ? "#303030" : "#ECECEC"), Foreground = TextBrush, VerticalContentAlignment = VerticalAlignment.Center };
            EnableControlSpotlight(name);
            AutomationProperties.SetName(name, T("settings.rename"));
            SetControlToolTip(name, T("settings.rename"));
            var committed = device.Name;
            void Commit()
            {
                if (name.Text != committed) { committed = name.Text; ChangeDevice("name", name.Text); }
            }
            pendingEditorCommit=Commit;
            name.LostFocus += (_, _) => Commit();
            name.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter) { Commit(); e.Handled = true; }
                else if (e.Key == VirtualKey.Escape) { name.Text = SelectedDevice?.Name ?? committed; committed = name.Text; e.Handled = true; }
            };
            pageBindings.Add(() => { if (name.FocusState == FocusState.Unfocused && SelectedDevice is { } d) { name.Text = committed = d.Name; } });
            p.Children.Add(Card(T("settings.rename"), "", name, "pencil"));
            var reset = Button(T("settings.reset"), true);
            reset.Click += (_, _) => ChangeDevice("reset_name", null);
            p.Children.Add(Card(T("settings.reset_name"), "", reset, "refresh-cw"));
            var visibilityGlyph = device.Hidden ? "eye-closed" : "eye";
            CardView? visibilityCard = null;
            void SetVisibilityGlyph(bool hidden)
            {
                var glyph = hidden ? "eye-closed" : "eye";
                if (glyph == visibilityGlyph) return;
                visibilityCard?.SetIcon(LucideIcon(glyph));
                visibilityGlyph = glyph;
            }
            var showLabel = T(WidgetSelected ? "settings.show_widget_device" : "settings.show_device");
            visibilityCard = Card(showLabel, "", ToggleControl(showLabel,
                () => SelectedDevice?.Hidden != true, show => { SetVisibilityGlyph(!show); ChangeDevice("hidden", !show); }), visibilityGlyph);
            p.Children.Add(visibilityCard);
            // #898: the device stays monitored; hiding it wins, so the choice is offered only while it is shown.
            var lowOnly = Card(T("settings.show_when_low"), T("settings.show_when_low_hint"), ToggleControl(T("settings.show_when_low"),
                () => SelectedDevice?.LowOnly == true, v => ChangeDevice("low_only", v)), "battery-medium");
            p.Children.Add(lowOnly);
            pageBindings.Add(() =>
            {
                SetVisibilityGlyph(SelectedDevice?.Hidden == true);
                lowOnly.Visibility = SelectedDevice?.Hidden == true ? Visibility.Collapsed : Visibility.Visible;
            });
            p.Children.Add(Card(T("settings.pictogram"), "", ChoiceBox(T("settings.pictogram"), () => Picks(State.Options.Pictograms), () => SelectedDevice?.Pictogram ?? "", v => ChangeDevice("pictogram", v)), "palette"));
            var brand = Card(T("menu.controller_logo"), "", ChoiceBox(T("menu.controller_logo"), () => Picks(State.Options.Brands), () => SelectedDevice?.Brand ?? "default", v => ChangeDevice("brand", v)), "palette");
            var color = Card(T("controller.color"), "", ToggleControl(T("controller.color"), () => SelectedDevice?.BrandColor == true, v => ChangeDevice("brand_color", v)), "palette");
            p.Children.Add(brand); p.Children.Add(color);
            pageBindings.Add(() => { var show = State.Options.Brands.Count > 0 && SelectedDevice?.Controller == true; brand.Visibility = color.Visibility = show ? Visibility.Visible : Visibility.Collapsed; });
            p.Children.Add(Card(T("menu.device_low"), "", ChoiceBox(T("menu.device_low"), () =>
            {
                var levels = Thresholds(SelectedDevice?.LowOverride);
                levels.Insert(0, Pick(null, IntCfg("low") == 0 ? T("menu.default_off") : F("menu.default_low", ("level", IntCfg("low")))));
                return levels;
            }, () => SelectedDevice?.LowOverride, v => ChangeDevice("low_override", v)), "bell"));
            var muteLabel = T("settings.mute_connected");
            p.Children.Add(Card(muteLabel, "", ToggleControl(muteLabel, () =>
                State.Settings.TryGetValue("mute_connected", out var muted) &&
                muted.ValueKind == JsonValueKind.Object && muted.TryGetProperty(deviceKey, out var value) &&
                value.ValueKind == JsonValueKind.True, muted => ChangeDevice("mute_connected", muted)), "bell-off"));
            BuildIconCatalog(p, deviceKey);
        }
        else p.Children.Add(Card(T("settings.no_devices"), "", icon: "mouse"));
        Section(p, T("settings.compatibility"));
        GlobalToggle(p, "bluetooth", icon: "bluetooth");
        GlobalToggle(p, "keep_disconnected", icon: "eye");
        GlobalToggle(p, "hide_disconnected", icon: "eye-closed");
    }

    // The flyout closes before the tray can acknowledge a write. Keep the
    // selected value (including the dependent rows) through that refresh.
    private readonly Dictionary<string, string> appearanceEdits = new();
    private string AppearanceValue(string key, string fallback) =>
        appearanceEdits.GetValueOrDefault(key, StrCfg(key, fallback));
    private bool WidgetSelected => AppearanceValue("display_mode", "tray") == "widget";

    private void ChangeAppearance(string key, string value)
    {
        appearanceEdits[key] = value;
        SetGlobal(key, value);
        RefreshBindings();
    }

    private void BuildAppearance(StackPanel p)
    {
        var label = T("settings.display_mode");
        var mode = new SettingToggle(this);
        var trayLabel = Text(T("settings.display_tray"), 13);
        var widgetLabel = Text(T("settings.display_widget"), 13);
        var picker = new Grid { ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
        picker.ColumnDefinitions.Add(new());
        picker.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        picker.ColumnDefinitions.Add(new());
        trayLabel.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(mode, 1);
        Grid.SetColumn(widgetLabel, 2);
        picker.Children.Add(trayLabel);
        picker.Children.Add(mode);
        picker.Children.Add(widgetLabel);
        AutomationProperties.SetName(mode, label);
        AutomationProperties.SetHelpText(mode, trayLabel.Text + " / " + widgetLabel.Text);
        mode.Checked += (_, _) => { if (!applyingState) ChangeAppearance("display_mode", "widget"); };
        mode.Unchecked += (_, _) => { if (!applyingState) ChangeAppearance("display_mode", "tray"); };
        p.Children.Add(Card(label, "", picker, "sliders-horizontal"));

        AddPreview(p, false);
        var widget = new StackPanel { Spacing = p.Spacing };
        BuildWidgetOptions(widget);
        p.Children.Add(widget);
        var separate = GlobalToggle(p, "separate_tray_icons", hint: "settings.separate_tray_icons_hint", icon: "eye");
        pageBindings.Add(() => separate.Visibility = WidgetSelected ? Visibility.Collapsed : Visibility.Visible);
        BuildIconOptions(p);
        GlobalToggle(p, "time_left", hint: "settings.estimate_hint", icon: "info");
        pageBindings.Add(() =>
        {
            bool useWidget = WidgetSelected;
            mode.IsChecked = useWidget;
            trayLabel.Opacity = useWidget ? .62 : 1;
            widgetLabel.Opacity = useWidget ? 1 : .62;
            widget.Visibility = useWidget ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    private void BuildWidgetOptions(StackPanel p)
    {
        ComboBox ChoiceFor(string key, string fallback, Func<List<Choice>> options, Func<bool>? enabled = null) =>
            ChoiceBox(T("settings." + key), options, () => AppearanceValue(key, fallback),
                value => ChangeAppearance(key, ((JsonElement)value!).GetString()!), enabled);

        bool OneRing() => AppearanceValue("widget_display", "one_ring") == "one_ring";
        var display = ChoiceFor("widget_display", "one_ring", () =>
        [
            Pick("one_ring", T("settings.widget_one_ring")),
            Pick("all", T("settings.widget_all"))
        ]);
        var title = T("settings.widget_display");
        var displayCard = Card(title, "", display, "eye");
        p.Children.Add(displayCard);
        var hint = Text("", 12, true);
        displayCard.SetDescription(hint);

        var size = ChoiceFor("widget_size", "medium", () =>
        [
            Pick("standard", T("settings.widget_standard")),
            Pick("medium", T("settings.widget_medium")),
            Pick("large", T("settings.widget_large"))
        ]);
        p.Children.Add(Card(T("settings.widget_size"), "", size, "maximize-2"));

        var animation = ChoiceFor("widget_animation", ConfigStore.DefaultWidgetAnimation, () =>
        [
            Pick("trace", T("settings.widget_trace")),
            Pick("rise", T("settings.widget_rise")),
            Pick("slide", T("settings.widget_slide")),
            Pick("focus", T("settings.widget_focus"))
        ], () => WidgetSelected && OneRing());
        var animationCard = Card(T("settings.widget_animation"), "", animation, "loader-circle");
        p.Children.Add(animationCard);
        var caption = GlobalToggle(p, "widget_caption", "settings.widget_caption", icon: "eye");
        pageBindings.Add(() =>
        {
            caption.Visibility = ContentMode != "percent" ? Visibility.Visible : Visibility.Collapsed;
            var text = T(OneRing() ? "settings.widget_one_ring_hint" : "settings.widget_all_hint");
            if (hint.Text != text)
            {
                hint.Text = text;
                SetControlToolTip(display, title, text);
                AutomationProperties.SetHelpText(display, text);
            }
            animationCard.Opacity = OneRing() ? 1 : .55;
        });
    }

    private void BuildIconOptions(StackPanel p)
    {
        Section(p, T("settings.content"));
        p.Children.Add(Card(T("settings.content"), "", ChoiceBox(T("settings.content"), () => new() { Pick("pictogram", T("settings.pictogram")), Pick("percent", T("settings.percentage")), Pick("ring", T("settings.ring_only")) }, () => ContentMode,
            mode => Bridge.SendCommand("setIconContent", SettingsJson.Object(("mode", mode)))), "circle"));
        GlobalChoice(p, "filled_icons", "preferences.icon_style", () => new() { Pick(false, T("icon_style.outline")), Pick(true, T("icon_style.filled")) }, () => BoolCfg("filled_icons"));
        var fallback = GlobalToggle(p, "badges", "settings.fallback", icon: "mouse");
        pageBindings.Add(() => fallback.Visibility = ContentMode == "percent" ? Visibility.Visible : Visibility.Collapsed);
        GlobalToggle(p, "animation", icon: "loader-circle");
        Section(p, T("settings.icons"));
        GlobalChoice(p, "ring_style", "settings.ring_thickness", () => new() { Pick("thin", T("settings.ring_thin")), Pick("classic", T("settings.ring_classic")) }, () => StrCfg("ring_style", "thin"), icon: "circle");
        GlobalChoice(p, "icon_theme", "preferences.theme", () => Picks(State.Options.IconThemes), () => StrCfg("icon_theme", "auto"), icon: "sun-moon");
        BuildRingColor(p);
    }

    // "Ring colour" (#590): Default, By battery level, Windows accent colour, Custom. Custom shows a
    // swatch of the saved colour next to the choice; it opens a colour picker (no alpha) in a flyout,
    // and the picked colour is saved as ring_color_custom only on confirmation.
    private void BuildRingColor(StackPanel p)
    {
        var title = T("preferences.ring_color");
        string Mode()
        {
            var mode = AppearanceValue(RingColorSettings.ModeKey, "default");
            return RingColorSettings.Modes.Contains(mode) ? mode : "default";
        }
        uint Custom() => RingColorSettings.TryParseHex(AppearanceValue(RingColorSettings.CustomKey, ""), out uint rgb) ? rgb : RingColorSettings.StartingCustom;
        var fill = new Border { Width = 16, Height = 16, CornerRadius = new(8), BorderThickness = new(1), BorderBrush = LineBrush };
        var swatch = new Button { Content = fill, Width = 30, Height = 30, MinWidth = 0, MinHeight = 30, Padding = new(0), CornerRadius = new(15),
            BorderThickness = new(0), Background = Brush(dark ? "#303030" : "#ECECEC"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(swatch, T("settings.ring_color_pick"));
        SetControlToolTip(swatch, T("settings.ring_color_pick"));
        // Selecting Custom starts a draft. Light dismiss, Escape and Cancel
        // discard it without changing either the previous mode or saved colour.
        bool choosing = false;
        Flyout? editor = null;
        void OpenEditor()
        {
            if (!swatch.IsLoaded || IsClosingSettings) return;
            if (editor is null)
            {
                editor = RingColourFlyout(Custom, rgb =>
                {
                    if (Custom() != rgb)
                        ChangeAppearance(RingColorSettings.CustomKey, RingColorSettings.Hex(rgb));
                    if (Mode() != "custom") ChangeAppearance(RingColorSettings.ModeKey, "custom");
                });
                editor.Closed += (_, _) =>
                {
                    choosing = false;
                    if (swatch.IsLoaded && !IsClosingSettings) RefreshBindings();
                };
            }
            editor.ShowAt(swatch);
        }
        swatch.Click += (_, _) => OpenEditor();
        var choice = ChoiceBox(title, () => Picks(State.Options.RingColors), () => choosing ? "custom" : Mode(), value =>
        {
            var mode = value is JsonElement { ValueKind: JsonValueKind.String } text ? text.GetString() ?? "default" : "default";
            if (mode != "custom")
            {
                choosing = false;
                ChangeAppearance(RingColorSettings.ModeKey, mode);
                return;
            }
            choosing = true;
            swatch.Visibility = Visibility.Visible;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (choosing) OpenEditor();
            });
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(swatch);
        row.Children.Add(choice);
        p.Children.Add(Card(title, T("settings.ring_color_hint"), row, "palette"));
        string shown = "";
        pageBindings.Add(() =>
        {
            swatch.Visibility = choosing || Mode() == "custom" ? Visibility.Visible : Visibility.Collapsed;
            var hex = RingColorSettings.Hex(Custom());
            if (hex != shown) { fill.Background = Brush(hex); shown = hex; }
        });
    }

    private void BuildNotifications(StackPanel p)
    {
        Section(p, T("settings.notification_delivery"));
        GlobalToggle(p, "notify", "settings.notify", icon: "bell");
        GlobalChoice(p, "notification_style", "settings.notification_style", () =>
            [Pick("capsule", "HaloBattery Capsule"), Pick("windows", "Windows Toast")],
            () => StrCfg("notification_style", "capsule"), icon: "palette");
        GlobalChoice(p, "notification_corner", "settings.notification_corner", () =>
            [Pick("top_left", T("settings.top_left")), Pick("top_center", T("settings.top_center")),
             Pick("top_right", T("settings.top_right")), Pick("bottom_left", T("settings.bottom_left")),
             Pick("bottom_center", T("settings.bottom_center")), Pick("bottom_right", T("settings.bottom_right"))],
            () => StrCfg("notification_corner", "top_right"), icon: "maximize-2");
        GlobalChoice(p, "notification_monitor", "settings.notification_monitor", () =>
            [Pick("primary", T("settings.monitor_primary")), Pick("active", T("settings.monitor_active"))],
            () => StrCfg("notification_monitor", "primary"), icon: "tv-minimal");
        GlobalToggle(p, "notification_focus_assist", icon: "bell-off", fallback: true);
        GlobalToggle(p, "notification_history", hint: "settings.notification_history_hint", icon: "bell", fallback: true);

        Section(p, T("settings.battery_alerts"));
        GlobalToggle(p, "notify_connected", icon: "bluetooth");
        GlobalToggle(p, "notify_charging", icon: "battery-full", fallback: true);
        GlobalChoice(p, "low", "preferences.low", () => Thresholds(IntCfg("low")), () => IntCfg("low"), "settings.low_hint", "bell");
        GlobalToggle(p, "notify_critical", icon: "bell", fallback: true);
        var critical = ChoiceBox(T("settings.critical_alert_at"), () =>
        {
            var values = new[] { 1, 2, 3, 5, 10, 15, IntCfg("critical_alert_at", 5) };
            return values.Distinct().Order().Select(n => Pick(n, n + "%")).ToList();
        }, () => IntCfg("critical_alert_at", 5), v => SetGlobal("critical_alert_at", v), () => BoolCfg("notify_critical", true));
        p.Children.Add(Card(T("settings.critical_alert_at"), "", critical, "bell"));
        GlobalToggle(p, "full_alert", "preferences.full", icon: "battery-full");
        GlobalToggle(p, "low_sound", hint: "settings.sound_hint", icon: "bell");

        Section(p, T("settings.fullscreen"));
        GlobalChoice(p, "notification_fullscreen", "settings.notification_fullscreen", () =>
            [Pick("overlay", T("settings.game_overlay")), Pick("windows", "Windows Toast"), Pick("defer", T("settings.game_defer"))],
            () => StrCfg("notification_fullscreen", "overlay"), "settings.game_overlay_hint", "gamepad-2");
        GlobalToggle(p, "notification_game_solid", icon: "gamepad-2");
        GlobalToggle(p, "quiet_fullscreen", "preferences.quiet", "settings.quiet_hint", "bell-off");
    }

    private void BuildAdvanced(StackPanel p)
    {
        Section(p, T("settings.compatibility"));
        p.Children.Add(Warning(T("settings.experimental"), ""));
        GlobalToggle(p, "playstation_full_mode", "preferences.playstation", "settings.playstation_hint", "info");
        // One banner for the section. Keep each opt-in warning next to its own switch.
        foreach (var name in HaloBattery.Core.Config.ProviderPolicy.OptIn)
        {
            var provider = State.Providers.FirstOrDefault(s => s.Name == name);
            if (provider is null) continue;
            p.Children.Add(Card(provider.Label, T("settings." + name + "_hint"), ToggleControl(provider.Label, () => State.Providers.FirstOrDefault(s => s.Name == name)?.Enabled == true,
                enabled => Bridge.SendCommand("setProvider", SettingsJson.Object(("name", name), ("enabled", enabled)))), "bluetooth"));
        }
        Section(p, T("settings.integrations"));
        GlobalToggle(p, "status_file", hint: "settings.status_hint", icon: "folder-open");
        var path = Text(State.StatusPath, 12, true);
        path.FontFamily = MonoFont; path.IsTextSelectionEnabled = true; path.Margin = new(24, 0, 24, 0);
        pageBindings.Add(() => path.Text = State.StatusPath);
        p.Children.Add(path);
        Section(p, T("settings.providers"));
        var providers = Expander(T("settings.providers"), T("settings.providers_hint"), icon: "wrench");
        providers.ViewportBoundMotion = true;
        // Yield to input and layout between batches. Waiting for the entrance
        // animation to finish used to leave every row for the first click.
        int next = 0, listed = 0;
        bool queued = false;
        void AddRows(int limit)
        {
            int firstBinding = pageBindings.Count;
            for (; next < State.Providers.Count && limit > 0; next++)
            {
                int index = next; // ApplyState rebuilds Advanced if the name sequence changes.
                var provider = State.Providers[index];
                var providerName = provider.Name;
                if (HaloBattery.Core.Config.ProviderPolicy.IsOptIn(providerName)) continue;   // own card above
                var control = ToggleControl(provider.Label, () => State.Providers[index].Enabled,
                    enabled => Bridge.SendCommand("setProvider", SettingsJson.Object(("name", providerName), ("enabled", enabled))), familyRow: true);
                var row = DetailRow(provider.Label, control, listed++ != 0);
                if (row is FrameworkElement element) element.Margin = new(60, 0, 24, 0);
                providers.AddBody(row);
                limit--;
            }
            bool previous = applyingState;
            applyingState = true;
            try { for (int i = firstBinding; i < pageBindings.Count; i++) pageBindings[i](); }
            finally { applyingState = previous; }
            if (next == State.Providers.Count) providers.PrepareBody = null;
        }
        void ScheduleRows()
        {
            if (queued || providers.PrepareBody is null) return;
            queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                queued = false;
                if (providers.PrepareBody is null || !providers.IsLoaded || !cards.Contains(providers) ||
                    IsClosingSettings || IsSettingsWindowHidden) return;
                AddRows(6);
                ScheduleRows();
            });
        }
        providers.PrepareBody = () => AddRows(int.MaxValue);
        providers.Loaded += (_, _) => ScheduleRows();
        p.Children.Add(providers);
    }

    private readonly HaloBattery.Core.Localization.Localizer updateLocalizer = new();
    private void BuildUpdates(StackPanel p)
    {
        Section(p, T("settings.updates"));
        GlobalToggle(p, "update_check", "preferences.updates", icon: "refresh-cw");
        GlobalToggle(p, HaloBattery.Core.Updates.AutoUpdatePolicy.AutoKey, "preferences.auto_updates", "preferences.auto_updates_hint", "download");
        var check = ActionButton("settings.check", "checkUpdate");
        p.Children.Add(Card(T("preferences.check_now"), "", check, "download"));
        var install = Button("", true);
        install.Click += (_, _) => Bridge.SendCommand("startUpdate", SettingsJson.Object());
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        var update = Card("", "", install, "download");
        update.SetFooter(progress);
        p.Children.Add(update);
        var updateStatus = Text("", 12, true); updateStatus.IsTextSelectionEnabled = true;
        p.Children.Add(updateStatus);
        pageBindings.Add(() =>
        {
            var u = State.Update;
            update.Visibility = string.IsNullOrEmpty(u.Version) ? Visibility.Collapsed : Visibility.Visible;
            // Python MainWindow.Pages (#631): waiting/installing labels; the bar shows only while downloading.
            var downloading = u.Status == "downloading" || (string.IsNullOrEmpty(u.Status) && u.Progress is not null);
            var label = u.Status is "waiting" or "installing"
                ? T("settings.update_" + u.Status)
                : F(downloading ? "menu.downloading" : u.InstallOk ? "menu.install_update" : "menu.download", ("version", u.Version), ("progress", u.Progress));
            update.SetTitle(Text(label));
            check.IsEnabled = u.Status != "checking" && u.Progress is null;
            install.Content = label; install.IsEnabled = u.Progress is null && u.Status != "checking";
            SetControlToolTip(install, label);
            progress.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = Math.Clamp(u.Progress ?? 0, 0, 100);
            updateStatus.Text = SettingsUpdatePresentation.Message(updateLocalizer, State.Language, u.Status, State.Version, u.Version, u.Message);
            updateStatus.Visibility = string.IsNullOrEmpty(updateStatus.Text) ? Visibility.Collapsed : Visibility.Visible;
        });
    }

    private void BuildAbout(StackPanel p)
    {
        var version = Card("HaloBattery", F("settings.version", ("version", State.Version)), icon: "loader-circle");
        p.Children.Add(version);
        pageBindings.Add(() => version.SetDescription(Text(F("settings.version", ("version", State.Version)), 12, true)));
        ActionCard(p, "whatsnew.title", "settings.open", "showWhatsNew", icon: "info");
        Section(p, T("settings.support"));
        ActionCard(p, "menu.diagnostics", "settings.open", "diagnostics", icon: "wrench");
        ActionCard(p, "settings.data_folder", "settings.open", "openData", State.DataDir, "folder-open");
        ActionCard(p, "settings.website", "settings.open", "openWebsite");
        ActionCard(p, "settings.discord", "settings.open", "openDiscord");
        ActionCard(p, "settings.project", "settings.open", "openProject");
        ActionCard(p, "settings.issue", "settings.open", "openIssue");
        var licenses = Button(T("settings.iconify_licenses"), true);
        licenses.Click += (_, _) => RequestAllIconLicenses();
        p.Children.Add(Card(T("settings.iconify_licenses"), "", licenses, "info"));
    }

    private void AddPreview(StackPanel p, bool devicePage)
    {
        previewPresenter ??= new DevicePreview();
        previewImage = previewPresenter.Image;
        previewPage = current;
        var previewGlyph = devicePage ? DeviceKindGlyph(SelectedDevice?.Kind) : "eye";
        var preview = Card(devicePage ? SelectedDevice?.Name ?? "" : T("settings.preview"), "", previewPresenter, previewGlyph);
        previewCard = preview;
        p.Children.Add(preview);
        pageBindings.Add(() =>
        {
            if (previewDeviceKey != selectedDeviceKey) { previewDirty = true; previewGeneration++; previewPending = false; }
            previewDeviceKey = selectedDeviceKey;
            if (devicePage && SelectedDevice is { } d)
            {
                var glyph = DeviceKindGlyph(d.Kind);
                if (glyph != previewGlyph)
                {
                    preview.SetIcon(LucideIcon(glyph));
                    previewGlyph = glyph;
                }
                preview.SetTitle(Text(d.Name));
                preview.SetDescription(Text(d.Description, 12, true));
            }
            else preview.SetDescription(Text(State.Devices.Count == 0 ? T("settings.preview_unavailable") : T("settings.preview_empty"), 12, true));
            ResizePreview();
        });
    }
    private void ResizePreview()
    {
        if (previewImage is null) return;
        var size = 80 / Scale;
        if (previewImage.Width != size || previewImage.Height != size)
        {
            previewPresenter?.Resize(Scale);
            previewDirty = true;
        }
    }
    private void StartPreview()
    {
        if (previewTimer is null)
        {
            previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            previewTimer.Tick += (_, _) =>
            {
                if (closing || !AppWindow.IsVisible || previewImage is null || current is not ("icons" or "devices") || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }) return;
                ResizePreview();
                var device = State.Devices.FirstOrDefault(d => d.Key == previewDeviceKey);
                var animate = BoolCfg("animation") && device is { Charging: true, Online: true };
                if (!previewPending && (previewDirty || animate)) RequestCurrentPreview();
            };
        }
        previewTimer.Start();
    }
    private bool RequestCurrentPreview()
    {
        if (previewPending) return false;
        // The unified bridge may reply synchronously. Install ownership BEFORE
        // asking for a frame, exactly as asynchronous IPC installed it before delivery.
        var generation = previewGeneration;
        var transition = previewDirty;
        previewPending = true;
        previewRequestGeneration = generation;
        previewDirty = false;
        if (Bridge.RequestPreview(previewDeviceKey, transition)) return true;
        if (previewRequestGeneration == generation && previewGeneration == generation)
        {
            previewPending = false;
            previewDirty = true;
        }
        return false;
    }
    private static async Task<BitmapImage> DecodePreviewAsync(string pngBase64)
    {
        var bytes = Convert.FromBase64String(pngBase64);
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes); await writer.StoreAsync(); await writer.FlushAsync(); writer.DetachStream();
        }
        stream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        if (bitmap.PixelWidth != 80 || bitmap.PixelHeight != 80)
            throw new InvalidDataException("Preview must be 80 physical pixels");
        return bitmap;
    }

    public async void ApplyPreview(string? deviceKey, string pngBase64, JsonElement? transition = null)
    {
        // Bind a reply to the page generation in which it was requested, not the
        // generation when its asynchronous PNG decode happens to complete.
        var generation = previewRequestGeneration;
        bool Current() => generation == previewGeneration && deviceKey == previewDeviceKey &&
            !closing && previewPresenter is not null && previewImage is not null;
        try
        {
            if (!Current()) return;
#if HALO_BATTERY_VERIFICATION
            if (previewDecodeBarrier is { } barrier) await barrier(deviceKey);
#endif
            var presenter = previewPresenter!;
            var bitmap = await DecodePreviewAsync(pngBase64);
            BitmapImage? background = null;
            DevicePreview.Ring? ring = null;
            if (transition is { } data)
            {
                ring = DevicePreview.Ring.Read(data);
                background = await DecodePreviewAsync(data.GetProperty("background").GetString() ?? "");
            }
            if (!Current() || !ReferenceEquals(previewPresenter, presenter)) return;
            ResizePreview();
            var motion = AnimationsEnabled && AppWindow.IsVisible && !pagesInitializing &&
                AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            presenter.Apply(deviceKey, bitmap, background, ring, motion);
        }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        finally
        {
            // An obsolete decode must not unlock a newer device/page request.
            if (generation == previewRequestGeneration && generation == previewGeneration)
            { previewPending = false; startupPreviewReady?.TrySetResult(true); }
        }
    }
}
