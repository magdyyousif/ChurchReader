# ChurchReader â€” Project Execution Plan (GitHub Issues Backlog)

This plan breaks the approved v2 architecture into **10 Milestones (M0â€“M9)** and **32 atomic, issue-ready tasks**. Once you confirm this plan and specify the target GitHub repository, every ticket below can be created 1-to-1 as a GitHub Issue with matching milestones and labels so we can iterate and deliver them systematically.

---

## Delivery Roadmap Overview

```mermaid
flowchart LR
    M0["M0: Repo & Dev Bootstrap"] --> M1["M1: SQLite Schema & Seed"]
    M1 --> M2["M2: Coptic Calendar & Variables"]
    M1 --> M3["M3: SignalR Hub & Admin Auth"]
    M2 --> M3
    M3 --> M4["M4: Tablet Reader PWA"]
    M3 --> M5["M5: Admin Controller Deck"]
    M5 --> M6["M6: In-App Content Editor"]
    M1 --> M7["M7: AI/LLM PDF Ingestion CLI"]
    M2 --> M7
    M4 --> M8["M8: Pi/Wi-Fi/Tablet Deployment"]
    M5 --> M8
    M6 --> M9["M9: QA, Load & Rehearsal Sign-Off"]
    M7 --> M9
    M8 --> M9
```

### Standard GitHub Labels
- **Type:** `feature`, `infrastructure`, `ai-pipeline`, `testing`, `docs`, `deployment`
- **Area:** `area:server`, `area:calendar`, `area:reader-ui`, `area:admin-ui`, `area:pdf-importer`, `area:network`
- **Priority:** `P0-critical`, `P1-high`, `P2-medium`

---

## Milestone 0 â€” Repository & Dev Environment Bootstrap
*Goal: Establish a clean repository, local toolchains, CI checks, and buildable empty scaffolds.*

### `CR-01` â€” Initialize Git Repository, Solution Scaffold & CI Pipeline
- **Labels:** `infrastructure`, `P0-critical`
- **Dependencies:** None
- **Scope:**
  - Initialize git repo in `ChurchReader`, add `.gitignore` (.NET, Node, Python, SQLite temp files, PDF caches), and `README.md`.
  - Verify/document local toolchain installation (.NET 8/9 SDK, Node.js 20 LTS, Python 3.11+).
  - Scaffold `src/ChurchReader.Server` (ASP.NET Core Web API + SignalR), `src/ChurchReader.Web` (Vite + React + TypeScript configured to build directly into `Server/wwwroot`), `tests/ChurchReader.Server.Tests`, `tests/ChurchReader.Web.E2E`, and `tools/pdf-importer`.
  - Add GitHub Actions CI workflow running `dotnet test`, frontend lint/build/unit tests, and `pytest`.
- **Acceptance Criteria:**
  - `dotnet build` and `npm run build` succeed cleanly from a fresh checkout.
  - Visiting `http://localhost:5000` serves the compiled React shell from ASP.NET Core `wwwroot/`.
  - GitHub Actions workflow runs green on push/PR.

---

## Milestone 1 â€” Core Data Model, SQLite + FTS5 & Seed Library
*Goal: Persistent, canonically ordered multilingual liturgical storage with fast search and JSON import/export.*

### `CR-02` â€” Implement SQLite Schema, Migrations & Canonical Ordering Repositories
- **Labels:** `feature`, `area:server`, `P0-critical`
- **Dependencies:** `CR-01`
- **Scope:**
  - Create SQLite schema & startup migration runner for `Book`, `Section` (self-referencing parent + `CanonicalOrder` + `SlotKey` + `LiturgicalRuleJson`), `Chunk` (`CanonicalOrder`, `SpeakerRole`, `IsInaudible`, `IsSeasonal`, `CrossRefSectionId`, `ColumnsJson`, `BlocksJson`), `LiturgicalVariable`, `LiturgicalVariableOption`, `ChurchProfile`, `Playlist`, `PlaylistItem`, and `LiveState`.
  - Configure SQLite WAL mode and foreign key enforcement.
  - Implement clean repositories returning books/sections/chunks strictly in `CanonicalOrder`.
