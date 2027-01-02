# My Cave (`v3.0.1`)

A free, open-source standalone **Meta Quest 3 / 3S** Mixed Reality space for **1080p60 PlayStation / HDMI gaming**, **local & DLNA movies**, **free built-in web browsing**, **real-room Ambilight**, **modular 60 cm Light Sticks**, **wall picture frames**, and **spatial room widgets** — built on the zero-extra-copy Vulkan foundation of [CineHDMI](https://github.com/imansaraei/CineHDMI).

> **Seamless Upgrade (`com.mygameroom.app`):** Installs cleanly in place over *My Game Room* `v2.0.2` so all saved wall frames, photos, playlists, and room poses carry over automatically while the visible app name updates to **My Cave**.

---

## What's New in `v3.0.0` (All 17 Backlog Features `F-001`–`F-017`)

### Core Media Hub & Rebrand
- **HDMI Capture + Local & DLNA Movies (`F-001`):** Switch seamlessly in **Menu → Sources** between live USB 3.0 HDMI capture (`GPU YUY2 → RGB`), local headset videos (`MediaStore.Video` + `/Movies` + `/Download`), and LAN **DLNA (UPnP/SSDP)** media servers with play/pause, seek (`±10s`), mute, and audio track cycling.
- **Free Built-In Android WebView Browser (`F-002`):** Offscreen `1280×720` browser projected directly onto your main glass screen with bookmarks, URL keyboard, ray-click links, and thumbstick scrolling. Pauses completely when inactive so gaming stays zero-overhead.
- **Rebranded to *My Cave* (`F-007`):** Updated launcher title, menu, uploader page, and docs while keeping package ID `com.mygameroom.app` and `mygameroom_settings.json` for seamless upgrades.

### Spatial Glass, Ambilight & Modular Light Sticks
- **Slimmer 1.0 cm Glass (`F-013`):** Halved glass slab thickness (`2.0 cm` → **`1.0 cm`**, bevel `2.5 mm` → **`1.5 mm`**) across the main Cinema Screen (flat & curved), Glass picture frames, and the Settings Menu backplate.
- **Apple visionOS Frosted Glass Menu + Control Orbs (`F-005`, `F-006`):** Refreshed frosted glass shader with balanced readability scrim and crisp bevel glints, plus a floating **Resize | Move | red-hover Close `X`** orb bar underneath the menu (replacing the old bottom drag handle).
- **Color-Synced Glass Fixtures (`F-008`) & Modular Light Sticks (`F-014`):** Saturated glowing glass shader keeps Orbs, Light Sticks, and Wall Pucks richly matching their emitted color without blowing out to white. Legacy Bulbs are replaced by fixed-length **`60 cm × 2.0 cm` Light Sticks** that sit **horizontally or vertically** anywhere in your room and snap together end-to-end magnetically.
- **Dynamic 14-Slot Screen-Edge Ambilight (`F-016`):** Ordered TV perimeter layout (**4 Top**: `TL`, `TM1`, `TM2`, `TR`; **3 Right**: `RT`, `RM`, `RB`; **4 Bottom**: `BL`, `BM1`, `BM2`, `BR`; **3 Left**: `LT`, `LM`, `LB`). Only the **4 corners** start enabled; toggle any slot ON/OFF from the visual TV diagram in **Menu → Ambilight → Lights & Orbs**, with zero-parallax edge dots.

### Wall Widgets, Selection-Only Orbs & Frames
- **Spatial Room Widgets System (`F-010`):** Hangable **1.0 cm frosted-glass Analog Clock** (circular dial, crisp ticks, numerals, date, sweeping hour/minute/second hands) and **Android-style Colored Battery** (Green/Yellow/Orange/Red charge bar, percentage inside, clear `Charging` / `Losing Power` status underneath), alongside up to 12 wall Picture Frames.
- **Direct Contextual Controls & Always-Facing Selection Orbs (`F-004`, `F-015`):** **Only the main Cinema Screen keeps permanent orbs underneath it.** Click/pinch any **Frame**, **Light (Orb / Stick / Puck)**, **Clock**, or **Battery** widget to reveal larger, distance-scaled, always-facing-you floating action orbs (**Prev/Next**, **Resize**, **Move**, **Snap to Wall**, **Wall Distance**, **More Options**, and red-hover **Deselect `X`**) lifted cleanly above floor/wall lights.
- **Per-Photo Slideshow Controls (`F-003`) & Painting Filter (`F-011`):** Store independent zoom, pan X/Y, and filter choices per photo inside each frame's slideshow, plus a new **Painting** GPU Kuwahara filter (`9` filters total).

### Power Panel, Recalibration & Onboarding
- **Real-Time Power Panel & Tier 1 Toggles (`F-017`):** Always-on **GPU YUY2 → RGB upload** (half memory bandwidth, zero CPU color conversion; no Tier 2 feature cuts, no preset profiles). Dedicated **Menu → Power** tab displays live `BatteryManager` wattage, charge/drain state, and estimated remaining playtime alongside 4 individual toggles: **Refresh Rate (`72 / 90 / 120 Hz`)**, **Auto GPU Clocks**, **Higher Peripheral Foveation**, and **Lightweight Screen Shader**.
- **Automatic Room & Frame Recalibration (`F-012`):** Anchors wall-mounted frames, widgets, lights, and screen to MRUK wall anchor UUIDs + local wall XY coordinates so they automatically stay locked after Quest reboots or app relaunches (plus a one-tap **Recalibrate Room** button in the footer and automatic migration of legacy `v2.0.2` world-space frames).
- **Interactive Onboarding (`F-009`):** Guided 4-step learn-by-doing walkthrough (Screen Placement, Ambilight, Gestures/Shortcuts, Widgets & Frames) with skippable UI, procedural chime, and **Guide Tour** replay button in the footer.

---

## How to Install on Meta Quest 3 / 3S

### What You Need
1. **Meta Quest 3 or 3S** with **Space Setup** scanned (**Settings → Environment Setup → Space Setup**) so Ambilight, wall-snapping, and auto-recalibration know your walls.
2. **USB 3.0 UVC/UAC HDMI Capture Card** (for HDMI console/PC capture mode).
3. **HDMI Source:** On PlayStation, disable **HDCP** first (**Settings → System → HDMI → Enable HDCP → Off**).

### Install via ADB or SideQuest
```bash
adb install -r MyCave-v3.0.1.apk
```
Or drag **`MyCave-v3.0.1.apk`** into [SideQuest](https://sidequestvr.com/) (**Developer Mode** enabled). Launch **My Cave** from **App Library → Unknown Sources**.

---

## Quick Controls Reference

| Action | Hand Tracking | Touch Controller |
|---|---|---|
| **Open / Close Settings Menu** | Left hand **Middle-finger pinch** (`0.25 s` hold) | Right **`B`** or Left **`Y`** |
| **Toggle Hand Pointer ON / OFF** | Right hand **Middle-finger pinch** (`0.55 s` hold) | — |
| **Select UI, Widgets, Links & Orbs** | Index-finger pinch | Right or Left **Index Trigger** |
| **Scroll Web Browser Page** | On-screen Scroll buttons | Right **Thumbstick Up / Down** |
| **Resize / Move Menu** | Pinch **Resize** / **Move** orbs below menu | Trigger **Resize** / **Move** orbs below menu |
| **Confirm / Cancel Placement** | Index pinch to confirm | **`A`** confirm / **`B`** cancel |

---

## Building from Source
- **Engine:** Unity `6000.0.85f2` (URP, Vulkan, OpenXR Single Pass Instanced + SRP Foveation)
- **Native Plugin:** `native/uvc-bridge` (`libquestuvc.so` + `QuestPowerBridge` + `QuestMediaHelper` + `QuestWebViewBridge`) → `Assets/Plugins/Android/cinehdmi-uvc-bridge.aar`
- **SDKs:** Meta XR Core & MRUK (`210.0.0`)
- Open the `MyGameRoom/` folder in Unity 6, then run **`MyGameRoom → Build Quest 3 APK`** from the top menu bar (outputs `Builds/MyCave-v3.0.1.apk`).

---

## License
Licensed under the [Apache License 2.0](LICENSE). Native USB UVC/UAC capture builds on [`facebookexperimental/usb-video`](https://github.com/facebookexperimental/usb-video) (Apache 2.0).
