"""CR-22 — Stage 3: Semantic Liturgical Tagging, Coptic Calendar Rules & Substitutions."""
from __future__ import annotations

import json
import re
from typing import Any

from churchreader_importer.models import (
    ChunkBlock,
    ChurchProfileEntry,
    ExtractedPageBlock,
    LiturgicalVariableOptionDto,
    LiturgicalVariablePackageDto,
    Stage3SectionSemantics,
    Stage3TaggedBlock,
)


def infer_liturgical_rule(text: str | None) -> str | None:
    """Parse natural-language Coptic liturgical rubrics/headings into validated LiturgicalRuleJson."""
    if not text:
        return None
    t = text.lower()
    rule: dict[str, Any] | None = None

    if "10th of babah" in t or "10 babah" in t or ("seeds" in t and "herbs" in t):
        rule = {"agriculturalPeriods": ["SeedsAndHerbs"], "priority": 20}
    elif "11th of touba" in t or "11 touba" in t or ("air" in t and "heaven" in t):
        rule = {"agriculturalPeriods": ["AirOfHeaven"], "priority": 20}
    elif "12th of baouna" in t or "12 baouna" in t or "waters of the rivers" in t:
        rule = {"agriculturalPeriods": ["WatersOfRivers"], "priority": 20}
    elif "nairouz" in t:
        rule = {"seasons": ["Nairouz"], "priority": 20}
    elif "feast of the cross" in t or "feasts of the cross" in t:
        rule = {"seasons": ["FeastOfTheCross"], "priority": 25}
    elif "kiahk" in t and "nativity" in t:
        rule = {"seasons": ["Kiahk", "NativityFeast"], "priority": 25}
    elif "kiahk" in t:
        rule = {"seasons": ["Kiahk"], "priority": 20}
    elif "nativity (paramoun)" in t:
        rule = {"copticDate": "04-28", "priority": 35}
    elif "nativity" in t:
        rule = {"seasons": ["NativityFeast"], "priority": 30}
    elif "circumcision" in t:
        rule = {"copticDate": "05-06", "priority": 30}
    elif "epiphany (paramoun)" in t:
        rule = {"copticDate": "05-10", "priority": 35}
    elif "epiphany" in t or "theophany" in t:
        rule = {"seasons": ["Theophany"], "priority": 30}
    elif "annunciation" in t or "annuciation" in t:
        rule = {"copticDate": "07-29", "priority": 35}
    elif "nineveh" in t:
        rule = {"seasons": ["NinevehFast"], "priority": 25}
    elif "preparation sunday" in t:
        rule = {"paschaOffset": -56, "priority": 40}
    elif "temptation sunday" in t:
        rule = {"paschaOffset": -42, "priority": 40}
    elif "prodigal son sunday" in t:
        rule = {"paschaOffset": -35, "priority": 40}
    elif "samaritan woman sunday" in t:
        rule = {"paschaOffset": -28, "priority": 40}
    elif "paralysed man sunday" in t:
        rule = {"paschaOffset": -21, "priority": 40}
    elif "man born blind sunday" in t:
        rule = {"paschaOffset": -14, "priority": 40}
    elif "lazarus saturday" in t:
        rule = {"seasons": ["LazarusSaturday"], "priority": 35}
    elif "palm sunday" in t:
        rule = {"seasons": ["PalmSunday"], "priority": 35}
    elif "maundy thursday" in t:
        rule = {"paschaOffset": -3, "priority": 40}
    elif "bright saturday" in t:
        rule = {"paschaOffset": -1, "priority": 40}
    elif "thomas sunday" in t:
        rule = {"paschaOffset": 7, "priority": 40}
    elif "great lent" in t or "holy forty days" in t:
        rule = {"seasons": ["GreatLent"], "priority": 20}
    elif "ascension" in t:
        rule = {"seasons": ["Ascension"], "priority": 35}
    elif "pentecost" in t:
        rule = {"seasons": ["Pentecost"], "priority": 35}
    elif "resurrection" in t or "holy fifty" in t or "easter" in t:
        rule = {"seasons": ["Resurrection", "Holy50Days"], "priority": 25}
    elif "watos" in t or "vatos" in t or ("wednesday" in t and "saturday" in t):
        rule = {"tune": "Watos", "priority": 15}
    elif "adam" in t or ("sunday" in t and "tuesday" in t):
        rule = {"tune": "Adam", "priority": 15}
    elif "vespers" in t and "matins" not in t:
        rule = {"serviceTypes": ["Vespers"], "priority": 15}
    elif "matins" in t and "vespers" not in t:
        rule = {"serviceTypes": ["Matins"], "priority": 15}

    return json.dumps(rule) if rule else None


