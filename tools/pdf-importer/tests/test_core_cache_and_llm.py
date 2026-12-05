from __future__ import annotations

import json
from pathlib import Path

import pytest

from churchreader_importer.cache import StageCache, compute_fingerprint, parse_page_range
from churchreader_importer.llm import AntigravityLocalAdapter, AntigravityPendingError, MockLlmAdapter
from churchreader_importer.models import (
    BookDto,
    BookPackageDto,
    ChunkBlock,
    ChunkPackageDto,
    SectionPackageDto,
    Stage2PageExtraction,
)


def test_parse_page_range_handles_ranges_singles_and_bounds() -> None:
    assert parse_page_range("1-3, 10, 5-6", max_page=20) == [1, 2, 3, 5, 6, 10]
    assert parse_page_range(None, max_page=4) == [1, 2, 3, 4]
    assert parse_page_range("1-100", max_page=3) == [1, 2, 3]
    with pytest.raises(ValueError):
        parse_page_range("10-5", max_page=20)


def test_book_package_serializes_to_server_camel_case_schema() -> None:
    pkg = BookPackageDto(
        book=BookDto(id="euch", title_en="The Holy Euchologion", title_ar="الخولاجي المقدس", canonical_order=10),
        sections=[
            SectionPackageDto(
                id="sec-1",
                title_en="Prayer of Thanksgiving",
                canonical_order=10,
                is_pinned_quick_jump=True,
                chunks=[
                    ChunkPackageDto(
                        id="c-1",
                        canonical_order=10,
                        speaker_role="P",
                        is_inaudible=False,
                        columns=["en", "cop", "ar"],
                        blocks=[ChunkBlock(type="verse", speaker="P", en="Let us give thanks", cop="Ⲙⲁⲣⲉⲛϣⲉⲡϩⲙⲟⲧ", ar="فلنشكر")],
                    )
                ],
            )
        ],
    )

    dumped = json.loads(pkg.model_dump_json(by_alias=True))
    assert dumped["schemaVersion"] == "1.0"
    assert dumped["book"]["titleEn"] == "The Holy Euchologion"
    assert dumped["sections"][0]["isPinnedQuickJump"] is True
    assert dumped["sections"][0]["chunks"][0]["speakerRole"] == "P"

    # Round-trip back into Pydantic
    reloaded = BookPackageDto.model_validate(dumped)
    assert reloaded == pkg


def test_stage_cache_avoids_redundant_llm_calls(tmp_path: Path) -> None:
    cache = StageCache(tmp_path, "euchologion")
    adapter = MockLlmAdapter(
        lambda _stage, _key, _schema: Stage2PageExtraction(pdf_index=0, page_number=1, detected_columns=["en", "cop", "ar"])
    )

    fp = compute_fingerprint("page-1-image-bytes", "prompt-v1")
    cached = cache.get("stage2", "p001", fp, Stage2PageExtraction)
    assert cached is None

    first = adapter.complete_structured(
        stage="stage2",
        item_key="p001",
        system_prompt="sys",
        user_prompt="usr",
        schema=Stage2PageExtraction,
    )
    cache.put("stage2", "p001", fp, first)
    assert adapter.stats.calls == 1

    # Second run hits cache -> 0 additional LLM calls
    hit = cache.get("stage2", "p001", fp, Stage2PageExtraction)
    assert hit is not None
    assert hit.page_number == 1
    assert adapter.stats.calls == 1

    # Changing fingerprint invalidates cache automatically
    assert cache.get("stage2", "p001", compute_fingerprint("page-1-v2"), Stage2PageExtraction) is None


def test_antigravity_local_adapter_emits_bundle_and_ingests_response(tmp_path: Path) -> None:
    adapter = AntigravityLocalAdapter(tmp_path / "queue")
    fake_img = tmp_path / "page_001.png"
    fake_img.write_bytes(b"PNG")

    with pytest.raises(AntigravityPendingError) as exc_info:
        adapter.complete_structured(
            stage="stage2",
            item_key="page_001",
            system_prompt="Extract prayer text",
            user_prompt="Read page 1",
            schema=Stage2PageExtraction,
            image_paths=[fake_img],
        )

    req_path = exc_info.value.request_path
    resp_path = exc_info.value.response_path
    assert req_path.exists()
    bundle = json.loads(req_path.read_text(encoding="utf-8"))
    assert bundle["stage"] == "stage2"
    assert str(fake_img.resolve()) in bundle["imagePaths"]

    # Simulate Antigravity writing verified response JSON
    resp_payload = Stage2PageExtraction(pdf_index=0, page_number=1, detected_columns=["en", "ar"])
    resp_path.write_text(resp_payload.model_dump_json(by_alias=True), encoding="utf-8")

    loaded = adapter.complete_structured(
        stage="stage2",
        item_key="page_001",
        system_prompt="Extract prayer text",
        user_prompt="Read page 1",
        schema=Stage2PageExtraction,
        image_paths=[fake_img],
    )
    assert loaded.detected_columns == ["en", "ar"]
