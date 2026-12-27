using HaloBattery.Core.Updates;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using Windows.UI.ViewManagement;
using SkiaSharp;

namespace HaloBattery.Settings;

internal sealed partial class WhatsNewWindow
{
    private const double LogoSize = 44;
    private const double BrandSize = LogoSize * 658.6038224327436 / 832;
    private const double LogoGap = LogoSize * 155.76923076923077 / 832;
    private readonly Canvas header = new();
    private readonly Image logo = new() { Width = LogoSize, Height = LogoSize, Stretch = Stretch.Uniform };
    private readonly TextBlock eyebrow = new(), brand = new(), version = new(), subtitle = new();
    private readonly SolidColorBrush ink = new(), muted = new(), linkInk = new(), brandInk = new(), brandAccent = new(), dividerInk = new();
    private readonly SolidColorBrush buttonFace = new(), buttonHover = new(), buttonPressed = new(), onAccent = new(), chipHover = new();
    private readonly SvgImageSource darkLogo = new(new Uri("ms-appx:///Assets/AppIconHeaderDark.svg"));
    private readonly SvgImageSource lightLogo = new(new Uri("ms-appx:///Assets/AppIconHeaderLight.svg"));
    private int bulletCount;
    private double brandLowercaseInkHeight, versionInkHeight, versionBaselineCorrection;
    private string versionMetricsFamily = "", versionMetricsError = "";

