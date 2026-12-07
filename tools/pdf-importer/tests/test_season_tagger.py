from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from tag_euchologion_seasons import detect_chunk_rule


def test_detects_fixed_minor_feasts_and_29th_commemoration():
    r_circ = detect_chunk_rule([{"type": "rubric", "en": "On the occasion of the Feast of Circumcision"}])
    assert r_circ is not None and r_circ["matchMode"] == "any"
    assert any(c.get("copticDate") == "05-06" for c in r_circ["rules"])

    r_cana = detect_chunk_rule([{"type": "rubric", "en": "On the occasion of the Feast of the Wedding of Cana of Galilee"}])
    assert r_cana is not None
    assert any(c.get("copticDate") == "05-13" for c in r_cana["rules"])

    r_29 = detect_chunk_rule([{"type": "rubric", "en": "On the 29th of the Month"}])
    assert r_29 is not None and r_29["copticDayOfMonth"] == 29 and r_29["excludeMonths"] == [5, 6]


def test_detects_ascension_pentecost_and_agricultural_litanies():
    r_asc = detect_chunk_rule([{"type": "rubric", "en": "During the Holy Fifty Days ... On the occasion of the Feast of Ascension"}])
    assert r_asc is not None and r_asc["seasons"] == ["Ascension"]

    r_pent = detect_chunk_rule([{"type": "rubric", "en": "On the occasion of the Feast of Pentecost"}])
    assert r_pent is not None and r_pent["seasons"] == ["Pentecost"]

    r_air = detect_chunk_rule([{"type": "verse", "en": "Remember O Lord, the air of heaven and the fruits of the earth, bless them."}])
    assert r_air is not None and r_air["agriculturalPeriods"] == ["AirOfHeaven"]

    r_waters = detect_chunk_rule([{"type": "verse", "en": "Remember, O Lord, the waters of the rivers, bless them."}])
    assert r_waters is not None and r_waters["agriculturalPeriods"] == ["WatersOfRivers"]

    r_seeds = detect_chunk_rule([{"type": "verse", "en": "Remember, O Lord, the seeds, the herbs and the plants of the field, bless them."}])
    assert r_seeds is not None and r_seeds["agriculturalPeriods"] == ["SeedsAndHerbs"]


def test_all_days_rubric_returns_none():
    assert detect_chunk_rule([{"type": "rubric", "en": "All days then continue with"}]) is None
