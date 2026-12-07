"""
Trilingual PDF Importer for *The Agpeya (Book of Hours)* — Coptic, English, Arabic.

Source PDF layout (334 pages, letter 612x792):
- Left column  (x < 268): Coptic in `CS Avva Shenouda` font -> restored to Unicode Coptic
- Middle column (268 <= x < 402): English in `Times New Roman`
- Right column (x >= 398): Arabic in `Times New Roman,Bold` with zero-width Lam-Alef
  ligature restoration & visual-RTL x-coordinate sorting (zero mid-word spaces!)
- All sections & chunks marked non-seasonal (`LiturgicalRuleJson = None`, `IsSeasonal = 0`).
- Balanced into 10-inch tablet no-scroll chunks (<= 440 px estimated height).
"""

from __future__ import annotations

import json
import math
import re
import sqlite3
import sys
import unicodedata
from dataclasses import dataclass, field
from pathlib import Path

import pymupdf

# ---------------------------------------------------------------------------
# 1. CS Avva Shenouda -> Unicode Coptic decoder
# ---------------------------------------------------------------------------

CS_COPTIC_MAP: dict[str, str] = {
    "A": "\u2C80", "a": "\u2C81",  # Alpha
    "B": "\u2C82", "b": "\u2C83",  # Vida
    "G": "\u2C84", "g": "\u2C85",  # Gamma
    "D": "\u2C86", "d": "\u2C87",  # Dalda
    "E": "\u2C88", "e": "\u2C89",  # Eie
    "Z": "\u2C8C", "z": "\u2C8D",  # Zata
    "Y": "\u2C8E", "y": "\u2C8F",  # Hate
    ":": "\u2C90", ";": "\u2C91",  # Thethe
    "I": "\u2C92", "i": "\u2C93",  # Iauda
    "K": "\u2C94", "k": "\u2C95",  # Kapa
    "L": "\u2C96", "l": "\u2C97",  # Laula
    "M": "\u2C98", "m": "\u2C99",  # Mi
    "N": "\u2C9A", "n": "\u2C9B",  # Ni
    "X": "\u2C9C", "x": "\u2C9D",  # Eksi
    "O": "\u2C9E", "o": "\u2C9F",  # O
    "P": "\u2CA0", "p": "\u2CA1",  # Pi
    "R": "\u2CA2", "r": "\u2CA3",  # Ro
    "C": "\u2CA4", "c": "\u2CA5",  # Sima
    "T": "\u2CA6", "t": "\u2CA7",  # Tav
    "U": "\u2CA8", "u": "\u2CA9",  # Epsilon
    "V": "\u2CAA", "v": "\u2CAB",  # Fei
    "<": "\u2CAC", ",": "\u2CAD",  # Kei
    '"': "\u2CAE", "'": "\u2CAF",  # Epsi
    "W": "\u2CB0", "w": "\u2CB1",  # Oou
    "S": "\u03E2", "s": "\u03E3",  # Shai
    "F": "\u03E4", "f": "\u03E5",  # Fai
    "Q": "\u03E6", "q": "\u03E7",  # Khai
    "H": "\u03E8", "h": "\u03E9",  # Hori
    "J": "\u03EA", "j": "\u03EB",  # Gangia
    "{": "\u03EC", "[": "\u03ED",  # Shima
    "}": "\u03EE", "]": "\u03EF",  # Ti
    "^": "\u2C8B",                 # Sou (stigma, numeral 6)
    "@": ":",                      # Coptic colon/stop
    ">": ":",                      # Rare stop variant
}


def decode_cs_coptic(text: str) -> str:
    """Convert CS Avva Shenouda ASCII-encoded text into clean Unicode Coptic."""
    out: list[str] = []
    pending_marks: list[str] = []

    for ch in text:
        if ch == "`":
            pending_marks.append("\u0300")  # Jenkim (combining grave accent)
            continue
        if ch == "=":
            pending_marks.append("\u0305")  # Overline (Coptic numeral / nomen sacrum)
            continue

        mapped = CS_COPTIC_MAP.get(ch, ch)
        out.append(mapped)
        if pending_marks and mapped not in (" ", "\t", "\n", ":", ".", ",", "(", ")"):
            out.extend(pending_marks)
            pending_marks.clear()

    if pending_marks:
        out.extend(pending_marks)

    res = "".join(out)
    res = re.sub(r"\s+:", ":", res)
    res = re.sub(r":([^\s\)\]\.,])", r": \1", res)
    res = re.sub(r"\s{2,}", " ", res)
    return res.strip()


