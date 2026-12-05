===========================================================================
  ChurchReader — Windows Mini PC Turnkey Deployment Package
===========================================================================

This folder is completely self-contained (no .NET SDK or Node.js required)
and includes the pre-loaded liturgical SQLite database in:
    data\churchreader.db

QUICK START (RECOMMENDED — AUTOMATIC WINDOWS SERVICE)
---------------------------------------------------------------------------
1. Extract this folder to a permanent path on the Windows Mini PC, e.g.:
       C:\ChurchReader

2. (Optional) Change the default Admin PIN before starting:
       Open appsettings.Production.json and edit "AdminPin" (default: 1234).

3. Open PowerShell **as Administrator**, cd to C:\ChurchReader, and run:
       powershell -ExecutionPolicy Bypass -File .\install-service.ps1 -SetNetworkPrivate

   This will:
     - Install ChurchReader as an automatic-start Windows Service
     - Configure auto-restart on failure
     - Open TCP port 5000 on the Private (LAN) Windows Firewall profile
     - Start the server and print your LAN URLs for tablets and admin

4. (Optional) Enable automated daily 3:00 AM SQLite backups:
       powershell -ExecutionPolicy Bypass -File .\register-backup-task.ps1

QUICK TEST WITHOUT INSTALLING A SERVICE
---------------------------------------------------------------------------
Run in PowerShell:
    powershell -ExecutionPolicy Bypass -File .\Start-ChurchReader.ps1

TABLET & ADMIN URLS (replace <MINI-PC-IP> with the IP printed at startup)
---------------------------------------------------------------------------
  Congregation Tablets : http://<MINI-PC-IP>:5000/
  Admin Controller     : http://<MINI-PC-IP>:5000/admin
  Health Check         : http://<MINI-PC-IP>:5000/api/health
