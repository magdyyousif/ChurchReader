"""
PDF Importer for *The Coptic Synaxarium* (Daily Commemorations of the Saints).

Parses all 13 Coptic months (1 Tout through 6 Nasie = 366 Coptic calendar days),
extracts every day's saint commemoration headings and biographies, binds each day
to its exact Coptic date (`{"copticDate": "MM-DD", "priority": 100}`), optimizes
chunk heights for 10-inch no-scroll tablet display, and imports into ChurchReader
SQLite + FTS5 as `BookType = "DailyReadings"`.
"""

from __future__ import annotations

import json
import math
import re
import sqlite3
import sys
from dataclasses import dataclass, field
from pathlib import Path

import pymupdf

# ---------------------------------------------------------------------------
# 1. Coptic Months & Ordinal Day Parsing
# ---------------------------------------------------------------------------

COPTIC_MONTHS: list[tuple[int, str, str, str, tuple[str, ...]]] = [
    (1, "Tout", "توت", "Ⲑⲱⲟⲩⲧ", ("tute", "tout", "thout", "toot")),
    (2, "Babah", "بابة", "Ⲡⲁⲟⲡⲓ", ("babah", "baba", "paopi", "paope")),
    (3, "Hatour", "هاتور", "Ⲁⲑⲱⲣ", ("hatour", "hathor", "hator", "hatoor")),
    (4, "Kiahk", "كيهك", "Ⲭⲟⲓⲁⲕ", ("kiahk", "kiyak", "khoiak", "kiahak", "kiyahk")),
    (5, "Touba", "طوبة", "Ⲧⲱⲃⲓ", ("tubah", "touba", "toba", "tobi", "tobah")),
    (6, "Amsheer", "أمشير", "Ⲙⲉϣⲓⲣ", ("amshir", "amsheer", "meshir", "amshier")),
    (7, "Baramhat", "برمهات", "Ⲡⲁⲣⲉⲙϩⲁⲧ", ("baramhat", "paremhat", "barmhat")),
    (8, "Baramouda", "برمودة", "Ⲡⲁⲣⲙⲟⲩⲧⲉ", ("baramoudah", "baramouda", "barmouda", "barmoudah", "barnmoudah", "parmoute")),
    (9, "Bashans", "بشنس", "Ⲡⲁϣⲟⲛⲥ", ("bashans", "pashons", "bashons", "bashnes")),
    (10, "Baouna", "بؤونة", "Ⲡⲁⲱⲛⲓ", ("baounah", "baouna", "paoni", "baona")),
    (11, "Abib", "أبيب", "Ⲉⲡⲏⲡ", ("abib", "epip", "ebib", "abeeb")),
    (12, "Mesra", "مسرى", "Ⲙⲉⲥⲱⲣⲏ", ("misra", "mesra", "mesore", "mesry", "misrah")),
    (13, "Nasie", "النسيء", "Ⲡⲓⲕⲟⲩϫⲓ ⲛ̀ⲁ̀ⲃⲟⲧ", ("el-nasi", "elnasi", "nasi", "nasie", "nesi", "little month")),
]

MONTH_BY_NUM = {m[0]: m for m in COPTIC_MONTHS}

