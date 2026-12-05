"""CR-21 — Stage 2: Multimodal Page Extraction & Unicode Script Restoration."""
from __future__ import annotations

import json
import re
from pathlib import Path
from typing import Any

import pymupdf

from churchreader_importer.cache import StageCache, parse_page_range
from churchreader_importer.llm import LlmAdapter
from churchreader_importer.models import ExtractedPageBlock, Stage2PageExtraction
from churchreader_importer.pdf_utils import discover_book_pdfs, render_page_png
from churchreader_importer.scripts_text import (
    clean_arabic_text,
    clean_english_text,
    convert_athanasius_to_unicode,
    fix_arabic_line_punct,
    join_spans_rtl,
)

SPEAKER_LABEL_MAP = {
    "priest": "P", "priest:": "P", "the priest": "P",
    "deacon": "D", "deacon:": "D", "the deacon": "D",
    "congregation": "C", "congregation:": "C", "people": "C", "people:": "C",
    "deacon and congregation": "D/C", "deacon & congregation": "D/C",
    "reader": "R", "reader:": "R",
}

STAGE2_SYSTEM_PROMPT = """You are an expert Coptic Orthodox liturgical typographer.
Given a rendered liturgical page PNG and structured PyMuPDF hint blocks, output clean Stage2PageExtraction JSON:
- Preserve exact row alignment across active columns (en, cop, ar, el).
- Coptic MUST be true Unicode Coptic (U+2C80..U+2CFF), never legacy CS ASCII.
- Arabic MUST have zero kashidas (U+0640) and clean RTL reading order.
- Grey left margin bar => is_inaudible=true; teal left margin bar => is_seasonal=true.
- Ignore proofreading highlight annotations."""


def _classify_gutter_fill(rgb: tuple[float, ...]) -> str | None:
    if len(rgb) < 3:
        return None
    r, g, b = rgb[0], rgb[1], rgb[2]
    if b > r + 0.25 and g > r + 0.15:
        return "teal"
    if abs(r - g) < 0.05 and abs(g - b) < 0.05 and 0.30 <= r <= 0.92:
        return "grey"
    return None


def _cluster_coords(vals: list[float], tol: float = 3.5) -> list[float]:
    if not vals:
        return []
    sv = sorted(vals)
    clusters: list[list[float]] = [[sv[0]]]
    for v in sv[1:]:
        if v - clusters[-1][-1] <= tol:
            clusters[-1].append(v)
        else:
            clusters.append([v])
    return [sum(c) / len(c) for c in clusters]


def _join_spans_ltr(spans: list[dict[str, Any]]) -> str:
    if not spans:
        return ""
    ordered = sorted(spans, key=lambda s: s["bbox"][0])
    parts: list[str] = [ordered[0]["text"]]
    prev_x1 = ordered[0]["bbox"][2]
    for sp in ordered[1:]:
        gap = sp["bbox"][0] - prev_x1
        txt = sp["text"]
        if gap > 1.8 and not parts[-1].endswith(" ") and not txt.startswith(" "):
            parts.append(" ")
        parts.append(txt)
        prev_x1 = max(prev_x1, sp["bbox"][2])
    return "".join(parts)


def _group_spans_by_line(spans: list[dict[str, Any]], y_tol: float = 6.5) -> list[list[dict[str, Any]]]:
    if not spans:
        return []
    ordered = sorted(spans, key=lambda s: s["bbox"][1])
    lines: list[list[dict[str, Any]]] = [[ordered[0]]]
    cur_y = ordered[0]["bbox"][1]
    for sp in ordered[1:]:
        if abs(sp["bbox"][1] - cur_y) <= y_tol:
            lines[-1].append(sp)
        else:
            lines.append([sp])
            cur_y = sp["bbox"][1]
    return lines