- **Acceptance Criteria:**
  - Fresh server start creates `churchreader.db` automatically with all tables and indexes.
  - Unit tests verify canonical ordering across nested 3-level sections (`Book â†’ Service â†’ Section â†’ Chunk`) and `SlotKey` grouping.

### `CR-03` â€” Build SQLite FTS5 Multilingual Search Engine (Arabic Normalization)
- **Labels:** `feature`, `area:server`, `P0-critical`
- **Dependencies:** `CR-02`
- **Scope:**
  - Create `ChunkSearchFts` virtual table indexing English, Coptic Unicode, and normalized Arabic text.
  - Implement Arabic text normalizer (strips diacritics/tashkeel `U+064Bâ€“U+065F`, Tatweel `U+0640`, normalizes Alef variants `Ø£/Ø¥/Ø¢â†’Ø§`, Teh Marbuta `Ø©â†’Ù‡`, Alef Maksura `Ù‰â†’ÙŠ`).
  - Expose `GET /api/search?q=...&bookId=...` returning top matches with highlighted snippets and breadcrumb context.
- **Acceptance Criteria:**
  - Searching Arabic without tashkeel matches vocalized Arabic verses in `<20ms` across 5,000+ chunks.
  - Searching English and Coptic Unicode phrases returns ranked matches with book/section metadata.

### `CR-04` â€” Create Multilingual Seed Dataset & Book JSON Importer/Exporter API
- **Labels:** `feature`, `area:server`, `P1-high`
- **Dependencies:** `CR-02`
- **Scope:**
  - Define canonical Book JSON schema (`v1`) shared between `tools/pdf-importer` and `ChurchReader.Server`.
  - Build CLI/API importer (`POST /api/admin/import-book`) and exporter (`GET /api/admin/export-book/{bookId}` + full DB JSON backup) with upsert support and FTS5 re-indexing.
  - Author a rich multilingual seed dataset (mini excerpt of *The Holy Euchologion* covering 3-col, 2-col En/Ar, 2-col Cop/Ar, 1-col, grey inaudible prayer, teal seasonal variants, `{{ChristAction}}`, `{{SeasonalBlessing}}`, and a 2-day sample Katameros) for immediate development & UI testing.
- **Acceptance Criteria:**
  - Server can boot with `--seed` to load the sample library cleanly.
  - Exporting a book to JSON and re-importing into a blank DB yields byte-equivalent content and identical ordering.

---

## Milestone 2 â€” Offline Coptic Liturgical Calendar & Dynamic Substitution Engine
*Goal: 100% offline Coptic date calculation, movable seasons, rule filtering, and dynamic inline word substitution.*

### `CR-05` â€” Implement Offline `CopticCalendarService` & Alexandrian Pascha Computus
- **Labels:** `feature`, `area:calendar`, `P0-critical`
- **Dependencies:** `CR-01`
- **Scope:**
  - Implement Gregorian â†” Coptic conversion covering all 13 months (including Nasie 5/6-day leap years).
  - Implement Orthodox/Alexandrian Pascha computus and compute all movable seasons & fasts (Nineveh, Great Lent + 8 named Sundays + Last Friday, Lazarus Saturday, Palm Sunday, Pascha Week, Resurrection, Thomas Sunday, Holy 50 Days, Ascension, Pentecost, Apostles' Fast, St. Mary's Fast, Nativity Fast).
  - Compute `Adam` vs. `Watos` tune, agricultural period (`SeedsAndHerbs` / `AirOfHeaven` / `WatersOfRivers`), `Is29thCommemoration` (excluding Touba & Amsheer), and Vespers next-day shift.
- **Acceptance Criteria:**
  - Comprehensive xUnit test suite passes against verified historical & future Coptic calendar dates (2020â€“2035), including Coptic leap years and Gregorian/Julian Easter edge cases.

### `CR-06` â€” Build `LiturgicalRuleEvaluator` for Seasonal Sections & Daily Readings
- **Labels:** `feature`, `area:calendar`, `P0-critical`
- **Dependencies:** `CR-02`, `CR-05`
- **Scope:**
  - Implement rule evaluator for `LiturgicalRuleJson` (`copticDate`, `copticRange` including year-wrap ranges like `28 Kiahkâ€“6 Touba`, `copticDayOfMonth` with `excludeMonths`, `paschaOffsetRange`, `seasons`, `daysOfWeek`, `tune`, `serviceTypes`, `priority`).
  - Expose `GET /api/books/{id}/toc?date=...&vespers=...` returning the ordered TOC with each section annotated as `matchesActiveDate` and grouped by `SlotKey` where alternatives exist.
  - Expose `GET /api/calendar/today-readings` resolving matching Katameros/Synaxarium sections for the active Coptic date.
