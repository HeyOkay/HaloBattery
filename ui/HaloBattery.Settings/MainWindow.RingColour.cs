using HaloBattery.Core.Rendering;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // Keep WinUI's keyboard-accessible wheel. A full ColorPicker also updates the
    // hidden RGB/HSV inputs, gradient and preview on every ColorChanged event.
    private Flyout RingColourFlyout(Func<uint> current, Action<uint> accept)
    {
        var wheel = new ColorSpectrum
        {
            Shape = ColorSpectrumShape.Ring, Components = ColorSpectrumComponents.HueSaturation,
            Width = 224, Height = 224, HorizontalAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetName(wheel, T("settings.ring_color_pick"));
        var brightness = new Slider { Minimum = 0, Maximum = 255, StepFrequency = 1, LargeChange = 16,
            IsThumbToolTipEnabled = false };
        AutomationProperties.SetName(brightness, T("settings.ring_brightness"));
        var sample = new SolidColorBrush();
        var preview = new Border { Background = sample, Width = 64, CornerRadius = new(6),
            BorderBrush = LineBrush, BorderThickness = new(1) };
        var hex = new TextBox { MaxLength = 7, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        AutomationProperties.SetName(hex, "HEX");
        var ok = Button(T("rename.ok"), true, primary: true);
        var cancel = Button(T("rename.cancel"), true);
        ok.HorizontalAlignment = cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        var panel = new StackPanel { Width = 252, Spacing = 10 };
        panel.Children.Add(wheel);
        panel.Children.Add(brightness);
        panel.Children.Add(Pair(preview, hex, GridLength.Auto));
        panel.Children.Add(Pair(ok, cancel, new(1, GridUnitType.Star)));
        var flyout = new Flyout { Content = panel };

        bool syncing = false, editing = false;
        uint? pointer = null;
        uint draft = 0;
        var hexUpdate = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        void SyncHex()
        {
            hexUpdate.Stop();
            syncing = true;
            try { hex.Text = RingColorSettings.Hex(draft); }
            finally { syncing = false; }
        }
        void Load(uint rgb)
        {
            syncing = true;
            try
            {
                draft = rgb;
                var color = Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                wheel.Color = color;
                brightness.Value = Math.Max(color.R, Math.Max(color.G, color.B));
                sample.Color = color;
            }
            finally { syncing = false; }
        }
        // ColorSpectrum handles pointer events internally. Observe even
        // handled events so capture loss, touch and release all finish edits.
        // Avoid reformatting and laying out a TextBox during pointer capture.
        void BeginDrag(object sender, PointerRoutedEventArgs args)
        {
            if (!editing) return;
            pointer = args.Pointer.PointerId;
            hexUpdate.Stop();
        }
        void EndDrag(object sender, PointerRoutedEventArgs args)
        {
            if (pointer != args.Pointer.PointerId) return;
            pointer = null;
            if (editing) SyncHex();
        }
        wheel.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(BeginDrag), true);
        wheel.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(EndDrag), true);
        wheel.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(EndDrag), true);
        wheel.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(EndDrag), true);
        hexUpdate.Tick += (_, _) => SyncHex();
        hex.GotFocus += (_, _) => { if (hexUpdate.IsEnabled) SyncHex(); };
        hex.TextChanging += (_, _) =>
        {
            if (syncing || !editing) return;
            hexUpdate.Stop();
            string text = hex.Text.Trim();
            if (text.Length == 6) text = "#" + text;
            ok.IsEnabled = RingColorSettings.TryParseHex(text, out uint rgb);
            if (ok.IsEnabled) Load(rgb);
        };
        wheel.ColorChanged += (_, args) =>
        {
            if (syncing || !editing) return;
            var color = args.NewColor;
            draft = (uint)(color.R << 16 | color.G << 8 | color.B);
            sample.Color = color;
            if (!ok.IsEnabled) ok.IsEnabled = true;
            // Keep at most one pending text update. OK always reads the latest
            // draft, including a release and click within the same frame.
            if (pointer is null && !hexUpdate.IsEnabled) hexUpdate.Start();
        };
        brightness.ValueChanged += (_, args) =>
        {
            if (syncing || !editing) return;
            var hsv = wheel.HsvColor;
            hsv.Z = (float)(args.NewValue / 255);
            wheel.HsvColor = hsv;
        };
        void Confirm()
        {
            if (!editing || !ok.IsEnabled) return;
            editing = false;
            hexUpdate.Stop();
            accept(draft);
            flyout.Hide();
        }
        ok.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => flyout.Hide();
        hex.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; Confirm(); }
        };
        flyout.Opening += (_, _) =>
        {
            Load(current());
            SyncHex();
            ok.IsEnabled = true;
            editing = true;
        };
        flyout.Closed += (_, _) => { editing = false; pointer = null; hexUpdate.Stop(); };
        return flyout;

        static Grid Pair(FrameworkElement left, FrameworkElement right, GridLength width)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new() { Width = width });
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            return row;
        }
    }
}