# ---------------------------------------------------------------------------
# 2. Exact Arabic RTL line extractor (zero-width Lam-Alef + visual-x sort)
# ---------------------------------------------------------------------------

ARABIC_CHAR_RE = re.compile(r"[\u0600-\u06FF\u0750-\u077F\uFB50-\uFDFF\uFE70-\uFEFF]")


def has_arabic(text: str) -> bool:
    return bool(ARABIC_CHAR_RE.search(text))


def normalize_arabic_for_fts(text: str) -> str:
    if not text:
        return ""
    s = unicodedata.normalize("NFKC", text)
    s = re.sub(r"[\u0610-\u061A\u064B-\u065F\u0670\u06D6-\u06ED\u0640]", "", s)
    s = re.sub(r"[أإآٱ]", "ا", s)
    s = s.replace("ى", "ي").replace("ة", "ه")
    return re.sub(r"\s+", " ", s).strip()


def extract_arabic_line_from_rawdict(line: dict) -> str:
    """
    Reconstruct logical Arabic text from a PyMuPDF rawdict line:
    1. Pair zero-width Alef (ا/أ/إ/آ with width < 0.15pt) followed by Lam (ل)
       into the logical Lam-Alef sequence (لا/لأ/لإ/لآ).
    2. Sort glyphs in visual right-to-left order (descending x1) so stray
       end-of-line spaces and periods appear at the logical end of the line.
    """
    raw_chars: list[tuple[str, float, float]] = []
    for span in line.get("spans", []):
        for ch in span.get("chars", []):
            c = ch.get("c", "")
            bbox = ch.get("bbox", (0.0, 0.0, 0.0, 0.0))
            raw_chars.append((c, float(bbox[0]), float(bbox[2])))

    if not raw_chars:
        return ""

    # Step 1: merge zero-width Lam-Alef pairs AND trailing zero-width ligature chars (e.g. الله)
    tokens: list[tuple[str, float, float, int]] = []
    i = 0
    while i < len(raw_chars):
        c, x0, x1 = raw_chars[i]
        is_zw = abs(x1 - x0) < 0.15
        if is_zw and i + 1 < len(raw_chars):
            c2, nx0, nx1 = raw_chars[i + 1]
            if c in ("ا", "أ", "إ", "آ") and c2 == "ل" and abs(nx1 - nx0) >= 0.15:
                tokens.append(("ل" + c, nx0, nx1, i))
                i += 2
                continue
        if is_zw and tokens and abs(x1 - tokens[-1][2]) < 0.5:
            prev_s, px0, px1, pidx = tokens[-1]
            tokens[-1] = (prev_s + c, px0, px1, pidx)
            i += 1
            continue
        tokens.append((c, x0, x1, i))
        i += 1

    # Step 2: attach Arabic combining marks to previous token before sorting
    grouped: list[tuple[str, float, float, int]] = []
    for tok_str, x0, x1, idx in tokens:
        if len(tok_str) == 1 and unicodedata.category(tok_str) == "Mn" and grouped:
            prev_s, px0, px1, pidx = grouped[-1]
            grouped[-1] = (prev_s + tok_str, px0, px1, pidx)
        else:
            grouped.append((tok_str, x0, x1, idx))

    # Step 3: sort right-to-left (descending right edge x1, then descending x0)
    # Keep multi-digit ASCII numbers in natural LTR order
    grouped.sort(key=lambda t: (-round(t[2], 2), -round(t[1], 2), t[3]))

    # Re-reverse runs of ASCII digits that got reversed by RTL sort
    reordered: list[str] = []
    j = 0
    while j < len(grouped):
        s = grouped[j][0]
        if s.isdigit() and s.isascii():
            run = [s]
            j += 1
            while j < len(grouped) and grouped[j][0].isdigit() and grouped[j][0].isascii():
                run.append(grouped[j][0])
                j += 1
            reordered.extend(reversed(run))
        else:
            reordered.append(s)
            j += 1

    text = "".join(reordered)
    text = text.replace("\u0640", "")  # strip kashida
    # Clean stray spaces around punctuation
    text = re.sub(r"\s+([.,،؛:!?])", r"\1", text)
    text = re.sub(r"\s{2,}", " ", text)
    return text.strip()