- **Acceptance Criteria:**
  - Changing the date from `15 Babah` â†’ `29 Kiahk` â†’ `11 Touba` â†’ `Resurrection` dynamically marks the exact right seasonal sections active while keeping strict canonical order.

### `CR-07` â€” Build Dynamic `LiturgicalVariableResolver` & Church Profile Settings
- **Labels:** `feature`, `area:calendar`, `P0-critical`
- **Dependencies:** `CR-02`, `CR-05`, `CR-06`
- **Scope:**
  - Implement token substitution engine resolving `{{Token}}` placeholders across `en`, `cop`, `ar` block fields using `LiturgicalVariableOption` priority rules + `ChurchProfile` clergy values (`{{PopeName}}`, `{{BishopName}}`, etc.) + optional live admin overrides.
  - Return both the **clean resolved strings** (for tablets) and a **token metadata map** (for `/admin` highlighting & 1-tap override).
  - Seed default variables for `{{ChristAction}}` (all 5 seasonal forms) and `{{SeasonalBlessing}}` (all 3 annual agricultural periods).
- **Acceptance Criteria:**
  - Broadcasting a prayer containing `{{ChristAction}}` outputs `"was born" / "â²â²©â²™â²â²¥â²•" / "ÙˆÙ„Ø¯Øª"` on `29 Kiahk`, `"was baptised"` on `11 Touba`, `"was crucified"` on `17 Tout`, `"has risen"` on `29 Baramhat` and `Easter`, and `"hast come"` on ordinary fasting days.
  - Unset optional clergy variables (e.g., blank `{{BishopName}}`) collapse cleanly without ugly dangling punctuation or raw `{{...}}` text.

---

## Milestone 3 â€” Real-Time SignalR Sync Hub, Admin PIN Auth & Controller Lock
*Goal: Sub-200ms reliable broadcasting to ~50 tablets with safe multi-admin handoff.*

### `CR-08` â€” Implement PIN Authentication & Active Controller Lock State Machine
- **Labels:** `feature`, `area:server`, `P0-critical`
- **Dependencies:** `CR-02`
- **Scope:**
  - Implement `POST /api/auth/login` (salted/hashed configurable PIN via appsettings/env, issuing `HttpOnly`, `SameSite=Lax` cookie valid over local HTTP) and `POST /api/auth/logout`.
  - Implement Active Controller lock stored in `LiveState` (`ActiveControllerId`, `ActiveControllerName`), plus `TakeOverControl` command notifying the displaced admin immediately in real time.
  - Reject broadcast mutations from unauthenticated or non-active-controller clients with clear `403/409` responses.
- **Acceptance Criteria:**
  - Admin A holds control; Admin B logs in and enters Observe Mode; Admin B's mutation attempts are rejected until Admin B clicks **Take Over Control**, at which point Admin A transitions smoothly into Observe Mode.

### `CR-09` â€” Build `ReaderHub` (SignalR) & Live Broadcast Pipeline
- **Labels:** `feature`, `area:server`, `P0-critical`
- **Dependencies:** `CR-07`, `CR-08`
- **Scope:**
  - Build `/hubs/reader` handling `Reader` group (tablets) and `Admin` group (controllers).
  - Persist `LiveState` mutations atomically in SQLite with strictly monotonic `Revision` increment (`ActiveChunkId`, `Mode` Live/Standby, `Theme` warm-dark/warm-light, `CopticDateOverride`, `UseVespersNextDay`, live variable overrides).
  - Push resolved `LiveStatePayload` on every change, on new client connect, and on reconnect; broadcast live connected tablet count to `/admin`.
  - Provide `NextChunk` / `PrevChunk` navigation endpoints respecting canonical order (skipping non-matching seasonal alternatives unless manually entered, or following active `Playlist`).
- **Acceptance Criteria:**
  - Server restart restores the exact active stanza, theme, standby mode, and date override from SQLite.
  - Changing the active Coptic date/override immediately re-resolves and re-broadcasts the active stanza if it contains dynamic tokens.

