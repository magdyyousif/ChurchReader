# ChurchReader — Deployment & Operator Guide (Windows Mini PC + Android Tablets)

This guide explains how to deploy **ChurchReader** on a **Windows 10/11 Mini PC** and connect your church's **Android congregation tablets** and **Admin controller device** over local Wi-Fi.

---

## What Is Inside the Deployment Package (`ChurchReader-win-x64-*.zip`)

The release `.zip` is **100% self-contained** — you do **not** need to install `.NET`, `Node.js`, Python, or any database software on the Mini PC:

- `ChurchReader.Server.exe` + `wwwroot\` — Web server, real-time tablet sync (SignalR), and offline fonts (English, Traditional Coptic `CopticForAll`, Arabic `Amiri`).
- `data\churchreader.db` — **Pre-loaded SQLite database** containing:
  - The complete 560-page **Holy Euchologion** (all 9 services, 220 sections, 2,257 chunks formatted for 10-inch tablets with zero scrolling)
  - Ready-to-use **Liturgy Playlists** in exact book order: *Liturgy of Saint Basil*, *Liturgy of Saint Gregory (Gregorian)*, and *Liturgy of Saint Cyril*
  - Coptic calendar rules, dynamic seasonal phrases, and multilingual search index
- PowerShell operator scripts (`install-service.ps1`, `uninstall-service.ps1`, `configure-firewall.ps1`, `Start-ChurchReader.ps1`, `backup-db.ps1`, `register-backup-task.ps1`).

---

## Part 1 — Windows Mini PC Installation (~5 Minutes)

### Step 1: Extract the Package
1. Copy `ChurchReader-win-x64-*.zip` to the Windows Mini PC.
2. Extract **all files** to a permanent folder:
   ```text
   C:\ChurchReader
   ```
3. Confirm that both `C:\ChurchReader\ChurchReader.Server.exe` and `C:\ChurchReader\data\churchreader.db` exist.

### Step 2: Set Your Church Admin PIN *(Recommended)*
1. Open `C:\ChurchReader\appsettings.Production.json` in Notepad.
2. Change `"AdminPin": "1234"` to your preferred 4–8 digit PIN and save the file.

### Step 3: Install & Start the Auto-Boot Windows Service
1. Click Start, type **PowerShell**, right-click **Windows PowerShell**, and select **Run as administrator**.
2. Run:
   ```powershell
   cd C:\ChurchReader
   powershell -ExecutionPolicy Bypass -File .\install-service.ps1 -SetNetworkPrivate
   ```
3. This script automatically:
   - Installs **ChurchReader** as an automatic-start Windows Service (starts on boot even without logging into Windows)
   - Configures automatic restart within 5 seconds if the process ever crashes
   - Switches the active network profile to **Private** and opens TCP port **5000** on Windows Defender Firewall (Private LAN only)
   - Starts the server, runs a health check, and prints your Mini PC's LAN IP address and URLs:
     ```text
     Tablet URL : http://<MINI-PC-IP>:5000/
     Admin URL  : http://<MINI-PC-IP>:5000/admin
     ```

> **Quick test without installing a Windows Service:** You can run `powershell -ExecutionPolicy Bypass -File .\Start-ChurchReader.ps1` from `C:\ChurchReader` to launch it in a console window instead.

### Step 4: Enable Automatic Daily Backups *(Recommended)*
In the same Administrator PowerShell window, run:
```powershell
powershell -ExecutionPolicy Bypass -File .\register-backup-task.ps1
```
This backs up `data\churchreader.db` every night at **3:00 AM** into `C:\ChurchReader\backups\` (keeping the last 30 backups).

### Step 5: Disable Sleep & Prevent Mid-Service Reboots
In the Administrator PowerShell window, run:
```powershell
powercfg /change standby-timeout-ac 0
powercfg /change hibernate-timeout-ac 0
powercfg /change disk-timeout-ac 0
```
Then open **Settings → Windows Update → Advanced options → Active hours** and set Active Hours to cover your church services (e.g., **6:00 AM – 10:00 PM**).

### Step 6: Pin the Mini PC's IP Address on Your Router
So the tablets always reach the same address:
1. Run `Get-NetAdapter | Where-Object Status -eq 'Up' | Select-Object Name, MacAddress` to get the Mini PC's MAC address.
2. In your church router's admin page → **DHCP / Address Reservation**, reserve a permanent IP for that MAC address (e.g., `192.168.1.50`).

---

## Part 2 — Single-SSID Wi-Fi: Server Online, Tablets Offline

Both the Windows Mini PC and the congregation tablets connect to the **same church Wi-Fi SSID**, while blocking internet access for the tablets only. Pick whichever method fits your router:

| Option | Best For | How to Set Up |
|---|---|---|
| **A. IP Range WAN Block** | UniFi, Asus, TP-Link, Netgear, MikroTik | Keep Mini PC/Admin on `.50–.59`, put tablets on `.100–.199`, add a router firewall rule blocking WAN/Internet for `.100–.199` while allowing LAN. |
| **B. Device Group / MAC Block** | TP-Link Deco, Eero, Google Nest, Asus App | Group all congregation tablets into a **"Church Tablets"** profile in the router app and pause/block internet access for that group only. |
| **C. Static IP with No Gateway** | **Any router** (zero router config needed) | On each tablet's Wi-Fi settings, switch IP to **Static**: set unique IP (`192.168.1.101`, `.102`, …), Subnet `24`, Gateway blank or unused IP (`192.168.1.254`), DNS `127.0.0.1`. |

*(See [deploy/windows/setup-minipc-and-wifi.md](deploy/windows/setup-minipc-and-wifi.md) for detailed router steps.)*

---

## Part 3 — Android Tablet Setup (Congregation Devices)

1. Connect the tablet to the church Wi-Fi.
2. When Android pops up **"Wi-Fi has no internet access"**, tap it and choose **"Stay connected"** + **"Don't ask again for this network"**.
3. Forget all other saved Wi-Fi networks and turn **OFF** *"Switch to mobile data"* / *"Auto-reconnect to open networks"*.
4. Lock the tablet in **Landscape** orientation (best for 3-column English / Coptic / Arabic viewing).
5. Open **Chrome** and go to `http://<MINI-PC-IP>:5000/`.
6. **Install as Full-Screen App (Free, Built-in):**
   - Tap Chrome's menu (`⋮`) → **"Add to Home screen"** → **"Install"**.
   - Launch **ChurchReader** from the home screen icon. If the browser bar is still visible, tap **`⛶ Full Screen`** in the bottom-right corner once (this also activates the keep-screen-awake Wake Lock).
   - Enable **Android Screen Pinning** (*Settings → Security → App pinning*) and pin ChurchReader so worshippers stay locked inside the prayer screen.
   - *(For dedicated pew tablets, **Fully Kiosk Browser** can also be used with Start URL `http://<MINI-PC-IP>:5000/`, Keep Screen On = ON, Kiosk Mode = ON, Launch on Boot = ON. See [deploy/tablet-kiosk-setup.md](deploy/tablet-kiosk-setup.md).)*

