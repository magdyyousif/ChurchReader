from __future__ import annotations

from pathlib import Path
from typing import Literal

import typer

from churchreader_importer import __version__
from churchreader_importer.cache import StageCache
from churchreader_importer.llm import AntigravityLocalAdapter, GeminiLlmAdapter, LlmAdapter
from churchreader_importer.stages.stage1_structure import run_stage1_structure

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


if __name__ == "__main__":
    app()