ORDINAL_MAP: dict[str, int] = {
    "first": 1, "1st": 1, "1": 1,
    "second": 2, "2nd": 2, "2": 2,
    "third": 3, "3rd": 3, "3": 3,
    "fourth": 4, "forth": 4, "4th": 4, "4": 4,
    "fifth": 5, "5th": 5, "5": 5,
    "sixth": 6, "6th": 6, "6": 6,
    "seventh": 7, "7th": 7, "7": 7,
    "eighth": 8, "eigth": 8, "8th": 8, "8": 8,
    "ninth": 9, "nineth": 9, "9th": 9, "9": 9,
    "tenth": 10, "10th": 10, "10": 10,
    "eleventh": 11, "11th": 11, "11": 11,
    "twelfth": 12, "twelveth": 12, "twelth": 12, "12th": 12, "12": 12,
    "thirteenth": 13, "13th": 13, "13": 13,
    "fourteenth": 14, "forteenth": 14, "fourteeth": 14, "14th": 14, "14": 14,
    "fifteenth": 15, "fifteeth": 15, "15th": 15, "15": 15,
    "sixteenth": 16, "sixteeth": 16, "16th": 16, "16": 16,
    "seventeenth": 17, "seventeeth": 17, "17th": 17, "17": 17,
    "eighteenth": 18, "eighteeth": 18, "18th": 18, "18": 18,
    "nineteenth": 19, "nineteeth": 19, "nineteen": 19, "19th": 19, "19": 19,
    "twentieth": 20, "twentith": 20, "20th": 20, "20": 20,
    "twenty-first": 21, "twenty first": 21, "twentyfirst": 21, "21st": 21, "21": 21,
    "twenty-second": 22, "twenty second": 22, "twentysecond": 22, "22nd": 22, "22": 22,
    "twenty-third": 23, "twenty third": 23, "twentythird": 23, "23rd": 23, "23": 23,
    "twenty-fourth": 24, "twenty fourth": 24, "twentyfourth": 24, "twenty-forth": 24, "twenty forth": 24, "24th": 24, "24": 24,
    "twenty-fifth": 25, "twenty fifth": 25, "twentyfifth": 25, "25th": 25, "25": 25,
    "twenty-sixth": 26, "twenty sixth": 26, "twentysixth": 26, "twenty-six": 26, "twenty six": 26, "26th": 26, "26": 26,
    "twenty-seventh": 27, "twenty seventh": 27, "twentyseventh": 27, "27th": 27, "27": 27,
    "twenty-eighth": 28, "twenty eighth": 28, "twentyeighth": 28, "twenty-eigth": 28, "28th": 28, "28": 28,
    "twenty-ninth": 29, "twenty ninth": 29, "twentyninth": 29, "29th": 29, "29": 29,
    "thirtieth": 30, "thirty": 30, "thirtith": 30, "30th": 30, "30": 30,
}


def detect_month_number(text: str) -> int | None:
    low = text.lower()
    for num, _, _, _, aliases in COPTIC_MONTHS:
        for alias in aliases:
            if re.search(rf"\b{re.escape(alias)}\b", low):
                return num
    return None


def parse_ordinal_day(text: str) -> int | None:
    low = re.sub(r"\s+", " ", text.lower().strip())
    low = low.replace("–", "-").replace("—", "-")
    # Check longest keys first ("twenty-first" before "first")
    for key in sorted(ORDINAL_MAP.keys(), key=len, reverse=True):
        if re.search(rf"\b{re.escape(key)}\b", low):
            return ORDINAL_MAP[key]
    return None


def parse_day_header(text: str, is_bold: bool, current_month: int | None) -> tuple[int, int] | None:
    """
    Detect a Synaxarium Coptic day header line and return (month_num, day_num),
    or None if the line is not a day header.
    """
    clean = re.sub(r"\s+", " ", text).strip()
    if len(clean) > 95:
        return None
    low = clean.lower()

    # Case A: "The Seventh Day of the Blessed Month of Tute" (tolerant of PDF typos like Blesses, Mouth, Day33, omitted Day)
    m_full = re.match(
        r"^the\s+([a-z0-9\-\s]+?)\s+(?:day\d*\s+)?of\s+(?:the\s+)?(?:blessed|blesses)?\s*(?:month|mouth)\s+of\s+(.+)$",
        low,
    )
    if m_full:
        day_num = parse_ordinal_day(m_full.group(1))
        month_num = detect_month_number(m_full.group(2))
        if day_num and month_num:
            return (month_num, day_num)

    # Case B: standalone "The First Day" (or "The Nineteenth Day") immediately under a month header
    if current_month is not None:
        m_short = re.match(r"^the\s+([a-z0-9\-\s]+?)\s+day\d*\.?$", low)
        if m_short and (is_bold or clean.istitle() or low == "the first day"):
            day_num = parse_ordinal_day(m_short.group(1))
            if day_num:
                return (current_month, day_num)

    return None


