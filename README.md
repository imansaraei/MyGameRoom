# My Game Room (v2.0)

Standalone **Meta Quest 3 / 3S** Mixed Reality living cinema & interactive room-lighting app built on the foundation of **CineHDMI** (`com.mygameroom.app` installs side-by-side alongside `CineHDMI`).

## What's New in v2.0.2

- **Per-Frame Slideshow Photo Picker:** Open **Frames → Slideshow** (or tap **Pick** on any frame) to choose the exact subset of photos for that individual frame using a paginated 2×4 visual thumbnail grid with `IN` / `OUT` badges, **All**, and **None** buttons.
- **Locked Frame Aspect Ratio & Crop During Slideshows:** When a frame cycles through portrait, square, or landscape photos during a slideshow, the frame's physical aspect ratio, size, zoom, pan, and filter stay completely locked — each incoming photo cover-fits cleanly with zero stretching or frame resizing.
- **Per-Frame Wall Distance Slider:** Fine-tune how far each individual frame sits off the wall (`-5.0 cm` to `+30.0 cm`) right inside **Frames → Frame**.

## Included from v2.0.1

- **Pure Colors When Menu Closes + 2.0 cm Rounded Glass & Oak Wood Grain Frames:** Fixed the lingering selected-frame color washout and orb selection halo after closing the menu. Hang up to **12** resizable pictures on any scanned wall — **Borderless** (default, flush zero-bezel print straight on the wall), **Glass** (exact 2.0 cm thick rounded optical glass slab matching the Cinema Screen, with zero forced photo glare and the user-controlled Ambilight Spill Reflection slider), **Black**, **Oak** (procedural Warm Oak wood grain), and **Gallery White** (with inner mat). Each reflects live room Ambilight spill with zero extra GPU light loops.
- **Per-Frame Slideshow:** Enable **Slide: ON** independently on any specific frame and cycle the interval (`5s / 15s / 30s / 60s / 5m`) to rotate smoothly through your local photo library with zero stutter or disk-write spikes.
- **Live Non-Destructive Image Cropping & Photo Filters:** Open **Frames → Crop / FX** to switch aspect ratios (`Auto`, `1:1`, `4:3`, `16:9`, `3:4`, `9:16`), **Zoom** (`1.0x–4.0x`), **Pan X / Y**, and apply **8 GPU photo filters** (`Original`, `Vivid`, `Warm`, `Cool`, `Mono`, `Sepia`, `Duotone`, `Film Fade`) live on the wall with zero extra memory.
- **Grab-and-Move Settings Panel:** Pinch & drag the sleek bottom pill handle (or empty top header strip) to reposition the Settings Panel anywhere in your room; it smoothly rotates to face you.
- **Built-in Wi-Fi Phone Uploader (QR Code):** Open **Frames → Phone QR**, toggle **Wi-Fi Upload: ON**, and scan the QR code with your phone on home Wi-Fi (no Google login or app needed). Supports JPG, PNG, WebP, and iPhone HEIC (automatically resized to crisp JPEG on your phone and stored locally on Quest 3).
- **Local Folder Loading:** Automatically scans your headset's `Frames/` folder and `/sdcard/Pictures/MyGameRoom`.

## Phase 1 Features (Included)

- **Unified 24-Light Per-Light Engine:** Expands Ambilight from 10 fixed zones to **24 simultaneous lights** (`10` screen edge zones + up to `14` custom placed room lamps) inside a single GPU pass with zero URP light-loop overhead.
- **Placeable Orbs, Bulbs & Wall Pucks:** Spawn glowing **Orbs**, frosted **Bulbs**, or flat **Wall Pucks** anywhere in your room — snapped onto scanned walls, ceiling, floor, tables, or floating freely in space.
- **Link Any Lamp to Any Point on the Screen:** Upgraded `AsyncGPUReadback` sampler (`32×18`, 25 Hz) lets you point at **any exact spot** on a flat or curved HDMI screen to tether a lamp's color dynamically (with a live curved Bezier preview), or switch it to a fixed mood color (`Warm`, `Gold`, `Cyan`, `Pink`, `Violet`, `White`).
- **Individual Visual Settings per Light:** Every screen zone (`TL1..BR2`) **and** every custom orb/bulb/puck has its own **On/Off**, **Throw Distance** (`0.0–8.0 m`), **Glow Intensity** (`0.0–3.0x`), and **Color Smoothing** (`4%–95%`).
- **Full CineHDMI v1.0.4 Core Preserved:** Zero-extra-copy 1080p60 HDMI capture + 48 kHz audio, frameless 2.0 cm rounded optical glass screen, Fluid Glass UI, 6 hand-tracked control bubbles, fixed `TrackingSpace` hand-tracking calibration, `Off/Hard/Soft` depth occlusion, SRP Foveation locked 90 FPS, left middle-pinch Menu toggle (`0.25 s`), and right middle-pinch Hand Pointer toggle (`0.55 s`).

## Roadmap
- **Phase 1 (Current):** Unified 24-light engine, placeable Orbs/Bulbs/Pucks, arbitrary screen-point color linking, per-light visual inspector.
- **Phase 2 (Next):** Hangable wall Picture Frames + local Quest folder (`Pictures/MyGameRoom`) + built-in LAN Wi-Fi Phone Uploader (scan QR on your phone to drop photos onto walls with zero OAuth).
- **Phase 3:** Polish, extra lamp/frame styles & final v2.0 release.

## Quick Install (Quest 3 / 3S)
1. Download **`MyGameRoom-v2.0.2.apk`** from the [Releases](../../releases) page.
2. Sideload onto your Quest 3 / 3S via SideQuest, a file manager, or `adb install -r MyGameRoom-v2.0.2.apk`.
3. Allow **Connected cameras**, **Spatial / Scene data**, and the **USB capture card** prompt on first launch.

## License
Licensed under the [Apache License 2.0](LICENSE). Native USB UVC/UAC capture builds on [`facebookexperimental/usb-video`](https://github.com/facebookexperimental/usb-video) (Apache 2.0).
