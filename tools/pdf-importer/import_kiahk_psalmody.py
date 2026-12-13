"""
Trilingual PDF Importer for *The Holy Psalmody of Kiahk* (Coptic, English, Arabic)
with automatic Day-of-Week (`daysOfWeek`) and Adam/Watos (`tune`) liturgical rules.

Source PDF (293 pages, St. George & St. Joseph Church, Montreal):
- Left column  (x < 245): Coptic in `CSAvvaShenouda` (two subsets disambiguated via
  exact glyph bbox width ratios: `s` -> ϣ vs ⲥ, `q` -> Ϭ vs ϧ, `x` -> ⲝ vs ϩ, `,` -> `,` vs ⲭ)
- Middle column (245 <= x < 408): English in `PalatinoLinotype-Roman`
- Right column (x >= 408): Arabic in `Tahoma` Presentation Forms with exact raw
  U+0622 -> ك (`U+0643`) restoration prior to NFKC normalization (preserving real
  Alef-Madda `U+FE81` -> `آ`).
- Every day-specific prayer (Sunday..Saturday) and Adam/Watos hymn carries exact
  `LiturgicalRuleJson` so Next/Previous automatically follows the active weekday!
- Packed into 10-inch tablet no-scroll chunks (<= 440 px).
"""

from __future__ import annotations

import json
import math
import re
import sqlite3
import sys
import unicodedata
from dataclasses import dataclass
from pathlib import Path

import pymupdf

# ---------------------------------------------------------------------------
# 1. CSAvvaShenouda (Montreal Kiahk edition) -> Unicode Coptic decoder
# ---------------------------------------------------------------------------

KIAHK_COPTIC_BASE_MAP: dict[str, str] = {
    "A": "\u2C80", "a": "\u2C81",  # Alpha
    "B": "\u2C82", "b": "\u2C83",  # Vida
    "G": "\u2C84", "g": "\u2C85",  # Gamma
    "D": "\u2C86", "d": "\u2C87",  # Dalda
    "E": "\u2C88", "e": "\u2C89",  # Eie
    "Z": "\u2C8C", "z": "\u2C8D",  # Zata
    "Y": "\u2C8E", "h": "\u2C8F",  # Hate (Eta: Y uppercase, h lowercase)
    ":": "\u2C90", "c": "\u2C91",  # Theta (: uppercase, c lowercase)
    "I": "\u2C92", "i": "\u2C93",  # Iota
    "K": "\u2C94", "k": "\u2C95",  # Kappa
    "L": "\u2C96", "l": "\u2C97",  # Lavla
    "M": "\u2C98", "m": "\u2C99",  # Mei
    "N": "\u2C9A", "n": "\u2C9B",  # Nei
    "3": "\u2C9C",                 # Eksi uppercase (lowercase via width-disambiguated x)
    "O": "\u2C9E", "o": "\u2C9F",  # O
    "P": "\u2CA0", "p": "\u2CA1",  # Pi
    "R": "\u2CA2", "r": "\u2CA3",  # Ro
    "C": "\u2CA4",                 # Sima uppercase (lowercase via width-disambiguated s)
    "T": "\u2CA6", "t": "\u2CA7",  # Tav
    "U": "\u2CA8", "u": "\u2CA9",  # Epsilon
    "V": "\u2CAA", "v": "\u2CAB",  # Fei
    "<": "\u2CAC",                 # Kei uppercase (lowercase via width-disambiguated ,)
    '"': "\u2CAE", "2": "\u2CAF",  # Epsi (" uppercase, 2 lowercase)
    "W": "\u2CB0", "w": "\u2CB1",  # Oo
    "0": "\u03E2",                 # Shai uppercase (lowercase via width-disambiguated s)
    "F": "\u03E4", "f": "\u03E5",  # Fai
    "4": "\u03E6",                 # Khai uppercase (lowercase via width-disambiguated q)
    "H": "\u03E8",                 # Hori uppercase (lowercase via width-disambiguated x)
    "J": "\u03EA", "j": "\u03EB",  # Gangia
    "[": "\u03ED",                 # Cheema lowercase (uppercase via width-disambiguated q)
    "}": "\u03EE", "+": "\u03EF",  # Ti (} uppercase, + lowercase)
    "^": "\u2C8B",                 # Sou (stigma)
    "@": ":",                      # Coptic colon
}


