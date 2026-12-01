# Battery history flyout fonts

Google Sans Regular (400) and Medium (500), licensed under the bundled SIL
Open Font License 1.1. See `TRADEMARKS.md` for the upstream naming statement.
No Reserved Font Name is specified. Font use does not imply Google sponsorship.

These are static TrueType derivatives of the official Google Fonts asset pinned
in `SOURCE.json`. The preparation fixes optical size 18 (upstream default),
grade 0, and weight 400/500. It retains all upstream glyphs in the listed Latin,
Cyrillic, Greek, combining-mark and common-symbol ranges, rather than only the
characters in a sample card. Both fonts cover the supported Latin/Cyrillic UI
languages, including Ukrainian and Kazakh. Unsupported scripts and arbitrary
device names outside this coverage require native system font fallback. CJK is
not included. The WinUI card always selects the packaged Google Sans first,
followed by Microsoft YaHei UI, Microsoft JhengHei UI or Yu Gothic UI for the
corresponding locale (Segoe UI otherwise). Only unsupported characters use the
fallback; Latin names, numbers and punctuation keep Google Sans in every locale.

WinUI loads the fonts directly from `ms-appx:///Assets/DayFonts/`. The 500 face
has legacy family name `Google Sans Medium`; its typographic family is Google
Sans. No system-wide or private GDI font installation is required.

The static faces contain offline hints from ttfautohint 1.8.4. The selected
`qsq` mode uses quantized grayscale stems, with the default small-size x-height
boost through 14 PPEM. It was compared in the actual WinUI card against unhinted
and softer variants. Hinting changes rasterized positions at small sizes, while
the font names, outlines, coverage and advance/bearing metrics remain unchanged.
It does not enable ClearType in WinUI.

To reproduce, use fontTools 4.60.1 and the verified portable ttfautohint 1.8.4
as preparation-only tools. Download the pinned `input_url` and portable release
from `SOURCE.json` to explicitly chosen development folders, then:

```
python generate.py PATH_TO_PINNED_VARIABLE_TTF OUTPUT_DIRECTORY --autohint PATH_TO_TTFAUTOHINT_EXE
```

The recipe performs no network access and rejects different source/tool SHA-256
values or tool versions. It instances/subsets first, adds the pinned hints,
normalizes timestamps to the pinned source and verifies preservation of names,
outlines, cmap and metrics. Output hashes and coverage are in `SOURCE.json`.
Independent runs must produce identical output bytes. Neither preparation tool
is needed by the application or its normal build; the original 5 MB variable
font and the portable executable are not bundled.

The original Google Sans OFL continues. `TTFAUTOHINT-COPYING.txt` retains the
upstream generated-bytecode exception: that bytecode can be copied, distributed
and modified without the FTL/GPL conditions applying to it. The preparation tool
itself remains covered by its upstream licenses and is not shipped with the app.
