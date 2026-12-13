# Sound Isle

## Sound Isle · Windows 4.0

The window is a panoramic scene. Keep the top row for landscape and window controls. The lower left holds the selected device, the center holds transport controls, and the lower right holds the sleep timer and immersion switch. Keep track metadata against the shaded part of the water. The miniature player keeps track, time, and transport controls visible.

`tools/Horizon` generates three skies, distant terrain and water from deterministic noise, reflection and color functions. The native WPF scene builds the lighthouse, cottages, trees, rocks, jetty and sailing boat as triangle meshes. The bird and light layer uses the projected lantern position. Map playback time to the boat's path between 11.5% and 57% of the view width. Keep preview gestures local until release and cancel pending input on source changes.

Stop foreground rendering while minimized, out of focus, in static or miniature mode, or with a panel open. The timer and transport remain independent from rendering. The local soundscapes opt into playback and never use the LAN command path.

## Mobile and macOS

Android draws the coast in a native Canvas. Apple platforms share SwiftUI views in `shared/Coast.swift` and `shared/SoundIsle.swift`. In portrait, reserve space for the title, transport and device controls. Crop the sky around the sun, put the lighthouse at 85% of the width and keep the sail clear of the jetty. Short landscape layouts place device controls at the top. Wide windows center transport between the device picker and timer.

The three scenes share the JPEG skies from `windows/Scenes`. The exporter projects the same island mesh and sail used by WPF onto transparent layers, with a waterline at 400 of 480 design units and the lantern 299 units above it. Each platform animates the beam, birds and sail independently. Honor reduced motion, background state and the static-scene preference.

The original loops are 96 seconds long. Windows synthesizes and caches them at first use. Other platforms bundle AAC encodings from the same deterministic composer. The loops stay on the local device and never autoplay at launch.

## Regeneration

From the repository root on Windows with .NET 8, run `dotnet run --project tools/Horizon -c Release` to regenerate the sky plates and Windows icon. Run `dotnet run --project tools/ExportIsle -c Release` for the native layers and launcher icons. Append `-- C:\path\to\ffmpeg.exe` to regenerate the audio tracks too.