    private void BuildLayout()
    {
        // The contour already occupies one DIP; total ink inset stays Python's28.
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        ConfigureText(eyebrow, payload.Heading, 14, true, linkInk);
        ConfigureText(version, payload.Version, 24, true, ink);
        version.FontFamily = new("Segoe UI Variable Display, Segoe UI");
        MatchVersionToWordmarkInk();
        ConfigureText(subtitle, payload.Subtitle, 12, true, muted);
        subtitle.Visibility = payload.Subtitle.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        brand.FontFamily = new("ms-appx:///Assets/Fonts/Outfit-SemiBold.ttf#Outfit");
        brand.FontWeight = FontWeights.SemiBold; brand.FontSize = BrandSize;
        brand.CharacterSpacing = -12; brand.TextLineBounds = TextLineBounds.Tight;
        brand.Inlines.Add(new Run
        {
            Text = "Halo", FontFamily = new("ms-appx:///Assets/Fonts/Outfit-Medium.ttf#Outfit"),
            FontWeight = FontWeights.Medium, Foreground = brandInk
        });
        brand.Inlines.Add(new Run { Text = "Battery", Foreground = brandAccent });
        AutomationProperties.SetName(brand, "HaloBattery");
        AutomationProperties.SetName(logo, "HaloBattery");
        foreach (var child in new UIElement[] { logo, eyebrow, brand, version, subtitle }) header.Children.Add(child);
        root.Children.Add(header);

        var divider = new Microsoft.UI.Xaml.Shapes.Rectangle { Height = 1, Fill = dividerInk, Margin = new(0, 20, 0, 0) };
        Grid.SetRow(divider, 1); root.Children.Add(divider);
        for (int sectionIndex = 0; sectionIndex < payload.Sections.Count; sectionIndex++)
        {
            var section = payload.Sections[sectionIndex];
            var group = new StackPanel();
            var heading = new TextBlock { Margin = new(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
            ConfigureText(heading, section.Heading, 14, true, ink); group.Children.Add(heading);
            for (int itemIndex = 0; itemIndex < section.Items.Count; itemIndex++)
            {
                bool last = sectionIndex == payload.Sections.Count - 1 && itemIndex == section.Items.Count - 1;
                var row = new Grid { Margin = new(0, 0, 0, last ? 0 : 8) };
                row.ColumnDefinitions.Add(new() { Width = new(16) });
                row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                var bullet = new TextBlock { Margin = new(4, 0, 0, 0), IsHitTestVisible = false };
                ConfigureText(bullet, "•", 13, false, linkInk);
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new(0, 0, 8, 0) };
                ConfigureText(text, section.Items[itemIndex], 13, false, ink);
                Grid.SetColumn(text, 1); row.Children.Add(bullet); row.Children.Add(text);
                group.Children.Add(row); bulletCount++;
            }
            sections.Children.Add(group);
        }
        // Keep the offer within reach even if the notes need to scroll.
        int bodyRow = 2;
        if (widgetOffer is { } offer)
        {
            root.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var panel = BuildWidgetOffer(offer);
            Grid.SetRow(panel, bodyRow++); root.Children.Add(panel);
        }
        scroll.Content = sections; scroll.MaxHeight = WhatsNewLayout.BodyMaximumHeight;
        scroll.Margin = new(0, 19, 0, 0); scroll.Padding = new(0);
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        scroll.HorizontalScrollMode = ScrollMode.Disabled; scroll.VerticalScrollMode = ScrollMode.Enabled;
        scroll.ZoomMode = ZoomMode.Disabled;
        Grid.SetRow(scroll, bodyRow); root.Children.Add(scroll);

        var footer = new StackPanel { Margin = new(0, 22, 0, 0), Spacing = 8 };
        ConfigureText(error, "", 12, false, muted); footer.Children.Add(error);
        var actions = new Grid();
        actions.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        // Python1.18 keeps text at PAD while the chip/hitbox extends6px on each side.
        var link = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(6, 0, 6, 0) };
        var linkText = new TextBlock(); ConfigureText(linkText, payload.FullNotesLabel, 13, true, linkInk);
        link.Children.Add(linkText);
        link.Children.Add(new FontIcon { Glyph = "\uE8A7", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = linkInk, VerticalAlignment = VerticalAlignment.Center });
        fullNotes.Padding = new(0); fullNotes.Height = 28; fullNotes.MinHeight = 0; fullNotes.MinWidth = 0;
        fullNotes.Margin = new(-6, 0, 0, 0); fullNotes.VerticalAlignment = VerticalAlignment.Center;
        fullNotes.HorizontalAlignment = HorizontalAlignment.Left; fullNotes.Foreground = linkInk;
        fullNotes.Resources["HyperlinkButtonForegroundPointerOver"] = linkInk;
        fullNotes.Resources["HyperlinkButtonBackgroundPointerOver"] = chipHover;
        AutomationProperties.SetName(fullNotes, payload.FullNotesLabel);
        gotIt.Height = 32; gotIt.MinHeight = 0; gotIt.MinWidth = 0;
        gotIt.Padding = new(22, 0, 22, 0); gotIt.CornerRadius = new(5);
        gotIt.FontFamily = new("Segoe UI Variable Text, Segoe UI"); gotIt.FontSize = 13; gotIt.FontWeight = FontWeights.SemiBold;
        gotIt.Background = buttonFace; gotIt.Foreground = onAccent; gotIt.BorderThickness = new(0);
        gotIt.Resources["ButtonBackgroundPointerOver"] = buttonHover;
        gotIt.Resources["ButtonBackgroundPressed"] = buttonPressed;
        gotIt.Resources["ButtonForegroundPointerOver"] = onAccent;
        gotIt.Resources["ButtonForegroundPressed"] = onAccent;
        var gotItText = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ConfigureText(gotItText, payload.GotItLabel, 13, true, onAccent);
        gotItText.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        gotIt.Width = gotItText.DesiredSize.Width + 44;
        gotItChrome = new(this, gotIt, gotItText, true, gotItText);
        AutomationProperties.SetName(gotIt, payload.GotItLabel);
        link.VerticalAlignment = VerticalAlignment.Center;
        linkChrome = new(this, fullNotes, link, false);
        Grid.SetColumn(gotIt, 1); actions.Children.Add(fullNotes); actions.Children.Add(gotIt);
        footer.Children.Add(actions); Grid.SetRow(footer, bodyRow + 1); root.Children.Add(footer);

        closeButton.Width = closeButton.Height = 32; closeButton.MinWidth = closeButton.MinHeight = 0;
        closeButton.Padding = new(0); closeButton.Margin = new(0, -16, -16, 0);
        closeButton.HorizontalAlignment = HorizontalAlignment.Right; closeButton.VerticalAlignment = VerticalAlignment.Top;
        var closeGlyph = new FontIcon { Glyph = "\uE8BB", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        closeButton.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        closeButton.Foreground = muted; closeButton.BorderThickness = new(0); closeButton.CornerRadius = new(5);
        closeButton.Resources["ButtonBackgroundPointerOver"] = chipHover;
        closeButton.Resources["ButtonForegroundPointerOver"] = ink;
        closeChrome = new(this, closeButton, closeGlyph, false);
        AutomationProperties.SetName(closeButton, payload.CloseLabel);
        ToolTipService.SetToolTip(closeButton, payload.CloseLabel);
        Grid.SetRowSpan(closeButton, root.RowDefinitions.Count); root.Children.Add(closeButton);
    }

    private Grid BuildWidgetOffer(WidgetOffer offer)
    {
        var panel = new Grid
        {
            Margin = new(0, 16, 0, 0), Padding = new(14, 11, 12, 12), ColumnSpacing = 12,
            Background = chipHover, BorderBrush = dividerInk, BorderThickness = new(1), CornerRadius = new(8)
        };
        panel.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap };
        ConfigureText(title, offer.Title, 14, true, ink);
        ConfigureText(hint, offer.Hint, 12, false, muted);
        copy.Children.Add(title); copy.Children.Add(hint); panel.Children.Add(copy);

        widgetToggle = new ToggleSwitch
        {
            OnContent = "", OffContent = "", MinWidth = 0, Padding = new(0),
            VerticalAlignment = VerticalAlignment.Center, IsOn = confirmedWidget = offer.Enabled
        };
        AutomationProperties.SetName(widgetToggle, offer.Title);
        AutomationProperties.SetHelpText(widgetToggle, offer.Hint);
        widgetToggle.Toggled += WidgetToggled;
        Grid.SetColumn(widgetToggle, 1); panel.Children.Add(widgetToggle);
        BuildModePicker(panel, offer);
        return panel;
    }

