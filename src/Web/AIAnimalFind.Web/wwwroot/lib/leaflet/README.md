# Leaflet 1.9.4 (vendored)

Leaflet is shipped from this site itself (no CDN, no new `script-src`; ADR-0019). The files below are **unchanged copies** from the
published npm package `leaflet@1.9.4` (BSD-2-Clause, see `LICENSE`). Do not edit them: update by replacing them from a newer
package and re-recording the hashes here.

- Source: <https://registry.npmjs.org/leaflet/-/leaflet-1.9.4.tgz>, the `package/dist/` folder and `package/LICENSE`.
- Registry integrity of the tarball (from `https://registry.npmjs.org/leaflet/1.9.4`):
  - `shasum` (SHA-1): `23fae724e282fa25745aff82ca4d394748db7d8d`
  - `integrity` (SHA-512): `sha512-nxS1ynzJOmOlHp+iL3FyWqK89GtNL8U8rvlMOsQdTTssxZwCXh8N2NB3GDQOL+YR3XnWyZAxwQixURb+FA74PA==`
  - The downloaded tarball matched both values before it was unpacked (2026-10-25).
- Only the files the site needs are copied: no source maps, no `leaflet-src.js`, no ESM build.
  (`leaflet.js` ends with a `sourceMappingURL` comment; the browser asks for the map only when developer tools are open.)

## SHA-256 of each file

| File | SHA-256 |
|---|---|
| `leaflet.js` | `db49d009c841f5ca34a888c96511ae936fd9f5533e90d8b2c4d57596f4e5641a` |
| `leaflet.css` | `a7837102824184820dfa198d1ebcd109ff6d0ff9a2672a074b9a1b4d147d04c6` |
| `LICENSE` | `53e8dc25862014e4324741ca18fbe3611e11d42ef69f59f86ea8c5389647d4cb` |
| `images/layers-2x.png` | `066daca850d8ffbef007af00b06eac0015728dee279c51f3cb6c716df7c42edf` |
| `images/layers.png` | `1dbbe9d028e292f36fcba8f8b3a28d5e8932754fc2215b9ac69e4cdecf5107c6` |
| `images/marker-icon-2x.png` | `00179c4c1ee830d3a108412ae0d294f55776cfeb085c60129a39aa6fc4ae2528` |
| `images/marker-icon.png` | `574c3a5cca85f4114085b6841596d62f00d7c892c7b03f28cbfa301deb1dc437` |
| `images/marker-shadow.png` | `264f5c640339f042dd729062cfc04c17f8ea0f29882b538e3848ed8f10edb4da` |

A unit test (`ListingScriptsTests`) recomputes these hashes from the files and compares them with this table. `.gitattributes`
marks this folder `-text` so a Windows checkout does not change line endings and break the hashes.

To verify by hand: download the tarball, check `sha1sum` and `openssl dgst -sha512 -binary | openssl base64 -A` against the values
above, unpack it into an empty folder, and run `sha256sum` on the files listed.

## Usage policies (the site must keep to them)

- OpenStreetMap tile usage policy: <https://operations.osmfoundation.org/policies/tiles/>. Standard tile server only, visible
  attribution "(c) OpenStreetMap contributors" with a link to <https://www.openstreetmap.org/copyright>, normal HTTP caching, no
  prefetch or offline use, and the browser must send a Referer (the picker pages send the site origin:
  `Referrer-Policy: strict-origin-when-cross-origin`). The map can be switched off with `Map:Enabled=false`.
- Nominatim usage policy: <https://operations.osmfoundation.org/policies/nominatim/> (the address search, not part of this folder).
  The search can be switched off with `Geocoding:Enabled=false`.

## Manual checks

The picker script (`../../js/location-picker.js`) is checked in a browser by hand, see manual check M1 in
`docs/features/FEAT-008-listings-rework/04-implementation.md`.