def default_liturgical_variables() -> list[LiturgicalVariablePackageDto]:
    return [
        LiturgicalVariablePackageDto(
            key="ChristAction",
            description="Seasonal phrase inserted in 'for Thou {{ChristAction}} and saved us'",
            category="Seasonal",
            options=[
                LiturgicalVariableOptionDto(
                    id="christ-action-nativity",
                    priority=30,
                    liturgical_rule_json=json.dumps({"seasons": ["NativityFeast"], "priority": 30}),
                    value_en="wast born",
                    value_cop="ⲁⲩⲙⲁⲥⲕ",
                    value_ar="وُلدت",
                ),
                LiturgicalVariableOptionDto(
                    id="christ-action-theophany",
                    priority=30,
                    liturgical_rule_json=json.dumps({"seasons": ["Theophany"], "priority": 30}),
                    value_en="wast baptised",
                    value_cop="ⲁⲕϭⲓⲱⲙⲥ",
                    value_ar="اعتمدت",
                ),
                LiturgicalVariableOptionDto(
                    id="christ-action-cross",
                    priority=30,
                    liturgical_rule_json=json.dumps({"seasons": ["FeastOfTheCross", "HolyPascha"], "priority": 30}),
                    value_en="wast crucified",
                    value_cop="ⲁⲩⲁϣⲕ",
                    value_ar="صُلبت",
                ),
                LiturgicalVariableOptionDto(
                    id="christ-action-resurrection",
                    priority=30,
                    liturgical_rule_json=json.dumps({"seasons": ["Resurrection", "Holy50Days"], "priority": 30}),
                    value_en="hast risen",
                    value_cop="ⲁⲕⲧⲱⲛⲕ",
                    value_ar="قمت",
                ),
                LiturgicalVariableOptionDto(
                    id="christ-action-annual",
                    priority=0,
                    liturgical_rule_json=None,
                    value_en="hast come",
                    value_cop="ⲁⲕⲓ̀",
                    value_ar="أتيت",
                ),
            ],
        ),
        LiturgicalVariablePackageDto(
            key="SeasonalBlessing",
            description="Seasonal agricultural blessing (Waters, Seeds & Herbs, or Air of Heaven) by Coptic date",
            category="Agricultural",
            options=[
                LiturgicalVariableOptionDto(
                    id="blessing-seeds",
                    priority=20,
                    liturgical_rule_json=json.dumps({"agriculturalPeriods": ["SeedsAndHerbs"], "priority": 20}),
                    value_en="the seeds, the herbs, and the plants of the field",
                    value_cop="ⲛⲓⲥⲓϯ ⲛⲉⲙ ⲛⲓⲥⲓⲙ ⲛⲉⲙ ⲛⲓⲣⲱⲧ ⲛ̀ⲧⲉ ⲧ̀ⲕⲟⲓ",
                    value_ar="الزروع والعشب ونبات الحقل",
                ),
                LiturgicalVariableOptionDto(
                    id="blessing-air",
                    priority=20,
                    liturgical_rule_json=json.dumps({"agriculturalPeriods": ["AirOfHeaven"], "priority": 20}),
                    value_en="the air of heaven and the fruits of the earth",
                    value_cop="ⲛⲓⲁ̀ⲏⲣ ⲛ̀ⲧⲉ ⲧ̀ⲫⲉ ⲛⲉⲙ ⲛⲓⲕⲁⲣⲡⲟⲥ ⲛ̀ⲧⲉ ⲡ̀ⲕⲁϩⲓ",
                    value_ar="أهوية السماء وثمرات الأرض",
                ),
                LiturgicalVariableOptionDto(
                    id="blessing-waters",
                    priority=20,
                    liturgical_rule_json=json.dumps({"agriculturalPeriods": ["WatersOfRivers"], "priority": 20}),
                    value_en="the waters of the rivers",
                    value_cop="ⲛⲓⲙⲱⲟⲩ ⲛ̀ⲧⲉ ⲛⲓⲓⲁⲣⲱⲟⲩ",
                    value_ar="مياه الأنهار",
                ),
            ],
        ),
    ]