# ---------------------------------------------------------------------------
# 3. Page & column extraction + TOC section slicing
# ---------------------------------------------------------------------------

@dataclass
class RawLine:
    page: int
    y0: float
    y1: float
    x0: float
    x1: float
    col: str  # "cop" | "en" | "ar" | "center"
    text: str
    is_bold: bool
    is_italic: bool
    font_size: float


def classify_line(line: dict, page_no: int) -> RawLine | None:
    spans = line.get("spans", [])
    if not spans:
        return None
    x0, y0, x1, y1 = line["bbox"]

    # Skip page numbers at bottom (y0 > 715) or top running headers if empty
    raw_plain = "".join(
        "".join(c.get("c", "") for c in s.get("chars", []))
        for s in spans
    ).strip()
    if not raw_plain:
        return None
    if y0 > 715 and raw_plain.isdigit():
        return None

    fonts = [s.get("font", "") for s in spans]
    sizes = [float(s.get("size", 11.0)) for s in spans]
    avg_size = sum(sizes) / max(1, len(sizes))
    is_bold = any("Bold" in f for f in fonts)
    is_italic = any("Italic" in f for f in fonts)
    is_coptic_font = any("Shenouda" in f or "Coptic" in f for f in fonts)
    arabic_present = has_arabic(raw_plain)

    if is_coptic_font:
        text = decode_cs_coptic(raw_plain)
        col = "cop" if x0 < 270 else "center"
    elif arabic_present:
        text = extract_arabic_line_from_rawdict(line)
        # Centered Arabic title (e.g. صلاة الشكر at x=[272, 332]) vs right column (x0 >= 395 or x1 > 500)
        if x0 < 395 and x1 < 460:
            col = "center"
        else:
            col = "ar"
    else:
        text = re.sub(r"\s{2,}", " ", raw_plain).strip()
        # Centered English title vs middle English column (x0 ~ 275..405)
        if x0 < 260 and x1 > 340:
            col = "center"
        elif x0 < 265 and is_bold and avg_size >= 11.5:
            col = "center"
        elif 265 <= x0 < 405:
            col = "en"
        elif x0 < 265:
            # Occasional full-width English note/rubric or heading
            col = "en"
        else:
            col = "en"

    if not text:
        return None

    return RawLine(
        page=page_no,
        y0=y0,
        y1=y1,
        x0=x0,
        x1=x1,
        col=col,
        text=text,
        is_bold=is_bold,
        is_italic=is_italic,
        font_size=avg_size,
    )


def slugify(text: str, max_len: int = 48) -> str:
    s = re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")
    return (s[:max_len].rstrip("-")) or "section"


@dataclass
class TocTarget:
    id: str
    parent_id: str | None
    title_en: str
    title_ar: str | None
    start_page: int
    end_page: int
    canonical_order: int
    level: int
    norm_title: str


def norm_match(s: str) -> str:
    s = s.lower().replace("’", "'").replace("‘", "'").replace("“", '"').replace("”", '"')
    return re.sub(r"[^a-z0-9]+", " ", s).strip()


def build_toc_targets(doc: pymupdf.Document) -> list[TocTarget]:
    raw_toc = doc.get_toc()
    # Start from "Introduction to Every Hour" (skip front matter p.1-9)
    filtered: list[tuple[int, str, int]] = []
    started = False
    for lvl, title, page in raw_toc:
        clean_title = re.sub(r"\s+", " ", title).strip()
        if not started:
            if "introduction to every hour" in clean_title.lower():
                started = True
            else:
                continue
        if page < 1:
            continue
        filtered.append((lvl, clean_title, page))

    used_ids: set[str] = set()
    targets: list[TocTarget] = []
    current_l1_id: str | None = None
    midnight_id: str | None = None

    for idx, (lvl, title, page) in enumerate(filtered):
        # Compute end_page as next entry's start page (inclusive overlap handled by line matching)
        next_page = filtered[idx + 1][2] if idx + 1 < len(filtered) else len(doc)

        # Nest First/Second/Third Watch under Midnight Prayer
        eff_lvl = lvl
        parent_id: str | None = None
        if lvl == 1:
            if any(w in title.lower() for w in ("first watch", "second watch", "third watch")) and midnight_id:
                eff_lvl = 2
                parent_id = midnight_id
            else:
                parent_id = None
        else:
            parent_id = current_l1_id

        base_slug = slugify(title)
        prefix = f"{parent_id}-" if parent_id else "agpeya-"
        cand = f"{prefix}{base_slug}"
        if len(cand) > 64:
            cand = cand[:64].rstrip("-")
        n = 2
        sec_id = cand
        while sec_id in used_ids:
            sec_id = f"{cand}-{n}"
            n += 1
        used_ids.add(sec_id)

        if eff_lvl == 1:
            current_l1_id = sec_id
            if "midnight prayer" in title.lower():
                midnight_id = sec_id
        elif eff_lvl == 2 and "watch" in title.lower() and midnight_id:
            current_l1_id = sec_id

        targets.append(
            TocTarget(
                id=sec_id,
                parent_id=parent_id,
                title_en=title,
                title_ar=None,
                start_page=page,
                end_page=max(page, next_page),
                canonical_order=(idx + 1) * 10,
                level=eff_lvl,
                norm_title=norm_match(title),
            )
        )

    return targets


