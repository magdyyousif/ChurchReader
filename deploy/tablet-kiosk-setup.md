# ChurchReader — Android Tablet Kiosk Setup Guide

This guide configures your 10-inch Android congregation tablets so worshippers see a clean, full-screen, always-awake prayer screen that stays locked to the church server with zero distractions.

---

## 1. Connect Tablet to Offline Church Wi-Fi

1. Join the church Wi-Fi SSID (e.g., `Church-WiFi`).
2. When Android displays **"Wi-Fi has no internet access"**, tap the notification and select:
   - **"Stay connected"** / **"Use network as is"**
   - Check **"Don't ask again for this network"**
3. Disable automatic network switching so the tablet never jumps to another Wi-Fi:
   - *Settings → Wi-Fi → Wi-Fi preferences* → turn **OFF** *"Switch to mobile data"*, *"Connect to open networks"*, and *"Auto-reconnect"* on any other saved SSIDs (forget all non-church Wi-Fi networks).
4. Set tablet orientation to **Landscape** (optimal for 3-column English / Coptic / Arabic no-scroll viewing) and lock auto-rotate in Landscape if desired.

---

## 2. Choose Your Kiosk Mode

### Option A — Chrome PWA + Android Screen Pinning *(Free, Built-in, Zero Extra Apps)*
1. Open **Google Chrome** on the tablet and navigate to:
   ```text
   http://<MINI-PC-IP>:5000/
   ```
2. Tap Chrome's menu (`⋮`) → **"Add to Home screen"** → **"Install"** (or **"Add"**).
   - ChurchReader's `manifest.json` requests `"display": "fullscreen"` and caches the shell + local fonts (`CopticForAll`, `Amiri`, `Literata`, `Inter`) offline via its Service Worker.
3. Open **ChurchReader** from the home screen icon.
4. Tap **`⛶ Full Screen`** once in the bottom-right corner if Chrome's bar is still visible (this also engages the Wake Lock keep-screen-awake safeguard).
5. **Enable Android Screen Pinning** so worshippers cannot accidentally leave the app:
   - *Settings → Security (or Biometrics & security) → Other security settings → Pin windows / App pinning* → turn **ON** (enable *"Ask for PIN before unpinning"*).
   - Open Recents → tap the ChurchReader icon at the top of the card → **"Pin this app"**.
6. Set Android Display Sleep timeout to the maximum available (e.g., 30 minutes) as an extra backup to ChurchReader's built-in Wake Lock.

### Option B — Fully Kiosk Browser *(Recommended for Dedicated Church Tablets)*
For permanently dedicated pew tablets, **Fully Kiosk Browser** (free tier or Plus license) gives automatic boot-to-app and hardware-level kiosk lock:
1. Install **Fully Kiosk Browser** (download APK while online before blocking WAN).
2. Configure these settings:
   - **Web Content Settings → Start URL:** `http://<MINI-PC-IP>:5000/`
   - **Web Auto Reload:** Leave **OFF** (ChurchReader uses live SignalR auto-reconnect with jittered backoff).
   - **Device Management → Keep Screen On:** **ON**
   - **Kiosk Mode → Enable Kiosk Mode:** **ON** (set your church Kiosk Exit PIN)
   - **Kiosk Mode → Disable Status Bar / Navigation Bar / Volume Buttons:** **ON**
   - **Other Settings → Launch on Boot:** **ON**
   - **Screen Orientation:** **Landscape**

---

## 3. Admin Controller Device Setup

Your priest/deacon/controller uses a separate phone, tablet, or laptop on the same Wi-Fi:
1. Open `http://<MINI-PC-IP>:5000/admin` and enter the church Admin PIN.
2. Give the device a clear name (e.g., *"Altar iPad"* or *"Deacon Tablet"*).
3. Useful controls during liturgy:
   - **Playlists (`/admin/playlists`):** Select *Liturgy of Saint Basil*, *Liturgy of Saint Gregory (Gregorian)*, or *Liturgy of Saint Cyril* for exact book-order stepping.
   - **Silent Prayers Toggle:** Defaults to **Skipped** (`🔇 Silent Prayers: Skipped`) so Next/Prev skips silent altar prayers.
   - **Instructions Toggle:** Defaults to **Hidden** (`📋 Instructions: Hidden`) so congregation tablets show clean prayer text with no clutter.
   - **Standby Mode (`⏸ Standby`):** Switches all tablets to a calm dark screen during the sermon.
   - **Take Over Control:** Safely hands leadership from one admin device to another with zero disruption to congregation tablets.

---

## 4. Pre-Service 2-Minute Checklist

- [ ] Power on tablets; confirm every tablet shows the live prayer screen in **Landscape** with zero vertical scrolling at default `1.0x` font size.
- [ ] Tap **Next →** on `/admin` and verify all tablets advance simultaneously.
- [ ] Confirm `A+` / `A−` adjusts font size on one tablet without affecting any other tablet.
- [ ] Confirm **Standby** mode switches all tablets dark and **Resume** returns to the active prayer.
- [ ] Confirm tablets remain awake without dimming or locking after 5+ minutes of idle time.