---

## Milestone 4 â€” Congregation Tablet Reader PWA (`/`)
*Goal: Distraction-free, zero-internet, locked tablet experience with crisp multilingual typography.*

### `CR-10` â€” Bundle Offline Fonts (Latin, Arabic, Coptic) & Configure Offline PWA Shell
- **Labels:** `feature`, `area:reader-ui`, `P0-critical`
- **Dependencies:** `CR-01`
- **Scope:**
  - Bundle self-hosted WOFF2 fonts in `wwwroot/fonts/`: clean Latin serif/sans (e.g., *Literata* / *Inter*), high-legibility Arabic Naskh (*Amiri* / *Noto Naskh Arabic*), and true Unicode Coptic (*Antinoou* / *Noto Sans Coptic*).
  - Verify zero external network requests (`fonts.googleapis.com`, CDNs, analytics).
  - Add PWA `manifest.json`, app icons, and offline-resilient shell caching via Service Worker (caching static assets + fonts while keeping SignalR/API live).
- **Acceptance Criteria:**
  - Network tab in DevTools shows **0** external requests; Coptic Unicode (`U+2C80â€“U+2CFF`) and Arabic ligatures render cleanly offline in Chromium/Android WebView.

### `CR-11` â€” Build Locked Congregation Reader View (`ReaderPage`)
- **Labels:** `feature`, `area:reader-ui`, `P0-critical`
- **Dependencies:** `CR-09`, `CR-10`
- **Scope:**
  - Build SignalR client hook with randomized jittered reconnect backoff (`0.5â€“2s`, `2â€“5s`, `5â€“10s`), `revision` guard, and automatic `scrollTop = 0` reset on `chunk.id` change.
  - Implement adaptive column grid (`3-col: En | Cop | Ar`, `2-col: En | Ar` or `Cop | Ar`, `1-col: En`) with `dir="rtl"` on Arabic cells, speaker badges (`P`, `D`, `C`, `R`, `D/C`), red/gold rubrics, and subtle left-border styling for inaudible priest prayers.
  - Implement floating translucent `Aâˆ’` / `A+` font controls (`0.8x` to `2.2x`, persisted in `localStorage`) â€” and zero other user controls or navigation escape hatches.
  - Ensure scrolling is locked unless content height exceeds viewport height.
- **Acceptance Criteria:**
  - Font preference survives browser reload and Android reboot.
  - No swipe, link, or button lets a congregant change the page or escape to `/admin`.
  - Disconnected state displays only a discreet amber corner dot without obscuring prayer text.

### `CR-12` â€” Implement Global Themes (Warm Dark / Warm Light) & Standby / Sermon Screen
- **Labels:** `feature`, `area:reader-ui`, `P1-high`
- **Dependencies:** `CR-11`
- **Scope:**
  - Design high-contrast low-glare **Warm Dark** (default) and **Warm Paper Light** CSS token palettes tailored for dim church lighting and elderly readers.
  - Build smooth crossfade **Standby / Sermon** screen displaying a dimmed dark canvas with a subtle Coptic cross / configurable church title.
- **Acceptance Criteria:**
  - Admin toggling theme or standby updates all connected tablets within `<200ms` with smooth transitions and zero layout flicker.

---

## Milestone 5 â€” Admin Controller Deck (`/admin` & `/admin/playlists`)
*Goal: Fast, thumb-friendly live liturgy control for priests and deacons on phones, tablets, or laptops.*

### `CR-13` â€” Build Admin Login, Active Controller Banner & Take Over Control UI
- **Labels:** `feature`, `area:admin-ui`, `P0-critical`
- **Dependencies:** `CR-08`, `CR-09`
- **Scope:**
  - PIN keypad login screen + device name tag (stored in `localStorage`, e.g., *"Deacon Mark's iPad"*).
  - Persistent top status strip showing active controller name, live connected tablet counter, and prominent **Take Over Control** button when in Observe Mode (disabling live navigation buttons while observing).
- **Acceptance Criteria:**
  - Observe Mode clearly prevents accidental taps; pressing **Take Over Control** immediately unlocks controls and notifies the previous controller.