def decode_kiahk_coptic_char(ch: str, width_ratio: float | None = None) -> str:
    """Decode one CSAvvaShenouda character using bbox width ratio for dual-subset glyphs."""
    if ch == "s":
        # MacRoman subset Shai = 0.720 vs WinAnsi subset Sima = 0.460
        if width_ratio is not None and width_ratio > 0.59:
            return "\u03E3"  # ϣ Shai
        return "\u2CA5"  # ⲥ Sima
    if ch == "q":
        # MacRoman subset Cheema uppercase = 0.900 vs WinAnsi Khai lowercase = 0.560
        if width_ratio is not None and width_ratio > 0.73:
            return "\u03EC"  # Ϭ Cheema uppercase
        return "\u03E7"  # ϧ Khai lowercase
    if ch == "x":
        # MacRoman subset Eksi lowercase = 0.550 vs WinAnsi Hori lowercase = 0.580
        if width_ratio is not None and width_ratio < 0.565:
            return "\u2C9D"  # ⲝ Eksi
        return "\u03E9"  # ϩ Hori
    if ch == ",":
        # MacRoman comma = 0.278 vs WinAnsi Kei lowercase = 0.720
        if width_ratio is not None and width_ratio < 0.45:
            return ","
        return "\u2CAD"  # ⲭ Kei
    return KIAHK_COPTIC_BASE_MAP.get(ch, ch)


def decode_kiahk_coptic_line(line: dict) -> str:
    """Decode a PyMuPDF rawdict line of CSAvvaShenouda into clean Unicode Coptic."""
    out: list[str] = []
    pending_marks: list[str] = []

    for span in line.get("spans", []):
        font = span.get("font", "")
        size = max(float(span.get("size", 12.0)), 1.0)
        is_cop = "Shenouda" in font

        for ch_obj in span.get("chars", []):
            ch = ch_obj.get("c", "")
            if not is_cop:
                out.append(ch)
                continue
            if ch == "8":
                pending_marks.append("\u0300")  # Jenkim
                continue
            if ch == "'":
                pending_marks.append("\u0305")  # Overline (e.g. 'a'l. -> ⲁ̅ⲗ̅.)
                continue

            bbox = ch_obj.get("bbox", (0.0, 0.0, 0.0, 0.0))
            ratio = (float(bbox[2]) - float(bbox[0])) / size
            mapped = decode_kiahk_coptic_char(ch, ratio)
            out.append(mapped)
            if pending_marks and mapped not in (" ", "\t", "\n", ":", ".", ",", "(", ")"):
                out.extend(pending_marks)
                pending_marks.clear()

    if pending_marks:
        out.extend(pending_marks)

    res = "".join(out).replace("\xa0", " ")
    res = re.sub(r"\s+:", ":", res)
    res = re.sub(r":([^\s\)\]\.,])", r": \1", res)
    res = re.sub(r"\s{2,}", " ", res)
    return res.strip()


# ---------------------------------------------------------------------------
# 2. Arabic Tahoma Presentation-Forms + U+0622->ك decoder
# ---------------------------------------------------------------------------

ARABIC_RE = re.compile(r"[\u0600-\u06FF\u0750-\u077F\uFB50-\uFDFF\uFE70-\uFEFF]")


def has_arabic(text: str) -> bool:
    return bool(ARABIC_RE.search(text))


def decode_kiahk_arabic(raw_text: str) -> str:
    """
    Fix Kiahk PDF Tahoma CMap where initial Kaf was encoded as U+0622 (آ) while
    real Alef-Madda uses presentation form U+FE81 (ﺁ). Replace raw U+0622 -> ك
    BEFORE NFKC normalization!
    """
    s = raw_text.replace("\xa0", " ").replace("\u0640", "")
    s = s.replace("\u0622", "\u0643")  # raw آ -> ك (before NFKC turns ﺁ -> آ!)
    s = unicodedata.normalize("NFKC", s)
    s = re.sub(r"\s+([.,،؛:!?])", r"\1", s)
    s = re.sub(r"\s{2,}", " ", s)
    return s.strip()


def normalize_arabic_for_fts(text: str) -> str:
    if not text:
        return ""
    s = unicodedata.normalize("NFKC", text)
    s = re.sub(r"[\u0610-\u061A\u064B-\u065F\u0670\u06D6-\u06ED\u0640]", "", s)
    s = re.sub(r"[أإآٱ]", "ا", s)
    s = s.replace("ى", "ي").replace("ة", "ه")
    return re.sub(r"\s+", " ", s).strip()


# ---------------------------------------------------------------------------
# 3. Day-of-Week & Adam/Watos Rule Classifier
# ---------------------------------------------------------------------------

