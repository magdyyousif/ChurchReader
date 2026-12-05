# ChurchReader — Automated & Manual Testing Plan

This testing plan ensures ChurchReader is reliable under live church conditions: zero-internet tablets, ~50 simultaneous devices, accurate Coptic liturgical dates and seasonal word substitutions, crisp multilingual rendering (English, Unicode Coptic, RTL Arabic), and verified AI-ingested prayer books.

---

## 1. Testing Strategy & Quality Gates

```mermaid
flowchart TD
    L1["Layer 1: Unit Tests (xUnit / Vitest / pytest) — Every Commit in CI"]
    L2["Layer 2: Integration & SignalR Hub Tests (WebApplicationFactory) — Every PR"]
    L3["Layer 3: Playwright Multi-Tab E2E & Offline Network Audit — Every PR"]
    L4["Layer 4: AI PDF Golden-Page Regression Suite — On Importer Changes"]
    L5["Layer 5: 60-Tablet SignalR Load & Wi-Fi Drop Storm — Pre-Release"]
    L6["Layer 6: Physical Android Tablet, Router Isolation & Dress Rehearsal — Release Gate"]

    L1 --> L2 --> L3 --> L4 --> L5 --> L6
```

### Release Exit Criteria
- **CI Green:** 100% pass rate on all unit, integration, Playwright E2E, and deterministic PDF-importer tests.
- **Zero External Requests on Reader:** Automated network assertion proves `/` makes **0** outbound requests outside `localhost`/LAN.
- **Scale Target Met:** 60 concurrent simulated tablets receive broadcasts at `p99 < 200ms` with 0 missed revisions after a simulated Wi-Fi drop.
- **Script Fidelity:** 0 legacy CS-font ASCII characters in Coptic fields and 0 Arabic kashidas/broken ligatures across imported books.
- **Live Rehearsal Passed:** Full physical walkthrough on church Wi-Fi router + real Android tablets passes with zero P0/P1 defects.

---

## 2. Automated Testing Plan

### 2.1 Backend Unit Tests (`tests/ChurchReader.Server.Tests` — xUnit)

| Test Suite | Key Automated Test Cases |
|---|---|
| **`CopticCalendarServiceTests`** | • Fixed Gregorian → Coptic dates across all 13 months (`1 Tout`, `29 Kiahk`, `11 Touba`, `1–5 Nasie`).<br>• Coptic leap year (`6 Nasie`) vs. common year (`5 Nasie`), including Gregorian leap years (2024, 2028, 2032).<br>• Alexandrian Pascha / Orthodox Easter dates verified for 2020–2035.<br>• Movable season boundaries: Fast of Nineveh, Great Lent weekdays vs. 8 named Sundays + Last Friday, Lazarus Saturday, Palm Sunday, Maundy Thursday, Good Friday, Bright Saturday, Resurrection, Thomas Sunday, Holy 50 Days, Ascension, Pentecost, Apostles' Fast, St. Mary's Fast.<br>• `Adam` (Sun/Mon/Tue) vs. `Watos` (Wed/Thu/Fri/Sat) tune detection.<br>• Agricultural periods: `10 Babah–10 Touba` (Seeds), `11 Touba–11 Baouna` (Air), `12 Baouna–9 Babah` (Waters) — including exact boundary transitions (`9→10 Babah`, `10→11 Touba`, `11→12 Baouna`).<br>• 29th-of-month commemoration true on `29 Baramhat` / `29 Tout`, false on `29 Touba` & `29 Amsheer`.<br>• Vespers next-day toggle shifts Saturday evening to Sunday's Coptic date & tune. |
| **`LiturgicalRuleEvaluatorTests`** | • Single fixed date (`17 Tout`), year-wrapping Coptic range (`28 Kiahk–6 Touba`), Pascha offset range (`0..39`), compound `matchMode: "all"` vs. `"any"`.<br>• Priority tie-breaking when a major feast overlaps a Sunday or monthly 29th.<br>• Canonical TOC ordering preserved while non-matching `SlotKey` variants are folded.<br>• Daily readings (`Katameros`/`Synaxarium`) exact lookup by Coptic date and by Pascha offset. |
| **`LiturgicalVariableResolverTests`** | • `{{ChristAction}}` resolves to exact English/Coptic/Arabic strings for all 5 seasonal cases.<br>• `{{SeasonalBlessing}}` resolves to Seeds / Air / Waters on boundary dates.<br>• `{{PopeName}}` & `{{BishopName}}` substitute from `ChurchProfile`; blank optional values omit cleanly with no dangling `{{...}}` tokens.<br>• Admin live override takes precedence over calendar default and reverts cleanly on clear. |
| **`SearchNormalizationTests`** | • Arabic search strips tashkeel (`U+064B–U+065F`), Tatweel (`U+0640`), normalizes `أ/إ/آ→ا`, `ة→ه`, `ى→ي`.<br>• Searching `"المجد"` matches `"اَلْمَجْدُ"`; searching Coptic Unicode and English phrases returns ranked chunks with `<20ms` latency on a 5,000-chunk fixture DB. |
| **`AuthAndLockTests`** | • Valid PIN issues HttpOnly cookie; invalid PIN returns `401` and rate-limits repeated bad attempts.<br>• Non-active controller mutation returns `409 Conflict`; `TakeOverControl` atomically transfers lock and increments revision. |

