using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinRT;

namespace HaloBattery.Settings;

// A managed WinRT-derived type crosses the native ABI here. Generate its AOT
// vtable explicitly, including the SystemBackdrop virtual overrides.
// https://github.com/microsoft/CsWinRT/blob/master/docs/aot-trimming.md
[WinRT.GeneratedWinRTExposedType]
internal sealed partial class SurfaceMaterial : SystemBackdrop
{
    private bool light;
    // Calibrated against the literal old ACCENT_POLICY(4,2,#99...) on the
    // same HWND/background. These APIs use different opacity models; .60/.10
    // is not visually equivalent to an alpha-0x99 SWCA tint.
    private float TintOpacity => light ? .30f : .55f;
    private float LuminosityOpacity => light ? .90f : .94f;
    private bool targetAttached;
    private bool suspendedForProbe;
    private ICompositionSupportsSystemBackdrop? connectedTarget;
    private XamlRoot? connectedRoot;
    internal int ConnectionCount {get;private set;}
    internal int ThemeUpdateCount {get;private set;}
    private bool retiring;
    internal void Retire()=>retiring=true;
    private DesktopAcrylicController? controller;
    private Windows.UI.Composition.Compositor? fallbackCompositor;
    private Windows.UI.Composition.CompositionColorBrush? fallback;
    internal bool AcrylicEnabled => targetAttached && controller?.State == SystemBackdropState.Active;
    internal ShellMaterialDiagnostics Diagnostics => new(AcrylicEnabled, controller?.Kind.ToString() ?? "Fallback",
        controller?.TintColor.ToString() ?? (light ? "#FFF3F3F3" : "#FF202020"),
        controller?.TintOpacity ?? TintOpacity, controller?.LuminosityOpacity ?? LuminosityOpacity,
        controller?.FallbackColor.ToString() ?? fallback?.Color.ToString() ?? (light ? "#FFF3F3F3" : "#FF202020"),
        ConnectionCount, ThemeUpdateCount);
    internal bool SoftEdgesEnabled { get; private set; }

    internal SurfaceMaterial(bool lightTheme) => light = lightTheme;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        connectedTarget=target;connectedRoot=root;ConnectionCount++;
        UiEventLog.Write("Day owned material connected count="+ConnectionCount+" runtime="+target.GetType().FullName);
        SoftEdgesEnabled = ExternalBackdropEdges.TryEnable(target);
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().EnsureSystemDispatcherQueue();
        if (!DesktopAcrylicController.IsSupported())
        {
            fallbackCompositor = new Windows.UI.Composition.Compositor();
            fallback = fallbackCompositor.CreateColorBrush(light ? Color.FromArgb(255, 243, 243, 243) : Color.FromArgb(255, 32, 32, 32));
            target.SystemBackdrop = suspendedForProbe ? null : fallback;
            return;
        }
        controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Base,
            TintColor = light ? Color.FromArgb(255, 243, 243, 243) : Color.FromArgb(255, 32, 32, 32),
            TintOpacity = TintOpacity,
            LuminosityOpacity = LuminosityOpacity,
            FallbackColor = light ? Color.FromArgb(255, 243, 243, 243) : Color.FromArgb(255, 32, 32, 32),
        };
        ApplyConfiguration(target, root);
        if (!suspendedForProbe)
        {
            targetAttached = controller.AddSystemBackdropTarget(target);
        }
        else target.SystemBackdrop = null;
    }

    // Probe only: retain this controller and the live external link. In-app
    // Acrylic must not be evaluated over an already blurred DesktopAcrylic pass.
    internal void SuspendForProbe(bool value)
    {
        if (!DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Suspend the surface material on its UI thread.");
        if (retiring || suspendedForProbe == value) return;
        if (value)
        {
            if (connectedTarget is {} target)
            {
                if (targetAttached && controller is not null && !controller.RemoveSystemBackdropTarget(target))
                    throw new InvalidOperationException("The Acrylic controller could not suspend its target.");
                targetAttached = false;
                target.SystemBackdrop = null;
            }
            suspendedForProbe = true;
        }
        else
        {
            if (connectedTarget is {} target)
            {
                if (controller is not null)
                {
                    if (connectedRoot is {} root) ApplyConfiguration(target, root);
                    targetAttached = controller.AddSystemBackdropTarget(target);
                    if (!targetAttached) throw new InvalidOperationException("The Acrylic controller could not restore its target.");
                }
                else if (fallback is not null) target.SystemBackdrop = fallback;
            }
            suspendedForProbe = false;
        }
    }
    internal void UpdateTheme(bool value)
    {
        if(light==value)return;
        light=value;ThemeUpdateCount++;
        if(controller is not null)
        {
            controller.TintColor=light?Color.FromArgb(255,243,243,243):Color.FromArgb(255,32,32,32);
            controller.TintOpacity=TintOpacity;controller.LuminosityOpacity=LuminosityOpacity;
            controller.FallbackColor=light?Color.FromArgb(255,243,243,243):Color.FromArgb(255,32,32,32);
            if(connectedTarget is {} target && connectedRoot is {} root)ApplyConfiguration(target,root);
        }
        if(fallback is not null)fallback.Color=light?Color.FromArgb(255,243,243,243):Color.FromArgb(255,32,32,32);
        UiEventLog.Write("Day material theme updated in place light="+light+" connections="+ConnectionCount+" updates="+ThemeUpdateCount);
    }
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnDefaultSystemBackdropConfigurationChanged(target, root);
        ApplyConfiguration(target, root);
    }

    private void ApplyConfiguration(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        if (controller is null) return;
        var configuration = GetDefaultSystemBackdropConfiguration(target, root);
        // A transient shell surface keeps its material during deactivation and
        // dismissal. Other system backdrop policies still use the default configuration.
        configuration.IsInputActive = true;
        configuration.Theme = light ? SystemBackdropTheme.Light : SystemBackdropTheme.Dark;
        controller.SetSystemBackdropConfiguration(configuration);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        SoftEdgesEnabled = false;
        if (targetAttached) controller?.RemoveSystemBackdropTarget(target);
        targetAttached = false;
        controller?.Dispose();
        controller = null;
        target.SystemBackdrop = null;
        fallback?.Dispose(); fallback = null;
        fallbackCompositor?.Dispose(); fallbackCompositor = null;
        base.OnTargetDisconnected(target);
        if(retiring){target.As<IDisposable>().Dispose();UiEventLog.Write("Owned SystemBackdropElement external link closed on UI thread: "+target.GetType().FullName);}
        connectedTarget=null;connectedRoot=null;
    }
}