### `CR-14` â€” Build Live Operating Deck (`Prev`/`Next`, Preview, Jump Back, Quick-Pins, Global Switches)
- **Labels:** `feature`, `area:admin-ui`, `P0-critical`
- **Dependencies:** `CR-13`
- **Scope:**
  - Current live stanza card (with resolved dynamic tokens visually underlined + popover to inspect/override wording) + dimmed **Next Stanza** preview card.
  - Large thumb-friendly `Prev` / `Next` buttons, **Jump Back (`â†© Return`)** history stack, **Cross-Reference** 1-tap jump buttons on linked rubrics, and **Quick-Pin** shortcut bar.
  - 1-tap `Live / Standby` and `Warm Dark / Warm Light` global toggles.
- **Acceptance Criteria:**
  - Jumping from Liturgy â†’ Psalm 150 â†’ Quick-Pin *Lord Have Mercy* â†’ tapping `â†© Return` twice lands back on the exact original Liturgy stanza.

### `CR-15` â€” Build Coptic Calendar Bar, Ordered TOC Drawer & Instant Multilingual Search
- **Labels:** `feature`, `area:admin-ui`, `P0-critical`
- **Dependencies:** `CR-06`, `CR-14`
- **Scope:**
  - Coptic Date & Season header bar showing today's Coptic date, season, and Adam/Watos tune, with modal for **Eve/Vespers toggle** and manual **Coptic Date / Season override** (plus 1-tap Reset to Today).
  - Ordered TOC drawer (`Book â†’ Service â†’ Section â†’ Stanza`) showing matching seasonal sections inline in canonical order and collapsing non-matching `SlotKey` variants under expandable `"Other Seasons (N)"` drawers, plus a 1-tap **"Today's Readings"** button.
  - Live multilingual search box calling `/api/search` with 1-tap jump to any matching chunk.
- **Acceptance Criteria:**
  - Admin can locate and broadcast any stanza in `<3 seconds` via TOC or Arabic/English/Coptic search.

### `CR-16` â€” Build Service Playlists Manager (`/admin/playlists`)
- **Labels:** `feature`, `area:admin-ui`, `P1-high`
- **Dependencies:** `CR-14`, `CR-15`
- **Scope:**
  - CRUD UI & REST endpoints for creating reusable Service Playlists (e.g., *Sunday St. Basil*, *Great Lent Liturgy*, *Feast Vespers*).
  - Add sections across books, reorder via drag-and-drop / up-down buttons, toggle individual sections as **Skipped**, and activate a playlist on the Live Deck.
- **Acceptance Criteria:**
  - When a playlist is active, `Next`/`Prev` flows strictly through non-skipped playlist sections in order, while still allowing ad-hoc jumps + Jump Back.

---

## Milestone 6 â€” Lightweight In-App Content Editor (`/admin/editor`)
*Goal: Easy day-to-day typo fixes, chunk adjustments, clergy profile updates, and backups without re-running PDF ingestion.*

### `CR-17` â€” Build Block & Chunk Editor (Typos, Split/Merge, Reorder & Rule Tagging)
- **Labels:** `feature`, `area:admin-ui`, `area:server`, `P1-high`
- **Dependencies:** `CR-13`, `CR-03`
- **Scope:**
  - Edit any chunk's English/Coptic/Arabic block text, block type (`heading`, `rubric`, `verse`, `refrain`), speaker role, `isInaudible`, `isSeasonal`, `LiturgicalRuleJson`, and `CrossRefSectionId`.
  - **Split Chunk** (divide blocks into two adjacent ordered chunks) and **Merge with Next Chunk** actions with automatic canonical order adjustment and FTS5 re-indexing.
  - If the edited chunk is currently live on tablets, optionally push the updated text immediately.
- **Acceptance Criteria:**
  - Fixing a typo on the currently displayed stanza updates all tablets within `<200ms` upon Save & Push.

### `CR-18` â€” Build Clergy Profile, Liturgical Variables & JSON Backup UI
- **Labels:** `feature`, `area:admin-ui`, `area:server`, `P2-medium`
- **Dependencies:** `CR-04`, `CR-07`, `CR-17`
- **Scope:**
  - Admin settings page to edit `ChurchProfile` values (`{{PopeName}}`, `{{BishopName}}`, church title for Standby screen), inspect/edit `LiturgicalVariable` seasonal tables, toggle Quick-Pin flags, and trigger 1-click JSON Book Import / Full Library Export.