### 2.2 Backend Integration & SignalR Tests (`WebApplicationFactory` + SignalR `HubConnection`)

| Scenario | Verification |
|---|---|
| **Live Fan-Out & Hydration** | Connect 5 SignalR `Reader` clients + 1 `Admin` client. Admin advances chunk → all 5 readers receive identical payload with `revision = N+1`. Connect 6th late-joining tablet → immediately receives snapshot `N+1`. |
| **Revision Guard** | Confirm monotonic `revision` increments on every chunk change, theme toggle, standby toggle, date override, and live edit. |
| **Multi-Admin Handoff** | Admin A holds lock; Admin B joins in Observe Mode; Admin B's `NavigateToChunk` fails; Admin B invokes `TakeOverControl` → Admin A receives `ControlTransferred` event and Admin B's next navigation succeeds. |
| **Server Restart Persistence** | Set active chunk, `Standby` mode, `warm-light` theme, and `29 Kiahk` override → dispose & recreate `WebApplicationFactory` on the same SQLite DB → newly connecting tablet hydrates the exact pre-restart state. |
| **Dynamic Date Override Broadcast** | While sitting on a chunk containing `{{ChristAction}}`, Admin overrides Coptic date from `15 Babah` to `29 Kiahk` → connected tablets automatically receive updated resolved text (`"was born"` / `ⲁⲩⲙⲁⲥⲕ` / `ولدت`). |
| **JSON Round-Trip Integrity** | Import multi-layout Book JSON → export Book JSON → re-import into fresh DB → assert exact canonical ordering, blocks, rules, and FTS5 search results match. |

### 2.3 Frontend Component & End-to-End Tests (`Vitest` + `Playwright`)

#### Component Unit Tests (`Vitest` + React Testing Library)
- Adaptive column layout renders 3-col (`En|Cop|Ar`), 2-col (`En|Ar`, `Cop|Ar`), and 1-col (`En`) without empty ghost columns.
- Arabic cells always carry `dir="rtl"` and Arabic font family; Coptic cells use bundled Coptic font class.
- Inaudible priest prayers render subtle left accent border; rubrics render distinct crimson/gold styling; speaker badges (`P`, `D`, `C`, `R`, `D/C`) render accurately.
- `A−` / `A+` buttons clamp cleanly to `[0.8x, 2.2x]` and persist to `localStorage`.
- Revision guard ignores out-of-order stale snapshots (`revision <= current`).

