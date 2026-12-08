using System.Diagnostics;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>One bounded, synchronous CPU initialization before transient surfaces
/// exist. Retains diagnostics only; every owned text context and bitmap retires.</summary>
internal static class NativeSurfaceStartupWarmup
{
    internal const int RasterWidth = 96, RasterHeight = 64;
    internal const int SampleCharacters = 19;

    internal static JsonObject Run(string? fontDirectory = null)
    {
        long started = Stopwatch.GetTimestamp();
        int draws = 0, fontsLoaded = 0;
        bool attempted = false, succeeded = false;
        string? failure = null, failureType = null;
        double registrationMs = 0, noiseMs = 0;
        string noiseStatus = "NotAttempted";
        // Called once by the native startup owner, before any window/show. A
        // later accidental call must never clear another live surface's data.
        bool occupied = NativeSurfaceText.CachedFontCount != 0 || NativeSurfaceText.CachedShapeCount != 0 || NativeSurfaceText.PhysicalScratchBytes != 0 ||
            NativeDirectWriteTextRasterizer.LiveFaceCount != 0;
        if (occupied)
        {
            failure = "Startup text initialization requires an empty transient text cache.";
            failureType = "ExistingTextResources";
        }
        else
        {
            SKTypeface? regular = null, medium = null, icons = null;
            SKSurface? surface = null;
            attempted = true;
            try
            {
                long classStarted = Stopwatch.GetTimestamp();
                NativeSkiaSurface.PreRegisterWindowClasses();
                registrationMs = Stopwatch.GetElapsedTime(classStarted).TotalMilliseconds;
                string directory = fontDirectory ?? Path.Combine(AppContext.BaseDirectory, "Assets", "DayFonts");
                regular = LoadOriginal(Path.Combine(directory, "GoogleSans-400.ttf")); ++fontsLoaded;
                medium = LoadOriginal(Path.Combine(directory, "GoogleSans-500.ttf")); ++fontsLoaded;
                icons = SKTypeface.FromFamilyName("Segoe Fluent Icons") ?? throw new InvalidOperationException("Missing Segoe Fluent Icons typeface.");
                if (!StringComparer.OrdinalIgnoreCase.Equals(icons.FamilyName, "Segoe Fluent Icons"))
                    throw new InvalidOperationException("Segoe Fluent Icons resolved to a different typeface.");
                ++fontsLoaded;
                surface = SKSurface.Create(new SKImageInfo(RasterWidth, RasterHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                    ?? throw new InvalidOperationException("Cannot create the bounded startup CPU text surface.");
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                NativeSurfaceText.Draw(canvas, "Halo Battery", regular, 13, 1, 16, SKColors.White); ++draws;
                NativeSurfaceText.Draw(canvas, "85%", medium, 36, 1, 52, SKColors.White); ++draws;
                NativeSurfaceText.Draw(canvas, "12h", regular, 11, 76, 62, SKColors.White); ++draws;
                NativeSurfaceText.Draw(canvas, "\uE946", icons, 16, 80, 16, SKColors.White); ++draws;
                // Initialize the existing PNG decoder/raster path once, retaining
                // neither its pixels nor an image/window pool after startup.
                long noiseStarted = Stopwatch.GetTimestamp();
                string noisePath = Path.Combine(AppContext.BaseDirectory, "Microsoft.UI.Xaml", "Assets", "NoiseAsset_256x256_PNG.png");
                using (var noise = NativeSurfaceNoiseAsset.Load(noisePath, out noiseStatus))
                    if (noise is not null) canvas.DrawImage(noise, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
                canvas.Flush();
                noiseMs = Stopwatch.GetElapsedTime(noiseStarted).TotalMilliseconds;
                canvas.Flush();
                succeeded = true;
            }
            catch (Exception error)
            {
                // Optional initialization must not disable the tray. Missing or
                // invalid canonical assets remain visible in these diagnostics
                // and are still handled normally by the real lazy draw path.
                failure = error.Message; failureType = error.GetType().FullName;
            }
            finally
            {
                try { NativeSurfaceText.ClearCache(); }
                catch (Exception error)
                {
                    succeeded = false;
                    failure = failure is null ? error.Message : failure + " Cleanup: " + error.Message;
                    failureType = error.GetType().FullName;
                }
                surface?.Dispose(); icons?.Dispose(); medium?.Dispose(); regular?.Dispose();
            }
        }
        return new JsonObject
        {
            ["Attempted"] = attempted, ["Succeeded"] = succeeded,
            ["ElapsedMilliseconds"] = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            ["TimingScope"] = "Startup CPU work wall time; first-click timing still begins at the actual show request",
            ["FontsLoaded"] = fontsLoaded, ["Draws"] = draws, ["SampleCharacters"] = SampleCharacters,
            ["ClassRegistrationMilliseconds"] = registrationMs,
            ["NoiseInitializationMilliseconds"] = noiseMs, ["NoiseStatus"] = noiseStatus,
            ["LiveSurfaceWindowsAfter"] = NativeSkiaSurface.LiveWindowCount,
            ["LiveShadowWindowsAfter"] = NativeSurfaceShadowLayer.LiveWindowCount,
            ["RasterWidth"] = RasterWidth, ["RasterHeight"] = RasterHeight,
            ["RasterBytes"] = RasterWidth * RasterHeight * 4,
            ["CachedFontsAfter"] = NativeSurfaceText.CachedFontCount,
            ["CachedShapesAfter"] = NativeSurfaceText.CachedShapeCount,
            ["CachedFontBytesAfter"] = NativeSurfaceText.CachedFontBytes,
            ["TextScratchBytesAfter"] = NativeSurfaceText.PhysicalScratchBytes,
            ["DirectWriteFacesAfter"] = NativeDirectWriteTextRasterizer.LiveFaceCount,
            ["FailureType"] = failureType, ["Failure"] = failure
        };
    }

    private static SKTypeface LoadOriginal(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Missing original Google Sans day font.", path);
        var face = SKTypeface.FromFile(path) ?? throw new InvalidOperationException("Cannot load original Google Sans day font: " + path);
        try { NativeSurfaceText.RegisterSource(face, path); return face; }
        catch { face.Dispose(); throw; }
    }
}