- **Acceptance Criteria:**
  - Updating `{{BishopName}}` immediately updates live prayers referencing `{{BishopName}}` without modifying individual chunks.

---

## Milestone 7 â€” AI/LLM Multi-Stage PDF Ingestion CLI (`tools/pdf-importer/`)
*Goal: High-accuracy AI-powered ingestion validated end-to-end on the 560-page Holy Euchologion PDF.*

### `CR-19` â€” Build Python CLI Core, Resumable Stage Cache & Gemini / Antigravity LLM Adapter
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P0-critical`
- **Dependencies:** `CR-01`, `CR-04`
- **Scope:**
  - Create Python package (`pyproject.toml`, `typer` CLI, `pydantic` v2 models matching the server's Book JSON v1 schema).
  - Build pluggable async LLM adapter defaulting to **Gemini Vision** (`google-genai` SDK with structured JSON outputs), plus an **Antigravity local-agent mode** (emitting per-stage prompt/image bundles and ingesting verified JSON outputs so stages can also be run locally through Antigravity + Gemini), rate-limit retries, token/cost logging, and per-page content-hash disk caching (`cache/<book>/stageN/`).
  - Add `--pages` range flag for cheap/fast pilot testing on subsets of pages.
- **Acceptance Criteria:**
  - Re-running the CLI on already-processed pages makes 0 redundant LLM API calls and resumes seamlessly after interruption.
  - Both automated Gemini API mode and local Antigravity stage-bundle mode produce identical Pydantic-validated JSON artifacts.

### `CR-20` â€” Stage 1: AI Book & TOC Structure Discovery (Multi-PDF Support)
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P0-critical`
- **Dependencies:** `CR-19`
- **Scope:**
  - Accept an ordered folder of `1..N` PDFs representing a single book.
  - Render cover + TOC pages + section-break candidate pages and prompt Vision/Text LLM to emit the canonical `Book â†’ Service â†’ Section` hierarchy, `CanonicalOrder`, `SlotKey` groupings, and exact PDF page ranges.
- **Acceptance Criteria:**
  - Running Stage 1 on *The Holy Euchologion* accurately extracts its top-level services (*Vespers & Matins*, *Additional Doxologies*, *St. Basil*, *St. Gregory*, *St. Cyril*, *Fractions 1â€“18*, *Refill of Chalice*, *Other Prayers*, *Blessings*) with accurate page ranges.

### `CR-21` â€” Stage 2: Multimodal Page Extraction & Unicode Script Restoration (Coptic/Arabic/English)
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P0-critical`
- **Dependencies:** `CR-19`
- **Scope:**
  - Pre-process pages with PyMuPDF: strip PDF `/Highlight` annotations before rendering high-DPI PNGs so proofreading highlights disappear cleanly; extract raw text spans, bounding boxes, colors, and apply a CS-Coptic legacy font lookup hint table.
  - Send rendered page PNG + structured raw hint payload to Vision LLM to extract clean Unicode English, kashida-free/ligature-correct RTL Arabic, true Unicode Coptic (`U+2C80â€“U+2CFF`), and Greek where present.
  - Detect active columns per block (`3-col`, `2-col En/Ar`, `2-col Cop/Ar`, `1-col`), left grey/teal margin bars (`isInaudible`, `isSeasonal`), and gutter speaker badges (`P`, `D`, `C`, `R`, `D/C`, `+`).
- **Acceptance Criteria:**
  - Tested on golden pages of *The Holy Euchologion* covering all 4 layout types + highlight-annotated pages: 0 legacy CS-font ASCII leaks, 0 Arabic kashidas, 0 broken Arabic ligatures, accurate speaker/inaudible/seasonal flags.

### `CR-22` â€” Stage 3: LLM Semantic Liturgical Tagging, Coptic Calendar Rules & Substitutions
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P0-critical`
- **Dependencies:** `CR-20`, `CR-21`
- **Scope:**
  - Prompt LLM over extracted section sequences to parse natural-language rubrics/headers into validated `LiturgicalRuleJson` (fixed dates/ranges, Pascha offsets, seasons, Adam/Watos, 29th-of-month rules).
  - Parameterize recurring seasonal substitution phrases into `{{ChristAction}}`, `{{SeasonalBlessing}}`, `{{PopeName}}`, `{{BishopName}}` + emit `LiturgicalVariableOption` records.
  - Resolve in-book page citations (*"see p. 290"*, *"as shown on p. 23"*) to `CrossRefSectionId`.