# ---------------------------------------------------------------------------
# 4. Paragraph grouping + trilingual y-band alignment
# ---------------------------------------------------------------------------

@dataclass
class ColPara:
    page: int
    y0: float
    y1: float
    col: str
    text: str
    is_rubric: bool = False


def merge_same_baseline_lines(lines: list[RawLine], rtl: bool) -> list[RawLine]:
    """Merge fragmented PyMuPDF line segments sitting on the same visual y-baseline."""
    if not lines:
        return []
    ordered = sorted(lines, key=lambda l: (l.page, round(l.y0, 1)))
    merged: list[RawLine] = []
    bucket: list[RawLine] = [ordered[0]]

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
            text = "".join(parts).strip()
        else:
            b.sort(key=lambda l: (l.x0, l.x1))
            parts = [b[0].text]
            prev = b[0]
            for seg in b[1:]:
                gap = seg.x0 - prev.x1
                parts.append(("" if gap < 1.8 else " ") + seg.text)
                prev = seg
            text = "".join(parts).strip()
        text = re.sub(r"\s{2,}", " ", text)
        return RawLine(
            page=b[0].page,
            y0=min(l.y0 for l in b),
            y1=max(l.y1 for l in b),
            x0=min(l.x0 for l in b),
            x1=max(l.x1 for l in b),
            col=b[0].col,
            text=text,
            is_bold=any(l.is_bold for l in b),
            is_italic=all(l.is_italic for l in b),
            font_size=sum(l.font_size for l in b) / len(b),
        )

    for ln in ordered[1:]:
        if ln.page == bucket[0].page and abs(ln.y0 - bucket[0].y0) < 4.5:
            bucket.append(ln)
        else:
            merged.append(flush(bucket))
            bucket = [ln]
    merged.append(flush(bucket))
    return merged


def group_column_paragraphs(lines: list[RawLine], col: str) -> list[ColPara]:
    col_lines = merge_same_baseline_lines([l for l in lines if l.col == col], rtl=(col == "ar"))
    if not col_lines:
        return []
    col_lines.sort(key=lambda l: (l.page, l.y0))

    paras: list[ColPara] = []
    cur: ColPara | None = None

    for ln in col_lines:
        is_rub = ln.is_italic and not ln.is_bold and col == "en"
        if cur is None:
            cur = ColPara(ln.page, ln.y0, ln.y1, col, ln.text, is_rub)
            continue

        same_page = ln.page == cur.page
        gap = ln.y0 - cur.y1 if same_page else 999.0

        # Coptic lines have larger vertical spacing (~22.6pt baseline, ~8pt gap between wrapped lines vs ~28pt between paragraphs)
        # English/Arabic have ~15pt baseline (~4pt gap between wrapped lines vs ~20pt+ between paragraphs)
        max_wrap_gap = 12.0 if col == "cop" else 10.5
        indented_new = (col == "cop" and ln.x0 > 83.0 and gap > 4.0)

        if same_page and gap <= max_wrap_gap and not indented_new and cur.is_rubric == is_rub:
            cur.text = f"{cur.text} {ln.text}".strip()
            cur.y1 = max(cur.y1, ln.y1)
        else:
            paras.append(cur)
            cur = ColPara(ln.page, ln.y0, ln.y1, col, ln.text, is_rub)

    if cur is not None:
        paras.append(cur)
    return paras


