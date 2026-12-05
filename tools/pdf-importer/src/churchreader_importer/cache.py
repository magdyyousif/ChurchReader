from __future__ import annotations

import hashlib
import json
from pathlib import Path
from typing import TypeVar

from pydantic import BaseModel

T = TypeVar("T", bound=BaseModel)


def parse_page_range(spec: str | None, max_page: int) -> list[int]:
    """Parse 1-based page range specs like '1-5,10,20-22' into sorted unique page numbers."""
    if not spec or not spec.strip():
        return list(range(1, max_page + 1))

    pages: set[int] = set()
    for part in spec.split(","):
        token = part.strip()
        if not token:
            continue
        if "-" in token:
            left, right = token.split("-", 1)
            start = max(1, int(left.strip()))
            end = min(max_page, int(right.strip()))
            if start > end:
                raise ValueError(f"Invalid descending page range: '{token}'")
            pages.update(range(start, end + 1))
        else:
            num = int(token)
            if 1 <= num <= max_page:
                pages.add(num)

    return sorted(pages)


def compute_fingerprint(*parts: object) -> str:
    hasher = hashlib.sha256()
    for part in parts:
        if isinstance(part, bytes):
            hasher.update(part)
        elif isinstance(part, Path):
            hasher.update(part.read_bytes())
        else:
            serialized = json.dumps(part, sort_keys=True, ensure_ascii=False, default=str)
            hasher.update(serialized.encode("utf-8"))
        hasher.update(b"\x00")
    return hasher.hexdigest()[:16]


class StageCache:
    """Content-hashed disk cache per book & pipeline stage so re-runs make 0 redundant LLM calls."""

    def __init__(self, root_dir: Path, book_id: str, force: bool = False) -> None:
        self.root_dir = root_dir / book_id
        self.force = force
        self.root_dir.mkdir(parents=True, exist_ok=True)

    def _entry_path(self, stage: str, item_key: str) -> Path:
        stage_dir = self.root_dir / stage
        stage_dir.mkdir(parents=True, exist_ok=True)
        safe_key = "".join(c if c.isalnum() or c in "-_." else "_" for c in item_key)
        return stage_dir / f"{safe_key}.json"

    def get(self, stage: str, item_key: str, fingerprint: str, model_cls: type[T]) -> T | None:
        if self.force:
            return None
        path = self._entry_path(stage, item_key)
        if not path.exists():
            return None
        try:
            wrapper = json.loads(path.read_text(encoding="utf-8"))
            if wrapper.get("fingerprint") != fingerprint:
                return None
            return model_cls.model_validate(wrapper["data"])
        except Exception:
            return None

    def put(self, stage: str, item_key: str, fingerprint: str, value: BaseModel) -> Path:
        path = self._entry_path(stage, item_key)
        wrapper = {
            "fingerprint": fingerprint,
            "data": value.model_dump(by_alias=True),
        }
        path.write_text(json.dumps(wrapper, indent=2, ensure_ascii=False), encoding="utf-8")
        return path