- **Acceptance Criteria:**
  - Stage 3 accurately extracts all 5 `{{ChristAction}}` rules, all 3 `{{SeasonalBlessing}}` date ranges, and cross-references from *The Holy Euchologion* golden pages, passing Pydantic + server `LiturgicalRuleEvaluator` validation.

### `CR-23` â€” Stage 4: LLM Cross-Page Stitching & Balanced Stanza Chunking
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P0-critical`
- **Dependencies:** `CR-22`
- **Scope:**
  - Prompt LLM with sliding cross-page windows to stitch sentences/prayers split across PDF page breaks and strip running headers/page numbers.
  - Group consecutive blocks into balanced **1â€“4 verse chunks** aligned row-by-row across active columns with concise admin labels.
- **Acceptance Criteria:**
  - No chunk splits mid-sentence across page boundaries; all parallel language columns stay aligned row-for-row.

### `CR-24` â€” Stage 5: LLM QA Critic, Invariant Validators & Interactive HTML Proof Viewer
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P1-high`
- **Dependencies:** `CR-23`
- **Scope:**
  - Run deterministic invariant checks (no CS-font ASCII in `cop`, no `U+0640` kashidas or `U+FFFD` replacement chars, valid `LiturgicalRuleJson`, valid `CrossRefSectionId`, non-empty aligned columns).
  - Run an independent LLM QA Critic pass comparing generated chunks against original page PNGs to assign confidence scores and flag discrepancies.
  - Generate a standalone **HTML Proof Viewer** displaying original PDF page screenshots side-by-side with tablet-rendered chunks, filterable to `"Flagged / Low Confidence"`, plus CLI `export-json` command to import into `ChurchReader.Server`.
- **Acceptance Criteria:**
  - End-to-end pilot run on representative chapters (and full run) of *The Holy Euchologion* produces a clean HTML Proof Viewer and imports into `churchreader.db` with zero schema errors.

---

## Milestone 8 â€” Raspberry Pi / Mini PC Deployment, Wi-Fi Isolation & Tablet Setup
*Goal: Turnkey church installation package and step-by-step operator guides.*

### `CR-25` â€” Build Self-Contained Linux Release Package, `systemd` Service & Backup Script
- **Labels:** `deployment`, `area:server`, `P1-high`
- **Dependencies:** `CR-12`, `CR-15`
- **Scope:**
  - Add publish scripts for `linux-arm64` (Raspberry Pi) and `linux-x64` (Mini PC) self-contained single-folder bundles.
  - Provide `deploy/churchreader.service` (`systemd`, `Restart=always`), `ufw` LAN-only firewall hardening script, mDNS (`avahi-daemon` â†’ `prayer.local`), and automated daily SQLite `.backup` cron script.
- **Acceptance Criteria:**
  - Deploying the published bundle onto a clean Linux host/VM starts automatically on boot and serves `/` and `/admin` on LAN with non-LAN inbound ports blocked by `ufw`.

### `CR-26` â€” Author Single-SSID Wi-Fi Isolation Guide & Android Tablet Kiosk Setup Guide
- **Labels:** `docs`, `deployment`, `area:network`, `P1-high`
- **Dependencies:** `CR-25`
- **Scope:**
  - Write `deploy/setup-pi-and-wifi.md` with step-by-step instructions for single-SSID server-online / tablets-offline router isolation (DHCP reservation + IP range WAN block, MAC group block, no-gateway fallback, VLAN option) and verification steps.
  - Write `deploy/tablet-kiosk-setup.md` covering Fully Kiosk Browser & Chrome PWA + Android Screen Pinning, stay-awake settings, and handling Android's one-time *"Wi-Fi has no internet â€” stay connected"* prompt.
- **Acceptance Criteria:**
  - Guides include concrete verification checklists (e.g., tablet loads `http://192.168.1.50` while `https://example.com` fails; server can run `apt update` over the same Wi-Fi).

---