def align_trilingual_blocks(lines: list[RawLine]) -> list[dict]:
    """
    Align Coptic, English, and Arabic paragraphs on each page into parallel
    trilingual `ChunkBlock` dicts by matching vertical y0 bands.
    """
    by_page: dict[int, list[RawLine]] = {}
    for ln in lines:
        by_page.setdefault(ln.page, []).append(ln)

    blocks: list[dict] = []

    for pno in sorted(by_page.keys()):
        plines = by_page[pno]
        cop_paras = group_column_paragraphs(plines, "cop")
        en_paras = group_column_paragraphs(plines, "en")
        ar_paras = group_column_paragraphs(plines, "ar")

        # Anchor primarily on English paragraphs if present, else Coptic, else Arabic
        if en_paras:
            used_cop: set[int] = set()
            used_ar: set[int] = set()

            for e_idx, ep in enumerate(en_paras):
                next_en_y = en_paras[e_idx + 1].y0 if e_idx + 1 < len(en_paras) else 999.0
                # Match Coptic paragraphs starting near ep.y0 (within [-18, next_en_y - 8])
                matched_cop = []
                for c_idx, cp in enumerate(cop_paras):
                    if c_idx in used_cop:
                        continue
                    if ep.y0 - 22.0 <= cp.y0 < next_en_y - 6.0:
                        matched_cop.append((c_idx, cp))
                # If multiple Coptic paras fall in the band, keep them together
                cop_text = None
                if matched_cop:
                    for c_idx, _ in matched_cop:
                        used_cop.add(c_idx)
                    cop_text = " ".join(cp.text for _, cp in matched_cop).strip()

                matched_ar = []
                for a_idx, ap in enumerate(ar_paras):
                    if a_idx in used_ar:
                        continue
                    if ep.y0 - 22.0 <= ap.y0 < next_en_y - 6.0:
                        matched_ar.append((a_idx, ap))
                ar_text = None
                if matched_ar:
                    for a_idx, _ in matched_ar:
                        used_ar.add(a_idx)
                    ar_text = " ".join(ap.text for _, ap in matched_ar).strip()

                btype = "rubric" if (ep.is_rubric and not cop_text and not ar_text) else "verse"
                blocks.append({
                    "type": btype,
                    "speaker": None if btype == "rubric" else "C",
                    "isInaudible": False,
                    "en": ep.text,
                    "cop": cop_text,
                    "ar": ar_text,
                })

            # Any leftover unmatched Coptic/Arabic paragraphs on the page
            leftover_cop = [cp for idx, cp in enumerate(cop_paras) if idx not in used_cop]
            leftover_ar = [ap for idx, ap in enumerate(ar_paras) if idx not in used_ar]
            if leftover_cop or leftover_ar:
                if blocks and blocks[-1]["type"] == "verse":
                    # Merge trailing orphan fragment into previous block if same page continuation
                    if leftover_cop:
                        prev_c = blocks[-1].get("cop") or ""
                        blocks[-1]["cop"] = (prev_c + " " + " ".join(p.text for p in leftover_cop)).strip()
                    if leftover_ar:
                        prev_a = blocks[-1].get("ar") or ""
                        blocks[-1]["ar"] = (prev_a + " " + " ".join(p.text for p in leftover_ar)).strip()
                else:
                    blocks.append({
                        "type": "verse",
                        "speaker": "C",
                        "isInaudible": False,
                        "en": None,
                        "cop": " ".join(p.text for p in leftover_cop).strip() or None,
                        "ar": " ".join(p.text for p in leftover_ar).strip() or None,
                    })
        else:
            # Rare page with no English column (e.g. Coptic/Arabic only)
            max_len = max(len(cop_paras), len(ar_paras))
            for k in range(max_len):
                blocks.append({
                    "type": "verse",
                    "speaker": "C",
                    "isInaudible": False,
                    "en": None,
                    "cop": cop_paras[k].text if k < len(cop_paras) else None,
                    "ar": ar_paras[k].text if k < len(ar_paras) else None,
                })

    return blocks


# ---------------------------------------------------------------------------
# 5. 10-inch tablet no-scroll chunker (<= 440 px height)
# ---------------------------------------------------------------------------