def default_church_profile() -> list[ChurchProfileEntry]:
    return [
        ChurchProfileEntry(
            key="PopeName",
            value_en="Pope Abba Tawadros II",
            value_cop="Ⲡⲁⲡⲁ Ⲁⲃⲃⲁ Ⲑⲉⲟ̀ⲇⲱⲣⲟⲥ",
            value_ar="البابا الأنبا تواضروس الثاني",
        ),
        ChurchProfileEntry(
            key="BishopName",
            value_en="Abba (...)",
            value_cop="Ⲁⲃⲃⲁ (...)",
            value_ar="الأنبا (...)",
        ),
    ]


def parameterize_variables(block: ChunkBlock) -> list[str]:
    """Replace clergy placeholders and seasonal inline variants with {{Variable}} tokens."""
    found: list[str] = []
    en_low = (block.en or "").lower()
    is_pope_ctx = ("pope" in en_low or "patriarch" in en_low) and ("bishop" not in en_low and "metropolitan" not in en_low)

    def _sub(text: str | None, lang: str) -> str | None:
        if not text:
            return text
        orig = text
        if lang == "en":
            text = re.sub(
                r"(?:Pope\s+)?Abba\s*\(\s*[\.…\s]+\s*\)",
                lambda m: "{{PopeName}}" if ("pope" in m.group(0).lower() or is_pope_ctx) else "{{BishopName}}",
                text,
                flags=re.IGNORECASE,
            )
            if re.search(r"\(hast come\)", text, flags=re.IGNORECASE):
                text = re.sub(r"\(hast come\)", "{{ChristAction}}", text, flags=re.IGNORECASE)
                found.append("ChristAction")
        elif lang == "cop":
            text = re.sub(
                r"(?:[ⲡⲠ]ⲁⲡⲁ\s+)?[ⲁⲀ]ⲃⲃⲁ\s*\(\s*[\.…\s]+\s*\)",
                lambda m: "{{PopeName}}" if ("ⲡⲁⲡⲁ" in m.group(0).lower() or is_pope_ctx) else "{{BishopName}}",
                text,
            )
            if "(ⲁⲕⲓ̀)" in text:
                text = text.replace("(ⲁⲕⲓ̀)", "{{ChristAction}}")
                found.append("ChristAction")
        elif lang == "ar":
            text = re.sub(
                r"(?:البابا\s+)?(?:ال)?أنبا\s*\(\s*[\.…\s]+\s*\)",
                lambda m: "{{PopeName}}" if ("البابا" in m.group(0) or is_pope_ctx) else "{{BishopName}}",
                text,
            )
            text = re.sub(
                r"\.?\(\s*[\.…\s]+\s*\)\s*(?:البابا\s+)?(?:ال)?أنبا",
                lambda m: "{{PopeName}}" if ("البابا" in m.group(0) or is_pope_ctx) else "{{BishopName}}",
                text,
            )
            if "(أتيت)" in text or ")أتيت(" in text:
                text = text.replace("(أتيت)", "{{ChristAction}}").replace(")أتيت(", "{{ChristAction}}")
                found.append("ChristAction")

        if text != orig:
            if "{{PopeName}}" in text:
                found.append("PopeName")
            if "{{BishopName}}" in text:
                found.append("BishopName")
        return text

    block.en = _sub(block.en, "en")
    block.cop = _sub(block.cop, "cop")
    block.ar = _sub(block.ar, "ar")
    return list(dict.fromkeys(found))


