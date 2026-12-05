# ChurchReader — System Architecture & Design (v2)

A local-network prayer book reader and live controller designed for ~50 Android tablets in church. One leader controls the active prayer stanza from `/admin`, while congregation tablets stay locked in real-time sync with independent local font-size adjustments and zero internet access.

---

## 1. Agreed Requirements Summary

| Area | Decision |
|---|---|
| **Books & Languages** | Under 20 liturgical prayer books (some split across multiple PDFs); adaptive multilingual columns (`English | Coptic | Arabic`, `English | Arabic`, `Coptic | Arabic`, `English-only`, plus occasional Greek). |
| **Canonical Order & Structure** | Sections follow a strict canonical liturgical order (`Book → Service → Section → Chunk`), preserving Speaker Roles (`P`, `D`, `C`, `R`, `D/C`), Red Rubrics, Inaudible/Silent Priest prayers, Seasonal blocks, Parallel Verse Rows, and Cross-Reference links. |
| **Coptic Calendar & Seasons** | Offline Coptic liturgical calendar engine linking sections/readings (e.g., Katameros, Synaxarium, seasonal hymns) to fixed Coptic dates, date ranges, movable Pascha-based feasts/fasts, and Adam/Watos days — plus **dynamic inline word/phrase substitution** for prayers/hymns whose wording changes by Coptic date or season. |
| **Sync Granularity** | Stanza / verse-block level (1–4 verses per step). Local vertical scroll is allowed **only** inside the active stanza when a user's large font overflows the screen. |
| **Tablet Reader UX** | Ultra-minimal offline PWA (Chrome / Kiosk Browser / Android Screen Pinning). Only local `A−` / `A+` font-size buttons (saved per tablet). No page navigation. |
| **Theme & Standby** | Admin-controlled church-wide theme (default **Warm Dark** for low glare; 1-tap toggle to **Warm Paper / Light**), plus a **Standby / Sermon** mode (church logo / dimmed screen). |
| **Admin Navigation** | Single church-wide broadcast channel. Hybrid controls: ordered TOC with automatic today's Coptic-season filtering, Next/Prev with live preview, instant multilingual search, **Jump Back** history stack, **Quick-Pin** frequent responses, Coptic Date/Season override, and optional saved **Service Playlists**. |
| **Admin Access** | PIN-protected `/admin` usable from any phone/tablet/laptop on local Wi-Fi, with an **Active Controller** lock and a **Take Over Control** handoff button. |
| **Ingestion & Editing** | One-time **AI/LLM-powered** multi-stage Python CLI pipeline (AI/LLM used at every stage, not just OCR) run on a PC to produce verified JSON imported into SQLite, plus a lightweight built-in `/admin` editor for ongoing typo fixes and chunk splitting/merging. |
| **Hosting & Networking** | Dedicated Raspberry Pi / Linux Mini PC connected to church Wi-Fi **with internet access** (for updates/backups/book syncs) while the ~50 tablets on the **same Wi-Fi SSID** are blocked from internet (LAN-only). **ASP.NET Core (C#) + SignalR + SQLite (FTS5)** + static offline **PWA**. |

---

## 2. High-Level System Architecture

```mermaid
flowchart LR
    subgraph Prep["One-Time AI Ingestion (Dev PC)"]
        PDFs["Multi-PDF Prayer Books"]
        PyAI["5-Stage AI/LLM Python CLI"]
        Proof["HTML QA Proof Viewer"]
        JSON["Verified Book JSON + Rules"]
        PDFs --> PyAI --> Proof --> JSON
    end

    subgraph Internet["Internet (Optional)"]
        Updates["OS Patches / Backups / Book Bundles"]
    end

    subgraph ChurchWiFi["Church Wi-Fi (Single SSID)"]
        Router["Church Router (Firewall: Server WAN Allowed / Tablets LAN-Only)"]

        subgraph Server["Raspberry Pi / Mini PC (192.168.1.50)"]
            API["REST API & Static PWA"]
            Cal["Offline Coptic Calendar & Substitution Engine"]
            Hub["SignalR Sync Hub"]
            DB[("SQLite + FTS5")]
            Fonts["Bundled Fonts (Latin, Arabic, Coptic)"]
            API --> Cal
            API --> DB
            Hub --> Cal
            Hub --> DB
        end

        Admin["Admin Controller (/admin)"]
        T1["Tablet 1 (LAN-Only PWA)"]
        T2["Tablet 2 (LAN-Only PWA)"]
        TN["Tablet 50 (LAN-Only PWA)"]

        Server <-->|"WAN Allowed"| Router
        Router <--> Updates
        Admin <-->|"SignalR + REST (PIN + Lock)"| Hub
        Admin <--> API
        Hub -->|"Real-Time Resolved Stanza Push"| T1
        Hub -->|"Real-Time Resolved Stanza Push"| T2
        Hub -->|"Real-Time Resolved Stanza Push"| TN
    end

    JSON -.->|"Import into DB"| DB
```

> [!IMPORTANT]
> **Zero External Runtime Dependencies on Tablets:** Every font (Latin serif/sans, Arabic Naskh/Amiri, Coptic Antinoou / Noto Sans Coptic), icon, CSS, and JS bundle is embedded in `wwwroot/` and served locally by ASP.NET Core. Tablets never touch the internet, and the entire liturgical service works identically even if the church's internet connection goes down.

---

## 3. Canonical Ordering & Data Model (SQLite)

A single SQLite database file (`churchreader.db`) stores the liturgical library, Coptic calendar rules, dynamic phrase substitutions, church profile variables, playlists, and live session state.

```mermaid
erDiagram
    Book ||--o{ Section : contains
    Section ||--o{ Section : nests
    Section ||--o{ Chunk : contains
    Playlist ||--o{ PlaylistItem : orders
    PlaylistItem }o--|| Section : references
    LiturgicalVariable ||--o{ LiturgicalVariableOption : has

    Book {
        string Id PK
        string TitleEn
        string TitleAr
        string TitleCop
        string BookType
        int CanonicalOrder
        string DefaultColumnsJson
    }

    Section {
        string Id PK
        string BookId FK
        string ParentSectionId FK
        string TitleEn
        string TitleAr
        string TitleCop
        int CanonicalOrder
        string SlotKey
        string LiturgicalRuleJson
        bool IsPinnedQuickJump
        string SourcePageRange
    }

    Chunk {
        string Id PK
        string SectionId FK
        int CanonicalOrder
        string Label
        string SpeakerRole
        bool IsInaudible
        bool IsSeasonal
        string LiturgicalRuleJson
        string CrossRefSectionId
        string ColumnsJson
        string BlocksJson
    }

    LiturgicalVariable {
        string Key PK
        string Description
        string Category
    }

    LiturgicalVariableOption {
        string Id PK
        string VariableKey FK
        int Priority
        string LiturgicalRuleJson
        string ValueEn
        string ValueCop
        string ValueAr
    }

    ChurchProfile {
        string Key PK
        string ValueEn
        string ValueCop
        string ValueAr
    }

    Playlist {
        string Id PK
        string Name
        string Description
        string CreatedAt
    }

    PlaylistItem {
        string Id PK
        string PlaylistId FK
        string SectionId FK
        int SortOrder
        bool IsSkipped
    }

    LiveState {
        int SingletonId PK
        string ActiveChunkId
        string ActivePlaylistId
        string Mode
        string Theme
        string CopticDateOverride
        bool UseVespersNextDay
        string ActiveControllerId
        string ActiveControllerName
        int Revision
        string UpdatedAt
    }
```

### Canonical Ordering & Seasonal Slots
- **Strict Canonical Flow:** Every `Book`, `Section` (nested up to 3 levels: `Book → Service → Section`), and `Chunk` carries an explicit integer `CanonicalOrder` (`10, 20, 30...`) matching the authoritative order of the prayer book.
- **Ordered Seasonal Slots (`SlotKey`):** When multiple seasonal alternatives belong to the exact same point in a service (e.g., *Verses of the Cymbals*, *Gospel Response*, *Praxis Response*, *Fractions*), they share a `SlotKey` (e.g., `basil.gospel-response`) and sit at that exact `CanonicalOrder` position.
  - When rendering the Admin TOC for a given Coptic date, the matching seasonal section(s) appear directly inline in canonical order.
  - Non-matching seasonal variants at that slot collapse into a neat expandable `"Other Seasons (N)"` group right at that slot so the priest/deacon can still override or jump to any variant in 1 tap.
- **Cross-References (`CrossRefSectionId`):** Rubrics that point elsewhere in the book (e.g., *"See Psalm 150 on p. 290"* or *"As shown on p. 23"*) become clickable 1-tap jump links in `/admin` that push the current stanza onto the **Jump Back** stack so the leader returns effortlessly.

### Adaptive Multi-Column `BlocksJson` Schema
Because real liturgical books switch layouts mid-book (confirmed in *The Holy Euchologion* analysis in Section 8), each chunk declares the columns present (`["en","cop","ar"]`, `["en","ar"]`, `["cop","ar"]`, or `["en"]`) and each block carries only the populated languages:

```json
{
  "columns": ["en", "cop", "ar"],
  "blocks": [
    {
      "type": "rubric",
      "en": "The priest prays silently while offering incense:",
      "ar": "يصلي الكاهن سراً أثناء تقديم البخور:"
    },
    {
      "type": "verse",
      "speaker": "P",
      "isInaudible": true,
      "en": "O God the Great, the Eternal... for Thou {{ChristAction}} and saved us.",
      "cop": "Ⲫϯ ⲡⲓⲛⲓϣϯ ⲡⲓϣⲁ ⲉ̀ⲛⲉϩ... ϫⲉ ⲁⲕ{{ChristAction}} ⲁⲕⲥⲱϯ ⲙ̀ⲙⲟⲛ.",
      "ar": "يا الله العظيم الأبدي... لأنك {{ChristAction}} وخلصتنا."
    }
  ]
}
```

Supported block types: `heading`, `subheading`, `rubric`, `verse`, `refrain`, `cross_ref`.
Supported speaker badges: `P` (Priest), `D` (Deacon), `C` (Congregation), `R` (Reader), `D/C` (Deacon & Congregation), `None`.

### Full-Text Search (`ChunkSearchFts`)
- SQLite **FTS5** virtual table indexing `Chunk.Id`, `Section` titles, and flattened `en` / normalized `ar` (diacritics/tashkeel, hamza variants, and tatweel stripped for forgiving search) / Unicode `cop` text.
- Sub-20ms multilingual live search across all ~20 books.

---

## 4. Offline Coptic Liturgical Calendar & Dynamic Substitution Engine

### A. Deterministic Offline `CopticCalendarService`
Runs 100% locally inside `ChurchReader.Server` with zero external API calls:

1. **Gregorian ↔ Coptic Conversion:** Converts any Gregorian date to `(CopticYear, CopticMonth [1..13], CopticDay [1..30])`, handling the 13th month (**Nasie**: 5 days, or 6 days in Coptic leap years when `(CopticYear + 1) % 4 == 0`).
2. **Liturgical Sunset / Vespers Rule:** Supports a 1-tap `Eve / Vespers (Next Liturgical Day)` toggle in `/admin` (since Coptic liturgical days begin at sunset — e.g., Saturday Vespers uses Sunday's Coptic date and readings).
3. **Movable Feasts & Fasts (Alexandrian Pascha Computus):** Computes Orthodox Easter Sunday for any year and derives every movable day by offset (`paschaOffset`):
   - Fast of Nineveh (`-69..-66`), Great Lent (`-55..-9` with all 8 named Sundays & Last Friday), Lazarus Saturday (`-8`), Palm Sunday (`-7`), Holy Pascha Week (`-6..-1`, Maundy Thursday `-3`, Good Friday `-2`, Bright Saturday `-1`), Resurrection (`0`), Thomas Sunday (`+7`), Holy 50 Days (`0..+49`), Ascension (`+39`), Pentecost (`+49`), Apostles' Fast (`+50` to `5 Abib`), Fast of St. Mary (`1–16 Mesra`), Nativity Fast (`16 Hatour–28 Kiahk`).
4. **Liturgical Tune & Period Flags:**
   - **Tune:** `Adam` (Sun, Mon, Tue) vs. `Watos` (Wed, Thu, Fri, Sat).
   - **Agricultural Blessing Period:** `SeedsAndHerbs` (`10 Babah–10 Touba`), `AirOfHeaven` (`11 Touba–11 Baouna`), `WatersOfRivers` (`12 Baouna–9 Babah`).
   - **29th of the Month Commemoration:** True on the 29th of every Coptic month **except** Touba and Amsheer.
5. **Admin Override:** Admins can override the active Coptic date, season, or tune from `/admin` (for rehearsals, feast transfers, or testing) without altering the server clock.

### B. `LiturgicalRule` JSON Schema (Sections, Chunks & Daily Readings)
Both `Section` and `Chunk` rows accept an optional `LiturgicalRuleJson` object (null = applies year-round):

```json
{
  "matchMode": "any",
  "rules": [
    { "copticRange": { "from": "12-28", "to": "05-06" } },
    { "paschaOffsetRange": { "min": 0, "max": 39 } },
    { "copticDayOfMonth": 29, "excludeMonths": [5, 6] },
    { "seasons": ["GreatLent"], "daysOfWeek": ["Saturday", "Sunday"] },
    { "tune": "Adam", "serviceTypes": ["Matins", "Liturgy"] }
  ],
  "priority": 50
}
```

- **Daily Readings Books (Katameros / Synaxarium):** Books tagged `BookType = "DailyReadings"` index sections directly by `copticDate` (e.g., `"01-17"` = 17 Tout) or `paschaOffset` (e.g., `paschaOffset: -7` = Palm Sunday). `/admin` surfaces a 1-tap **"Today's Readings (e.g., 14 Kiahk)"** shortcut directly at the top of the TOC.

### C. Dynamic Inline Word & Phrase Substitution
Many Coptic hymns and prayers repeat the same core text year-round while swapping specific words based on the Coptic calendar (or local clergy).

| Token | Driven By | Example Seasonal Values (English / Coptic / Arabic) |
|---|---|---|
| `{{ChristAction}}` | Coptic Date & Pascha Season | Ordinary: *hast come* / `ⲁⲕⲓ̀` / `أتيت`<br>28 Kiahk–6 Touba (Nativity): *was born* / `ⲁⲩⲙⲁⲥⲕ` / `ولدت`<br>10–12 Touba (Theophany): *was baptised* / `ⲁⲕϭⲓⲱⲙⲥ` / `اعتمدت`<br>17 Tout, 10 Baramhat (Cross): *was crucified* / `ⲁⲩⲁϣⲕ` / `صلبت`<br>Resurrection–Ascension, 29th of month (excl. Touba/Amsheer), Sundays Apostles'–Hatour: *has risen* / `ⲁⲕⲧⲱⲛⲕ` / `قمت` |
| `{{SeasonalBlessing}}` | Annual Coptic Date Range | `10 Babah–10 Touba`: *seeds and herbs*<br>`11 Touba–11 Baouna`: *air of heaven*<br>`12 Baouna–9 Babah`: *waters of the rivers* |
| `{{PopeName}}` | `ChurchProfile` table | Configurable per church (e.g., *Pope Abba Tawadros II* / `Ⲡⲁⲡⲁ Ⲁⲃⲃⲁ Ⲑⲉⲟ̀ⲇⲱⲣⲟⲥ` / `البابا الأنبا تواضروس الثاني`) |
| `{{BishopName}}` | `ChurchProfile` table | Configurable diocesan bishop / metropolitan name (or omitted if blank) |

**Server-Side Resolution:** Right before broadcasting a chunk over SignalR, `ChurchReader.Server` resolves every `{{Token}}` using the active Coptic date + `LiturgicalVariableOption` priority rules (plus any live admin override). Tablets receive final, clean multilingual text—no rule engine needed on the tablet—while `/admin` visually underlines resolved tokens with a 1-tap popover to inspect or override the active seasonal wording.

---

## 5. Real-Time Sync Protocol (SignalR)

All congregation tablets connect to `/hubs/reader` on page load.

### Live State Payload
```json
{
  "revision": 42,
  "mode": "Reading",
  "theme": "warm-dark",
  "copticDate": {
    "formatted": "29 Kiahk 1743",
    "season": "Nativity Feast",
    "tune": "Watos"
  },
  "bookTitle": { "en": "The Holy Euchologion", "ar": "الخولاجي المقدس" },
  "sectionTitle": { "en": "Liturgy of St. Basil — Prayer of Reconciliation", "ar": "قداس القديس باسيليوس — صلاة الصلح" },
  "chunk": {
    "id": "euch-basil-reconcil-03",
    "columns": ["en", "cop", "ar"],
    "blocks": [ /* Resolved multilingual blocks */ ]
  }
}
```

### Reliability & Resilience Guarantees
- **Instant Hydration:** On initial connect and on any reconnect, the server immediately pushes the current resolved `LiveState` snapshot.
- **Revision Guard:** Tablets ignore stale messages where `revision <= lastSeenRevision`.
- **Jittered Reconnect Backoff:** Randomized backoff intervals (`0.5–2s`, `2–5s`, `5–10s`) prevent a 50-tablet thundering herd after a Wi-Fi blip.
- **Restart Persistence:** `LiveState` (including active chunk, theme, standby mode, and Coptic date override) is persisted in SQLite so power flickers resume on the exact stanza.
- **Scroll Reset:** Changing `chunk.id` resets tablet scroll position to `scrollTop = 0`.

---

## 6. User Interfaces

### A. Congregation Tablet Reader (`/`)
- **Zero-clutter display:** Minimal top bar showing Book & Section breadcrumb (subtle, non-interactive) + active stanza in adaptive 1-, 2-, or 3-column layout (auto-RTL for Arabic, crisp Unicode Coptic, speaker badge `P`/`D`/`C`/`R`, muted crimson/gold rubrics, subtle left border accent for inaudible priest prayers).
- **Locked navigation:** No navigation links, no swipe gestures, no history buttons. Vertical scrolling activates **only** if a tablet's enlarged font overflows the viewport height.
- **Local font controls only:** Two subtle corner pills (`A−` / `A+`) adjusting scale (`0.8x` to `2.2x`), saved in `localStorage`. Fixed languages and admin-controlled theme.
- **Standby Mode:** Smooth crossfade to a dimmed Warm Dark screen with a minimal cross/church emblem during sermons or pre-service.
- **Connection status:** Invisible while connected; tiny amber dot in the corner only when offline/reconnecting.

### B. Admin Controller (`/admin`)
- **PIN Auth & Active Controller Lock:** Local PIN login (HttpOnly session cookie). Displays the current active controller (e.g., *"Active: Deacon Mark's iPad"*). Other logged-in admins default to **Observe Mode** until pressing **Take Over Control**.
- **Coptic Date & Season Ribbon:** Displays today's Coptic date, active season, and Adam/Watos tune at the top with a 1-tap modal to toggle **Vespers (Next Day)** or override the Coptic date/season for rehearsals or feast days.
- **Live Operating Deck:**
  - **Current & Next Stanza Preview** with resolved seasonal words subtly highlighted (click to inspect/override).
  - **Thumb-friendly `Prev` / `Next` buttons** following the canonical ordered flow (or active Service Playlist).
  - **Jump Back Stack (`↩ Return`)** for non-linear jumps to seasonal hymns, cross-referenced pages, or other books.
  - **Quick-Pin Bar** for frequent responses (*Lord Have Mercy*, *Our Father*, *Creed*, *Psalm 150*).
  - **Ordered TOC Drawer:** `Book → Service → Section → Stanza` in strict canonical order, automatically showing today's matching seasonal sections inline and folding non-matching seasons into expandable `"Other Seasons"` groups, plus a 1-tap **"Today's Readings"** shortcut for Katameros/Synaxarium.
  - **Instant Multilingual Search:** Searches English, diacritic-insensitive Arabic, and Coptic in `<20ms`.
  - **Global Switches & Telemetry:** `Live / Standby`, `Warm Dark / Warm Light`, and connected tablet counter (e.g., `47 tablets connected`).
- **Service Playlists (`/admin/playlists`):** Build ordered custom flows across books and toggle sections as Skipped.
- **Lightweight Content Editor (`/admin/editor`):** Fix typos, edit blocks/speakers/rubrics/`LiturgicalRule`s, manage `LiturgicalVariables` and `ChurchProfile` clergy names, **Split** or **Merge** chunks, and **Export/Import JSON** backups.

---

## 7. AI/LLM-Powered One-Time PDF Ingestion Pipeline (`tools/pdf-importer/`)

Liturgical PDFs combine legacy non-Unicode Coptic fonts, corrupted Arabic ligatures, variable column layouts, visual margin bars, and natural-language Coptic calendar rubrics. Deterministic Python heuristics alone cannot reliably parse them.

Therefore, **every stage of the ingestion pipeline uses AI/LLM models** orchestrated by a resumable Python CLI (using structured JSON schemas via Pydantic and per-page disk caching so re-runs never repay API cost for unchanged pages):

```mermaid
flowchart TD
    In["Book Folder (1..N Ordered PDFs)"] --> S1["Stage 1: AI TOC & Book Structure Discovery (Vision + Text LLM)"]
    S1 -->|"Canonical Section Tree & Page Ranges"| S2["Stage 2: Multimodal Page Extraction & Script Restoration (Vision LLM + Raw PDF Hints)"]
    S2 -->|"Clean Unicode EN / AR / COP + Margin Cues"| S3["Stage 3: LLM Semantic Tagging, Coptic Calendar Rules & Substitutions"]
    S3 -->|"Speakers, Rubrics, LiturgicalRule JSON, Tokens, Cross-Refs"| S4["Stage 4: LLM Cross-Page Stitching & Stanza Chunking"]
    S4 -->|"Balanced 1-4 Verse Chunks"| S5["Stage 5: LLM QA Critic + Automated Invariant Validators"]
    S5 -->|"Confidence Scores & Flagged Diffs"| Proof["Interactive HTML Proof Viewer (Human Sign-Off)"]
    Proof -->|"Approved Book JSON"| DB[("Import into churchreader.db")]
```

### Detailed Role of AI/LLM in Each Stage
1. **Stage 1 — AI TOC & Structure Discovery:**
   - Renders TOC pages + scans section-break pages across all PDFs in a book folder.
   - Vision/Text LLM produces the hierarchical `Book → Service → Section` outline with exact `CanonicalOrder`, `SlotKey` groupings for parallel seasonal hymns, and PDF page ranges.
2. **Stage 2 — Multimodal Page Extraction & Unicode Restoration:**
   - Renders each page as a high-DPI PNG and passes **both** the page image and a structured hint payload (raw PyMuPDF text spans, bounding boxes, font names, RGB colors, plus a CS-Coptic legacy font lookup hint) to a **Vision LLM**.
   - The Vision LLM reads the actual visual glyphs to output clean Unicode English, kashida-free/ligature-correct RTL Arabic, true Unicode Coptic (`U+2C80–U+2CFF`), and Greek where present.
   - Explicitly detects column layout per block (`3-col`, `2-col En/Ar`, `2-col Cop/Ar`, `1-col`), visual left-margin bars (grey = inaudible, teal = seasonal), speaker gutter letters (`P`, `D`, `C`, `R`, `D/C`, `+`), and **ignores** distracting proofreading highlight rectangles.
3. **Stage 3 — LLM Liturgical Tagging, Calendar Rules & Dynamic Substitutions:**
   - An LLM analyzes each section's headers, rubrics, and teal-bar seasonal callouts to emit structured `LiturgicalRuleJson` (fixed Coptic dates/ranges, Pascha offsets, seasons, Adam/Watos, 29th-of-month rules).
   - Identifies inline seasonal substitution clauses (e.g., *"for Thou (hast come / was born / was baptised / was crucified / has risen) and saved us"*) and parameterizes them into canonical `{{Token}}` placeholders + `LiturgicalVariableOption` entries.
   - Resolves textual page references (e.g., *"as shown on p. 23"*, *"Psalm 150 on p. 290"*) into typed `CrossRefSectionId` links.
4. **Stage 4 — LLM Cross-Page Stitching & Balanced Stanza Chunking:**
   - Stitches prayers and multi-verse hymns that break across PDF page boundaries.
   - Segments long prayers into balanced, liturgically natural **1–4 verse chunks** aligned row-by-row across all active languages (never splitting mid-sentence or separating a short priest cue from its immediate rubric).
5. **Stage 5 — LLM QA Critic Pass & HTML Proof Viewer:**
   - A second critic LLM pass cross-checks generated chunks against the original page images alongside deterministic validators (zero legacy CS-font ASCII leaks, zero Arabic kashidas/replacement chars, valid JSON schemas, aligned column row counts).
   - Outputs an interactive **HTML Proof Viewer** displaying the original PDF page image side-by-side with the rendered tablet preview and any flagged low-confidence items for rapid human review before importing into SQLite.

> [!TIP]
> **Cost & Speed Control:** The CLI caches every stage output per page hash (`cache/<book>/stageN/page_XXX.json`), supports `--pages 1-20` pilot runs, supports pluggable LLM providers (Gemini / OpenAI / Anthropic via a clean provider adapter), and supports batch APIs to keep full 560-page book ingestion fast and inexpensive.

---

## 8. Sample PDF Feasibility Analysis (*The Holy Euchologion*, 560 Pages)

We analyzed the uploaded sample PDF (*The Holy Euchologion — Diocese of the Midlands, UK*, 560 pages) across its TOC, Vespers/Matins, Liturgies of St. Basil/Gregory/Cyril, Fractions, Communion Hymns, and Back-of-Book Blessings. **Conclusion: The updated architecture handles this book end-to-end**, and inspecting it surfaced 7 critical real-world requirements now baked into our design:

| Forensic Finding in Sample PDF | Concrete Evidence Observed | How the Updated Architecture Handles It |
|---|---|---|
| **1. Legacy Non-Unicode Coptic Font** | Coptic column renders visually as Coptic, but PDF text layer is ASCII-mapped CS/Coptic Standard font (`Pieuxologion \`eqouab`, `~P_` for `Ⲡϭ̅ⲥ̅`, `V;` for `Ⲫϯ`, `]` for `ϣ`). | Stage 2 Vision LLM + CS-to-Unicode hint decoder converts to true Unicode Coptic (`U+2C80–U+2CFF`), verified by Stage 5 validator checking zero ASCII leaks in Coptic fields. |
| **2. Corrupted Arabic Text Layer & Heavy Kashidas** | Embedded text breaks ligatures (`اïـد` instead of `المجد`, `الأùـار` instead of `الأنهار`), reverses short phrases (`.ارحم رب يا`), and pads lines with Tatweel/Kashidas (`إرحمنـــــــا`). | Stage 2 Vision LLM reads the rendered page image directly, producing clean reflowable Unicode Arabic with zero kashidas and proper RTL word order. |
| **3. Variable Column Layouts Within One Book** | Contains **3-col** (`En|Cop|Ar` — main liturgies), **2-col** (`En|Ar` — Communion spiritual hymns), **2-col** (`Cop|Ar` — pp. 531–550 Blessings/Other Prayers), **1-col** (`En` — short Lenten/English hymns), and **mixed Greek+Coptic** (p. 341 *Asomen*). | Per-chunk `columns` array + optional per-language fields; Tablet Reader dynamically adapts to 3-col, 2-col, or 1-col cleanly. |
| **4. Visual Margin Bars & Speaker Gutter** | Grey left bar = silent/inaudible priest prayers; Teal left bar = seasonal inserts; Gutter letters `P`, `D`, `C`, `R`, `D/C`, `+` plus centered italic headers in back sections. | Stage 2 Vision LLM extracts `isInaudible`, `isSeasonal`, and normalized `speaker` directly from page visuals. |
| **5. Sporadic Proofreading Highlight Annotations** | PDF contains stray yellow/red/green highlight rectangles over random words (e.g., `bodkin`, `my lords`, `sufferings`). | Stage 2 prompt explicitly instructs Vision LLM to ignore highlight rectangles (and PyMuPDF strips PDF `/Highlight` annotations before rendering page PNGs!). |
| **6. Concrete Coptic Calendar & Word Substitution Rules** | Document explicitly defines `{{ChristAction}}` (*hast come / was born / was baptised / was crucified / has risen* with exact Coptic dates & 29th-of-month exclusions), `{{SeasonalBlessing}}` (`10 Babah–10 Touba`, `11 Touba–11 Baouna`, `12 Baouna–9 Babah`), Adam/Watos rules, movable Great Lent Sundays, and `Pope Abba (...)` / `Bishop Abba (...)` placeholders. | First-class `CopticCalendarService`, `LiturgicalRuleJson`, `LiturgicalVariable` substitution table, and `ChurchProfile` clergy settings handle every single rule natively. |
| **7. In-Book Page Cross-References** | Rubrics frequently direct readers elsewhere (*"as shown on p.23"*, *"see p.493"*, *"Psalm 150 on p290"*). | Stage 3 links page references to `CrossRefSectionId` for 1-tap Jump & Return in `/admin`. |

---

## 9. Hosting, Wi-Fi Network Isolation & Android Tablet Setup

### Answering Your Wi-Fi Question: Can the Server Have Internet While Tablets Do Not on the Same Wi-Fi?
**Yes — 100% possible on a single church Wi-Fi SSID.** You do **not** need a second router or separate Wi-Fi network. Because Wi-Fi LAN communication happens inside your router's local subnet (`192.168.1.x`) while internet access crosses the router's WAN interface, you simply allow the server's IP to reach WAN while blocking the tablets' IP range from WAN:

```mermaid
flowchart LR
    WAN(("Church Internet (WAN)"))
    Router["Church Wi-Fi Router (192.168.1.1)"]
    Server["ChurchReader Server (Static/Reserved 192.168.1.50)"]
    Tablets["50 Android Tablets (DHCP Pool 192.168.1.100 - 192.168.1.200)"]

    Server <-->|"LAN + WAN Allowed"| Router
    Router <-->|"Internet"| WAN
    Tablets <-->|"LAN to 192.168.1.50 Allowed"| Server
    Tablets -.-x|"WAN Blocked by Router Firewall"| WAN
```

### Recommended Router Configuration Options (Pick What Your Router Supports)
1. **Option A — Static Server IP + Tablet DHCP Range WAN Block (Recommended):**
   - Give the Raspberry Pi / Mini PC a **DHCP IP Reservation** outside the tablet range (e.g., `192.168.1.50`).
   - Set the DHCP pool for dynamic clients (or static reservations for tablets) to `192.168.1.100–192.168.1.200`.
   - Add one **Outbound Firewall / Access Control Rule** on the router: **Block WAN / Internet** for `192.168.1.100–192.168.1.200` (local LAN traffic to `192.168.1.50` remains unrestricted).
2. **Option B — Per-Device MAC Internet Pause (Consumer Routers: Asus, TP-Link, Netgear, Eero, Deco):**
   - Connect each tablet once, group them under a router profile named `"Church Tablets"`, and set Internet Access = **Blocked / Paused**. LAN traffic to `http://192.168.1.50` continues working normally.
3. **Option C — No-Gateway Static IP Fallback (Very Basic Routers):**
   - Assign tablets static IPs with **no default gateway** (or blank DNS) — tablets can reach `192.168.1.50` on the LAN and physically cannot route to the internet. *(Note: Android will show a one-time `"Wi-Fi has no internet — Stay connected"` prompt; check "Don't ask again" once per tablet.)*
4. **Option D — VLAN Separation (UniFi / Omada / MikroTik APs):**
   - Place tablets on a WAN-blocked VLAN with a single allow rule to `192.168.1.50:80`; place the server on the main LAN with internet.

> [!IMPORTANT]
> **Security Hardening Since the Server Has Internet Access:**
> - **Zero Router Port Forwarding:** Never expose port 80/5000 to the public internet.
> - **Server Firewall (`ufw`):** Allow inbound ports `80/tcp` (ChurchReader) and `22/tcp` (SSH) **only** from the local subnet (`192.168.1.0/24`); deny all other inbound traffic.
> - **Outbound Internet Use:** Used only for OS security patches, encrypted cloud backups of `churchreader.db`, or pulling newly ingested prayer book JSON bundles.

### Raspberry Pi / Mini PC & Android Tablet Setup
- **Self-Contained Deployment:** `dotnet publish -c Release -r linux-arm64 --self-contained` (Pi) or `linux-x64` (Mini PC), managed by `systemd` (`churchreader.service`, `Restart=always`).
- **Keep-Awake on Local HTTP:** Use **Fully Kiosk Browser** (free/low-cost, auto-launches `http://192.168.1.50/` on boot, keeps screen awake over HTTP, blocks back/home navigation) **or** Chrome PWA ("Add to Home Screen") + Android Screen Pinning + 30-minute screen timeout / Stay Awake.

---

## 10. Project Structure

```text
ChurchReader/
├── src/
│   ├── ChurchReader.Server/          # ASP.NET Core 8/9 + SignalR + SQLite + FTS5
│   │   ├── Calendar/                 # Offline CopticCalendarService, Pascha computus, LiturgicalRuleEvaluator
│   │   ├── Data/                     # SQLite schema, migrations, FTS5 search, VariableResolver, repositories
│   │   ├── Hubs/                     # ReaderHub (broadcast, reconnect, controller lock)
│   │   ├── Endpoints/                # REST APIs (books, calendar, playlists, editor, auth, import/export)
│   │   └── wwwroot/                  # Built offline PWA + bundled Latin/Arabic/Coptic fonts
│   └── ChurchReader.Web/             # React + TypeScript + Vite (builds into Server/wwwroot)
│       ├── src/pages/ReaderPage      # Ultra-minimal locked tablet view (adaptive 1/2/3-col)
│       ├── src/pages/AdminPage       # Live deck, Coptic date bar, ordered TOC, search, jump-back, pins
│       ├── src/pages/PlaylistsPage   # Service order builder
│       └── src/pages/EditorPage      # Typo, rule, variable & chunk split/merge editor
├── tests/
│   ├── ChurchReader.Server.Tests/    # xUnit unit + SignalR integration tests
│   ├── ChurchReader.Web.E2E/         # Playwright multi-tab live sync & tablet UX tests
│   └── ChurchReader.LoadTests/       # 50+ concurrent SignalR tablet simulation harness
├── tools/
│   └── pdf-importer/                 # 5-stage AI/LLM Python CLI + pytest golden-page suite + HTML Proof Viewer
└── deploy/
    ├── churchreader.service          # systemd unit file
    ├── setup-pi-and-wifi.md          # Server hardening & single-SSID Wi-Fi isolation guide
    └── tablet-kiosk-setup.md         # Android tablet setup checklist
```