def extract_page_deterministic(page: pymupdf.Page, pdf_index: int, page_number: int) -> Stage2PageExtraction:
    """Extract clean, layout-aware liturgical blocks from a PDF page using vector grid & font geometry."""
    gutter_bars: list[tuple[float, float, str]] = []
    vlines: list[tuple[float, float, float]] = []
    y_boundaries: list[float] = [36.0, 748.0]

    for dr in page.get_drawings():
        r = dr["rect"]
        f = dr.get("fill")
        if f and r.x0 < 52.0 and r.x1 < 60.0 and r.height > 8.0:
            kind = _classify_gutter_fill(tuple(f))
            if kind:
                gutter_bars.append((r.y0, r.y1, kind))
                y_boundaries.extend([r.y0, r.y1])
        if r.width < 2.0 and r.height > 12.0 and 150.0 < r.x0 < 520.0:
            vlines.append((r.x0, r.y0, r.y1))
            y_boundaries.extend([r.y0, r.y1])
        if r.height < 2.0 and r.width > 120.0 and r.x0 < 60.0 and 35.0 < r.y0 < 750.0:
            y_boundaries.append(r.y0)

    running_header: str | None = None
    all_spans: list[dict[str, Any]] = []
    for b in page.get_text("dict")["blocks"]:
        if b.get("type") != 0:
            continue
        for line in b["lines"]:
            for sp in line["spans"]:
                y0, y1 = sp["bbox"][1], sp["bbox"][3]
                txt = sp["text"].strip()
                if not txt:
                    continue
                if y1 < 37.0 or (y0 < 40.0 and "Italic" in sp["font"] and sp["size"] <= 12.5):
                    running_header = (running_header + " " + txt).strip() if running_header else txt
                    continue
                if y0 > 748.0:
                    continue
                all_spans.append(sp)

    y_cuts = _cluster_coords([y for y in y_boundaries if 35.0 <= y <= 750.0], tol=3.5)
    if len(y_cuts) < 2:
        y_cuts = [36.0, 748.0]

    def band_bar_kind(y0: float, y1: float) -> str:
        for by0, by1, kind in gutter_bars:
            if min(y1, by1) - max(y0, by0) > min(8.0, (y1 - y0) * 0.35):
                return kind
        return "none"

    blocks: list[ExtractedPageBlock] = []
    detected_col_set: set[str] = set()
    pending_speaker: str | None = None

    for y0, y1 in zip(y_cuts, y_cuts[1:]):
        if y1 - y0 < 6.0:
            continue
        b_spans = [
            sp for sp in all_spans
            if y0 - 1.5 <= (sp["bbox"][1] + sp["bbox"][3]) * 0.5 < y1 + 1.5
        ]
        if not b_spans:
            continue

        bar = band_bar_kind(y0, y1)
        gutter_sp, en_sp, cop_sp, ar_sp = [], [], [], []
        for sp in b_spans:
            f = sp["font"]
            if sp["bbox"][0] < 51.0 and sp["bbox"][2] < 58.0 and "Arabic" not in f and "Athanasius" not in f:
                gutter_sp.append(sp)
            elif "Athanasius" in f:
                cop_sp.append(sp)
            elif "Arabic" in f:
                ar_sp.append(sp)
            else:
                en_sp.append(sp)

        speaker: str | None = None
        if gutter_sp:
            toks = [s["text"].strip() for s in sorted(gutter_sp, key=lambda s: s["bbox"][1]) if s["text"].strip()]
            joined = "/".join(t for t in toks if t in ("P", "D", "C", "R", "+"))
            speaker = "D/C" if joined in ("D/C", "C/D") else (joined.split("/")[0] if joined else None)

        en_text: str | None = None
        btype: str = "verse"
        if en_sp:
            en_lines = _group_spans_by_line(en_sp, y_tol=6.0)
            en_text = clean_english_text(" ".join(_join_spans_ltr(ln).strip() for ln in en_lines)) or None
            if en_text and not cop_sp and not ar_sp:
                low = en_text.lower()
                if low in SPEAKER_LABEL_MAP:
                    pending_speaker = SPEAKER_LABEL_MAP[low]
                    continue
                total_c = max(1, sum(len(s["text"].strip()) for s in en_sp))
                italic_c = sum(len(s["text"].strip()) for s in en_sp if "Italic" in s["font"])
                large_plain = sum(len(s["text"].strip()) for s in en_sp if s["font"] == "Garamond" and s["size"] >= 13.5)
                if large_plain / total_c >= 0.7:
                    btype = "heading"
                elif italic_c / total_c >= 0.7:
                    btype = "rubric"

        cop_text: str | None = None
        if cop_sp:
            cop_lines = _group_spans_by_line(cop_sp, y_tol=6.0)
            cop_raw = " ".join(_join_spans_ltr(ln).strip() for ln in cop_lines)
            cop_raw = re.sub(r"-\s+", "", cop_raw)
            cop_text = convert_athanasius_to_unicode(cop_raw) or None

        ar_text: str | None = None
        if ar_sp:
            ar_lines = _group_spans_by_line(ar_sp, y_tol=7.0)
            cleaned = [fix_arabic_line_punct(clean_arabic_text(join_spans_rtl(ln))) for ln in ar_lines]
            ar_text = re.sub(r"\s+", " ", " ".join(c for c in cleaned if c)).strip() or None

        cols = [c for c, v in (("en", en_text), ("cop", cop_text), ("ar", ar_text)) if v]
        if not cols:
            continue
        if btype == "verse":
            detected_col_set.update(cols)

        eff_speaker = speaker or pending_speaker
        pending_speaker = None

        blocks.append(
            ExtractedPageBlock(
                type=btype,  # type: ignore[arg-type]
                speaker=eff_speaker if btype == "verse" else None,
                is_inaudible=(bar == "grey"),
                is_seasonal=(bar == "teal"),
                columns=cols,
                en=en_text,
                cop=cop_text,
                ar=ar_text,
                margin_bar=bar,  # type: ignore[arg-type]
            )
        )

    detected_cols = [c for c in ("en", "cop", "ar") if c in detected_col_set] or ["en"]
    return Stage2PageExtraction(
        pdf_index=pdf_index,
        page_number=page_number,
        detected_columns=detected_cols,
        running_header=running_header,
        blocks=blocks,
    )


