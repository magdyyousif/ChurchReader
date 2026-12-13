"""
Wire authentic cross-book links inside *The Holy Euchologion*:
- Offering of the Lamb / Prayer of Preparation -> Agpeya 3rd Hour & 6th Hour
- The Praxis (end of Acts reading) -> Today's Coptic Synaxarium (`book:synaxarium`)

Idempotent: safe to run multiple times without duplicating link blocks.
"""

from __future__ import annotations

import json
import sqlite3
import sys
from pathlib import Path


def ensure_cross_ref_blocks(blocks: list[dict], links: list[tuple[str, str]]) -> tuple[list[dict], bool]:
    existing_refs = {b.get("crossRefSectionId") for b in blocks if b.get("crossRefSectionId")}
    changed = False
    new_blocks = list(blocks)
    for target_id, label_en in links:
        if target_id not in existing_refs:
            new_blocks.append({
                "type": "cross_ref",
                "speaker": None,
                "isInaudible": False,
                "en": label_en,
                "cop": None,
                "ar": None,
                "el": None,
                "crossRefSectionId": target_id,
            })
            existing_refs.add(target_id)
            changed = True
    return new_blocks, changed


def wire_euchologion_links(db_path: str | Path) -> dict[str, int]:
    conn = sqlite3.connect(str(db_path))
    cur = conn.cursor()

    has_agpeya_3rd = cur.execute("SELECT 1 FROM Section WHERE Id = 'agpeya-the-third-hour'").fetchone() is not None
    has_agpeya_6th = cur.execute("SELECT 1 FROM Section WHERE Id = 'agpeya-the-sixth-hour'").fetchone() is not None
    has_synax = cur.execute("SELECT 1 FROM Book WHERE Id = 'synaxarium'").fetchone() is not None

    agpeya_links: list[tuple[str, str]] = []
    if has_agpeya_3rd:
        agpeya_links.append(("agpeya-the-third-hour", "Agpeya — The Third Hour (Terce)"))
    if has_agpeya_6th:
        agpeya_links.append(("agpeya-the-sixth-hour", "Agpeya — The Sixth Hour (Sext)"))

    updated_chunks = 0

    # 1. Offering of the Lamb / Preparation & Selection of the Lamb -> 3rd & 6th Hour of Agpeya
    if agpeya_links:
        for cid in ("basil-the-prayer-of-preparation-001", "basil-selection-of-the-lamb-001"):
            row = cur.execute("SELECT BlocksJson FROM Chunk WHERE Id = ?", (cid,)).fetchone()
            if not row:
                continue
            blocks = json.loads(row[0])
            new_blocks, changed = ensure_cross_ref_blocks(blocks, agpeya_links)
            if changed:
                cur.execute(
                    "UPDATE Chunk SET BlocksJson = ? WHERE Id = ?",
                    (json.dumps(new_blocks, ensure_ascii=False), cid),
                )
                updated_chunks += 1

    # 2. The Praxis ("The Synaxarium is read...") -> Today's Coptic Synaxarium
    if has_synax:
        row = cur.execute("SELECT BlocksJson FROM Chunk WHERE Id = 'basil-the-praxis-019'").fetchone()
        if row:
            blocks = json.loads(row[0])
            new_blocks, changed = ensure_cross_ref_blocks(
                blocks,
                [("book:synaxarium", "Read Today's Coptic Synaxarium")],
            )
            if changed:
                cur.execute(
                    "UPDATE Chunk SET BlocksJson = ? WHERE Id = 'basil-the-praxis-019'",
                    (json.dumps(new_blocks, ensure_ascii=False),),
                )
                updated_chunks += 1

    conn.commit()
    conn.close()
    return {
        "updated_chunks": updated_chunks,
        "agpeya_links_available": len(agpeya_links),
        "synaxarium_available": 1 if has_synax else 0,
    }


if __name__ == "__main__":
    target = sys.argv[1] if len(sys.argv) > 1 else "data/churchreader.db"
    print(json.dumps(wire_euchologion_links(target), indent=2))