#### Playwright Multi-Tab Live Sync E2E Tests (`tests/ChurchReader.Web.E2E`)
- **Zero-External-Network Audit:** Intercept all requests from `/` Reader tab — fail the test if **any** request targets an external domain (verifies 100% bundled fonts/assets).
- **Multi-Tablet Live Sync:** Open 1 Admin browser context + 3 Reader browser contexts (representing 3 Android tablets at portrait & landscape viewports). Admin logs in with PIN, steps `Next`/`Prev`, jumps via TOC, jumps via Arabic search, and verifies all 3 Reader tabs mirror the exact stanza within `<500ms`.
- **Tablet Lock & Local Independence:**
  - Verify Reader tab contains zero navigation links/buttons to `/admin` or other stanzas.
  - Set Tablet 1 font to `2.0x` and Tablet 2 font to `0.9x` → verify Tablet 1 scrolls vertically when overflowing while Tablet 2 stays unscrollable; reload Tablet 1 and verify `2.0x` persists.
  - Scroll Tablet 1 halfway down a long chunk → Admin pushes next chunk → verify Tablet 1 resets to `scrollTop === 0`.
- **Global Theme & Standby:** Admin toggles `Warm Light` and `Standby` → verify all Reader tabs update CSS theme attribute and show the Standby emblem cleanly.
- **Jump Back & Cross-Reference Flow:** Admin clicks a cross-reference link (e.g., *Psalm 150*) and a Quick-Pin (*Lord Have Mercy*) → clicks `↩ Return` twice → verify return to original stanza.
- **Coptic Calendar & Seasonal TOC Flow:** Admin overrides Coptic date to `29 Kiahk` → verify TOC surfaces Nativity seasonal section in canonical order, folds non-matching seasons under `"Other Seasons"`, and Reader tabs show `"was born"`.
- **Dual-Admin Handoff:** Open Admin A & Admin B → Admin B sees Observe Mode banner with disabled controls → Admin B clicks **Take Over Control** → Admin A switches to Observe Mode immediately.
- **Live Typo Fix & Split/Merge:** Admin edits a word in `/admin/editor` on the live chunk and clicks Save & Push → Reader tabs display corrected text immediately.

### 2.4 AI PDF Ingestion Pipeline Tests (`tools/pdf-importer/tests/` — `pytest`)

#### Curated Golden-Page Fixture Set (Extracted from *The Holy Euchologion*)
Create a ~12-page golden benchmark covering every real-world edge case discovered in the sample PDF:
1. TOC pages (`vi–x`) — canonical 3-level hierarchy & page ranges.
2. Standard 3-column page (`En | Cop | Ar`) with `P`/`D`/`C` gutter badges.
3. Grey left-bar page (inaudible silent priest prayer, e.g., Prayer of Incense / Veil).
4. Teal left-bar page with explicit Coptic date rules (`{{SeasonalBlessing}}` 10 Babah / 11 Touba / 12 Baouna).
5. Dynamic phrase substitution page (`{{ChristAction}}` — all 5 seasonal forms + 29th-of-month exclusion).
6. 2-column `English | Arabic` Communion hymn page (no Coptic).
7. 2-column `Coptic | Arabic` Back-of-Book blessing page (no English, pp. 531–550).
8. 1-column `English-only` short Lenten hymn page.
9. Mixed Greek + Coptic page (p. 341 *Asomen*).
10. Proofreading highlight-annotated page (stray yellow/red/green highlight rectangles).
11. Page-boundary split prayer (2 consecutive pages to test Stage 4 cross-page stitching).
12. Page with explicit cross-references (*"see p. 290"*, *"as shown on p. 23"*).

#### Automated Pipeline Test Categories
- **Fast Deterministic Tests (Run in CI on every commit — mocked LLM responses):**
  - PyMuPDF highlight-annotation stripping produces clean highlight-free PNGs.
  - CS-Coptic hint decoder converts known legacy strings (`~P_` → `Ⲡϭ̅ⲥ̅`, `V;` → `Ⲫϯ`, `]` → `ϣ`).
  - Stage cache hits prevent duplicate LLM calls on re-run.
  - Pydantic schema validator & Stage 5 invariant checkers catch:
    - Legacy ASCII characters leaked inside Coptic fields.
    - Arabic Tatweel/Kashida (`U+0640`), Unicode replacement chars (`U+FFFD`), or isolated/corrupted glyph artifacts.
    - Empty/misaligned columns or invalid `LiturgicalRuleJson` / dangling `CrossRefSectionId`.
  - HTML Proof Viewer generator outputs valid self-contained HTML with side-by-side images and flagged filter.
