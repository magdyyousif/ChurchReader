from __future__ import annotations

from pathlib import Path
from typing import Literal

import typer

from churchreader_importer import __version__
from churchreader_importer.cache import StageCache
from churchreader_importer.llm import AntigravityLocalAdapter, GeminiLlmAdapter, LlmAdapter
from churchreader_importer.models import BookPackageDto
from churchreader_importer.stages.stage1_structure import run_stage1_structure
from churchreader_importer.stages.stage2_extract import run_stage2_extract
from churchreader_importer.stages.stage5_qa import generate_html_proof_viewer, run_stage5_qa

app = typer.Typer(help="ChurchReader 5-stage AI/LLM liturgical PDF importer.")


def build_adapter(provider: Literal["gemini", "antigravity"], cache_root: Path, book_id: str, model: str) -> LlmAdapter:
    if provider == "antigravity":
        return AntigravityLocalAdapter(cache_root / book_id / "antigravity_queue")
    return GeminiLlmAdapter(model=model)


@app.command()
def version() -> None:
    """Print the importer version."""
    typer.echo(f"churchreader-importer {__version__}")


@app.command()
def stage1(
    source: Path = typer.Argument(..., help="Path to a single PDF or folder of ordered PDFs."),
    book_id: str = typer.Option(..., "--book-id", help="Canonical book ID (e.g. euchologion)."),
    toc_pages: str = typer.Option("1-12", "--toc-pages", help="1-based page range for TOC/cover scan."),
    provider: Literal["gemini", "antigravity"] = typer.Option("gemini", "--provider"),
    model: str = typer.Option("gemini-2.5-flash", "--model"),
    cache_dir: Path = typer.Option(Path("cache"), "--cache-dir"),
    force: bool = typer.Option(False, "--force"),
) -> None:
    """Stage 1: AI Book & TOC Structure Discovery across 1..N PDFs."""
    cache = StageCache(cache_dir, book_id, force=force)
    llm = build_adapter(provider, cache_dir, book_id, model)
    structure = run_stage1_structure(
        source=source,
        book_id=book_id,
        cache=cache,
        llm=llm,
        toc_pages_spec=toc_pages,
    )
    typer.echo(
        f"Stage 1 complete for '{structure.book.title_en}': "
        f"{len(structure.sections)} sections discovered (LLM calls={llm.stats.calls}, cache hits={llm.stats.cache_hits})."
    )


@app.command()
def stage2(
    source: Path = typer.Argument(..., help="Path to a single PDF or folder of ordered PDFs."),
    book_id: str = typer.Option(..., "--book-id", help="Canonical book ID."),
    pages: str | None = typer.Option(None, "--pages", help="Optional 1-based page range (e.g. 11-25)."),
    use_vision_llm: bool = typer.Option(False, "--vision-llm", help="Refine extracted blocks with Vision LLM."),
    provider: Literal["gemini", "antigravity"] = typer.Option("gemini", "--provider"),
    model: str = typer.Option("gemini-2.5-flash", "--model"),
    cache_dir: Path = typer.Option(Path("cache"), "--cache-dir"),
    force: bool = typer.Option(False, "--force"),
) -> None:
    """Stage 2: Multimodal Page Extraction & Unicode Script Restoration."""
    cache = StageCache(cache_dir, book_id, force=force)
    llm = build_adapter(provider, cache_dir, book_id, model) if use_vision_llm else None
    extracted = run_stage2_extract(
        source=source,
        cache=cache,
        llm=llm,
        pages_spec=pages,
        use_vision_llm=use_vision_llm,
    )
    total_blocks = sum(len(p.blocks) for p in extracted)
    typer.echo(f"Stage 2 complete: {len(extracted)} pages extracted ({total_blocks} blocks).")


@app.command()
def stage5(
    package_json: Path = typer.Argument(..., help="Path to Book Package v1 JSON file."),
    html_out: Path | None = typer.Option(None, "--html-out", help="Optional path to write standalone HTML Proof Viewer."),
) -> None:
    """Stage 5: Run QA invariants and optionally generate standalone HTML Proof Viewer."""
    pkg = BookPackageDto.model_validate_json(package_json.read_text(encoding="utf-8"))
    report = run_stage5_qa(pkg)
    typer.echo(
        f"Stage 5 QA for '{report.book_id}': {report.total_chunks} chunks checked, "
        f"{report.flagged_chunks} flagged."
    )
    if html_out is not None:
        generate_html_proof_viewer(pkg, report, html_out)
        typer.echo(f"HTML Proof Viewer written to {html_out}")


if __name__ == "__main__":
    app()