def detect_kiahk_section_rule(title_en: str) -> dict | None:
    """
    Determine the Day-of-Week or Adam/Watos liturgical rule for a Kiahk Psalmody section.
    Returns None for common prayers chanted every day.
    """
    low = title_en.lower().replace("’", "'").replace("‐", "-").replace("–", "-")

    # 1. Explicit weekday sections
    weekday_patterns: list[tuple[str, str]] = [
        ("Sunday", r"\bsunday\b|interpretation\s*-\s*part\s*[1-7]|aikoty|shere\s+ne\s+maria|ya\s+mariam|teoi-enhekanos|your\s+love\s+embraced\s+me"),
        ("Monday", r"\bmonday\b"),
        ("Tuesday", r"\btuesday\b"),
        ("Wednesday", r"\bwednesday\b"),
        ("Thursday", r"\bthursday\b"),
        ("Friday", r"\bfriday\b"),
        ("Saturday", r"\bsaturday\b"),
    ]
    for day_name, pat in weekday_patterns:
        if re.search(pat, low):
            return {"daysOfWeek": [day_name], "priority": 30}

    # 2. Tune-specific sections (Adam = Sun/Mon/Tue, Watos = Wed/Thu/Fri/Sat)
    if re.search(r"\badam\b", low):
        return {"tune": "Adam", "priority": 20}
    if re.search(r"\bwatos\b", low):
        return {"tune": "Watos", "priority": 20}

    # 3. Common sections (Opening, 4 Canticles, Commemoration, Doxologies, Creed, Ending)
    return None


# ---------------------------------------------------------------------------
# 4. Printed TOC Parser (pages 9-10 -> PDF pages = printed_page + 8)
# ---------------------------------------------------------------------------

@dataclass
class KiahkTocEntry:
    id: str
    title_en: str
    title_ar: str | None
    title_cop: str | None
    start_pdf_page: int
    end_pdf_page: int
    canonical_order: int
    rule_json: str | None
    norm_title: str


def slugify(text: str, max_len: int = 52) -> str:
    s = re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")
    return (s[:max_len].rstrip("-")) or "section"


def norm_match(text: str) -> str:
    s = text.lower().replace("’", "'").replace("‘", "'").replace("“", '"').replace("”", '"').replace("‐", "-")
    return re.sub(r"[^a-z0-9]+", " ", s).strip()


def parse_printed_toc(doc: pymupdf.Document) -> list[KiahkTocEntry]:
    raw_entries: list[tuple[str, int]] = []
    for pno in (9, 10):
        for b in doc[pno - 1].get_text("dict").get("blocks", []):
            if b.get("type") != 0:
                continue
            for ln in b.get("lines", []):
                txt = "".join(s.get("text", "") for s in ln.get("spans", [])).replace("\xa0", " ").strip()
                m = re.match(r"^(.+?)\.{3,}\s*(\d+)\s*$", txt)
                if not m:
                    continue
                title = re.sub(r"\s+", " ", m.group(1)).strip()
                printed_page = int(m.group(2))
                raw_entries.append((title, printed_page))

    # Filter out front-matter essay ("The Praises of Kiahk"), container headers that share a page
    # with their first child ("Midnight Praising", "The Doxologies"), and appendix ("The Coptic alphabet", "Synexarium of Kiahk")
    skip_titles = {
        "the praises of kiahk",
        "midnight praising",
        "the doxologies",
        "the coptic alphabet",
        "synexarium of kiahk",
    }

    filtered: list[tuple[str, int]] = []
    for title, pp in raw_entries:
        if norm_match(title) in skip_titles:
            continue
        # Fix common typos in printed TOC titles for clean UI display
        clean_title = (
            title.replace("Theotekia", "Theotokia")
            .replace("Apostoles", "Apostles")
            .replace("Pilopater", "Philopater")
            .replace("Lopsh", "Lobsh")
            .replace("‐", "-")
        )
        filtered.append((clean_title, pp + 8))  # printed page + 8 = PDF 1-based page

    # Ensure Kiahk's Canticle (p.29) wasn't dropped if dot count differed
    if not any("kiahk" in t.lower() and "canticle" in t.lower() and "after" not in t.lower() for t, _ in filtered):
        for i, (t, p) in enumerate(filtered):
            if "psalm 50" in t.lower():
                filtered.insert(i + 1, ("Kiahk's Canticle", 29))
                break

    used_ids: set[str] = set()
    entries: list[KiahkTocEntry] = []
    last_content_page = 289  # Before Synexarium of Kiahk (p.290) and Coptic Alphabet (p.292)

    for idx, (title, pdf_page) in enumerate(filtered):
        next_page = filtered[idx + 1][1] if idx + 1 < len(filtered) else last_content_page
        base = f"kiahk-{slugify(title)}"
        sec_id = base
        n = 2
        while sec_id in used_ids:
            sec_id = f"{base}-{n}"
            n += 1
        used_ids.add(sec_id)

        rule = detect_kiahk_section_rule(title)
        rule_json = json.dumps(rule, ensure_ascii=False) if rule else None

        entries.append(
            KiahkTocEntry(
                id=sec_id,
                title_en=title,
                title_ar=None,
                title_cop=None,
                start_pdf_page=pdf_page,
                end_pdf_page=max(pdf_page, min(next_page, last_content_page)),
                canonical_order=(idx + 1) * 10,
                rule_json=rule_json,
                norm_title=norm_match(title),
            )
        )

    return entries