def estimate_block_px(blk: dict, num_cols: int = 3) -> float:
    cpl_en = 32 if num_cols == 3 else (48 if num_cols == 2 else 74)
    cpl_cop = 24 if num_cols == 3 else 40
    cpl_ar = 28 if num_cols == 3 else (44 if num_cols == 2 else 68)

    lines_en = math.ceil(len(blk.get("en") or "") / cpl_en) if blk.get("en") else 0
    lines_cop = math.ceil(len(blk.get("cop") or "") / cpl_cop) if blk.get("cop") else 0
    lines_ar = math.ceil(len(blk.get("ar") or "") / cpl_ar) if blk.get("ar") else 0

    h_en = lines_en * 30.0
    h_cop = lines_cop * 34.0
    h_ar = lines_ar * 36.0
    return max(h_en, h_cop, h_ar, 36.0) + 14.0


def split_sentences(text: str) -> list[str]:
    parts = re.split(r"(?<=[.!?;:؟])\s+", text.strip())
    return [p.strip() for p in parts if p.strip()]


def split_oversized_block(blk: dict, max_px: float = 340.0, num_cols: int = 3) -> list[dict]:
    """Proportionally split a single very tall trilingual paragraph into <= max_px sub-blocks."""
    est = estimate_block_px(blk, num_cols)
    if est <= max_px:
        return [blk]

    n_parts = max(2, math.ceil(est / (max_px - 40.0)))

    def chunk_text(text: str | None, n: int) -> list[str | None]:
        if not text:
            return [None] * n
        sents = split_sentences(text)
        if len(sents) >= n:
            total = sum(len(s) for s in sents)
            target = total / n
            groups: list[list[str]] = [[] for _ in range(n)]
            gi = 0
            acc = 0
            for s in sents:
                if gi < n - 1 and groups[gi] and acc + len(s) * 0.5 > target:
                    gi += 1
                    acc = 0
                groups[gi].append(s)
                acc += len(s)
            return [" ".join(g).strip() or None for g in groups]

        words = text.split()
        if len(words) < n:
            out: list[str | None] = [text] + [None] * (n - 1)
            return out
        step = math.ceil(len(words) / n)
        return [" ".join(words[i * step : (i + 1) * step]).strip() or None for i in range(n)]

    en_parts = chunk_text(blk.get("en"), n_parts)
    cop_parts = chunk_text(blk.get("cop"), n_parts)
    ar_parts = chunk_text(blk.get("ar"), n_parts)

    def ensure_fit(item: dict, depth: int = 0) -> list[dict]:
        if estimate_block_px(item, num_cols) <= 380.0 or depth >= 4:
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
        parts_out = ensure_fit({**item, "en": e1, "cop": c1, "ar": a1}, depth + 1)
        if e2 or c2 or a2:
            parts_out.extend(ensure_fit({**item, "en": e2, "cop": c2, "ar": a2}, depth + 1))
        return parts_out

    result = []
    for k in range(n_parts):
        if not (en_parts[k] or cop_parts[k] or ar_parts[k]):
            continue
        sub = dict(blk)
        sub["en"] = en_parts[k]
        sub["cop"] = cop_parts[k]
        sub["ar"] = ar_parts[k]
        result.extend(ensure_fit(sub))
    return result or [blk]


def pack_blocks_into_chunks(
    section_id: str,
    blocks: list[dict],
    max_chunk_px: float = 370.0,
) -> list[dict]:
    sec_cols = max(1, sum(1 for k in ("en", "cop", "ar") if any(b.get(k) for b in blocks)))
    expanded: list[dict] = []
    for b in blocks:
        expanded.extend(split_oversized_block(b, max_px=340.0, num_cols=sec_cols))

    chunks_blocks: list[list[dict]] = []
    cur: list[dict] = []
    cur_px = 0.0

    for b in expanded:
        bpx = estimate_block_px(b, sec_cols)
        if cur and cur_px + bpx > max_chunk_px:
            chunks_blocks.append(cur)
            cur = [b]
            cur_px = bpx
        else:
            cur.append(b)
            cur_px += bpx
    if cur:
        chunks_blocks.append(cur)

    out: list[dict] = []
    for idx, cblocks in enumerate(chunks_blocks, start=1):
        cols = [c for c in ("en", "cop", "ar") if any(b.get(c) for b in cblocks)] or ["en"]
        first_en = next((b.get("en") for b in cblocks if b.get("en")), None) or ""
        label = first_en[:56].strip()
        if len(first_en) > 56:
            label = label.rstrip(" ,;:") + "…"
        if len(cblocks) > 1 and label:
            label = f"{label[:44]} ({len(cblocks)} verses)"

        out.append({
            "id": f"{section_id}-{idx:03d}",
            "section_id": section_id,
            "canonical_order": idx * 10,
            "label": label or f"Part {idx}",
            "speaker_role": "C",
            "is_inaudible": 0,
            "is_seasonal": 0,
            "liturgical_rule_json": None,
            "columns_json": json.dumps(cols, ensure_ascii=False),
            "blocks_json": json.dumps(cblocks, ensure_ascii=False),
        })
    return out


