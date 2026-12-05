from __future__ import annotations

import json
from pathlib import Path

from churchreader_importer.models import (
    BookDto,
    ChunkBlock,
    ExtractedPageBlock,
    SectionPackageDto,
)
from churchreader_importer.scripts_text import (
    clean_arabic_text,
    convert_athanasius_to_unicode,
    fix_arabic_line_punct,
    join_spans_rtl,
)
from churchreader_importer.stages.stage3_semantics import (
    default_liturgical_variables,
    infer_liturgical_rule,
    parameterize_variables,
    resolve_cross_reference,
    tag_section_semantics,
)
from churchreader_importer.stages.stage4_chunking import (
    assemble_book_package,
    chunk_section_blocks,
    estimate_chunk_height_px,
    split_oversized_block,
)
from churchreader_importer.stages.stage5_qa import (
    generate_html_proof_viewer,
    run_stage5_qa,
)


def test_stage2_athanasius_to_unicode_and_arabic_repair() -> None:
    # Coptic Athanasius-Plain -> Unicode Coptic (jenkims, nomina sacra, overlines, punctuation)
    cop = convert_athanasius_to_unicode("~P_ V; `nte nijom> Tenouw]t `mmok `w Pxc?> `e/q/u/.")
    assert "Ⲡ̀ϭ̅ⲥ̅" in cop
    assert "Ⲫϯ" in cop
    assert "Ⲡⲭ̅ⲥ̅" in cop
    assert "ⲉ̀̅ⲑ̅ⲩ̅" in cop or "ⲉ̅ⲑ̅ⲩ̅" in cop
    assert all(ch not in cop for ch in ("~", "`", "_", "?", ">", "]"))

    # Arabic CMap ligatures + Tatweel stripping + double Alef + RTL punctuation
    raw_ar = ".ا\x95د االله فى الأ\x9dار وـ°للوا وÉذا"
    cleaned = fix_arabic_line_punct(clean_arabic_text(raw_ar))
    assert cleaned == "المجد الله فى الأنهار وتهللوا وبهذا."
    assert "\u0640" not in cleaned
    assert "االله" not in cleaned

    # Right-edge RTL span sorting keeps punctuation outside split words
    spans = [
        {"bbox": (555.8, 100.0, 567.1, 120.0), "text": "ا\x95"},
        {"bbox": (543.9, 100.0, 548.9, 120.0), "text": "،"},
        {"bbox": (539.4, 100.0, 555.8, 120.0), "text": "د "},
    ]
    joined = clean_arabic_text(join_spans_rtl(spans))
    assert joined.startswith("المجد")


def test_stage3_liturgical_rules_variables_and_cross_refs() -> None:
    # Ordinary "sign of the cross" rubric MUST NOT be tagged as Feast of the Cross!
    assert infer_liturgical_rule("The priest signs them with the sign of the cross") is None
    assert json.loads(infer_liturgical_rule("On the occasion of the Feast of the Cross") or "{}")["seasons"] == ["FeastOfTheCross"]
    assert json.loads(infer_liturgical_rule("From the 10th of Babah to the 10th of Touba: seeds and herbs") or "{}")["agriculturalPeriods"] == ["SeedsAndHerbs"]
    assert json.loads(infer_liturgical_rule("Preparation Sunday (English Short)") or "{}")["paschaOffset"] == -56

    # All 5 ChristAction & 3 SeasonalBlessing options present
    vars_by_key = {v.key: v for v in default_liturgical_variables()}
    assert len(vars_by_key["ChristAction"].options) == 5
    assert len(vars_by_key["SeasonalBlessing"].options) == 3

    # Trilingual variable substitution
    blk = ChunkBlock(
        type="verse",
        speaker="C",
        en="For Thou (hast come) and saved us, preserve Pope Abba (…) and our bishop Abba (…).",
        cop="ϫⲉ (ⲁⲕⲓ̀) ⲁⲕⲥⲱϯ ⲙ̀ⲙⲟⲛ: ⲡⲁⲡⲁ ⲁⲃⲃⲁ (…) ⲛⲉⲙ ⲁⲃⲃⲁ (…).",
        ar="لأنك (أتيت) وخلصتنا، احفظ البابا الأنبا (…) والأنبا (…).",
    )
    found = parameterize_variables(blk)
    assert {"ChristAction", "PopeName", "BishopName"}.issubset(set(found))
    assert "{{ChristAction}}" in (blk.en or "") and "{{ChristAction}}" in (blk.cop or "") and "{{ChristAction}}" in (blk.ar or "")
    assert "{{PopeName}}" in (blk.en or "") and "{{BishopName}}" in (blk.en or "")

    # Title-first cross-ref resolves stale print page numbers accurately
    target, page = resolve_cross_reference(
        "Then the priest says The Final Blessing on page 53.",
        "gregory-the-commemoration-of-saints",
        {53: "vespers-the-doxologies"},
    )
    assert target == "vespers-the-final-blessing"
    assert page == 53