# ---------------------------------------------------------------------------
# 5. Page Line Classification, Merging & Trilingual Alignment
# ---------------------------------------------------------------------------

@dataclass
class RawLine:
    page: int
    y0: float
    y1: float
    x0: float
    x1: float
    col: str  # "cop" | "en" | "ar" | "heading"
    text: str
    is_heading: bool
    is_italic: bool
    font_size: float


def extract_page_lines(page: pymupdf.Page, pno: int) -> list[RawLine]:
    rdict = page.get_text("rawdict")
    raw_items: list[RawLine] = []

    for b in rdict.get("blocks", []):
        if b.get("type") != 0:
            continue
        for ln in b.get("lines", []):
            spans = ln.get("spans", [])
            if not spans:
                continue
            x0, y0, x1, y1 = (float(v) for v in ln["bbox"])

            # Skip decorative dividers & running page headers ("Kiahk Psalmody", "Page 43", "St George & St Joseph Church")
            fonts = [s.get("font", "") for s in spans]
            if all(any(d in f for d in ("Florals", "Fleurons", "Wingdings")) for f in fonts):
                continue

            raw_plain = "".join(
                "".join(c.get("c", "") for c in s.get("chars", []))
                for s in spans
            ).replace("\xa0", " ").strip()
            if not raw_plain:
                continue
            if y0 < 62 and (
                raw_plain.startswith("Kiahk")
                or raw_plain.startswith("Page ")
                or raw_plain.startswith("St George")
                or raw_plain.isdigit()
            ):
                continue
            if y0 > 735 and (raw_plain.startswith("Page ") or raw_plain.isdigit()):
                continue

            # Split mixed-language spans on a single line (e.g. 'Part 2 اﻟﻘﻄﻌﺔ اﻟﺜﺎﻧﻴﺔ')
            has_cop_span = any("Shenouda" in f for f in fonts)
            has_ar_span = any(has_arabic("".join(c.get("c", "") for c in s.get("chars", []))) for s in spans)
            has_en_span = any(
                "Shenouda" not in s.get("font", "")
                and not has_arabic("".join(c.get("c", "") for c in s.get("chars", [])))
                and "".join(c.get("c", "") for c in s.get("chars", [])).strip()
                for s in spans
            )

            max_sz = max(float(s.get("size", 11.0)) for s in spans)
            is_arial_black = any("Arial-Black" in f for f in fonts)
            is_italic = all("Italic" in f or "Ita" in f for f in fonts)

            if is_arial_black and has_en_span and has_ar_span:
                # Split English heading & Arabic heading cleanly
                en_part = "".join(
                    "".join(c.get("c", "") for c in s.get("chars", []))
                    for s in spans if "Arial-Black" in s.get("font", "") or not has_arabic("".join(c.get("c", "") for c in s.get("chars", [])))
                ).replace("\xa0", " ").strip()
                ar_part = "".join(
                    "".join(c.get("c", "") for c in s.get("chars", []))
                    for s in spans if has_arabic("".join(c.get("c", "") for c in s.get("chars", [])))
                )
                if en_part:
                    raw_items.append(RawLine(pno, y0, y1, x0, x1, "en", re.sub(r"\s+", " ", en_part), True, False, max_sz))
                if ar_part.strip():
                    raw_items.append(RawLine(pno, y0, y1, x0, x1, "ar", decode_kiahk_arabic(ar_part), True, False, max_sz))
                continue

            if has_cop_span:
                txt = decode_kiahk_coptic_line(ln)
                is_hdr = max_sz >= 13.5
                col = "cop"
            elif has_ar_span and not has_en_span:
                txt = decode_kiahk_arabic(raw_plain)
                is_hdr = max_sz >= 13.5 or any("Tahoma-Bold" in f for f in fonts)
                col = "ar"
            elif raw_plain in (".", ",", ":", ";", "!", "?", "،", "؛") and x0 >= 402.0:
                txt = raw_plain
                is_hdr = False
                col = "ar"
            elif has_ar_span and has_en_span:
                # Rare mixed line (e.g. 'house of our God: Glory .. ﻟﻚ ﻳﺎﻣﺤﺐ اﻟﺒﺸﺮ')
                en_spans = [s for s in spans if not has_arabic("".join(c.get("c", "") for c in s.get("chars", [])))]
                ar_spans = [s for s in spans if has_arabic("".join(c.get("c", "") for c in s.get("chars", [])))]
                en_t = re.sub(r"\s+", " ", "".join("".join(c.get("c", "") for c in s.get("chars", [])) for s in en_spans).replace("\xa0", " ")).strip()
                ar_t = decode_kiahk_arabic("".join("".join(c.get("c", "") for c in s.get("chars", [])) for s in ar_spans))
                if en_t:
                    raw_items.append(RawLine(pno, y0, y1, x0, 405.0, "en", en_t, is_arial_black, is_italic, max_sz))
                if ar_t:
                    raw_items.append(RawLine(pno, y0, y1, 408.0, x1, "ar", ar_t, max_sz >= 13.5, False, max_sz))
                continue
            else:
                txt = re.sub(r"\s+", " ", raw_plain).replace("ʺ", '"').replace("ʹ", "’").strip()
                is_hdr = is_arial_black or max_sz >= 13.5
                col = "en"

            if txt:
                raw_items.append(RawLine(pno, y0, y1, x0, x1, col, txt, is_hdr, is_italic, max_sz))

    # Merge fragmented same-baseline tokens within each column
    def merge_col(items: list[RawLine], rtl: bool) -> list[RawLine]:
        if not items:
            return []
        items.sort(key=lambda l: (round(l.y0, 1), -l.x1 if rtl else l.x0))
        out: list[RawLine] = []
        bucket = [items[0]]

        def flush(b: list[RawLine]) -> RawLine:
            if len(b) == 1:
                return b[0]
            if rtl:
                b.sort(key=lambda l: (-l.x1, -l.x0))
                parts = [b[0].text]
                prev = b[0]
                for seg in b[1:]:
                    gap = prev.x0 - seg.x1
                    parts.append(("" if gap < 1.8 else " ") + seg.text)
                    prev = seg
                txt = re.sub(r"\s+([.,،؛:!?])", r"\1", "".join(parts)).strip()
            else:
                b.sort(key=lambda l: (l.x0, l.x1))
                parts = [b[0].text]
                prev = b[0]
                for seg in b[1:]:
                    gap = seg.x0 - prev.x1
                    parts.append(("" if gap < 1.5 else " ") + seg.text)
                    prev = seg
                txt = re.sub(r"\s{2,}", " ", "".join(parts)).strip()
            return RawLine(
                page=b[0].page,
                y0=min(l.y0 for l in b),
                y1=max(l.y1 for l in b),
                x0=min(l.x0 for l in b),
                x1=max(l.x1 for l in b),
                col=b[0].col,
                text=txt,
                is_heading=any(l.is_heading for l in b),
                is_italic=all(l.is_italic for l in b),
                font_size=max(l.font_size for l in b),
            )

        for ln in items[1:]:
            if abs(ln.y0 - bucket[0].y0) < 4.5 and ln.is_heading == bucket[0].is_heading:
                bucket.append(ln)
            else:
                out.append(flush(bucket))
                bucket = [ln]
        out.append(flush(bucket))
        return out

    cop_m = merge_col([l for l in raw_items if l.col == "cop"], rtl=False)
    en_m = merge_col([l for l in raw_items if l.col == "en"], rtl=False)
    ar_m = merge_col([l for l in raw_items if l.col == "ar"], rtl=True)
    merged = cop_m + en_m + ar_m
    merged.sort(key=lambda l: (l.y0, l.x0))
    return merged