- **Live-LLM Regression Benchmark (Run manually / nightly when prompts or models change):**
  - Runs Stages 1–5 against the 12 golden pages using the configured Vision LLM.
  - Asserts `>= 98%` character accuracy against human-verified golden JSON, `0` CS-font leaks, `0` kashidas, `100%` accurate column-layout classification, and `100%` valid `LiturgicalRuleJson` parsing against `ChurchReader.Server`.

### 2.5 Load & Network Resilience Testing (`tests/ChurchReader.LoadTests`)

| Test | Method | Pass Threshold |
|---|---|---|
| **60-Tablet Steady-State Broadcast** | Spawn 60 concurrent SignalR `Reader` connections + 1 `Admin` advancing every 3 seconds for 10 minutes against Raspberry Pi / Mini PC target. | Broadcast delivery `p95 < 100ms`, `p99 < 200ms`; 0 dropped messages; server RAM `< 250MB`, CPU `< 40%`. |
| **Wi-Fi Blip & Reconnect Storm** | Drop network interface / restart server while 60 clients are connected; bring back online. | All 60 clients reconnect via jittered backoff within `< 10s`, hydrate exact persisted stanza, and resume live sync with 0 stuck clients. |
| **Long Service Soak (3 Hours)** | Run 50 simulated clients for 3 continuous hours (typical Sunday Liturgy duration) with periodic standby/theme toggles and searches. | Zero memory leak trend, zero SignalR disconnections, FTS5 search stays `< 25ms`. |

---

## 3. Manual Testing Plan (Church Hardware & Dress Rehearsal)

Automated tests cannot replace verifying real Android tablets, church router firewall rules, room lighting readability, and actual liturgical flow. Execute these checklists before first Sunday deployment.

### 3.1 Single-SSID Wi-Fi Isolation Verification
- [ ] **Server Internet Check:** SSH into Raspberry Pi / Mini PC (`192.168.1.50`) on church Wi-Fi and verify outbound internet works (e.g., `curl -I https://deb.debian.org` or `apt update`).
- [ ] **Server Inbound Hardening Check:** Verify `ufw status` allows ports `80` and `22` only from `192.168.1.0/24` and router has zero port-forwarding rules to `.50`.
- [ ] **Tablet LAN Access Check:** Connect a test Android tablet to the **exact same church Wi-Fi SSID**; confirm IP is in the tablet pool (`192.168.1.100–.200`) and `http://192.168.1.50/` loads the Reader PWA instantaneously.
- [ ] **Tablet Zero-Internet Check:** On the same tablet, attempt to open `https://google.com`, YouTube, and Play Store — confirm **all external internet access is blocked** by the router firewall.
- [ ] **Android Captive-Portal / Stay-Connected Check:** Verify Android does not drop the Wi-Fi connection due to "No Internet" once *"Stay connected / Don't ask again"* is accepted (and survives tablet reboot).
- [ ] **ISP Outage Failover Check:** Physically unplug the church router's WAN/modem cable during a live sync session — confirm tablets and Admin controller continue syncing with **zero interruption**.