def run_stage2_extract(
    source: Path,
    cache: StageCache,
    llm: LlmAdapter | None = None,
    pages_spec: str | None = None,
    dpi: int = 150,
    use_vision_llm: bool = False,
) -> list[Stage2PageExtraction]:
    """Run Stage 2 page extraction across 1..N PDFs with per-page hash caching."""
    pdfs = discover_book_pdfs(source)
    results: list[Stage2PageExtraction] = []

    for pdf_idx, pdf_path in enumerate(pdfs):
        doc = pymupdf.open(pdf_path)
        try:
            page_nums = parse_page_range(pages_spec, len(doc)) if pages_spec else list(range(1, len(doc) + 1))
            for pnum in page_nums:
                page = doc[pnum - 1]
                hint = extract_page_deterministic(page, pdf_idx, pnum)
                cache_key = f"pdf{pdf_idx}_p{pnum:04d}"
                content_hash = cache.hash_text(hint.model_dump_json() + f"|vision={use_vision_llm}")

                cached = cache.load("stage2", cache_key, content_hash, Stage2PageExtraction)
                if cached is not None:
                    if llm is not None:
                        llm.stats.cache_hits += 1
                    results.append(cached)
                    continue

                if use_vision_llm and llm is not None:
                    png_bytes = render_page_png(page, dpi=dpi, strip_highlights=True)
                    prompt = (
                        f"Extract clean liturgical blocks for PDF #{pdf_idx}, page {pnum}.\n"
                        f"PyMuPDF pre-extracted Unicode hint JSON:\n{json.dumps(hint.model_dump(by_alias=True), ensure_ascii=False)}"
                    )
                    extracted = llm.generate_structured(
                        stage="stage2",
                        item_key=cache_key,
                        system_prompt=STAGE2_SYSTEM_PROMPT,
                        user_prompt=prompt,
                        schema=Stage2PageExtraction,
                        images=[png_bytes],
                    )
                else:
                    extracted = hint

                cache.save("stage2", cache_key, content_hash, extracted)
                results.append(extracted)
        finally:
            doc.close()

    return results