@dataclass
class ColPara:
    page: int
    y0: float
    y1: float
    col: str
    text: str
    is_heading: bool = False
    is_rubric: bool = False


def group_column_paragraphs(lines: list[RawLine], col: str) -> list[ColPara]:
    col_lines = [l for l in lines if l.col == col]
    if not col_lines:
        return []
    col_lines.sort(key=lambda l: (l.page, l.y0))

    paras: list[ColPara] = []
    cur: ColPara | None = None

    for ln in col_lines:
        is_rub = ln.is_italic and not ln.is_heading and col == "en"
        if cur is None:
            cur = ColPara(ln.page, ln.y0, ln.y1, col, ln.text, ln.is_heading, is_rub)
            continue

        same_page = ln.page == cur.page
        gap = ln.y0 - cur.y1 if same_page else 999.0
        # Within-stanza wrapped lines have gap ~2-9pt; stanza breaks have gap >= 12pt
        max_gap = 10.5

        if same_page and gap <= max_gap and cur.is_heading == ln.is_heading and cur.is_rubric == is_rub:
            cur.text = f"{cur.text} {ln.text}".strip()
            cur.y1 = max(cur.y1, ln.y1)
        else:
            paras.append(cur)
            cur = ColPara(ln.page, ln.y0, ln.y1, col, ln.text, ln.is_heading, is_rub)

    if cur is not None:
        paras.append(cur)
    return paras