def parse_month_header(text: str, is_bold: bool) -> int | None:
    clean = re.sub(r"\s+", " ", text).strip()
    if len(clean) > 85:
        return None
    low = clean.lower()
    if "day" in low and "of" in low:
        return None
    if re.match(r"^(?:the\s+)?(?:blessed|blesses)\s+(?:month|mouth)\s+of\b", low):
        return detect_month_number(low)
    if is_bold and low.startswith("month of "):
        return detect_month_number(low)
    return None


# ---------------------------------------------------------------------------
# 2. Data Model & Text Extraction
# ---------------------------------------------------------------------------

@dataclass
class SynaxariumDay:
    month: int
    day: int
    start_page: int
    end_page: int
    commemorations: list[str] = field(default_factory=list)
    paragraphs: list[tuple[str, bool]] = field(default_factory=list)  # (text, is_italic)


def clean_commemoration_title(text: str) -> str:
    s = re.sub(r"\s+", " ", text).strip()
    # Fix OCR "I." -> "1." at start of first commemoration
    s = re.sub(r"^I\.\s+", "1. ", s)
    return s


def extract_synaxarium_days(pdf_path: str | Path) -> list[SynaxariumDay]:
    doc = pymupdf.open(str(pdf_path))
    days_by_key: dict[tuple[int, int], SynaxariumDay] = {}
    ordered_keys: list[tuple[int, int]] = []

    current_month: int | None = None
    current_day: SynaxariumDay | None = None
    collecting_commemorations = False
    cur_para_text = ""
    cur_para_italic = False
    cur_para_y1 = -1.0
    cur_para_page = -1

    def flush_para() -> None:
        nonlocal cur_para_text, cur_para_italic, cur_para_y1, cur_para_page, collecting_commemorations
        txt = re.sub(r"\s+", " ", cur_para_text).strip()
        cur_para_text = ""
        cur_para_y1 = -1.0
        if not txt or current_day is None:
            return
        # Skip boilerplate invocation header at start of month
        low = txt.lower()
        if low.startswith("in the name of the father and the son and the holy spirit") or low == "one god. amen" or low == "one god. amen.":
            return
        if collecting_commemorations and cur_para_italic and len(txt) < 280:
            current_day.commemorations.append(clean_commemoration_title(txt))
        else:
            collecting_commemorations = False
            current_day.paragraphs.append((txt, cur_para_italic))

    # Content starts on page 6 (Tute 1) and ends before "INTRODUCTIONS TO EARLIER EDITIONS" (p. 503)
    stop_page = len(doc)
    for lvl, title, page in doc.get_toc():
        if "introductions to earlier editions" in title.lower() and page > 490:
            stop_page = page - 1
            break

    for pno in range(6, stop_page + 1):
        page = doc[pno - 1]
        for b in page.get_text("dict").get("blocks", []):
            if b.get("type") != 0:
                continue
            for ln in b.get("lines", []):
                spans = ln.get("spans", [])
                if not spans:
                    continue
                txt = "".join(s.get("text", "") for s in spans).strip()
                if not txt:
                    continue

                fonts = [s.get("font", "") for s in spans]
                y0, y1 = float(ln["bbox"][1]), float(ln["bbox"][3])
                x0 = float(ln["bbox"][0])

                # Skip CourierNew page numbers at top/bottom
                if all("Courier" in f for f in fonts) and txt.isdigit():
                    continue
                if txt.isdigit() and (y0 < 80 or y0 > 710):
                    continue

                is_bold = any("Bold" in f for f in fonts) and not any("Italic" in f for f in fonts)
                is_italic = all("Italic" in f for f in fonts)

                # 1. Check Month header
                m_hdr = parse_month_header(txt, is_bold)
                if m_hdr is not None:
                    flush_para()
                    current_month = m_hdr
                    continue

                # 2. Check Day header
                d_hdr = parse_day_header(txt, is_bold, current_month)
                if d_hdr is not None:
                    flush_para()
                    m_num, d_num = d_hdr
                    current_month = m_num
                    key = (m_num, d_num)
                    if key not in days_by_key:
                        day_obj = SynaxariumDay(month=m_num, day=d_num, start_page=pno, end_page=pno)
                        days_by_key[key] = day_obj
                        ordered_keys.append(key)
                    current_day = days_by_key[key]
                    current_day.end_page = max(current_day.end_page, pno)
                    collecting_commemorations = True
                    continue

                if current_day is None:
                    continue

                current_day.end_page = max(current_day.end_page, pno)

                # Separate numbered commemoration bullets while collecting commemorations
                if collecting_commemorations and is_italic:
                    if cur_para_text and re.match(r"^(?:\d+|I)\.\s+", txt):
                        flush_para()
                    if not cur_para_text:
                        cur_para_text = txt
                        cur_para_italic = True
                        cur_para_y1 = y1
                        cur_para_page = pno
                    elif pno == cur_para_page and (y0 - cur_para_y1) < 12.0:
                        cur_para_text = f"{cur_para_text} {txt}"
                        cur_para_y1 = y1
                    else:
                        flush_para()
                        cur_para_text = txt
                        cur_para_italic = True
                        cur_para_y1 = y1
                        cur_para_page = pno
                    continue

                # Body prose / blessing paragraph grouping
                is_new_para = False
                if not cur_para_text:
                    is_new_para = True
                elif is_italic != cur_para_italic:
                    is_new_para = True
                elif re.match(r"^\d+\.\s+", txt) and not is_italic:
                    is_new_para = True
                elif pno == cur_para_page and (y0 - cur_para_y1) > 10.5:
                    is_new_para = True
                elif pno == cur_para_page and x0 > 82.0 and cur_para_text.endswith((".", "!", "?", '"', "”")):
                    # Indented new paragraph
                    is_new_para = True
                elif pno != cur_para_page and cur_para_text.endswith((".", "!", "?", '"', "”")) and x0 > 82.0:
                    is_new_para = True

                if is_new_para:
                    flush_para()
                    cur_para_text = txt
                    cur_para_italic = is_italic
                    cur_para_y1 = y1
                    cur_para_page = pno
                else:
                    # Dehyphenate soft line-break hyphens
                    if cur_para_text.endswith("-") and len(cur_para_text) > 2 and cur_para_text[-2].isalpha() and txt[0].islower():
                        cur_para_text = cur_para_text[:-1] + txt
                    else:
                        cur_para_text = f"{cur_para_text} {txt}"
                    cur_para_y1 = y1
                    cur_para_page = pno

    flush_para()
    doc.close()

    return [days_by_key[k] for k in ordered_keys]


