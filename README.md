# ChurchReader

A local-network liturgical prayer book reader and live-sync controller for Android tablets in church.

One leader controls the active prayer stanza from `/admin`, while up to ~50 congregation tablets on the same Wi-Fi (with LAN-only, zero-internet firewall rules) stay locked in real-time sync with independent local font-size adjustments (`A−` / `A+`).

## Highlights
- **Real-Time Stanza Sync:** ASP.NET Core + SignalR + SQLite (FTS5) serving a 100% offline PWA with bundled Latin, Arabic, and Unicode Coptic fonts.
- **Canonical Ordering & Offline Coptic Calendar:** Full Gregorian ↔ Coptic conversion, Alexandrian Pascha computus, Adam/Watos tunes, seasonal TOC filtering, Katameros/Synaxarium daily readings, and dynamic inline phrase substitution (`{{ChristAction}}`, `{{SeasonalBlessing}}`, clergy names).
- **AI/LLM-Powered PDF Ingestion (`tools/pdf-importer/`):** 5-stage Gemini Vision + Antigravity local pipeline with HTML Proof Viewer for importing legacy-encoded multilingual prayer books.
- **Single-SSID Wi-Fi Isolation:** Server stays online on church Wi-Fi for updates/backups while congregation tablets on the same Wi-Fi SSID are LAN-only.

## Documentation
- [System Architecture & Design](docs/architecture_design.md)
- [Project Execution Plan](docs/execution_plan.md)
- [Automated & Manual Testing Plan](docs/testing_plan.md)