def align_trilingual_blocks(lines: list[RawLine]) -> list[dict]:
    by_page: dict[int, list[RawLine]] = {}
    for ln in lines:
        by_page.setdefault(ln.page, []).append(ln)

    blocks: list[dict] = []

    for pno in sorted(by_page.keys()):
        plines = by_page[pno]
        cop_p = group_column_paragraphs(plines, "cop")
        en_p = group_column_paragraphs(plines, "en")
        ar_p = group_column_paragraphs(plines, "ar")

        if en_p:
            used_cop: set[int] = set()
            used_ar: set[int] = set()

            for i, ep in enumerate(en_p):
                next_y = en_p[i + 1].y0 if i + 1 < len(en_p) else 999.0

                matched_c = [
                    (ci, cp) for ci, cp in enumerate(cop_p)
                    if ci not in used_cop and ep.y0 - 20.0 <= cp.y0 < next_y - 6.0 and cp.is_heading == ep.is_heading
                ]
                if not matched_c and not ep.is_heading:
                    matched_c = [
                        (ci, cp) for ci, cp in enumerate(cop_p)
                        if ci not in used_cop and ep.y0 - 16.0 <= cp.y0 < next_y - 6.0
                    ]
                cop_txt = None
                if matched_c:
                    for ci, _ in matched_c:
                        used_cop.add(ci)
                    cop_txt = " ".join(cp.text for _, cp in matched_c).strip()

                matched_a = [
                    (ai, ap) for ai, ap in enumerate(ar_p)
                    if ai not in used_ar and ep.y0 - 20.0 <= ap.y0 < next_y - 6.0 and ap.is_heading == ep.is_heading
                ]
                if not matched_a and not ep.is_heading:
                    matched_a = [
                        (ai, ap) for ai, ap in enumerate(ar_p)
                        if ai not in used_ar and ep.y0 - 16.0 <= ap.y0 < next_y - 6.0
                    ]
                ar_txt = None
                if matched_a:
                    for ai, _ in matched_a:
                        used_ar.add(ai)
                    ar_txt = " ".join(ap.text for _, ap in matched_a).strip()

                btype = "heading" if ep.is_heading else ("rubric" if (ep.is_rubric and not cop_txt and not ar_txt) else "verse")
                blocks.append({
                    "type": btype,
                    "speaker": None if btype in ("heading", "rubric") else "C",
                    "isInaudible": False,
                    "en": ep.text,
                    "cop": cop_txt,
                    "ar": ar_txt,
                })

            # Append any unmatched Coptic/Arabic paragraphs
            left_c = [cp for idx, cp in enumerate(cop_p) if idx not in used_cop]
            left_a = [ap for idx, ap in enumerate(ar_p) if idx not in used_ar]
            if left_c or left_a:
                if blocks and blocks[-1]["type"] == "verse":
                    if left_c:
                        blocks[-1]["cop"] = ((blocks[-1].get("cop") or "") + " " + " ".join(p.text for p in left_c)).strip()
                    if left_a:
                        blocks[-1]["ar"] = ((blocks[-1].get("ar") or "") + " " + " ".join(p.text for p in left_a)).strip()
                else:
                    blocks.append({
                        "type": "verse",
                        "speaker": "C",
                        "isInaudible": False,
                        "en": None,
                        "cop": " ".join(p.text for p in left_c).strip() or None,
                        "ar": " ".join(p.text for p in left_a).strip() or None,
                    })
        else:
            max_n = max(len(cop_p), len(ar_p))
            for k in range(max_n):
                blocks.append({
                    "type": "verse",
                    "speaker": "C",
                    "isInaudible": False,
                    "en": None,
                    "cop": cop_p[k].text if k < len(cop_p) else None,
                    "ar": ar_p[k].text if k < len(ar_p) else None,
                })

    return blocks


# ---------------------------------------------------------------------------
# 6. 10-Inch Tablet No-Scroll Chunker (<= 440 px)
# ---------------------------------------------------------------------------

def estimate_block_px(blk: dict, num_cols: int = 3) -> float:
    cpl_en = 32 if num_cols == 3 else (48 if num_cols == 2 else 74)
    cpl_cop = 24 if num_cols == 3 else 40
    cpl_ar = 28 if num_cols == 3 else (44 if num_cols == 2 else 68)

    lines_en = math.ceil(len(blk.get("en") or "") / cpl_en) if blk.get("en") else 0
    lines_cop = math.ceil(len(blk.get("cop") or "") / cpl_cop) if blk.get("cop") else 0
    lines_ar = math.ceil(len(blk.get("ar") or "") / cpl_ar) if blk.get("ar") else 0
    return max(lines_en * 30.0, lines_cop * 34.0, lines_ar * 36.0, 36.0) + 14.0


