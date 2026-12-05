from __future__ import annotations

import json
from pathlib import Path

from churchreader_importer.cache import StageCache, compute_fingerprint, parse_page_range
from churchreader_importer.llm import LlmAdapter
from churchreader_importer.models import Stage1BookStructure
from churchreader_importer.pdf_utils import discover_book_pdfs, inspect_book_pdfs, render_page_png

STAGE1_SYSTEM_PROMPT = """You are an expert Coptic Orthodox liturgical archivist and book structure analyst.
Analyze the provided liturgical book cover, Table of Contents (TOC) page images, and PDF outline hints across 1..N ordered PDFs.
Emit a canonical hierarchical Book -> Service -> Section tree as valid JSON matching the exact schema:
- Preserve exact canonical liturgical ordering using increasing integer `canonicalOrder` (10, 20, 30...).
- Assign a shared `slotKey` (e.g., "vespers.gospel-response", "basil.praxis-response") whenever sibling sections are seasonal alternatives occupying the exact same liturgical slot.
- Record accurate 1-based `startPage` and `endPage` PDF page numbers (and `sourcePdfIndex` for multi-PDF books).
- Mark frequently repeated responses (e.g., Prayer of Thanksgiving, Psalm 150, The Creed, Lord Have Mercy) with `isPinnedQuickJump: true`.
- Provide clean English, Arabic, and Unicode Coptic titles when visible on the pages.
"""


def run_stage1_structure(
    *,
    source: Path,
    book_id: str,
    cache: StageCache,
    llm: LlmAdapter,
    toc_pages_spec: str | None = "1-12",
    dpi: int = 150,
) -> Stage1BookStructure:
    pdfs = discover_book_pdfs(source)
    hints = inspect_book_pdfs(pdfs)

    # Render TOC candidate pages from first PDF (and cover pages of additional PDFs)
    renders_dir = cache.root_dir / "renders" / "stage1"
    image_paths: list[Path] = []
    first_pdf_pages = hints["pdfs"][0]["pageCount"]
    toc_pages = parse_page_range(toc_pages_spec, max_page=first_pdf_pages)
    for page_num in toc_pages:
        img = render_page_png(
            pdfs[0],
            page_num,
            renders_dir / f"pdf0_p{page_num:04d}.png",
            dpi=dpi,
            strip_highlights=True,
        )
        image_paths.append(img)

    for idx in range(1, len(pdfs)):
        img = render_page_png(
            pdfs[idx],
            1,
            renders_dir / f"pdf{idx}_p0001.png",
            dpi=dpi,
            strip_highlights=True,
        )
        image_paths.append(img)

    fingerprint = compute_fingerprint(
        "stage1-v1",
        book_id,
        [(p.name, p.stat().st_size) for p in pdfs],
        toc_pages,
        hints,
    )
    cached = cache.get("stage1", "structure", fingerprint, Stage1BookStructure)
    if cached is not None:
        llm.stats.cache_hits += 1
        return cached

    user_prompt = (
        f"Book ID: {book_id}\n"
        f"Total PDF files in book: {len(pdfs)}\n"
        f"Rendered TOC/cover pages attached ({len(image_paths)} images).\n\n"
        f"PDF Metadata & Outline Hints:\n{json.dumps(hints, indent=2, ensure_ascii=False)}"
    )

    result = llm.complete_structured(
        stage="stage1",
        item_key="structure",
        system_prompt=STAGE1_SYSTEM_PROMPT,
        user_prompt=user_prompt,
        schema=Stage1BookStructure,
        image_paths=image_paths,
    )

    # Normalize canonical ordering & ensure book.id matches requested book_id
    result.book.id = book_id
    cache.put("stage1", "structure", fingerprint, result)
    return result