def test_stage4_combines_short_dialogues_and_splits_oversized_prayers() -> None:
    # 4 rapid 1-line exchanges should combine onto ONE 10-inch screen
    short_blocks = [
        ExtractedPageBlock(type="verse", speaker="P", columns=["en", "cop", "ar"], en="Let us pray.", cop="Ϣ̀ⲗⲏⲗ.", ar="صل."),
        ExtractedPageBlock(type="verse", speaker="D", columns=["en", "cop", "ar"], en="Stand up for prayer.", cop="Ⲉⲡⲓ ⲡ̀ⲣⲟⲥⲉⲩⲭⲏ ⲥ̀ⲧⲁⲑⲏⲧⲉ.", ar="للصلاة قفوا."),
        ExtractedPageBlock(type="rubric", columns=["en"], en="The priest signs them with the sign of the cross."),
        ExtractedPageBlock(type="verse", speaker="P", columns=["en", "cop", "ar"], en="Peace be with you all.", cop="Ⲓⲣⲏⲛⲏ ⲡⲁⲥⲓ.", ar="السلام للكل."),
        ExtractedPageBlock(type="verse", speaker="C", columns=["en", "cop", "ar"], en="And with your spirit.", cop="Ⲕⲉ ⲧⲱ ⲡ̀ⲛⲉⲩⲙⲁ ⲧⲓ ⲥⲟⲩ.", ar="ولروحك أيضا."),
    ]
    sem = tag_section_semantics("sec-thanks", "Prayer of Thanksgiving", short_blocks, {})
    chunked = chunk_section_blocks(sem)
    assert len(chunked.chunks) == 1
    assert estimate_chunk_height_px(chunked.chunks[0].blocks, chunked.chunks[0].columns) <= 415.0

    # Oversized single prayer splits proportionally across all 3 languages
    long_block = ChunkBlock(
        type="verse",
        speaker="P",
        en=" ".join(f"Sentence number {i} praising God Almighty with all our heart." for i in range(1, 12)),
        cop=" ".join(f"Ⲙⲁⲣⲉⲛϣⲉⲡϩ̀ⲙⲟⲧ ⲛ̀ⲧⲟⲧϥ ⲙ̀Ⲫϯ ϧⲉⲛ ⲡⲉⲛϩⲏⲧ ⲧⲏⲣϥ {i}." for i in range(1, 12)),
        ar=" ".join(f"فلنشكر صانع الخيرات الرحوم الله أبا ربنا وإلهنا ومخلصنا {i}." for i in range(1, 12)),
    )
    parts = split_oversized_block(long_block, ["en", "cop", "ar"])
    assert len(parts) >= 2
    assert all(p.en and p.cop and p.ar for p in parts)


def test_stage5_qa_validators_and_html_proof_viewer(tmp_path: Path) -> None:
    clean_blocks = [
        ExtractedPageBlock(type="verse", speaker="P", columns=["en", "cop", "ar"], en="Peace be with you all.", cop="Ⲓⲣⲏⲛⲏ ⲡⲁⲥⲓ.", ar="السلام للكل."),
    ]
    sem = tag_section_semantics("sec-clean", "Prayer of Thanksgiving", clean_blocks, {})
    chunked = chunk_section_blocks(sem)
    pkg = assemble_book_package(
        BookDto(id="test-book", title_en="Test Euchologion"),
        [SectionPackageDto(id="sec-clean", title_en="Prayer of Thanksgiving", canonical_order=10, chunks=chunked.chunks)],
    )
    report = run_stage5_qa(pkg)
    assert report.total_chunks == 1
    assert report.flagged_chunks == 0

    # Generate HTML Proof Viewer and verify output
    viewer = generate_html_proof_viewer(pkg, report, tmp_path / "proof.html")
    html_text = viewer.read_text(encoding="utf-8")
    assert "Test Euchologion" in html_text
    assert "Show Flagged Only" in html_text

    # Inject a Coptic ASCII leak and Arabic kashida -> QA MUST flag both!
    pkg.sections[0].chunks[0].blocks[0].cop = "~P_ V;"
    pkg.sections[0].chunks[0].blocks[0].ar = "اﻟﺴـــﻼم"
    bad_report = run_stage5_qa(pkg)
    assert bad_report.flagged_chunks == 1
    codes = {i.code for i in bad_report.reviews[0].issues}
    assert "COPTIC_ASCII_LEAK" in codes
    assert "ARABIC_KASHIDA" in codes
