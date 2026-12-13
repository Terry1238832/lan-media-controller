# Sound Isle

## Sound Isle · Windows 4.0

The window is a panoramic scene. Keep the top row for landscape and window controls. The lower left holds the selected device, the center holds transport controls, and the lower right holds the sleep timer and immersion switch. Keep track metadata against the shaded part of the water. The miniature player keeps track, time, and transport controls visible.

`tools/Horizon` generates three skies, distant terrain and water from deterministic noise, reflection and color functions. The native WPF scene builds the lighthouse, cottages, trees, rocks, jetty and sailing boat as triangle meshes. The bird and light layer uses the projected lantern position. Map playback time to the boat's path between 11.5% and 57% of the view width. Keep preview gestures local until release and cancel pending input on source changes.

Stop foreground rendering while minimized, out of focus, in static or miniature mode, or with a panel open. The timer and transport remain independent from rendering. The local soundscapes opt into playback and never use the LAN command path.

## Windows 3.5 (historical)

The left column contains the device list, manual connection, local address and settings. Below 730 logical pixels the device picker moves above the player. The selected device owns one deck and retains its selected source while that source is available.

The dark green sidebar (#193A34) contrasts with a warm paper surface (#F8F6EF). The wooden plinth, record, label, arm and meter use scalable WPF drawing layers. The needle indicates elapsed track percentage. The amber light follows playback. Rotation and arm motion stop when the window loses focus, is minimized or is hidden. A paused deck releases its frame callback once the arm parks.

## Original cross-platform design (v3.3)

Inspired by curated editorial and tactile craft systems in `VoltAgent/awesome-design-md` (Anthropic/Claude warm ivory paper, Oura editorial serif pairing, PostHog physical keycap tactility) and Braun/Dieter Rams acoustic hardware.

## Visual Thesis
A warm, tactile, analog-inspired listening console on ivory rag paper (`#F4EFE6`). Rejects generic cold blue-and-white SaaS templates in favor of physical craft: a live spinning vinyl turntable platter with an articulated tonearm per device, editorial serif track typography, precision brass-and-terracotta vernier tape scrubbing, and sculpted physical keycap transport controls.

## Color Tokens
- **Canvas (Warm Rag Paper)**: `#F4EFE6`
- **Deck Surface (Warm Ivory Card)**: `#FFFDF8` -> `#FBF8F1` subtle vertical paper sheen
- **Recessed Well (Oat Linen)**: `#ECE5D8`
- **Hairline Border (Warm Sand)**: `#E2DACB` (active playing border: `#D99375`)
- **Primary Ink (Deep Espresso)**: `#1C1917`
- **Secondary Ink (Warm Stone)**: `#635C52`
- **Muted Ink (Ash Linen)**: `#968E82`
- **Primary Accent (Terracotta Coral)**: `#D9653B` (light `#E7815A`, deep `#BC4D26`)
- **Online Status Accent (Botanical Sage)**: `#4B8361`
- **Vinyl Platter**: `#221F1D` matte espresso charcoal with `#2F2B28` engraved grooves & warm specular highlight

## Typography
- **Track Hero Title**: Editorial Serif (`Georgia` / SF `New York` / Android `Typeface.SERIF`) — `18.5–19pt`, crisp contrast in `#1C1917`
- **UI & Hardware Meta**: Clean Sans (`Segoe UI Variable` / `SF Pro` / `Roboto`), quiet uppercase tracked metadata (`11pt`)
- **Timecodes & LAN IP**: Tabular Monospace (`Consolas` / `.monospacedDigit()` / `tnum`) — zero horizontal jitter

## Motion & Strict Foreground-Only Lifecycle
- **Vinyl Platter**: Smooth 33⅓ RPM rotation (`~110°/sec` calm visual cadence) ONLY when playing and window/app is in active foreground.
- **Articulated Tonearm**: Spring-damped pivot from parked resting angle (`-26°`) onto the vinyl groove (`+3°`) when playback starts; pivots cleanly back to rest when paused.
- **Vernier Tape Scrubber**: 45 rhythmic precision ticks (every 5th tall, cosine fade-out on outer 18%), exponentially damped ivory-and-terracotta playhead puck.
- **Background Zero-Load Guarantee**: Moving to background / tray / menu bar / minimized immediately cancels all 60fps frame callbacks, stops UI timers, and unmounts animated deck views while keeping low-power LAN sync sockets alive.