def split_oversized_block(blk: dict, num_cols: int = 3, max_px: float = 340.0) -> list[dict]:
    def ensure_fit(item: dict, depth: int = 0) -> list[dict]:
        if estimate_block_px(item, num_cols) <= max_px or depth >= 4:
            return [item]

        def wsplit(t: str | None) -> tuple[str | None, str | None]:
            if not t:
                return None, None
            ws = t.split()
            if len(ws) < 2:
                return t, None
            mid = len(ws) // 2
            return " ".join(ws[:mid]), " ".join(ws[mid:])

        e1, e2 = wsplit(item.get("en"))
        c1, c2 = wsplit(item.get("cop"))
        a1, a2 = wsplit(item.get("ar"))
        res = ensure_fit({**item, "en": e1, "cop": c1, "ar": a1}, depth + 1)
        if e2 or c2 or a2:
            res.extend(ensure_fit({**item, "en": e2, "cop": c2, "ar": a2}, depth + 1))
        return res

    return ensure_fit(blk)


def pack_section_chunks(
    entry: KiahkTocEntry,
    blocks: list[dict],
    max_chunk_px: float = 370.0,
) -> list[dict]:
    sec_cols = max(1, sum(1 for k in ("en", "cop", "ar") if any(b.get(k) for b in blocks)))
    expanded: list[dict] = []
    for b in blocks:
        expanded.extend(split_oversized_block(b, num_cols=sec_cols, max_px=340.0))

    groups: list[list[dict]] = []
    cur: list[dict] = []
    cur_px = 0.0

    for b in expanded:
        bpx = estimate_block_px(b, sec_cols)
        # Keep "Part N" sub-headings at the start of a new screen when current screen already has content
        is_part_hdr = b["type"] == "heading" and bool(re.match(r"^part\s+\d+", (b.get("en") or "").lower()))
        if cur and (cur_px + bpx > max_chunk_px or (is_part_hdr and cur_px > 90.0)):
            groups.append(cur)
            cur = [b]
            cur_px = bpx
        else:
            cur.append(b)
            cur_px += bpx
    if cur:
        groups.append(cur)

    is_seasonal = 1 if entry.rule_json else 0
    out: list[dict] = []
    for idx, cblocks in enumerate(groups, start=1):
        cols = [c for c in ("en", "cop", "ar") if any(b.get(c) for b in cblocks)] or ["en"]
        first_en = next((b.get("en") for b in cblocks if b.get("en")), None) or ""
        label = first_en[:56].strip()
        if len(first_en) > 56:
            label = label.rstrip(" ,;:") + "…"
        if len(cblocks) > 1 and label:
            label = f"{label[:44]} ({len(cblocks)} stanzas)"

        out.append({
            "id": f"{entry.id}-{idx:03d}",
            "section_id": entry.id,
            "canonical_order": idx * 10,
            "label": label or f"Part {idx}",
            "speaker_role": "C",
            "is_inaudible": 0,
            "is_seasonal": is_seasonal,
            "liturgical_rule_json": entry.rule_json,
            "columns_json": json.dumps(cols, ensure_ascii=False),
            "blocks_json": json.dumps(cblocks, ensure_ascii=False),
        })
    return out


# ---------------------------------------------------------------------------
# 7. Full Extraction & SQLite + FTS5 Import
# ---------------------------------------------------------------------------

def extract_kiahk_psalmody(pdf_path: str | Path) -> tuple[list[KiahkTocEntry], list[dict]]:
    doc = pymupdf.open(str(pdf_path))
    entries = parse_printed_toc(doc)

    # Extract all lines from first section page (19) through last content page (289)
    all_lines: list[RawLine] = []
    first_page = entries[0].start_pdf_page
    last_page = entries[-1].end_pdf_page
    for pno in range(first_page, last_page + 1):
        all_lines.extend(extract_page_lines(doc[pno - 1], pno))

    section_lines: dict[str, list[RawLine]] = {e.id: [] for e in entries}
    cur_idx = 0

    for ln in all_lines:
        norm_ln = norm_match(ln.text)
        advanced = False

        # Check upcoming entries starting on this page for a heading match
        for look in range(cur_idx + 1, min(len(entries), cur_idx + 4)):
            e = entries[look]
            if e.start_pdf_page > ln.page:
                break
            if e.start_pdf_page == ln.page and ln.is_heading and ln.col == "en":
                if norm_ln and (
                    norm_ln == e.norm_title
                    or (len(e.norm_title) >= 6 and e.norm_title in norm_ln)
                    or (len(norm_ln) >= 6 and norm_ln in e.norm_title)
                ):
                    cur_idx = look
                    advanced = True
                    break

        if not advanced:
            while cur_idx + 1 < len(entries) and ln.page > entries[cur_idx + 1].start_pdf_page:
                cur_idx += 1
            # Also advance if we reached the next entry's start page and this is the first heading on that page
            if (
                cur_idx + 1 < len(entries)
                and ln.page == entries[cur_idx + 1].start_pdf_page
                and ln.is_heading
                and ln.col == "en"
                and not re.match(r"^part\s+\d+", norm_ln)
            ):
                # Check word overlap with next entry title
                e_words = set(entries[cur_idx + 1].norm_title.split())
                l_words = set(norm_ln.split())
                if len(e_words & l_words) >= max(1, min(2, len(e_words))):
                    cur_idx += 1

        cur_e = entries[cur_idx]

        # Capture section-level Arabic / Coptic titles from the heading lines at section start
        if ln.is_heading and ln.page == cur_e.start_pdf_page and not re.match(r"^part\s+\d+", norm_ln):
            if ln.col == "ar" and not cur_e.title_ar:
                cur_e.title_ar = ln.text
                continue
            if ln.col == "cop" and not cur_e.title_cop:
                cur_e.title_cop = ln.text
                continue
            if ln.col == "en" and norm_ln and (norm_ln == cur_e.norm_title or norm_ln in cur_e.norm_title or cur_e.norm_title in norm_ln):
                continue

        section_lines[cur_e.id].append(ln)

    all_chunks: list[dict] = []
    for e in entries:
        lines = section_lines[e.id]
        if not lines:
            continue
        blocks = align_trilingual_blocks(lines)
        if not blocks:
            continue
        all_chunks.extend(pack_section_chunks(e, blocks))

    doc.close()
    return entries, all_chunks