### 3.2 Physical Android Tablet UX & Typography Checklist
Test on at least 2–3 representative Android tablet models (different screen sizes & Android versions):
- [ ] **Kiosk / Lockout Test:** Confirm a user cannot swipe back, open another tab, visit `/admin`, or exit the Reader view (Fully Kiosk Browser or Android Screen Pinning).
- [ ] **Keep-Awake Test:** Leave tablet untouched for 45 minutes in Warm Dark mode — confirm screen stays awake and never dims to lock screen.
- [ ] **Multilingual Rendering Audit:** Visually inspect rendered English, Unicode Coptic (including overline nomina sacra like `Ⲡϭ̅ⲥ̅`, `Ⲫϯ`), and RTL Arabic side-by-side at `0.8x`, `1.0x`, `1.5x`, and `2.2x` font sizes in both **portrait** and **landscape** orientations.
- [ ] **Adaptive Layout Check:** Step through a 3-col stanza (`En|Cop|Ar`), 2-col (`En|Ar`), 2-col (`Cop|Ar`), and 1-col (`En`) — verify balanced column widths, clean wrapping, and zero horizontal overflow.
- [ ] **Overflow Scroll & Auto-Reset:** At `2.2x` font size, scroll to the bottom of a tall stanza; have Admin advance to the next stanza — confirm screen smoothly jumps back to the top.
- [ ] **Church Lighting Check:** View **Warm Dark** and **Warm Light** modes in actual dim nave lighting from arm's length — verify comfortable contrast with minimal glare onto neighboring pews.
- [ ] **Battery Drain Check:** Measure battery percentage drop over a 2.5-hour continuous session in Warm Dark mode at ~40–50% brightness to confirm tablets comfortably last a full Sunday service.

### 3.3 Live Liturgical Dress Rehearsal Checklist
Perform with a priest/deacon operating `/admin` on a phone or tablet while 5+ tablets mirror live:
- [ ] **Full Service Flow:** Walk through *Vespers / Matins Incense → Liturgy of St. Basil → Distribution → Psalm 150 → Conclusion* strictly following canonical order via `Next` / `Prev`.
- [ ] **Non-Linear Jumps & Jump Back:** Mid-liturgy, jump via TOC to a specific Fraction, then via cross-reference to *Psalm 150*, then via Quick-Pin to *Lord Have Mercy*, then tap `↩ Return` repeatedly to confirm seamless return to the exact prior stanza.
- [ ] **Instant Multilingual Search:** Search mid-service using an English phrase, an unvocalized Arabic phrase (without tashkeel), and a Coptic word — verify `<3s` find-and-push.
- [ ] **Coptic Calendar & Seasonal Substitution Walkthrough:** Override the Coptic date across 5 key dates and verify both TOC filtering and live substituted words (`{{ChristAction}}`, `{{SeasonalBlessing}}`):
  1. `15 Babah` (Ordinary / Seeds & Herbs / `hast come`)
  2. `29 Kiahk` (Nativity / Seeds & Herbs / `was born`)
  3. `11 Touba` (Theophany / Air of Heaven / `was baptised`)
  4. `17 Tout` (Feast of the Cross / Waters of the Rivers / `was crucified`)
  5. `Easter Sunday` & `29 Baramhat` (`has risen`) + `29 Touba` (verify 29th exclusion!)
- [ ] **Eve / Vespers Toggle:** On Saturday evening, toggle **Vespers (Next Liturgical Day)** and confirm Sunday's Coptic date, tune (`Adam`), and readings become active.
- [ ] **Dual-Admin Handoff:** Have Deacon A lead on Phone 1 while Deacon B signs into `/admin` on Tablet 2 (Observe Mode). Verify Deacon B cannot accidentally advance, then test **Take Over Control** handoff smoothly mid-prayer.
- [ ] **Sermon Standby & Resume:** Switch to **Standby** mode for 10 minutes, then resume **Live** — confirm all tablets wake back onto the active stanza cleanly.
- [ ] **On-the-Fly Typo Fix:** Edit a sample typo in `/admin/editor` and click Save & Push — confirm instant fix on all tablets.

### 3.4 Human Proof-Reading Sign-Off for AI-Ingested PDF Books
Before moving any newly ingested PDF book into production `churchreader.db`:
- [ ] Open the generated **HTML Proof Viewer** for the book.
- [ ] Review 100% of chunks flagged `"Low Confidence"` by the Stage 5 LLM QA Critic (comparing side-by-side against the original PDF page screenshot).
- [ ] Spot-check at least 10% of high-confidence pages across every distinct layout type (3-col, 2-col, 1-col, seasonal teal-bar pages, grey-bar silent prayers).
- [ ] Verify every seasonal `LiturgicalRule` and `{{Token}}` substitution against a knowledgeable deacon/priest.
- [ ] Import approved JSON into `churchreader.db` and create a dated backup snapshot.