# ---------------------------------------------------------------------------
# 6. Full PDF extraction & SQLite importer
# ---------------------------------------------------------------------------

def extract_agpeya_book(pdf_path: str | Path) -> tuple[list[TocTarget], list[dict]]:
    doc = pymupdf.open(str(pdf_path))
    targets = build_toc_targets(doc)

    # Extract all lines from page 10 through end, merging fragmented same-baseline centered headings
    all_lines: list[RawLine] = []
    for pno in range(10, len(doc) + 1):
        page = doc[pno - 1]
        rdict = page.get_text("rawdict")
        page_raw: list[RawLine] = []
        for b in rdict.get("blocks", []):
            if b.get("type") != 0:
                continue
            for ln in b.get("lines", []):
                rl = classify_line(ln, pno)
                if rl is not None:
                    page_raw.append(rl)

        # Merge same-baseline fragments within each column/center before section assignment
        center_ar = merge_same_baseline_lines([l for l in page_raw if l.col == "center" and has_arabic(l.text)], rtl=True)
        center_other = merge_same_baseline_lines([l for l in page_raw if l.col == "center" and not has_arabic(l.text)], rtl=False)
        cop_l = merge_same_baseline_lines([l for l in page_raw if l.col == "cop"], rtl=False)
        en_l = merge_same_baseline_lines([l for l in page_raw if l.col == "en"], rtl=False)
        ar_l = merge_same_baseline_lines([l for l in page_raw if l.col == "ar"], rtl=True)
        combined = center_other + center_ar + cop_l + en_l + ar_l
        combined.sort(key=lambda l: (l.y0, l.x0))
        all_lines.extend(combined)

    # Assign each line to the matching TOC section in book order
    # Walk targets in order and advance target index when a line is on/after next target's start_page
    # and either matches the next target's title OR page > current target's end_page.
    section_lines: dict[str, list[RawLine]] = {t.id: [] for t in targets}
    cur_idx = 0

    for ln in all_lines:
        # Advance across any targets that start on this page or earlier if line matches their title
        norm_ln = norm_match(ln.text)
        advanced = False

        # Check up to 3 upcoming targets that start on ln.page
        for look in range(cur_idx + 1, min(len(targets), cur_idx + 5)):
            t = targets[look]
            if t.start_page > ln.page:
                break
            if t.start_page == ln.page:
                # Does this line match the heading of target `t`?
                t_words = t.norm_title
                if norm_ln and (
                    norm_ln == t_words
                    or (len(t_words) >= 6 and t_words in norm_ln)
                    or (len(norm_ln) >= 6 and norm_ln in t_words and ln.is_bold)
                ):
                    cur_idx = look
                    advanced = True
                    break

        if not advanced:
            # If we moved past the start page of a subsequent target, advance to it
            while cur_idx + 1 < len(targets) and ln.page > targets[cur_idx + 1].start_page:
                cur_idx += 1

        cur_t = targets[cur_idx]

        # Capture Arabic title if centered Arabic heading line right at start of section
        if ln.col == "center" and has_arabic(ln.text) and not cur_t.title_ar and ln.page == cur_t.start_page:
            cur_t.title_ar = ln.text
            continue
        # Skip repeated centered English title matching the section title itself
        if ln.col == "center" and norm_ln and (norm_ln == cur_t.norm_title or cur_t.norm_title in norm_ln):
            continue
        if ln.is_bold and norm_ln == cur_t.norm_title and ln.page == cur_t.start_page:
            continue

        # Treat remaining centered non-title lines as English or Arabic depending on script
        if ln.col == "center":
            ln.col = "ar" if has_arabic(ln.text) else "en"

        section_lines[cur_t.id].append(ln)

    all_chunks: list[dict] = []
    for t in targets:
        lines = section_lines[t.id]
        if not lines:
            continue
        blocks = align_trilingual_blocks(lines)
        if not blocks:
            continue
        chunks = pack_blocks_into_chunks(t.id, blocks)
        all_chunks.extend(chunks)

    doc.close()
    return targets, all_chunks


