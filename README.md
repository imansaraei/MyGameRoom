# My Game Room (`v2.0.2`)

A free, open-source standalone **Meta Quest 3 / 3S** Mixed Reality app that turns your living room into a responsive PlayStation / HDMI cinema & interactive lighted space — built on the zero-extra-copy Vulkan foundation of [CineHDMI](https://github.com/imansaraei/CineHDMI).

> **Download & Install (Quest 3 / 3S):** [**Download `MyGameRoom-v2.0.2.apk` (Latest Release)**](https://github.com/imansaraei/MyGameRoom/releases/latest)
> Installs side-by-side (`com.mygameroom.app`) alongside CineHDMI.

---

## What It Does

- **1080p60 HDMI Cinema Screen (`Vulkan` Zero-Extra-Copy + 48 kHz Audio):** Connect a PlayStation, PC, Nintendo Switch, or any HDMI device through a standard **USB 3.0 UVC/UAC HDMI capture card** into your Quest 3 USB-C port. Displays on a frameless **2.0 cm rounded optical glass** panel (flat or curved) locked at 90 FPS.
- **Toggleable Real-World Depth Occlusion:** Switch live between **Off**, **Hard**, and **Soft** occlusion (with optional **Hand Removal** and **Depth Bias** tuning) so your hands, controller, and people walking past naturally appear in front of the screen.
- **Unified 24-Light Ambilight & Room Orbs Engine:** Projects live screen colors onto your scanned real walls, ceiling, and floor using **10 screen-edge zones** plus up to **14 placeable Orbs, Bulbs, or Wall Pucks**. Link any lamp to **any exact spot** on the screen (with a live curved Bezier preview) or set a fixed mood color, and tune **Throw Distance**, **Glow Intensity**, and **Smoothing** individually per light.
- **Hangable Wall Picture Frames & Per-Frame Slideshows:** Hang up to **12 resizable wall frames** on any scanned wall in **5 styles** — **Borderless** (flush zero-bezel print), **2.0 cm Rounded Glass** (matching the screen), **Matte Black**, **Warm Oak** (procedural wood grain), and **Gallery White** (with inner mat).
  - **Built-in Wi-Fi Phone Uploader (QR Code):** Open **Frames → Phone QR**, turn on Wi-Fi Upload, and scan with your phone on the same Wi-Fi (supports JPG, PNG, WebP, and iPhone HEIC — no app or cloud login required).
  - **Per-Frame Slideshow Picker:** Choose which exact photos belong to each frame's slideshow (`Frames → Slideshow` / `Pick`) with customizable timers (`5s / 15s / 30s / 60s / 5m`) while keeping frame aspect ratio, size, zoom, pan, and filter locked.
  - **Live Non-Destructive Crop, Wall Distance & 8 GPU Photo Filters:** Adjust aspect ratio, zoom, pan, wall distance (`-5 cm` to `+30 cm`), Ambilight spill reflection, and 8 live GPU filters (`Original`, `Vivid`, `Warm`, `Cool`, `Mono`, `Sepia`, `Duotone`, `Film Fade`).
- **Hands-First Fluid Glass Controls:** Pinch 6 small floating glass bubbles below the screen to resize, rotate, push/pull, move, snap to a wall, or open the **grab-and-move** Settings Panel.

---

## How to Install on Meta Quest 3 / 3S

### What You Need
1. **Meta Quest 3 or 3S** with **Space Setup** scanned (Settings → Environment Setup → Space Setup) so Ambilight and wall-snapping know your walls.
2. **USB 3.0 UVC/UAC HDMI Capture Card** (USB-C or USB-A with a USB-C adapter) plugged into the Quest 3.
3. **HDMI Source (PlayStation / Console / PC):** On PlayStation, disable **HDCP** first (**Settings → System → HDMI → Enable HDCP → Off**).

### Option A — Install with SideQuest (Recommended)
1. Download **`MyGameRoom-v2.0.2.apk`** from the [**Latest Release**](https://github.com/imansaraei/MyGameRoom/releases/latest).
2. Connect your Quest 3 to your PC or phone with [SideQuest](https://sidequestvr.com/) (Developer Mode enabled).
3. Click **Install APK file from folder** and select `MyGameRoom-v2.0.2.apk`.
4. Put on your Quest 3, open **App Library → Filter (top right) → Unknown Sources**, and launch **My Game Room**.

### Option B — Install via ADB (Command Line)
```bash
adb install -r MyGameRoom-v2.0.2.apk
```

### Option C — Install Directly Inside the Headset
1. Open the Quest Browser and download **`MyGameRoom-v2.0.2.apk`** from [**Releases**](https://github.com/imansaraei/MyGameRoom/releases/latest).
2. Open any sideloaded Quest file manager (such as **Lightning Launcher** / **AnExplorer** / **Mobile VR Station**), navigate to `Downloads`, and tap `MyGameRoom-v2.0.2.apk` to install.

### First Launch Permissions
When prompted on first launch, tap **Allow** for:
- **Connected cameras** (`horizonos.permission.USB_CAMERA`) — required by Horizon OS for external USB capture cards.
- **Spatial / Scene data** — required for MRUK Ambilight wall relighting, depth occlusion, and snapping frames/screen to walls.
- **USB capture card access** — tap **OK** when your capture card is plugged in.

---

## Quick Controls Reference

| Action | Hand Tracking | Touch Controller |
|---|---|---|
| **Open / Close Settings Panel** | Left hand **Middle-finger pinch** (`0.25 s` hold) | Right **`B`** or Left **`Y`** |
| **Toggle Hand Pointer ON / OFF** | Right hand **Middle-finger pinch** (`0.55 s` hold) | — |
| **Select / Pinch UI & Bubbles** | Index-finger pinch | Right or Left **Index Trigger** |
| **Move Settings Panel** | Pinch & drag the bottom pill handle or top header strip | Trigger & drag bottom pill handle |
| **Confirm / Cancel Wall Snap or Placement** | Index pinch to confirm | **`A`** confirm / **`B`** cancel |

---

## Building from Source
- **Engine:** Unity `6000.0.85f2` (URP, Vulkan, OpenXR Single Pass Instanced + SRP Foveation)
- **SDKs:** Meta XR Core & MRUK (`210.0.0`)
- Open the `MyGameRoom/` folder in Unity 6, then run **`MyGameRoom → Build Quest 3 APK`** from the top menu bar.

---

## License
Licensed under the [Apache License 2.0](LICENSE). Native USB UVC/UAC capture builds on [`facebookexperimental/usb-video`](https://github.com/facebookexperimental/usb-video) (Apache 2.0).