## Milestone 9 â€” Automated & Manual QA Hardening & 50-Tablet Load Testing
*Goal: Prove production church-day reliability under real load and real liturgical workflows.*

### `CR-27` â€” Backend Unit & SignalR Integration Test Suite (`xUnit`)
- **Labels:** `testing`, `area:server`, `P0-critical`
- **Dependencies:** `CR-05`, `CR-06`, `CR-07`, `CR-09`
- **Scope:**
  - Complete automated unit and `WebApplicationFactory` + SignalR integration tests as specified in [testing_plan.md](testing_plan.md).
- **Acceptance Criteria:**
  - 100% pass rate in CI with >85% coverage on Calendar, Rule Evaluator, Variable Resolver, Auth/Lock, and Hub state transitions.

### `CR-28` â€” Playwright End-to-End Multi-Tab Sync & Tablet Lock Test Suite
- **Labels:** `testing`, `area:reader-ui`, `area:admin-ui`, `P1-high`
- **Dependencies:** `CR-12`, `CR-15`, `CR-17`
- **Scope:**
  - Implement Playwright E2E suite simulating 1 Admin + 2â€“5 concurrent Reader browser contexts testing live stanza sync, font persistence, locked navigation, scroll reset, theme/standby toggles, seasonal date override, Take Over Control, playlists, and live typo editing.
- **Acceptance Criteria:**
  - Full Playwright suite runs headless in CI and verifies zero console errors and zero external network requests from Reader tabs.

### `CR-29` â€” Golden-Page Benchmark Suite for AI PDF Ingestion (`pytest`)
- **Labels:** `testing`, `ai-pipeline`, `area:pdf-importer`, `P1-high`
- **Dependencies:** `CR-24`
- **Scope:**
  - Build a curated 10â€“15 golden-page test fixture set extracted from *The Holy Euchologion* (spanning 3-col, 2-col En/Ar, 2-col Cop/Ar, 1-col, mixed Greek, grey bar, teal bar, seasonal rubrics, and highlight-annotated pages) plus mocked-LLM deterministic tests and live-LLM quality regression checks.
- **Acceptance Criteria:**
  - Deterministic unit/invariant tests run in CI (`<15s`); live-LLM golden-page suite passes all script cleanliness and rule accuracy thresholds.

### `CR-30` â€” 60-Tablet SignalR Load & Wi-Fi Reconnect Storm Test Harness
- **Labels:** `testing`, `area:server`, `P1-high`
- **Dependencies:** `CR-09`, `CR-25`
- **Scope:**
  - Build `tests/ChurchReader.LoadTests` spawning 60 simultaneous SignalR tablet clients + 2 admin clients against the running server (and Raspberry Pi target).
  - Measure broadcast fan-out latency (`p50`, `p95`, `p99`), memory/CPU overhead, and simulate simultaneous network drop + jittered reconnect storm.
- **Acceptance Criteria:**
  - 60 concurrent tablets receive every stanza push with `p99 < 200ms`, 0 dropped revisions, and full recovery within `<10s` after simulated Wi-Fi drop.

### `CR-31` â€” Full Ingestion & Liturgical Proof-Reading of *The Holy Euchologion*
- **Labels:** `ai-pipeline`, `area:pdf-importer`, `P1-high`
- **Dependencies:** `CR-24`, `CR-29`
- **Scope:**
  - Run the 5-stage AI ingestion pipeline across all 560 pages of *The Holy Euchologion*, review flagged chunks in the HTML Proof Viewer, fix any edge cases, and import the verified JSON into `churchreader.db`.
- **Acceptance Criteria:**
  - All services in the TOC are navigable in canonical order with verified Unicode Coptic/Arabic/English and active seasonal rules.

### `CR-32` â€” Church Hardware Dress Rehearsal & Manual QA Sign-Off
- **Labels:** `testing`, `deployment`, `P1-high`
- **Dependencies:** `CR-26`, `CR-30`, `CR-31`
- **Scope:**
  - Execute the full Manual Testing Plan on physical Android tablets + Raspberry Pi/Mini PC + church router (single-SSID isolation, full Vespers/Matins/Liturgy walkthrough, seasonal overrides, controller handoff, standby mode).
- **Acceptance Criteria:**
  - All manual sign-off checklist items in `testing_plan.md` pass with zero P0/P1 defects.
