# Bundled Google Sans derivatives - Stage 4.2d

These are modified static subsets of the official Google Sans variable source pinned in SOURCE.json. They are not a separately sourced Google Sans Text family.

- GoogleSans-400.ttf / GoogleSans-500.ttf / GoogleSans-700.ttf: UI opsz17 (the actual fvar minimum), GRAD0, real weights400/500/700, Latin/Cyrillic and symbols; ttfautohint1.8.4 Windows-compatible hints, ppem8..48, qsq, hinting limit48; gasp symmetric gridfit/smoothing retained.
- GoogleSans-Display-500.ttf: accepted opsz18 Medium outlines/advances retained, with a resource-only HaloBattery Display family identity to avoid colliding with UI Medium. This is the same Google Sans design, not another downloaded font.
- U+2212 is added to UI subsets from the pinned input. U+202F is absent upstream; system fallback remains required. Full available Latin/RU/UK/KK coverage is retained.

Copyright, exact pinned OFL1.1 and TRADEMARKS notices ship with the assets. The copyright header declares no RFN; modifying/autohinting does not require renaming the UI family. There is no Google endorsement. Typeface source, tool versions, options, output names/hints and SHA-256 are in SOURCE.json.

The reproducible preparation script for the current assets is:
D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/generate-hinted.py
Its SHA-256 is recorded in SOURCE.json. It runs the specifically authorized fonttools4.60.1 and ttfautohint1.8.4 from that D: evidence folder. Both are build-only tools, not application dependencies. Inputs, candidate modes, hinting/metadata logs and comparisons are retained alongside.

The protected generate.py is unchanged and remains the historical opsz18, unhinted recipe. It does NOT generate the Stage4.2d hinted assets; do not treat it as the current recipe.
