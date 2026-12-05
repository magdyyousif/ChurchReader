from __future__ import annotations

from pathlib import Path
import pymupdf


HIGHLIGHT_ANNOT_TYPES = {
    pymupdf.PDF_ANNOT_HIGHLIGHT,
    pymupdf.PDF_ANNOT_UNDERLINE,
    pymupdf.PDF_ANNOT_SQUIGGLY,
    pymupdf.PDF_ANNOT_STRIKE_OUT,
}


def discover_book_pdfs(source: Path) -> list[Path]:
    """Return ordered list of 1..N PDFs from a single file or a book folder."""
    if source.is_file():
        if source.suffix.lower() != ".pdf":
            raise ValueError(f"Expected a PDF file, got: {source}")
        return [source]

    if not source.is_dir():
        raise FileNotFoundError(f"Book source not found: {source}")

    pdfs = sorted(
        (p for p in source.iterdir() if p.is_file() and p.suffix.lower() == ".pdf"),
        key=lambda p: p.name.lower(),
    )
    if not pdfs:
        raise FileNotFoundError(f"No PDF files found inside folder: {source}")
    return pdfs


def render_page_png(
    pdf_path: Path,
    page_number: int,
    out_path: Path,
    dpi: int = 180,
    strip_highlights: bool = True,
) -> Path:
    """
    Render a 1-based PDF page to PNG.
    When `strip_highlights=True`, removes proofreading highlight/underline annotations
    from the in-memory page before rasterization so Vision LLMs read clean text.
    """
    out_path.parent.mkdir(parents=True, exist_ok=True)
    with pymupdf.open(pdf_path) as doc:
        if page_number < 1 or page_number > len(doc):
            raise ValueError(f"Page {page_number} out of range 1..{len(doc)} for {pdf_path.name}")
        page = doc[page_number - 1]

        if strip_highlights:
            annots_to_delete = [
                annot for annot in (page.annots() or [])
                if annot.type[0] in HIGHLIGHT_ANNOT_TYPES
            ]
            for annot in annots_to_delete:
                page.delete_annot(annot)

        zoom = dpi / 72.0
        pix = page.get_pixmap(matrix=pymupdf.Matrix(zoom, zoom), alpha=False)
        pix.save(str(out_path))
    return out_path


def inspect_book_pdfs(pdfs: list[Path], max_toc_scan_pages: int = 15) -> dict:
    """Collect lightweight PDF metadata, embedded bookmarks, and front-matter text hints for Stage 1."""
    pdf_infos = []
    for idx, pdf_path in enumerate(pdfs):
        with pymupdf.open(pdf_path) as doc:
            toc = doc.get_toc(simple=True)
            front_pages = []
            scan_count = min(len(doc), max_toc_scan_pages)
            for p in range(scan_count):
                text = doc[p].get_text("text").strip()
                snippet = "\n".join(text.splitlines()[:25])
                front_pages.append({"page": p + 1, "snippet": snippet})
            pdf_infos.append(
                {
                    "pdfIndex": idx,
                    "fileName": pdf_path.name,
                    "pageCount": len(doc),
                    "embeddedBookmarks": [
                        {"level": lvl, "title": title, "page": pg}
                        for lvl, title, pg in toc[:200]
                    ],
                    "frontMatterHints": front_pages,
                }
            )
    return {"pdfs": pdf_infos}
