from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from import_synaxarium import (
    SynaxariumDay,
    build_day_chunks,
    estimate_en_block_px,
    parse_day_header,
    parse_month_header,
)


def test_parse_month_and_day_headers_including_pdf_typos():
    assert parse_month_header("The Blessed Month of Tute", True) == 1
    assert parse_month_header("The Blessed Month Of Baramoudah", False) == 8
    assert parse_month_header("The Blessed Month of El-Nasi (The Little Month)", True) == 13

    assert parse_day_header("The First Day", True, 1) == (1, 1)
    assert parse_day_header("The First Day", False, 8) == (8, 1)
    assert parse_day_header("The Seventh Day of the Blessed Month of Tute", True, 1) == (1, 7)
    assert parse_day_header("The Twenty Second Day Of The Blesses Month Of Baramhat", False, 7) == (7, 22)
    assert parse_day_header("The Twenty Ninth Of The Blessed Month Of Baramhat", False, 7) == (7, 29)
    assert parse_day_header("The Fourteenth Day of the Blessed Mouth of Baramouda", False, 8) == (8, 14)
    assert parse_day_header("The Twenty First Day of the Blessed Month of Barnmoudah", False, 8) == (8, 21)
    assert parse_day_header("The Twenty Six Day Of The Blessed Month Of Bashans", False, 9) == (9, 26)
    assert parse_day_header("The Sixth Day33 of the Blessed Month of El-Nasi", True, 13) == (13, 6)


def test_synaxarium_chunks_carry_coptic_date_rule_and_fit_10_inch_screen():
    day = SynaxariumDay(
        month=4,
        day=29,
        start_page=160,
        end_page=161,
        commemorations=["1. The Glorious Feast of the Nativity of Our Lord Jesus Christ."],
        paragraphs=[
            (" ".join(["On this day our Lord Jesus Christ was born in Bethlehem of Judea."] * 18), False),
            ("May His blessings be with us all. Amen.", True),
        ],
    )
    rule = json.dumps({"copticDate": "04-29", "priority": 100})
    chunks = build_day_chunks(day, "synax-04-29", rule)
    assert len(chunks) >= 2
    for ch in chunks:
        assert ch["is_seasonal"] == 1
        assert json.loads(ch["liturgical_rule_json"]) == {"copticDate": "04-29", "priority": 100}
        blocks = json.loads(ch["blocks_json"])
        assert sum(estimate_en_block_px(b) for b in blocks) <= 440.0
