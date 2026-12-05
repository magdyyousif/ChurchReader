from __future__ import annotations

import typer

from churchreader_importer import __version__

app = typer.Typer(help="ChurchReader 5-stage AI/LLM liturgical PDF importer.")


@app.command()
def version() -> None:
    """Print the importer version."""
    typer.echo(f"churchreader-importer {__version__}")


if __name__ == "__main__":
    app()
