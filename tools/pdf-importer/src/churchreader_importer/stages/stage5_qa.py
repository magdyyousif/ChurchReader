"""CR-24 — Stage 5: Invariant QA Validators, Confidence Review & Standalone HTML Proof Viewer."""
from __future__ import annotations

import html
import json
import re
from pathlib import Path

from churchreader_importer.models import (
    BookPackageDto,
    ChunkQaReview,
    QaIssue,
    Stage5QaReport,
)
from churchreader_importer.stages.stage4_chunking import estimate_chunk_height_px

BROKEN_ARABIC_CMAP = ("\x95", "\x9d", "\u00c9", "\u00b0")
MAX_TABLET_10IN_PX = 440.0


def run_stage5_qa(package: BookPackageDto) -> Stage5QaReport:
    """Run deterministic liturgical QA invariants across every chunk in a Book Package v1."""
    valid_section_ids = {s.id for s in package.sections}
    reviews: list[ChunkQaReview] = []
    flagged_count = 0

    for sec in package.sections:
        for ch in sec.chunks:
            issues: list[QaIssue] = []

            if ch.cross_ref_section_id and ch.cross_ref_section_id not in valid_section_ids:
                issues.append(QaIssue(
                    chunk_id=ch.id,
                    severity="error",
                    code="INVALID_CROSS_REF",
                    message=f"crossRefSectionId '{ch.cross_ref_section_id}' does not exist in book.",
                ))

            if ch.liturgical_rule_json:
                try:
                    json.loads(ch.liturgical_rule_json)
                except Exception as exc:
                    issues.append(QaIssue(
                        chunk_id=ch.id,
                        severity="error",
                        code="INVALID_RULE_JSON",
                        message=f"Malformed liturgicalRuleJson: {exc}",
                    ))

            est_px = estimate_chunk_height_px(ch.blocks, ch.columns, include_rubrics=False)
            if est_px > MAX_TABLET_10IN_PX:
                issues.append(QaIssue(
                    chunk_id=ch.id,
                    severity="warning",
                    code="TABLET_OVERFLOW",
                    message=f"Estimated 10-inch tablet height {est_px:.0f}px exceeds {MAX_TABLET_10IN_PX:.0f}px no-scroll budget.",
                ))

            for bl in ch.blocks:
                if bl.cop:
                    cop_no_vars = re.sub(r"\{\{[A-Za-z0-9_]+\}\}", "", bl.cop)
                    if re.search(r"[A-Za-z`~_?>\[\]\\]", cop_no_vars):
                        issues.append(QaIssue(
                            chunk_id=ch.id,
                            severity="error",
                            code="COPTIC_ASCII_LEAK",
                            message=f"Legacy CS-Coptic ASCII characters found in Coptic text: {bl.cop[:60]}",
                        ))
                    if "\ufffd" in bl.cop:
                        issues.append(QaIssue(
                            chunk_id=ch.id,
                            severity="error",
                            code="UNICODE_REPLACEMENT_CHAR",
                            message="Replacement character U+FFFD found in Coptic block.",
                        ))

                if bl.ar:
                    if "\u0640" in bl.ar:
                        issues.append(QaIssue(
                            chunk_id=ch.id,
                            severity="error",
                            code="ARABIC_KASHIDA",
                            message="Arabic tatweel/kashida U+0640 found.",
                        ))
                    if any(g in bl.ar for g in BROKEN_ARABIC_CMAP):
                        issues.append(QaIssue(
                            chunk_id=ch.id,
                            severity="error",
                            code="ARABIC_CMAP_GLITCH",
                            message=f"Unrepaired Arabic PDF CMap ligature found: {bl.ar[:60]}",
                        ))
                    if "\ufffd" in bl.ar:
                        issues.append(QaIssue(
                            chunk_id=ch.id,
                            severity="error",
                            code="UNICODE_REPLACEMENT_CHAR",
                            message="Replacement character U+FFFD found in Arabic block.",
                        ))

                if bl.en and "\ufffd" in bl.en:
                    issues.append(QaIssue(
                        chunk_id=ch.id,
                        severity="error",
                        code="UNICODE_REPLACEMENT_CHAR",
                        message="Replacement character U+FFFD found in English block.",
                    ))

            has_error = any(i.severity == "error" for i in issues)
            has_warning = any(i.severity == "warning" for i in issues)
            confidence = 0.5 if has_error else (0.85 if has_warning else 0.99)
            flagged = has_error or has_warning
            if flagged:
                flagged_count += 1

            reviews.append(ChunkQaReview(
                chunk_id=ch.id,
                confidence=confidence,
                flagged=flagged,
                issues=issues,
            ))

    return Stage5QaReport(
        book_id=package.book.id,
        total_chunks=len(reviews),
        flagged_chunks=flagged_count,
        reviews=reviews,
    )