    private static void ConfigureText(TextBlock text, string value, double size, bool semibold, Brush brush)
    {
        text.Text = value; text.FontFamily = new("Segoe UI Variable Text, Segoe UI");
        text.FontSize = size; text.FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal;
        text.Foreground = brush;
    }
    private void LayoutHeader()
    {
        var unlimited = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var text in new[] { eyebrow, brand, version, subtitle }) text.Measure(unlimited);
        double x = LogoSize + LogoGap;
        double baseline = eyebrow.DesiredSize.Height - 2 + Math.Max(brand.BaselineOffset, version.BaselineOffset);
        double titleBottom = baseline + Math.Max(brand.DesiredSize.Height - brand.BaselineOffset, version.DesiredSize.Height - version.BaselineOffset);
        Canvas.SetLeft(eyebrow, x); Canvas.SetTop(eyebrow, -4);
        Canvas.SetLeft(brand, x); Canvas.SetTop(brand, baseline - brand.BaselineOffset);
        // Keep the measured font/ink height; compensate its one-pixel optical
        // drop relative to Outfit e/r in physical pixels, including at125% DPI.
        Canvas.SetLeft(version, x + brand.DesiredSize.Width + 8); Canvas.SetTop(version, baseline - version.BaselineOffset + versionBaselineCorrection - 1 / (root.XamlRoot?.RasterizationScale ?? scale));
        Canvas.SetLeft(subtitle, x); Canvas.SetTop(subtitle, titleBottom - 2);
        // Align the ring/logo to the Outfit H ink and original lightning center.
        double boltBelowRing = ((291.99294929707946 + 753.015625) / 2 - 512) / 658.6038224327436;
        // The bundled Outfit Medium OS/2 cap height is700/1000 em (the H ink).
        double logoCenter = baseline - BrandSize * (.35 + boltBelowRing);
        Canvas.SetTop(logo, logoCenter - LogoSize / 2);
        header.Height = Math.Max(LogoSize, titleBottom + (subtitle.Visibility == Visibility.Visible ? subtitle.DesiredSize.Height : 0));
    }
    private void MatchVersionToWordmarkInk()
    {
        try
        {
            using var outfit = SKTypeface.FromFile(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", WhatsNewChrome.BatteryInkFontFile))
                ?? throw new InvalidOperationException("Bundled Outfit wordmark face is unavailable.");
            using var face = SKTypeface.FromFamilyName("Segoe UI Variable Display", new SKFontStyle(600, 5, SKFontStyleSlant.Upright))
                ?? throw new InvalidOperationException("Version face is unavailable.");
            using var brandFont = new SKFont(outfit, 1000);
            using var versionFont = new SKFont(face, 1000);
            brandFont.MeasureText(WhatsNewChrome.BatteryInkText, out var lowercase);
            versionFont.MeasureText(payload.Version, out var digits);
            var typography = WhatsNewChrome.MatchBatteryVersion(BrandSize, lowercase.Height, digits.Height);
            version.FontSize = typography.FontSize;
            // Battery is SemiBold. Its rounded e/r band includes the real overshoot;
            // the source keeps a common baseline, rather than aligning ink bottoms.
            brandLowercaseInkHeight = lowercase.Height * BrandSize / 1000;
            versionInkHeight = digits.Height * version.FontSize / 1000;
            versionBaselineCorrection = typography.BaselineCorrection;
            // Keep the explicit XAML Display family/weight selected above. The
            // metric face name is evidence, not a replacement font-family request.
            versionMetricsFamily = face.FamilyName;
        }
        catch (Exception exception) when (exception is System.IO.IOException or ArgumentException or InvalidOperationException)
        {
            versionMetricsError = exception.Message;
            UiEventLog.Write("What's New version ink measurement failed; retaining readable version", exception);
        }
    }
    private bool IsLightTheme()
    {
        var background = colors.GetColorValue(UIColorType.Background);
        return diagnosticTheme ?? (background.R * .299 + background.G * .587 + background.B * .114 >= 128);
    }
    private void ApplyTheme()
    {
        bool light = IsLightTheme();
        root.RequestedTheme = light ? ElementTheme.Light : ElementTheme.Dark;
        ink.Color = light ? Color.FromArgb(255, 26, 26, 26) : Color.FromArgb(255, 242, 242, 242);
        muted.Color = light ? Color.FromArgb(153, 26, 26, 26) : Color.FromArgb(153, 242, 242, 242);
        brandInk.Color = light ? Color.FromArgb(255, 27, 27, 27) : Microsoft.UI.Colors.White;
        dividerInk.Color = light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x1F, 255, 255, 255);
        chipHover.Color = light ? Color.FromArgb(0x0F, 0, 0, 0) : Color.FromArgb(0x14, 255, 255, 255);
        var accent = colors.GetColorValue(light ? UIColorType.AccentDark1 : UIColorType.AccentLight2);
        linkInk.Color = colors.GetColorValue(light ? UIColorType.AccentDark1 : UIColorType.AccentLight3);
        brandAccent.Color = BrandAccent(accent, light);
        buttonFace.Color = accent; buttonHover.Color = Mix(accent, Microsoft.UI.Colors.White, .12);
        buttonPressed.Color = Mix(accent, Microsoft.UI.Colors.Black, .12);
        onAccent.Color = ContrastInk(accent);
        normalTile.Color = light ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(9, 255, 255, 255);
        RefreshPreviews();
        logo.Source = light ? lightLogo : darkLogo;
        backing.UpdateTheme(light); surface?.UpdateTheme(light);
        gotItChrome?.Paint(); closeChrome?.Paint(); linkChrome?.Paint();
    }
    private static Color Mix(Color a, Color b, double amount) => Color.FromArgb(255,
        (byte)Math.Round(a.R + (b.R - a.R) * amount), (byte)Math.Round(a.G + (b.G - a.G) * amount), (byte)Math.Round(a.B + (b.B - a.B) * amount));
    private static Color ContrastInk(Color color)
    {
        static double Linear(byte value) { double c = value / 255d; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        double luminance = .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        return (luminance + .05) / .05 >= 1.05 / (luminance + .05) ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White;
    }
    private static Color BrandAccent(Color accent, bool light)
    {
        double r = accent.R / 255d, g = accent.G / 255d, b = accent.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double luminance = (max + min) / 2, delta = max - min;
        double saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * luminance - 1));
        double hue = delta == 0 ? 0 : max == r ? ((g - b) / delta + (g < b ? 6 : 0)) / 6 : max == g ? ((b - r) / delta + 2) / 6 : ((r - g) / delta + 4) / 6;
        if (!light) luminance = .76;
        saturation *= .8;
        double chroma = (1 - Math.Abs(2 * luminance - 1)) * saturation;
        double secondary = chroma * (1 - Math.Abs(hue * 6 % 2 - 1)), m = luminance - chroma / 2;
        var (red, green, blue) = (hue * 6) switch
        {
            < 1 => (chroma, secondary, 0d), < 2 => (secondary, chroma, 0d), < 3 => (0d, chroma, secondary),
            < 4 => (0d, secondary, chroma), < 5 => (secondary, 0d, chroma), _ => (chroma, 0d, secondary)
        };
        return Color.FromArgb(255, (byte)Math.Round((red + m) * 255), (byte)Math.Round((green + m) * 255), (byte)Math.Round((blue + m) * 255));
    }
}
