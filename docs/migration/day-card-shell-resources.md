# Battery card shell reference

The reference is the lower/footer surface of Windows Quick Settings. Values
were read from installed Windows build 26300.9974, rather than inferred from a
screenshot. No Windows binaries or compiled XAML are redistributed.

`Windows.UI.ShellCommon.pri`, resource
`Files/QuickActions/ControlCenter/controlcenterstyles.xbf`, defines:

| Resource | Value |
| --- | --- |
| ControlCenterWidth | 360 DIP |
| ControlCenterMargin | 0, 0, 2, 12 DIP |
| VisibleAnimationDuration | 250 ms |
| CollapsedAnimationDuration | 167 ms |
| VerticalVisibleAnimationDuration | 167 ms |
| VerticalCollapsedAnimationDuration | 167 ms |
| ControlCenterPanelBorderBrush | SurfaceStrokeColorDefaultBrush |
| ControlCenterPanelBorderThickness | 1 DIP; high contrast 2 DIP |
| ControlCenterPageShadow | Default ThemeShadow |
| ShellSurfaceBackgroundBrush | AcrylicInAppFillColorBaseBrush |

The installed Windows App Runtime `Microsoft.UI.Xaml.Controls.pri` defines:

| Material property | Dark | Light |
| --- | --- | --- |
| Tint | #202020 | #F3F3F3 |
| Tint opacity | 0.5 | 0 |
| Luminosity opacity | 0.96 | 0.9 |
| Fallback | #1C1C1C | #EEEEEE |
| SurfaceStrokeColorDefault | #66757575 | #66757575 |
| OverlayCornerRadius | 8 DIP | 8 DIP |

Quick Settings applies `LayerOnAcrylicFillColorDefaultBrush` to the upper
content rows, excluding the footer. The card therefore uses base acrylic
without that white overlay. A `DesktopAcrylicController` applies these material
parameters to the card's `SystemBackdropElement`. Its managed backdrop class
registers its WinRT interfaces for NativeAOT. The configuration keeps the
material active through deactivation and dismissal.

The external backdrop also needs `ExternalBackdropBorderMode=Soft`. Its default
`Hard` mode clips rounded corners without proper edge coverage, even when the
placement visual uses soft borders. The pinned runtime exposes
`IContentExternalBackdropLink`; the stable managed SDK does not yet project it.
The small optional interop queries that interface before using its documented
property. Its IID and method order were checked against the official
`Microsoft.WindowsAppSDK.InteractiveExperiences` 2.1.10-experimental WinMD, used
only for inspection. This does not add an experimental runtime dependency.

The card's 5-second hidden-window cache is an application policy that bounds
RAM use while supporting rapid reopening. It is not a claim about Windows'
private cache lifetime. Compiled shell resource names do not establish that
lifetime. Likewise, a ThemeShadow resource alone does not establish an HWND's
native shadow geometry; visual validation must inspect the rendered result.
