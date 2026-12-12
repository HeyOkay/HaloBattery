# Bundled Google Sans derivatives - Stage 4.2d

These are modified static subsets of the official Google Sans variable source pinned in SOURCE.json. They are not a separately sourced Google Sans Text family.

- GoogleSans-400.ttf / GoogleSans-500.ttf / GoogleSans-700.ttf: UI opsz17 (the actual fvar minimum), GRAD0, real weights400/500/700, Latin/Cyrillic and symbols; ttfautohint1.8.4 Windows-compatible hints, ppem8..48, qsq, hinting limit48; gasp symmetric gridfit/smoothing retained.
- GoogleSans-Display-500.ttf: accepted opsz18 Medium outlines/advances retained, with a resource-only HaloBattery Display family identity to avoid colliding with UI Medium. This is the same Google Sans design, not another downloaded font.
- U+2212 is added to UI subsets from the pinned input. U+202F is absent upstream; system fallback remains required. Full available Latin/RU/UK/KK coverage is retained.

Copyright, exact pinned OFL1.1 and TRADEMARKS notices ship with the assets. The copyright header declares no RFN; modifying/autohinting does not require renaming the UI family. There is no Google endorsement. Typeface source, tool versions, options, output names/hints and SHA-256 are in SOURCE.json.

The historical preparation recipe is identified by its SHA-256 in SOURCE.json. Tool versions, options, source URLs and output hashes are retained there. The application consumes the reviewed font bytes; no font-generation tool is required for application builds.
