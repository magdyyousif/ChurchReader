# ChurchReader — Windows Mini PC & Single-SSID Wi-Fi Isolation Guide

This guide walks you through deploying ChurchReader onto a **Windows 10/11 Mini PC** on your church Wi-Fi so that:
- The **Windows Mini PC** hosts ChurchReader automatically on boot (with the pre-loaded liturgical SQLite database `data\churchreader.db`) and **retains internet access** for updates/maintenance.
- All **Android congregation tablets** connect to the **exact same Wi-Fi SSID**, load ChurchReader over LAN (`http://<MINI-PC-IP>:5000/`), and have **zero internet access**.

---

## 1. Install ChurchReader on the Windows Mini PC

1. Copy the release archive (`ChurchReader-win-x64-*.zip`) to the Mini PC and extract it to a permanent folder:
   ```text
   C:\ChurchReader
   ```
   Verify that `C:\ChurchReader\ChurchReader.Server.exe` and `C:\ChurchReader\data\churchreader.db` are present.
2. *(Recommended)* Change the default Admin PIN before going live:
   - Open `C:\ChurchReader\appsettings.Production.json` in Notepad and set `"AdminPin"` to your church's 4–8 digit PIN.
3. Open **PowerShell as Administrator**, navigate to `C:\ChurchReader`, and run:
   ```powershell
   cd C:\ChurchReader
   powershell -ExecutionPolicy Bypass -File .\install-service.ps1 -SetNetworkPrivate
   ```
   This single script:
   - Installs `ChurchReader` as an automatic-start Windows Service (`sc.exe create`)
   - Configures automatic crash recovery (restarts after 5 seconds)
   - Switches the active network profile to **Private** and creates a LAN-only Windows Defender Firewall rule for TCP port `5000`
   - Starts the service, runs a `/api/health` check, and prints your Mini PC's LAN URLs
4. *(Recommended)* Enable automated daily 3:00 AM SQLite backups (keeps last 30 snapshots in `C:\ChurchReader\backups\`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\register-backup-task.ps1
   ```

---

## 2. Prevent Windows Sleep & Mid-Liturgy Reboots

On the Windows Mini PC:
1. **Disable Sleep & Hibernation (Plugged In):**
   Open an Administrator PowerShell window and run:
   ```powershell
   powercfg /change standby-timeout-ac 0
   powercfg /change hibernate-timeout-ac 0
   powercfg /change disk-timeout-ac 0
   ```
2. **Set Active Hours for Windows Update:**
   - Open *Settings → Windows Update → Advanced options → Active hours* and cover your church service window (e.g., **6:00 AM – 10:00 PM**), or pause updates on weekends.
3. **BIOS Power Recovery *(Optional)*:**
   - Enable *"Restore on AC Power Loss → Power On"* in the Mini PC BIOS so it automatically boots and starts ChurchReader after a power outage.

---

## 3. Pin the Mini PC's LAN IP Address (DHCP Reservation)

Never let DHCP change the server's IP address on Sunday morning:
1. Find the Mini PC's Wi-Fi/Ethernet MAC address:
   ```powershell
   Get-NetAdapter | Where-Object Status -eq 'Up' | Select-Object Name, MacAddress
   ```
2. Log in to your church Wi-Fi router's admin page → **DHCP / Address Reservation**.
3. Reserve a fixed IP for the Mini PC, for example **`192.168.1.50`** (adjust subnet to match your router, e.g., `192.168.68.50`).
4. Reboot or renew IP (`ipconfig /release` then `ipconfig /renew`) and confirm `http://192.168.1.50:5000/api/health` returns `healthy`.

---

## 4. Single-SSID Wi-Fi Isolation (Server Online, Tablets LAN-Only)

Both the Mini PC and the congregation tablets join the **same Wi-Fi SSID** (e.g., `Church-WiFi`). Choose whichever router method your hardware supports:

### Option A — DHCP IP Range WAN Block *(Best for UniFi, Asus, TP-Link, Netgear, MikroTik)*
1. Keep the Mini PC and Admin controller device on reserved low IPs (e.g., `192.168.1.50`–`192.168.1.59`).
2. Assign congregation tablets to a dedicated IP range (either via DHCP reservations `192.168.1.100`–`192.168.1.199` or static IPs in that range).
3. In the router's **Firewall / Access Control / Parental Controls**, add a rule:
   - **Source:** `192.168.1.100–192.168.1.199`
   - **Destination:** WAN / Internet (all external IPs; allow LAN `192.168.1.0/24`)
   - **Action:** **Drop / Block**

### Option B — Router MAC Address / Device Group Block *(Easiest on TP-Link Deco, Eero, Asus, Google Nest)*
1. Connect each congregation tablet once to `Church-WiFi`.
2. In the router app, group all congregation tablets into a profile named **"Church Tablets"**.
3. Pause/Block Internet access for **"Church Tablets"** (local LAN traffic to `192.168.1.50:5000` remains allowed on standard home/church routers; verify with the checklist below).
4. Leave the Windows Mini PC outside that blocked group so it retains full internet access.

### Option C — No-Gateway Static IP on Tablets *(Works on ANY router, zero router config needed)*
1. On each Android tablet: *Wi-Fi → Church-WiFi → Advanced → IP settings → Static*:
   - **IP address:** `192.168.1.101` (unique per tablet: `.101`, `.102`, `.103`, …)
   - **Subnet prefix length:** `24`
   - **Gateway / Router:** leave blank or set to an unused local IP (e.g., `192.168.1.254`)
   - **DNS 1:** `127.0.0.1`
2. Tablets can talk directly on Layer-2 LAN to `192.168.1.50:5000` with zero route to the internet, while the Mini PC uses DHCP/normal gateway and stays online.

---

## 5. Verification Checklist

Run these 4 checks before putting tablets in the pews:

- [ ] **Mini PC Service Auto-Start:** Restart the Windows Mini PC; without logging in, verify `http://<MINI-PC-IP>:5000/api/health` responds `{"status":"healthy"}`.
- [ ] **Mini PC Has Internet:** On the Mini PC, verify `Test-NetConnection 1.1.1.1 -Port 443` succeeds.
- [ ] **Tablet Reaches ChurchReader:** On a congregation tablet, open `http://<MINI-PC-IP>:5000/` — prayers load instantly with English, traditional Coptic font, and RTL Arabic, and advancing on `/admin` updates the tablet in `< 200ms`.
- [ ] **Tablet Has NO Internet:** On the same tablet, attempt to open `https://example.com` — it must fail/time out.
