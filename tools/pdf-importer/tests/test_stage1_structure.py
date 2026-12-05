from __future__ import annotations

from pathlib import Path

import pymupdf
from PIL import Image

from churchreader_importer.cache import StageCache
from churchreader_importer.llm import MockLlmAdapter
from churchreader_importer.models import BookDto, Stage1BookStructure, TocSectionEntry
from churchreader_importer.pdf_utils import discover_book_pdfs, render_page_png
from churchreader_importer.stages.stage1_structure import run_stage1_structure


def _create_synthetic_pdf(path: Path, pages: list[str], add_highlight: bool = False) -> None:
    doc = pymupdf.open()
    for text in pages:
        page = doc.new_page(width=595, height=842)
        rect = pymupdf.Rect(72, 72, 500, 120)
        page.insert_textbox(rect, text, fontsize=14)
        if add_highlight:
            annot = page.add_highlight_annot(pymupdf.Rect(72, 72, 300, 100))
            annot.set_colors(stroke=(1, 1, 0))
            annot.update()
    doc.save(str(path))
    doc.close()


def test_discover_book_pdfs_orders_multi_pdf_folder(tmp_path: Path) -> None:
    book_dir = tmp_path / "agpeya"
    book_dir.mkdir()
    _create_synthetic_pdf(book_dir / "02_terce.pdf", ["Terce Hour"])
    _create_synthetic_pdf(book_dir / "01_prime.pdf", ["Prime Hour"])

    pdfs = discover_book_pdfs(book_dir)
    assert [p.name for p in pdfs] == ["01_prime.pdf", "02_terce.pdf"]


def test_render_page_png_strips_proofreading_highlights(tmp_path: Path) -> None:
    pdf_path = tmp_path / "highlighted.pdf"
    _create_synthetic_pdf(pdf_path, ["Prayer of Thanksgiving"], add_highlight=True)

    with_hl = render_page_png(pdf_path, 1, tmp_path / "with_hl.png", dpi=100, strip_highlights=False)
    without_hl = render_page_png(pdf_path, 1, tmp_path / "without_hl.png", dpi=100, strip_highlights=True)

    # Confirm yellow highlight pixels exist when NOT stripped, and disappear when stripped
    def count_yellow_pixels(img_path: Path) -> int:
        im = Image.open(img_path).convert("RGB")
        raw = im.tobytes()
        return sum(1 for i in range(0, len(raw), 3) if raw[i] > 220 and raw[i + 1] > 220 and raw[i + 2] < 80)

    assert count_yellow_pixels(with_hl) > 100
    assert count_yellow_pixels(without_hl) == 0


def test_stage1_discovers_structure_across_multi_pdf_and_caches(tmp_path: Path) -> None:
    book_dir = tmp_path / "euch"
    book_dir.mkdir()
    _create_synthetic_pdf(book_dir / "01_vespers.pdf", ["Table of Contents\n1. Vespers\n2. Basil", "Vespers Incense"])
    _create_synthetic_pdf(book_dir / "02_basil.pdf", ["Liturgy of Saint Basil"])

    expected = Stage1BookStructure(
        book=BookDto(id="euchologion", title_en="The Holy Euchologion", title_ar="الخولاجي المقدس"),
        sections=[
            TocSectionEntry(
                id="svc-vespers",
                title_en="Vespers & Matins Incense",
                canonical_order=10,
                source_pdf_index=0,
                start_page=2,
                end_page=2,
            ),
            TocSectionEntry(
                id="svc-basil",
                title_en="Liturgy of Saint Basil",
                canonical_order=20,
                source_pdf_index=1,
                start_page=1,
                end_page=1,
            ),
        ],
    )
    adapter = MockLlmAdapter(lambda _s, _k, _cls: expected)
    cache = StageCache(tmp_path / "cache", "euchologion")

    first = run_stage1_structure(source=book_dir, book_id="euchologion", cache=cache, llm=adapter, toc_pages_spec="1-2")
    assert len(first.sections) == 2
    assert adapter.stats.calls == 1

    # Second run hits cache -> 0 extra LLM calls
    second = run_stage1_structure(source=book_dir, book_id="euchologion", cache=cache, llm=adapter, toc_pages_spec="1-2")
    assert second == first
    assert adapter.stats.calls == 1
    assert adapter.stats.cache_hits == 1
