"""
Audit & tag seasonal rules (`LiturgicalRuleJson`, `IsSeasonal`) across all
chunks in *The Holy Euchologion* inside a ChurchReader SQLite database.

Handles:
- Minor & major feasts (Circumcision, Wedding of Cana, Entry into Temple,
  Annunciation, Entry into Egypt, Transfiguration, Paramouns, Nativity,
  Theophany, Nairouz, Cross, Palm Sunday, Lazarus Saturday, Resurrection,
  Thomas Sunday, Ascension, Pentecost, Feast of Apostles, Assumption)
- Fasts & multi-season rubrics (Fast of Nineveh + Great Lent, Saturdays/Sundays
  vs Weekdays of Great Lent, Fast of Apostles, St. Mary's Fast, Kiahk, Nativity Fast)
- 29th of the Month commemorations (copticDayOfMonth=29, excludeMonths=[5, 6])
- Continuation chunks that immediately follow a seasonal heading chunk inside
  seasonal response lists (e.g. Verses of Cymbals, Gospel Responses)
- Agricultural period litanies (Air of Heaven, Waters of the Rivers, Seeds & Herbs)
"""

from __future__ import annotations

import json
import re
import sqlite3
import sys
from pathlib import Path


def detect_chunk_rule(blocks: list[dict]) -> dict | None:
    """Inspect rubric/heading/opening block text and return a LiturgicalRuleSet dict, or None."""
    rubric_texts = [
        (b.get("en") or "").strip()
        for b in blocks
        if (b.get("type") or "").lower() in ("rubric", "heading", "subheading")
        and (b.get("en") or "").strip()
    ]
    verse_texts = [
        (b.get("en") or "").strip()
        for b in blocks
        if (b.get("type") or "").lower() in ("verse", "refrain")
        and (b.get("en") or "").strip()
    ]

    header = " ".join(rubric_texts).lower()
    first_verse = (verse_texts[0] if verse_texts else "").lower()

    # "All days then continue with" explicitly ends a seasonal list -> common/unrestricted
    if re.search(r"\ball days\b|\bevery day\b|\bin the vespers and matins incense,\s*the congregation says\b", header):
        return None

    # Agricultural litanies in Prayer for the Gospel / Seven Short Prayers (only the 3 distinct short litanies)
    if not header and verse_texts:
        if (
            re.search(r"remember,?\s*o\s+lord,?\s*the\s+air\s+of\s+heaven\b", first_verse)
            or re.search(r"pray\s+for\s+the\s+wholesome\s+air\b", first_verse)
        ) and "waters of the rivers" not in first_verse:
            return {"agriculturalPeriods": ["AirOfHeaven"], "priority": 20}
        if (
            re.search(r"remember,?\s*o\s+lord,?\s*the\s+waters\s+of\s+the\s+rivers\b", first_verse)
            or re.search(r"pray\s+for\s+the\s+rising\s+of\s+the\s+waters\b", first_verse)
        ) and "air of heaven" not in first_verse:
            return {"agriculturalPeriods": ["WatersOfRivers"], "priority": 20}
        if (
            re.search(r"remember,?\s*o\s+lord,?\s*the\s+seeds,?\s*the\s+herbs\b", first_verse)
            or re.search(r"pray\s+for\s+rain\s+in\s+season\b", first_verse)
        ) and "air of heaven" not in first_verse:
            return {"agriculturalPeriods": ["SeedsAndHerbs"], "priority": 20}

    if not header:
        return None

    # Ignore non-seasonal liturgical instructions ("Priest says...", "Deacon says...")
    seasonal_signal = re.search(
        r"on\s+the\s+occasion|during\s+the|on\s+palm\s+sunday|on\s+lazarus\s+saturday|"
        r"on\s+saturdays|on\s+sundays|on\s+the\s+29th|on\s+the\s+feast|for\s+the\s+feast|"
        r"adam\s+days|vatos\s+days|watos\s+days|paramoun|pentecost|ascension|transfiguration|"
        r"circumcision|cana\s+of\s+galilee|entry\s+into\s+the\s+temple|entry\s+into\s+egypt|"
        r"annunciation|fast\s+of\s+the\s+apostles|feast\s+of\s+the\s+apostles|fast\s+of\s+nineveh|"
        r"lent\s+of\s+nineveh|great\s+lent|holy\s+fifty\s+days|feast\s+of\s+nairouz|"
        r"feast\s+of\s+the\s+cross|month\s+of\s+kiahk|feast\s+of\s+nativity|eve\s+of\s+the\s+fea|"
        r"feast\s+of\s+epiphany|feast\s+of\s+the\s+resurrection|bright\s+saturday|thomas\s+sunday|"
        r"st\.\s*mary|assumption|waters\s+of\s+the\s+rivers|seeds\s+and\s+herbs|air\s+of\s+heaven",
        header,
    )
    if not seasonal_signal:
        return None

    conditions: list[dict] = []
    priority = 25

    # Adam / Watos tune introductions (only when not a feast)
    if "adam days" in header or ("sunday, monday and tuesday" in header and "lent" not in header):
        return {"tune": "Adam", "priority": 15}
    if "vatos days" in header or "watos days" in header or ("wednesday, thursday, friday and saturday" in header and "lent" not in header):
        return {"tune": "Watos", "priority": 15}

    # Specific feasts / fasts (check most specific first, collecting compound conditions!)
    if "paramoun" in header and "nativity" in header:
        conditions.append({"seasons": ["NativityParamoun"]})
        conditions.append({"copticDate": "04-28"})
        priority = max(priority, 35)
    elif "eve of the feat of nativity" in header or "eve of the feast of nativity" in header:
        conditions.append({"seasons": ["NativityParamoun", "NativityFeast"]})
        priority = max(priority, 30)
    elif "nativity" in header:
        conditions.append({"seasons": ["NativityFeast"]})
        priority = max(priority, 30)

    if "circumcision" in header:
        conditions.append({"seasons": ["Circumcision"]})
        conditions.append({"copticDate": "05-06"})
        priority = max(priority, 30)

    if "paramoun" in header and ("epiphany" in header or "theophany" in header):
        conditions.append({"seasons": ["TheophanyParamoun"]})
        conditions.append({"copticDate": "05-10"})
        priority = max(priority, 35)
    elif "epiphany" in header or "theophany" in header:
        conditions.append({"seasons": ["Theophany"]})
        priority = max(priority, 30)

    if "cana of galilee" in header or "first miracle" in header:
        conditions.append({"seasons": ["WeddingOfCana"]})
        conditions.append({"copticDate": "05-13"})
        priority = max(priority, 30)

    if "entry into the temple" in header:
        conditions.append({"seasons": ["EntryIntoTemple"]})
        conditions.append({"copticDate": "06-08"})
        priority = max(priority, 30)

    if "annunciation" in header:
        conditions.append({"seasons": ["Annunciation"]})
        conditions.append({"copticDate": "07-29"})
        priority = max(priority, 35)

    if "entry into egypt" in header:
        conditions.append({"seasons": ["EntryIntoEgypt"]})
        conditions.append({"copticDate": "09-24"})
        priority = max(priority, 30)

    if "transfiguration" in header:
        conditions.append({"seasons": ["Transfiguration"]})
        conditions.append({"copticDate": "12-13"})
        priority = max(priority, 30)

    if "nairouz" in header:
        conditions.append({"seasons": ["Nairouz"]})
        priority = max(priority, 20)

    if "feast of the cross" in header or "feasts of the cross" in header:
        conditions.append({"seasons": ["FeastOfTheCross"]})
        priority = max(priority, 25)

    if "kiahk" in header:
        conditions.append({"seasons": ["Kiahk"]})
        priority = max(priority, 20)

    if "nineveh" in header:
        if "except for its sundays" in header or "weekdays" in header:
            conditions.append({"seasons": ["NinevehFast"], "daysOfWeek": ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"]})
        else:
            conditions.append({"seasons": ["NinevehFast"]})
        priority = max(priority, 25)

    if "great lent" in header or "holy forty days" in header:
        if "saturdays and sundays" in header:
            conditions.append({"seasons": ["GreatLent"], "daysOfWeek": ["Saturday", "Sunday"]})
        elif "except for its sundays" in header or "weekdays" in header:
            conditions.append({"seasons": ["GreatLent"], "daysOfWeek": ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"]})
        else:
            conditions.append({"seasons": ["GreatLent"]})
        priority = max(priority, 25)

    if "lazarus saturday" in header:
        conditions.append({"seasons": ["LazarusSaturday"]})
        priority = max(priority, 35)

    if "palm sunday" in header:
        conditions.append({"seasons": ["PalmSunday"]})
        priority = max(priority, 35)

    if "bright saturday" in header:
        conditions.append({"paschaOffset": -1})
        priority = max(priority, 40)

    if "thomas sunday" in header:
        conditions.append({"seasons": ["ThomasSunday"]})
        conditions.append({"paschaOffset": 7})
        priority = max(priority, 40)

    # Ascension & Pentecost must take priority over generic Holy50Days/Resurrection mentions in cross-ref notes!
    if "ascension" in header:
        conditions.append({"seasons": ["Ascension"]})
        priority = max(priority, 35)
    elif "pentecost" in header:
        conditions.append({"seasons": ["Pentecost"]})
        priority = max(priority, 35)
    elif "resurrection" in header or "easter" in header or "holy fifty days" in header:
        conditions.append({"seasons": ["Resurrection", "Holy50Days"]})
        priority = max(priority, 25)

    if "fast of the apostles" in header:
        conditions.append({"seasons": ["ApostlesFast"]})
        priority = max(priority, 25)

    if "feast of the apostles" in header:
        conditions.append({"seasons": ["ApostlesFeast"]})
        priority = max(priority, 30)

    if "assumption" in header:
        conditions.append({"seasons": ["StMaryAssumption"]})
        priority = max(priority, 30)

    if "29th of the month" in header or "29th of every" in header:
        conditions.append({"copticDayOfMonth": 29, "excludeMonths": [5, 6]})
        priority = max(priority, 25)

    if not conditions:
        return None

    if len(conditions) == 1:
        rule = dict(conditions[0])
        rule["priority"] = priority
        return rule

    return {
        "matchMode": "any",
        "priority": priority,
        "rules": conditions,
    }


def tag_euchologion_database(db_path: str | Path) -> dict[str, int]:
    conn = sqlite3.connect(str(db_path))
    cur = conn.cursor()

    sections = cur.execute(
        "SELECT Id, LiturgicalRuleJson FROM Section WHERE BookId = 'euchologion' ORDER BY CanonicalOrder"
    ).fetchall()

    updated_chunks = 0
    cleared_false_rules = 0

    for sec_id, sec_rule in sections:
        rows = cur.execute(
            "SELECT Id, IsSeasonal, LiturgicalRuleJson, BlocksJson FROM Chunk WHERE SectionId = ? ORDER BY CanonicalOrder, Id",
            (sec_id,),
        ).fetchall()

        # Track carryover rule for multi-chunk seasonal entries (e.g. 29th of the Month spanning 4 chunks)
        carry_rule: str | None = None

        for cid, is_seasonal, existing_rule, blocks_json in rows:
            blocks = json.loads(blocks_json)
            rubric_en = " ".join(
                (b.get("en") or "").strip()
                for b in blocks
                if (b.get("type") or "").lower() in ("rubric", "heading", "subheading")
            ).lower()

            detected = detect_chunk_rule(blocks)

            # Check if an explicit "All days..." rubric resets carryover
            if re.search(r"\ball days\b|\bevery day\b|\bin the vespers and matins incense,\s*the congregation says\b", rubric_en):
                carry_rule = None
                if existing_rule is not None:
                    cur.execute("UPDATE Chunk SET LiturgicalRuleJson = NULL, IsSeasonal = 0 WHERE Id = ?", (cid,))
                    cleared_false_rules += 1
                continue

            if detected is not None:
                new_rule_json = json.dumps(detected, ensure_ascii=False)
                # Only propagate carryover within sections that don't already have a section-level rule
                # and only when this chunk started with a seasonal rubric (not standalone agri litanies)
                carry_rule = new_rule_json if rubric_en else None
                if new_rule_json != existing_rule or not is_seasonal:
                    cur.execute(
                        "UPDATE Chunk SET LiturgicalRuleJson = ?, IsSeasonal = 1 WHERE Id = ?",
                        (new_rule_json, cid),
                    )
                    updated_chunks += 1
            elif is_seasonal and not existing_rule and not sec_rule and carry_rule:
                # Continuation chunk of a multi-chunk seasonal stanza (e.g. verses 2..4 of 29th of Month)
                cur.execute(
                    "UPDATE Chunk SET LiturgicalRuleJson = ?, IsSeasonal = 1 WHERE Id = ?",
                    (carry_rule, cid),
                )
                updated_chunks += 1
            elif not is_seasonal and not existing_rule:
                carry_rule = None
            elif existing_rule and not rubric_en:
                # Keep existing carryover if already explicitly ruled
                carry_rule = existing_rule

    conn.commit()

    stats = {
        "updated_chunks": updated_chunks,
        "cleared_false_rules": cleared_false_rules,
        "total_ruled_chunks": cur.execute(
            "SELECT COUNT(*) FROM Chunk WHERE LiturgicalRuleJson IS NOT NULL AND LiturgicalRuleJson != ''"
        ).fetchone()[0],
        "unruled_seasonal_without_section_rule": cur.execute(
            """
            SELECT COUNT(*) FROM Chunk ch
            JOIN Section s ON s.Id = ch.SectionId
            WHERE s.BookId = 'euchologion'
              AND ch.IsSeasonal = 1
              AND (ch.LiturgicalRuleJson IS NULL OR ch.LiturgicalRuleJson = '')
              AND (s.LiturgicalRuleJson IS NULL OR s.LiturgicalRuleJson = '')
            """
        ).fetchone()[0],
    }
    conn.close()
    return stats


if __name__ == "__main__":
    target = sys.argv[1] if len(sys.argv) > 1 else "data/churchreader.db"
    result = tag_euchologion_database(target)
    print(json.dumps(result, indent=2))