def detect_referenced_page(text: str | None) -> int | None:
    if not text:
        return None
    m = re.search(r"\b(?:on|see|to|shown on)\s+(?:p\.?|page)\s*(\d{1,3})\b", text, flags=re.IGNORECASE)
    return int(m.group(1)) if m else None


def resolve_cross_reference(
    text: str | None,
    current_section_id: str,
    page_to_section_id: dict[int, str],
) -> tuple[str | None, int | None]:
    """Title-first cross-reference resolver with verified page-number fallback."""
    ref_page = detect_referenced_page(text)
    if ref_page is None or not text:
        return None, None
    low = text.lower()
    title_rules: list[tuple[str, str]] = [
        ("final blessing", "vespers-the-final-blessing"),
        ("psalm 150", "basil-psalm-150"),
        ("prayer for the fraction", "fractions-1-annual-short-fraction-to-the-father"),
        ("o king of peace", "basil-o-king-of-peace"),
        ("commemoration in the liturgy of st. gregory", "gregory-the-commemoration-of-saints"),
        ("commemoration of the saints", "basil-the-commemoration-of-saints"),
        ("three short prayers", "vespers-the-five-short-prayers"),
        ("prayer of preparation", "basil-the-prayer-of-preparation"),
        ("procession of the lamb", "basil-procession-of-the-lamb"),
    ]
    for phrase, target_id in title_rules:
        if phrase in low and target_id != current_section_id:
            return target_id, ref_page
    fallback = page_to_section_id.get(ref_page)
    return (fallback if fallback != current_section_id else None), ref_page


def tag_section_semantics(
    section_id: str,
    section_title_en: str,
    extracted_blocks: list[ExtractedPageBlock],
    page_to_section_id: dict[int, str],
    slot_key: str | None = None,
) -> Stage3SectionSemantics:
    """Tag all extracted blocks of a section with seasonal rules, variables, and cross-references."""
    section_rule = infer_liturgical_rule(section_title_en)
    tagged: list[Stage3TaggedBlock] = []
    last_rubric_rule: str | None = None

    for eb in extracted_blocks:
        ref_sec_id, ref_page = resolve_cross_reference(eb.en, section_id, page_to_section_id)
        btype = "cross_ref" if (ref_sec_id and eb.type == "rubric") else eb.type

        blk = ChunkBlock(
            type=btype,  # type: ignore[arg-type]
            speaker=eb.speaker,
            is_inaudible=eb.is_inaudible,
            en=eb.en,
            cop=eb.cop,
            ar=eb.ar,
            el=eb.el,
            cross_ref_section_id=ref_sec_id,
        )
        detected_vars = parameterize_variables(blk)

        if eb.type == "rubric" and eb.en:
            last_rubric_rule = infer_liturgical_rule(eb.en)

        block_rule = last_rubric_rule if (eb.is_seasonal or (last_rubric_rule and ("tune" in last_rubric_rule or "agriculturalPeriods" in last_rubric_rule))) else None
        tagged.append(
            Stage3TaggedBlock(
                block=blk,
                is_seasonal=eb.is_seasonal or (block_rule is not None) or (section_rule is not None),
                liturgical_rule_json=block_rule,
                detected_variables=detected_vars,
                referenced_page_number=ref_page,
            )
        )

    return Stage3SectionSemantics(
        section_id=section_id,
        section_liturgical_rule_json=section_rule,
        slot_key=slot_key,
        blocks=tagged,
        discovered_variables=default_liturgical_variables(),
    )
