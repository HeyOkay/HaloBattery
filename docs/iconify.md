# Iconify custom tray pictograms

## User behavior

In **Settings > Devices**, expand **Custom icon (Iconify)** below the selected
device's controls. Search, choose a result, inspect its preview and license, then
apply it. Search results use 50-candidate pages, with round previous/next and
number buttons; unsupported SVGs are omitted after safety checks. Matching is
against reviewed icon names, including `prefix:name` queries. **Restore default icon** returns to the device's saved standard
pictogram. Selecting a standard pictogram also clears that device's custom choice.

Only the centre changes. The battery ring, colors, low-level warnings, offline
opacity, known-charge breathing and unknown-charge rotating arc use the existing
tray renderer. **Tray icons > Ring thickness** switches between the current
1-logical-pixel ring and the classic 1.625-logical-pixel ring at 16 px; pictograms
and charging behavior remain the same. The global percentage and ring-only modes keep priority; a custom
choice remains saved while either mode hides the pictogram. Candidate previews
show the actual ring with the proposed symbol, including a preview at the taskbar's
physical icon size and one at 80 physical pixels.

Search is opt-in. Normal device polling, tray animation and startup with current
caches never contact Iconify. Old selected white-only masks receive one cancellable
background upgrade only when their verified source is already stored locally.
Without it, the saved fallback remains visible; opening the catalog and choosing
an icon can download its current verified source. The collapsed catalog card
states that search downloads icons from `api.iconify.design` before browsing begins. Unchanged built-in Lucide profiles need no fetch. A selected PNG and its attribution are stored under `iconify/` in the
same data directory as `config.json`. This follows the existing portable-mode
data directory. Previously applied selections work without the network. Search, source and
preview caches exist only for the settings-window session and are discarded
when it closes. Inspecting an icon does not persist its full-size master;
applying it saves the artwork and complete attribution for offline use.
**About > Custom icon licenses** and the device catalogue expose attribution and
complete license texts, including additional notices and modifications.

## Architecture

- `src/HaloBattery.Core/Iconify/IconifyCatalogService.cs` owns the reviewed
  registry, verified downloads, attribution and persistent offline selections.
- `IconifyCatalogSearch.cs` supplies bounded search, batched fetching, progressive
  replies and cancellation. `IconifyGalleryRenderer.cs` renders small previews
  without constructing a full selected-icon master for every search result.
- `IconifySvgMaster.cs` validates the static SVG subset, measures actual ink and
  prepares monochrome, fixed-color or mixed-theme artwork using Svg.Skia and Skia.
- Core's tray and Settings renderers composite verified artwork inside the ring.
  The tray host owns durable configuration writes through profile-isolated IPC;
  WinUI consumes preview data rather than loading remote SVG directly into XAML.

Network access, source validation and rasterization run outside UI dispatch and
tray model locks. Session caches and workers are bounded and cancelled when the
catalog closes. Applied icons and their complete license evidence use a separate
persistent asset store, so existing selections remain available offline.
Search matches reviewed icon names rather than remote keyword tags. Unit tests
use no network or hardware; live API timings are separate checks.

## API constraints