def import_kiahk_psalmody_to_db(pdf_path: str | Path, db_path: str | Path) -> dict[str, int]:
    entries, chunks = extract_kiahk_psalmody(pdf_path)

    conn = sqlite3.connect(str(db_path))
    cur = conn.cursor()

    book_id = "kiahk-psalmody"
    book_title_en = "The Holy Psalmody of Kiahk"
    book_title_ar = "الأبصلمودية الكيهكية المقدسة"
    book_title_cop = "Ϯⲯⲁⲗⲙⲱⲇⲓⲁ̀ Ⲉⲑⲟⲩⲁⲃ ⲛ̀ⲧⲉ ⲡⲓⲁ̀ⲃⲟⲧ Ⲭⲟⲓⲁⲕ"

    cur.execute(
        """
        INSERT INTO Book (Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson)
        VALUES (?, ?, ?, ?, 'Liturgical', 18, '["en","cop","ar"]')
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

    cur.execute("DELETE FROM ChunkSearchFts WHERE BookId = ?;", (book_id,))
    cur.execute("DELETE FROM Chunk WHERE SectionId IN (SELECT Id FROM Section WHERE BookId = ?);", (book_id,))
    cur.execute("DELETE FROM Section WHERE BookId = ?;", (book_id,))

    used_sec_ids = {c["section_id"] for c in chunks}
    kept = [e for e in entries if e.id in used_sec_ids]
    title_by_id = {e.id: e.title_en for e in kept}

    for e in kept:
        pr = f"p.{e.start_pdf_page}" if e.start_pdf_page == e.end_pdf_page else f"p.{e.start_pdf_page}-{e.end_pdf_page}"
        cur.execute(
            """
            INSERT INTO Section (
                Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange
            ) VALUES (?, ?, NULL, ?, ?, ?, ?, NULL, ?, 0, ?);
            """,
            (e.id, book_id, e.title_en, e.title_ar, e.title_cop, e.canonical_order, e.rule_json, pr),
        )

    max_px = 0.0
    over_440 = 0
    for ch in chunks:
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
        cols = json.loads(ch["columns_json"])
        en_txt = " ".join((b.get("en") or "") for b in blocks).strip()
        cop_txt = " ".join((b.get("cop") or "") for b in blocks).strip()
        ar_txt = normalize_arabic_for_fts(" ".join((b.get("ar") or "") for b in blocks))
        cur.execute(
            """
            INSERT INTO ChunkSearchFts (
                ChunkId, BookId, SectionId, BookTitle, SectionTitle, TextEn, TextArNormalized, TextCop
            ) VALUES (?, ?, ?, ?, ?, ?, ?, ?);
            """,
            (ch["id"], book_id, ch["section_id"], book_title_en, title_by_id.get(ch["section_id"], ""), en_txt, ar_txt, cop_txt),
        )

        px = sum(estimate_block_px(b, len(cols)) for b in blocks)
        if px > max_px:
            max_px = px
        if px > 440.0:
            over_440 += 1

    conn.commit()
    conn.close()

    return {
        "sections": len(kept),
        "day_or_tune_ruled_sections": sum(1 for e in kept if e.rule_json),
        "common_sections": sum(1 for e in kept if not e.rule_json),
        "chunks": len(chunks),
        "max_chunk_px": int(round(max_px)),
        "chunks_over_440px": over_440,
    }


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python import_kiahk_psalmody.py <kiahk_psalmody.pdf> [db_path]")
        sys.exit(1)
    pdf = sys.argv[1]
    db = sys.argv[2] if len(sys.argv) > 2 else "data/churchreader.db"
    stats = import_kiahk_psalmody_to_db(pdf, db)
    print(json.dumps(stats, indent=2))