# ---------------------------------------------------------------------------
# 3. 10-Inch Tablet No-Scroll Chunker (Single-Column English)
# ---------------------------------------------------------------------------

def estimate_en_block_px(blk: dict) -> float:
    text = blk.get("en") or ""
    btype = blk.get("type", "verse")
    cpl = 64 if btype == "heading" else 74
    line_h = 34.0 if btype == "heading" else 30.0
    lines = max(1, math.ceil(len(text) / cpl))
    return lines * line_h + 14.0


def split_long_prose(text: str, max_chars: int = 680) -> list[str]:
    if len(text) <= max_chars:
        return [text]
    sents = [s.strip() for s in re.split(r"(?<=[.!?\"”])\s+", text.strip()) if s.strip()]
    if len(sents) <= 1:
        words = text.split()
        out, cur = [], []
        acc = 0
        for w in words:
            if cur and acc + len(w) + 1 > max_chars:
                out.append(" ".join(cur))
                cur = [w]
                acc = len(w)
            else:
                cur.append(w)
                acc += len(w) + 1
        if cur:
            out.append(" ".join(cur))
        return out

    out, cur = [], []
    acc = 0
    for s in sents:
        if len(s) > max_chars:
            if cur:
                out.append(" ".join(cur))
                cur, acc = [], 0
            out.extend(split_long_prose(s, max_chars))
        elif cur and acc + len(s) + 1 > max_chars:
            out.append(" ".join(cur))
            cur = [s]
            acc = len(s)
        else:
            cur.append(s)
            acc += len(s) + 1
    if cur:
        out.append(" ".join(cur))
    return out