The client uses official collection metadata and batched
`/{prefix}.json?icons=...` requests at `https://api.iconify.design`.
The API has no commercial-use filter. The
[documented search API](https://iconify.design/docs/api/search.html) describes a
maximum of 999, but the public deployment was observed returning at most 128
on 2026-11-14. Its `start` slices an already limited prefix and must be smaller
than `limit`; it cannot retrieve the rest of a large result set. See the
[official 3.2.0 search handler](https://github.com/iconify/api/blob/407792e2bc59eaf5cc683496c688733b5aa14ba3/src/http/responses/search.ts#L52-L95).
The 128 value is an observed deployment limit, not a claim about that source's
published default. Local matching over the authenticated reviewed names avoids
this cap and provides stable page numbers and exact candidate totals. SVG safety
and live source/license checks still run before a symbol can be displayed or used.
New or changed upstream artwork requires registry review.

Queries are debounced in WinUI. HTTPS requests retain response-size limits,
timeouts, cancellation checks and `429` backoff, with at most four concurrent
requests across foreground and background work. A settings session sends bounded
HTTPS requests through the configured .NET HTTP client and its proxy settings. Connections close
with the session; redirects remain rejected. One metadata-only response can
verify all collections; SVG downloads remain limited to needed pages. First-time
pages depend on network speed; prepared neighbors and revisited pages reuse RAM.
The service has no assumed availability guarantee or invented fixed quota; see
the [official API documentation](https://iconify.design/docs/api/).

## License policy

The mandatory allowlist covers 207 verified collections with 400,056 approved
icon names and full source hashes. MIT, Apache 2.0, ISC, BSD, CC0 and CC BY grants
are included where their actual artwork scope and notices are confirmed.
Attribution-required licenses remain eligible. All 276 collections in the pinned
Iconify snapshot have an explicit decision in
`assets/iconify/audit_report.json`; 69 remain excluded for unverified,
restricted or ambiguous artwork rights, unsupported license obligations. There is no six-collection cap or user bypass switch. There are no independent
brand, logo, Bluetooth, filename or category exclusions. Copyright-license scope
exceptions and unverified per-icon grants remain excluded on that basis alone.
Historical `provenance.excluded_names` fields are retained to keep old cached
proof intact; `current_policy` states the current license-only rule.

`registry.json.gz` stores the reviewed actual license texts and provenance. Each
`manifests/<prefix>.json.gz` contains approved names and full canonical SHA-256
hashes, and is authenticated by the metadata registry. Only used manifests enter
a bounded LRU cache (up to eight collections / 100,000 names). No SVG bodies are
bundled. Runtime packaging includes metadata and hash manifests; duplicate
plaintext legal exports and developer audit inputs remain in source.

API license labels and actual artwork grants can differ. Where reviewed upstream
terms resolve that difference, `api_license` retains the API identity for drift
checks while `license` records the actual artwork license displayed and saved.
Unknown or unsafe SVGs remain excluded. This catalogue policy is not a universal
legal guarantee covering every possible use or trademark right.

The upstream legal sources and reviewed decisions are recorded in
`assets/iconify/audit_sources.json` and `audit_report.json`; adjacent LICENSE
files preserve the actual texts. In particular, Codicons' icons/content are CC BY 4.0 while repository code
is MIT, and Lucide has embedded Feather-derived exceptions. Simple Icons and
mixed-license Material Design Icons are not blanket-approved from their top-level
labels. Review actual upstream license scope and extra notices before adding a
collection or updating pins. Registry updates require a separate source and
license review, refreshed hashes and the Iconify contract tests; the app never
regenerates this reviewed data during startup.

Each asset saves the author, collection, icon source, source hash, acquisition
time, upstream revisions, full license/NOTICE and a modification statement
(theme recoloring only for monochrome icons, preserved fixed colors, scaling and
rasterization). New selections must match the current reviewed registry. Saved
v2 selections instead bind their complete selection-time evidence and PNG hash
to the immutable ID in `config.json`. They remain usable offline if a later
registry changes or removes the artwork or its metadata. Browsing lookup files
are disposable and are not needed to load a selected icon.

Older selections are sealed locally into this format only while their original
evidence still matches the reviewed registry. Their pixels are preserved. If an
older selection is already unverifiable, or its files are missing or damaged,
the configured choice and remaining files are retained. A localized startup
warning and the device's catalog card explain the temporary default icon and
offer choosing the icon again or restoring the default. A read-only profile
keeps any still-verifiable old selection even if migration cannot be saved.
These integrity checks do not protect against an attacker replacing both the
configuration and the saved asset.

## SVG limits and rendering

A bounded XML static subset permits groups, paths and basic shapes, transforms,
solid fills/strokes, opacity and fill rules. DTDs/entities, scripts/events,
external resources, URLs, `use`, embedded images/fonts, text, styles, gradients,
filters, masks, clipping and animation are rejected before Svg.Skia receives them.
Byte, depth, node, path-operation and numeric limits also apply. The verified SVG's effective paints select the mode, independently of collection
labels: symbols painted only with `currentColor` follow the taskbar foreground; fixed-color artwork
keeps its RGB; mixed artwork preserves fixed colors while `currentColor` follows
the taskbar. A single explicit color (including black or white), implicit SVG black and black/white contrast artwork
are preserved too. Color pixels are not dimmed by the neutral-ink opacity; the
existing offline device opacity still applies.

New assets retain canonical source data in `source.json`, checked against the
reviewed full source hash before reuse. This enables future renderer upgrades
offline. The v3 cache uses L1024-square monochrome masters, RGBA1024-square fixed
color masters, or paired black/white-currentColor RGBA masters in one 2048×1024 PNG.
The pair shares exact alpha and placement, preserving occlusion and opacity.
Catalog master RAM is capped at 64 MiB plus separately held active selections.

Conservative geometry bounds include strokes and transforms, followed by two
real-alpha raster passes to remove empty viewBox margins. The ink is centered
and uniformly fitted to the established 11 / 16 maximum ink span and 5.9 / 16 radial budget, preserving
clearance from the ring. A separate draw-time placement pass compensates for
asymmetric alpha coverage with a small bounded translation, preserving the
existing scale, source colors and stored PNG masters. Balanced artwork stays
in place; translations that would violate the safe circle are refused. The
same pass applies to catalogue previews and offline selections. The 13 already
bundled Lucide symbols reuse the exact
existing per-size masks, coverage and reviewed optical placement, so choosing
`lucide:mouse` produces the same pixels as the standard mouse. Other names use
the general real-ink fitting policy. Previously saved v1 masters are validated
against their original evidence and refitted offline without modifying their
stored PNG or losing selections. Physical-size coverage sampling and theme/offline
opacity follow the existing tray conventions. Highly detailed source artwork
may still be less legible at 16 pixels; the actual-size preview lets the user
judge it before applying.

The C# renderer uses the bundled Skia/Svg.Skia native dependency tree. Keep its
registry metadata, hash manifests, graphics libraries and license notices with
the published executable; see [Building](building.md). No browser or Python SVG
package is required.
