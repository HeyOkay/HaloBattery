using HaloBattery.Core.Rendering;

namespace HaloBattery.Core.Presentation;

/// <summary>
/// When this changes, Settings redraws the open Iconify gallery's thumbnails. It holds everything the
/// thumbnails are drawn from: the selected device's state, the taskbar theme, the low threshold, the ring
/// settings and the ring colour the tray resolved. With "Ring colour: Windows accent colour" an accent
/// change alters only that last part, so it must be in the key (#590 review).
/// </summary>
public static class IconCatalogPreviewSignature
{
    public static string Build(int? level, bool? charging, bool online, int? lowOverride, bool paused, bool lightTaskbar,
        string low, string ringStyle, string ringMode, string ringCustom, RingColor resolvedRing) =>
        string.Join("|", level, charging, online, lowOverride, paused, lightTaskbar, low, ringStyle, ringMode, ringCustom,
            RingColorSettings.PreviewKey(resolvedRing));
}