def build_day_chunks(day_obj: SynaxariumDay, section_id: str, rule_json: str) -> list[dict]:
    blocks: list[dict] = []

    # Add commemoration summary heading(s) at top of the day
    if day_obj.commemorations:
        summary_text = "\n".join(day_obj.commemorations)
        for part in split_long_prose(summary_text, max_chars=520):
            blocks.append({
                "type": "heading",
                "speaker": "R",
                "isInaudible": False,
                "en": part,
            })

    for para_txt, is_italic in day_obj.paragraphs:
        btype = "refrain" if is_italic else "verse"
        for piece in split_long_prose(para_txt, max_chars=660):
            blocks.append({
                "type": btype,
                "speaker": "R",
                "isInaudible": False,
                "en": piece,
            })

    # Pack into <= 370 px chunks (10-inch tablet, zero scroll)
    chunks_blocks: list[list[dict]] = []
    cur: list[dict] = []
    cur_px = 0.0
    max_chunk_px = 370.0

    for blk in blocks:
        bpx = estimate_en_block_px(blk)
        # Start a fresh chunk when a new numbered story begins if current chunk already has content
        starts_new_story = blk["type"] == "verse" and bool(re.match(r"^\d+\.\s+", blk["en"] or ""))
        if cur and (cur_px + bpx > max_chunk_px or (starts_new_story and cur_px > 120.0)):
            chunks_blocks.append(cur)
            cur = [blk]
            cur_px = bpx
        else:
            cur.append(blk)
            cur_px += bpx
    if cur:
        chunks_blocks.append(cur)

    out: list[dict] = []
    for idx, cblocks in enumerate(chunks_blocks, start=1):
        first_en = (cblocks[0].get("en") or "").split("\n")[0].strip()
        label = first_en[:56]
        if len(first_en) > 56:
            label = label.rstrip(" ,;:") + "…"
        out.append({
            "id": f"{section_id}-{idx:03d}",
            "section_id": section_id,
            "canonical_order": idx * 10,
            "label": label or f"Part {idx}",
            "speaker_role": "R",
            "is_inaudible": 0,
            "is_seasonal": 1,
            "liturgical_rule_json": rule_json,
            "columns_json": '["en"]',
            "blocks_json": json.dumps(cblocks, ensure_ascii=False),
        })
    return out


# ---------------------------------------------------------------------------
# 4. SQLite + FTS5 Importer
# ---------------------------------------------------------------------------