---

## Part 4 — Operating ChurchReader During Services (Admin Guide)

Open `http://<MINI-PC-IP>:5000/admin` on the altar/deacon device and enter your **Admin PIN**.

- **Start a Liturgy Playlist:** Click **Playlists** in the top bar and activate **Liturgy of Saint Basil**, **Liturgy of Saint Gregory (Gregorian)**, or **Liturgy of Saint Cyril** to step through every prayer in exact book order.
- **Step Through Prayers:** Use the large **← Previous** and **Next →** buttons. All connected tablets update together in under `50 ms`.
- **Silent Prayers (`🔇 Silent Prayers: Skipped`):** Skipped automatically by default when pressing Next/Previous. Tap the button (or change it in **Settings**) if you want to display silent altar prayers.
- **Instructions / Rubrics (`📋 Instructions: Hidden`):** Hidden on congregation tablets by default so prayers have maximum room, and instruction-only screens are skipped automatically. Toggle anytime if needed.
- **Ordered Table of Contents:** Opens collapsed to the 9 top-level services for fast navigation; tap any service to expand it, or use **Collapse All / Expand All** and instant **Search** (English, Arabic without diacritics, or Coptic).
- **Standby Mode (`⏸ Standby`):** Switches all tablets to a calm dark screen during the sermon; tap again to resume right where you left off.
- **Church & Clergy Names:** Open **Settings** (`/admin/settings`) to set `PopeName`, `BishopName`, and `ChurchTitle` once — prayers automatically update live on all tablets.
- **Handing Off Control:** If a second deacon/priest signs in to `/admin`, they enter safe **Observe Mode** and can tap **Take Over Control** at any time without interrupting congregation tablets.

---

## Part 5 — Pre-Service Verification & Troubleshooting

### Verification Checklist
- [ ] Reboot the Mini PC; confirm `http://<MINI-PC-IP>:5000/api/health` returns `{"status":"healthy"}` automatically without logging in.
- [ ] On a congregation tablet, confirm `http://<MINI-PC-IP>:5000/` loads all 3 languages (including the traditional Coptic font) with **no scrolling** at default `1.0x` font size.
- [ ] Confirm `https://example.com` fails on the congregation tablet while the Mini PC still has internet access.
- [ ] Tap **Next →** on `/admin` and verify all tablets advance together; test `A+` / `A−` on one tablet and verify other tablets keep their own font size.

### Common Fixes
- **Tablets time out / cannot reach `http://<MINI-PC-IP>:5000/`:**
  1. Confirm the Mini PC's IP hasn't changed (`ipconfig`).
  2. Confirm the Mini PC's Wi-Fi/Ethernet profile is **Private** (not **Public**) and re-run `powershell -ExecutionPolicy Bypass -File .\configure-firewall.ps1 -SetActiveProfilesToPrivate` as Administrator.
- **Restart the service:** Run `Restart-Service ChurchReader` in Administrator PowerShell.
- **Update to a newer release without losing edits/playlists:** Stop the service (`Stop-Service ChurchReader`), keep your existing `C:\ChurchReader\data\churchreader.db`, overwrite the application files, and run `Start-Service ChurchReader`.
- **Restore a database backup:** Stop the service, copy a snapshot from `C:\ChurchReader\backups\churchreader-*.db` over `C:\ChurchReader\data\churchreader.db`, and start the service.
- **Uninstall the service:** Run `powershell -ExecutionPolicy Bypass -File .\uninstall-service.ps1` as Administrator *(preserves `data\churchreader.db`)*.