def generate_html_proof_viewer(
    package: BookPackageDto,
    report: Stage5QaReport,
    output_path: Path,
) -> Path:
    """Write a standalone offline HTML Proof Viewer filterable to All vs Flagged chunks."""
    reviews_by_id = {r.chunk_id: r for r in report.reviews}
    cards: list[str] = []

    for sec in package.sections:
        for ch in sec.chunks:
            rev = reviews_by_id.get(ch.id)
            flagged = rev.flagged if rev else False
            issues_html = ""
            if rev and rev.issues:
                items = "".join(
                    f"<li><strong>[{html.escape(i.severity.upper())} {html.escape(i.code)}]</strong> {html.escape(i.message)}</li>"
                    for i in rev.issues
                )
                issues_html = f"<ul class='issues'>{items}</ul>"

            blocks_html = []
            for bl in ch.blocks:
                en = html.escape(bl.en or "")
                cop = html.escape(bl.cop or "")
                ar = html.escape(bl.ar or "")
                spk = f"<span class='spk'>{html.escape(bl.speaker)}</span>" if bl.speaker else ""
                blocks_html.append(
                    f"<div class='blk blk-{html.escape(bl.type)}'>{spk}"
                    f"<div class='cols cols-{len(ch.columns)}'>"
                    + (f"<div class='en'>{en}</div>" if "en" in ch.columns else "")
                    + (f"<div class='cop'>{cop}</div>" if "cop" in ch.columns else "")
                    + (f"<div class='ar' dir='rtl'>{ar}</div>" if "ar" in ch.columns else "")
                    + "</div></div>"
                )

            cards.append(
                f"<article class='card {'flagged' if flagged else 'clean'}' data-flagged='{'true' if flagged else 'false'}'>"
                f"<header><strong>{html.escape(sec.title_en)}</strong> · <code>{html.escape(ch.id)}</code> "
                f"<span class='meta'>cols={','.join(ch.columns)} | silent={ch.is_inaudible} | seasonal={ch.is_seasonal}</span></header>"
                f"{issues_html}{''.join(blocks_html)}</article>"
            )

    doc = f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8" />
<title>ChurchReader Proof Viewer — {html.escape(package.book.title_en)}</title>
<style>
  body {{ font-family: system-ui, sans-serif; background: #14110f; color: #f3ece1; margin: 0; padding: 1.25rem; }}
  .bar {{ display: flex; gap: 1rem; align-items: center; margin-bottom: 1rem; padding: 0.75rem 1rem; background: #1e1916; border-radius: 0.5rem; }}
  .card {{ background: #1e1916; border: 1px solid rgba(212,163,89,.25); border-radius: .6rem; padding: 1rem; margin-bottom: .9rem; }}
  .card.flagged {{ border-color: #e07a6b; }}
  .card header {{ display: flex; justify-content: space-between; gap: .75rem; margin-bottom: .6rem; color: #d4a359; font-size: .9rem; }}
  .cols {{ display: grid; gap: 1rem; }}
  .cols-3 {{ grid-template-columns: repeat(3, 1fr); }}
  .cols-2 {{ grid-template-columns: repeat(2, 1fr); }}
  .cols-1 {{ grid-template-columns: 1fr; }}
  .blk-rubric {{ color: #e07a6b; font-style: italic; }}
  .spk {{ display: inline-block; background: #d4a359; color: #14110f; font-weight: 700; padding: 0 .45rem; border-radius: 999px; font-size: .75rem; margin-bottom: .3rem; }}
  .issues {{ color: #f87171; font-size: .85rem; }}
</style>
</head>
<body>
  <div class="bar">
    <strong>{html.escape(package.book.title_en)}</strong>
    <span>Total chunks: {report.total_chunks} | Flagged: {report.flagged_chunks}</span>
    <label><input type="checkbox" id="onlyFlagged" /> Show Flagged Only</label>
  </div>
  <main id="list">{''.join(cards)}</main>
  <script>
    document.getElementById('onlyFlagged').addEventListener('change', (e) => {{
      const only = e.target.checked;
      document.querySelectorAll('.card').forEach(el => {{
        el.style.display = (!only || el.dataset.flagged === 'true') ? '' : 'none';
      }});
    }});
  </script>
</body>
</html>"""
    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(doc, encoding="utf-8")
    return output_path