def import_synaxarium_to_db(pdf_path: str | Path, db_path: str | Path) -> dict[str, int]:
    days = extract_synaxarium_days(pdf_path)

    conn = sqlite3.connect(str(db_path))
    cur = conn.cursor()

    book_id = "synaxarium"
    book_title_en = "The Coptic Synaxarium"
    book_title_ar = "السنكسار المقدس"
    book_title_cop = "Ⲡⲓⲥⲩⲛⲁⲝⲁⲣⲓⲟⲛ"

    cur.execute(
        """
        INSERT INTO Book (Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson)
        VALUES (?, ?, ?, ?, 'DailyReadings', 25, '["en"]')
        ON CONFLICT(Id) DO UPDATE SET
            TitleEn = excluded.TitleEn,
            TitleAr = excluded.TitleAr,
            TitleCop = excluded.TitleCop,
            BookType = excluded.BookType,
            CanonicalOrder = excluded.CanonicalOrder,
            DefaultColumnsJson = excluded.DefaultColumnsJson;
        """,
        (book_id, book_title_en, book_title_ar, book_title_cop),
    )

    # Idempotent clean re-import
    cur.execute("DELETE FROM ChunkSearchFts WHERE BookId = ?;", (book_id,))
    cur.execute("DELETE FROM Chunk WHERE SectionId IN (SELECT Id FROM Section WHERE BookId = ?);", (book_id,))
    cur.execute("DELETE FROM Section WHERE BookId = ?;", (book_id,))

    # Insert 13 Month parent sections
    for m_num, name_en, name_ar, name_cop, _ in COPTIC_MONTHS:
        m_id = f"synax-m{m_num:02d}"
        cur.execute(
            """
            INSERT INTO Section (
                Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange
            ) VALUES (?, ?, NULL, ?, ?, ?, ?, NULL, NULL, 0, NULL);
            """,
            (m_id, book_id, f"Month of {name_en}", f"شهر {name_ar}", name_cop, m_num * 1000),
        )

    total_chunks = 0
    max_px = 0.0
    over_440 = 0

    for d in sorted(days, key=lambda x: (x.month, x.day)):
        _, m_en, m_ar, m_cop, _ = MONTH_BY_NUM[d.month]
        sec_id = f"synax-{d.month:02d}-{d.day:02d}"
        parent_id = f"synax-m{d.month:02d}"
        mm_dd = f"{d.month:02d}-{d.day:02d}"
        rule_json = json.dumps({"copticDate": mm_dd, "priority": 100})

        first_comm = ""
        if d.commemorations:
            first_comm = re.sub(r"^\d+\.\s*", "", d.commemorations[0]).strip()
            if len(first_comm) > 65:
                first_comm = first_comm[:65].rstrip(" ,;:") + "…"
        title_en = f"{d.day} {m_en}" + (f" — {first_comm}" if first_comm else "")
        title_ar = f"{d.day} {m_ar}"
        page_range = f"p.{d.start_page}" if d.start_page == d.end_page else f"p.{d.start_page}-{d.end_page}"

        cur.execute(
            """
            INSERT INTO Section (
                Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange
            ) VALUES (?, ?, ?, ?, ?, ?, ?, NULL, ?, 0, ?);
            """,
            (
                sec_id,
                book_id,
                parent_id,
                title_en,
                title_ar,
                f"{d.day} {m_cop}",
                d.month * 1000 + d.day * 10,
                rule_json,
                page_range,
            ),
        )

        day_chunks = build_day_chunks(d, sec_id, rule_json)
        for ch in day_chunks:
            cur.execute(
                """
                INSERT INTO Chunk (
                    Id, SectionId, CanonicalOrder, Label, SpeakerRole,
                    IsInaudible, IsSeasonal, LiturgicalRuleJson, CrossRefSectionId,
                    ColumnsJson, BlocksJson
                ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, NULL, ?, ?);
                """,
                (
                    ch["id"],
                    ch["section_id"],
                    ch["canonical_order"],
                    ch["label"],
                    ch["speaker_role"],
                    ch["is_inaudible"],
                    ch["is_seasonal"],
                    ch["liturgical_rule_json"],
                    ch["columns_json"],
                    ch["blocks_json"],
                ),
            )
            blocks = json.loads(ch["blocks_json"])
            en_txt = " ".join((b.get("en") or "") for b in blocks).strip()
            cur.execute(
                """
                INSERT INTO ChunkSearchFts (
                    ChunkId, BookId, SectionId, BookTitle, SectionTitle, TextEn, TextArNormalized, TextCop
                ) VALUES (?, ?, ?, ?, ?, ?, '', '');
                """,
                (ch["id"], book_id, sec_id, book_title_en, title_en, en_txt),
            )

            px = sum(estimate_en_block_px(b) for b in blocks)
            if px > max_px:
                max_px = px
            if px > 440.0:
                over_440 += 1
            total_chunks += 1

    conn.commit()
    conn.close()

    return {
        "months": 13,
        "days_extracted": len(days),
        "chunks": total_chunks,
        "max_chunk_px": int(round(max_px)),
        "chunks_over_440px": over_440,
    }


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python import_synaxarium.py <synaxarium.pdf> [db_path]")
        sys.exit(1)
    pdf = sys.argv[1]
    db = sys.argv[2] if len(sys.argv) > 2 else "data/churchreader.db"
    stats = import_synaxarium_to_db(pdf, db)
    print(json.dumps(stats, indent=2))