def import_agpeya_to_db(pdf_path: str | Path, db_path: str | Path) -> dict[str, int]:
    targets, chunks = extract_agpeya_book(pdf_path)

    conn = sqlite3.connect(str(db_path))
    cur = conn.cursor()

    book_id = "agpeya"
    book_title_en = "The Agpeya (Book of Hours)"
    book_title_ar = "كتاب الأجبية المقدسة"
    book_title_cop = "Ϯⲁⲅⲡⲓⲁ"

    # Upsert Book
    cur.execute(
        """
        INSERT INTO Book (Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson)
        VALUES (?, ?, ?, ?, 'Liturgical', 15, '["en","cop","ar"]')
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

    # Remove old Agpeya FTS entries, Chunks, and Sections for clean idempotent re-import
    cur.execute("DELETE FROM ChunkSearchFts WHERE BookId = ?;", (book_id,))
    cur.execute("DELETE FROM Chunk WHERE SectionId IN (SELECT Id FROM Section WHERE BookId = ?);", (book_id,))
    cur.execute("DELETE FROM Section WHERE BookId = ?;", (book_id,))

    # Only insert sections that either have chunks OR have descendant sections with chunks
    sections_with_chunks = {c["section_id"] for c in chunks}
    target_by_id = {t.id: t for t in targets}
    keep_sections = set(sections_with_chunks)
    for sid in list(sections_with_chunks):
        p = target_by_id[sid].parent_id
        while p:
            keep_sections.add(p)
            p = target_by_id[p].parent_id if p in target_by_id else None

    kept_targets = [t for t in targets if t.id in keep_sections]

    for t in kept_targets:
        page_range = f"p.{t.start_page}" if t.start_page == t.end_page else f"p.{t.start_page}-{t.end_page}"
        cur.execute(
            """
            INSERT INTO Section (
                Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange
            ) VALUES (?, ?, ?, ?, ?, NULL, ?, NULL, NULL, 0, ?);
            """,
            (t.id, book_id, t.parent_id, t.title_en, t.title_ar, t.canonical_order, page_range),
        )

    sec_title_by_id = {t.id: t.title_en for t in kept_targets}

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
        en_txt = " ".join((b.get("en") or "") for b in blocks).strip()
        cop_txt = " ".join((b.get("cop") or "") for b in blocks).strip()
        ar_txt = normalize_arabic_for_fts(" ".join((b.get("ar") or "") for b in blocks))
        cur.execute(
            """
            INSERT INTO ChunkSearchFts (
                ChunkId, BookId, SectionId, BookTitle, SectionTitle, TextEn, TextArNormalized, TextCop
            ) VALUES (?, ?, ?, ?, ?, ?, ?, ?);
            """,
            (
                ch["id"],
                book_id,
                ch["section_id"],
                book_title_en,
                sec_title_by_id.get(ch["section_id"], ""),
                en_txt,
                ar_txt,
                cop_txt,
            ),
        )

    conn.commit()

    max_px = 0.0
    over_440 = 0
    for ch in chunks:
        blocks = json.loads(ch["blocks_json"])
        cols = json.loads(ch["columns_json"])
        px = sum(estimate_block_px(b, len(cols)) for b in blocks)
        if px > max_px:
            max_px = px
        if px > 440.0:
            over_440 += 1

    conn.close()
    return {
        "sections": len(kept_targets),
        "chunks": len(chunks),
        "max_chunk_px": int(round(max_px)),
        "chunks_over_440px": over_440,
        "seasonal_chunks": sum(1 for c in chunks if c["is_seasonal"] or c["liturgical_rule_json"]),
    }


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python import_agpeya.py <agpeya.pdf> [db_path]")
        sys.exit(1)
    pdf = sys.argv[1]
    db = sys.argv[2] if len(sys.argv) > 2 else "data/churchreader.db"
    stats = import_agpeya_to_db(pdf, db)
    print(json.dumps(stats, indent=2))
