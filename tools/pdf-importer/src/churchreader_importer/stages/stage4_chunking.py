"""CR-23 — Stage 4: 10-Inch Tablet No-Scroll Chunking & Short-Dialogue Combining."""
from __future__ import annotations

import math
import re

from churchreader_importer.models import (
    BookDto,
    BookPackageDto,
    ChunkBlock,
    ChunkPackageDto,
    SectionPackageDto,
    Stage3SectionSemantics,
    Stage3TaggedBlock,
    Stage4ChunkedSection,
)
from churchreader_importer.stages.stage3_semantics import (
    default_church_profile,
    default_liturgical_variables,
    infer_liturgical_rule,
)

# Calibrated to ChurchReader 10-inch landscape tablet viewport at default 1.0x font scale
TABLET_10IN_MAX_CHUNK_PX = 415.0
TABLET_10IN_SPLIT_BLOCK_PX = 340.0
TABLET_10IN_TARGET_PART_PX = 285.0


def estimate_block_height_px(block: ChunkBlock, active_cols: list[str] | None = None) -> float:
    cols = active_cols or [c for c, v in (("en", block.en), ("cop", block.cop), ("ar", block.ar)) if v] or ["en"]
    n_cols = max(1, len(cols))

    if block.type in ("rubric", "cross_ref"):
        txt = block.en or block.ar or block.cop or ""
        return max(1, math.ceil(len(txt) / 82.0)) * 28.0 + (20.0 if block.is_inaudible else 0.0)

    if block.type in ("heading", "subheading"):
        txt = block.en or block.ar or block.cop or ""
        return max(1, math.ceil(len(txt) / 56.0)) * 38.0

    if n_cols >= 3:
        cpl_en, cpl_cop, cpl_ar = 30.0, 26.0, 25.0
    elif n_cols == 2:
        cpl_en, cpl_cop, cpl_ar = 46.0, 40.0, 38.0
    else:
        cpl_en, cpl_cop, cpl_ar = 66.0, 56.0, 54.0

    heights: list[float] = []
    if block.en:
        heights.append(max(1, math.ceil(len(block.en) / cpl_en)) * 33.5)
    if block.cop:
        heights.append(max(1, math.ceil(len(block.cop) / cpl_cop)) * 35.5)
    if block.ar:
        heights.append(max(1, math.ceil(len(block.ar) / cpl_ar)) * 48.5)

    text_h = max(heights) if heights else 34.0
    overhead = (30.0 if block.speaker else 0.0) + (28.0 if block.is_inaudible else 0.0)
    return text_h + overhead


def estimate_chunk_height_px(
    blocks: list[ChunkBlock],
    active_cols: list[str],
    include_rubrics: bool = False,
) -> float:
    relevant = blocks if include_rubrics else [b for b in blocks if b.type not in ("rubric", "cross_ref")]
    if not relevant:
        return 0.0
    return sum(estimate_block_height_px(b, active_cols) for b in relevant) + max(0, len(relevant) - 1) * 22.0


def _split_text_into_k_parts(text: str, k: int) -> list[str]:
    text = text.strip()
    if k <= 1 or len(text) < 40:
        return [text]

    strong_breaks = [m.end() for m in re.finditer(r"[\.!\?؟]\s+", text)]
    medium_breaks = [m.end() for m in re.finditer(r"[:;،,]\s+", text)]
    word_breaks = [m.end() for m in re.finditer(r"\s+", text)]

    parts: list[str] = []
    start = 0
    total_len = len(text)

    for i in range(1, k):
        target = int(round((i / k) * total_len))
        lo = max(start + 15, int(target - total_len * 0.22 / k * 2.2))
        hi = min(total_len - 15, int(target + total_len * 0.22 / k * 2.2))
        if lo >= hi:
            lo = max(start + 10, target - 40)
            hi = min(total_len - 10, target + 40)

        cut: int | None = None
        for pool in (strong_breaks, medium_breaks, word_breaks):
            cands = [p for p in pool if lo <= p <= hi]
            if cands:
                cut = min(cands, key=lambda p: abs(p - target))
                break

        if cut is None or cut <= start:
            after = [p for p in word_breaks if start + 10 <= p <= total_len - 10]
            if after:
                cut = min(after, key=lambda p: abs(p - target))
            else:
                break

        parts.append(text[start:cut].strip())
        start = cut

    tail = text[start:].strip()
    if tail:
        parts.append(tail)
    return parts if parts else [text]


def split_oversized_block(block: ChunkBlock, active_cols: list[str]) -> list[ChunkBlock]:
    """Split a single verse block exceeding the 10-inch no-scroll budget across all active columns."""
    if block.type != "verse":
        return [block]
    est = estimate_block_height_px(block, active_cols)
    if est <= TABLET_10IN_SPLIT_BLOCK_PX:
        return [block]

    k = max(2, math.ceil(est / TABLET_10IN_TARGET_PART_PX))
    en_parts = _split_text_into_k_parts(block.en, k) if block.en else None
    cop_parts = _split_text_into_k_parts(block.cop, k) if block.cop else None
    ar_parts = _split_text_into_k_parts(block.ar, k) if block.ar else None

    actual_k = max(len(en_parts or []), len(cop_parts or []), len(ar_parts or []), 1)

    def _pad(lst: list[str] | None) -> list[str | None]:
        if lst is None:
            return [None] * actual_k
        return list(lst) + [None] * (actual_k - len(lst))

    en_p, cop_p, ar_p = _pad(en_parts), _pad(cop_parts), _pad(ar_parts)
    result: list[ChunkBlock] = []
    for idx in range(actual_k):
        if not (en_p[idx] or cop_p[idx] or ar_p[idx]):
            continue
        result.append(
            ChunkBlock(
                type="verse",
                speaker=block.speaker if idx == 0 else None,
                is_inaudible=block.is_inaudible,
                en=en_p[idx],
                cop=cop_p[idx],
                ar=ar_p[idx],
                cross_ref_section_id=block.cross_ref_section_id if idx == 0 else None,
            )
        )
    return result or [block]


def chunk_section_blocks(semantics: Stage3SectionSemantics) -> Stage4ChunkedSection:
    """Group tagged blocks into 10-inch tablet no-scroll chunks with short multi-speaker dialogue combining."""
    chunks: list[ChunkPackageDto] = []
    current_blocks: list[ChunkBlock] = []
    current_speaker = "None"
    current_inaudible = False
    current_seasonal = False
    current_cols: list[str] = []
    current_rule: str | None = None
    current_cross_ref: str | None = None

    def _block_cols(b: ChunkBlock) -> list[str]:
        return [c for c, v in (("en", b.en), ("cop", b.cop), ("ar", b.ar)) if v] or ["en"]

    def flush() -> None:
        nonlocal current_blocks, current_speaker, current_inaudible, current_seasonal
        nonlocal current_cols, current_rule, current_cross_ref
        if not current_blocks:
            return
        idx = len(chunks) + 1
        verse_only = [bl for bl in current_blocks if bl.type in ("verse", "refrain")]
        first_txt = next((bl.en for bl in current_blocks if bl.type in ("heading", "subheading") and bl.en), "")
        if not first_txt and verse_only:
            first_txt = verse_only[0].en or verse_only[0].ar or verse_only[0].cop or ""
        if not first_txt and current_blocks[0].en:
            first_txt = current_blocks[0].en

        if len(verse_only) >= 2 and first_txt:
            unique_spk = list(dict.fromkeys(b.speaker for b in verse_only if b.speaker))
            base = first_txt[:42].rstrip(" ,;:") + ("…" if len(first_txt) > 42 else "")
            label = f"{base} ({'/'.join(unique_spk)} · {len(verse_only)} lines)" if len(unique_spk) > 1 else f"{base} ({len(verse_only)} verses)"
        else:
            label = (first_txt[:56].rstrip(" ,;:") + ("…" if len(first_txt) > 56 else "")) if first_txt else f"{semantics.section_id} #{idx}"

        col_src = verse_only if verse_only else current_blocks
        col_set = {c for bl in col_src for c in _block_cols(bl)}
        cols = [c for c in ("en", "cop", "ar") if c in col_set] or ["en"]

        chunks.append(
            ChunkPackageDto(
                id=f"{semantics.section_id}-{idx:03d}",
                canonical_order=idx * 10,
                label=label,
                speaker_role=current_speaker,
                is_inaudible=current_inaudible,
                is_seasonal=current_seasonal or (semantics.section_liturgical_rule_json is not None),
                liturgical_rule_json=current_rule,
                cross_ref_section_id=current_cross_ref,
                columns=cols,
                blocks=current_blocks,
            )
        )
        current_blocks = []
        current_speaker = "None"
        current_inaudible = False
        current_seasonal = False
        current_cols = []
        current_rule = None
        current_cross_ref = None

    for tb in semantics.blocks:
        row_cols = _block_cols(tb.block)
        sub_blocks = split_oversized_block(tb.block, row_cols)

        for sub_idx, sb in enumerate(sub_blocks):
            verse_so_far = [b for b in current_blocks if b.type == "verse"]
            has_verse = len(verse_so_far) > 0
            verse_count = len(verse_so_far)
            eff_cols = current_cols or row_cols
            sb_h = estimate_block_height_px(sb, eff_cols)
            projected_h = estimate_chunk_height_px(current_blocks + [sb], eff_cols, include_rubrics=False)
            prev_v = verse_so_far[-1] if verse_so_far else None
            prev_h = estimate_block_height_px(prev_v, eff_cols) if prev_v else 0.0

            is_short_dialogue = sb.type == "verse" and sb_h <= 145.0 and prev_h <= 145.0 and projected_h <= TABLET_10IN_MAX_CHUNK_PX and verse_count < 4
            is_short_followup = sb.type == "verse" and sb_h <= 105.0 and projected_h <= TABLET_10IN_MAX_CHUNK_PX - 30.0 and verse_count < 4
            is_rule_rubric = sb.type == "cross_ref" or (sb.type == "rubric" and infer_liturgical_rule(sb.en) is not None)
            is_inline_rubric = (
                sb.type == "rubric"
                and not is_rule_rubric
                and has_verse
                and prev_h <= 145.0
                and verse_count < 4
                and estimate_chunk_height_px(current_blocks, eff_cols, include_rubrics=False) <= 290.0
            )

            should_split = False
            if current_blocks:
                if sub_idx > 0 or sb.type == "heading":
                    should_split = True
                elif has_verse and (is_rule_rubric or (sb.type == "rubric" and not is_inline_rubric)):
                    should_split = True
                elif has_verse and sb.is_inaudible != current_inaudible:
                    should_split = True
                elif has_verse and tb.is_seasonal != current_seasonal:
                    should_split = True
                elif has_verse and sb.type == "verse" and current_cols and row_cols != current_cols:
                    should_split = True
                elif has_verse and sb.type == "verse":
                    speaker_changed = bool(sb.speaker and prev_v and prev_v.speaker and sb.speaker != prev_v.speaker)
                    if projected_h > TABLET_10IN_MAX_CHUNK_PX:
                        should_split = True
                    elif speaker_changed and not (is_short_dialogue or is_short_followup):
                        should_split = True
                    elif not speaker_changed and verse_count >= 3:
                        should_split = True
                    elif verse_count >= 4:
                        should_split = True

            if should_split:
                flush()

            if not current_blocks:
                current_inaudible = sb.is_inaudible
                current_seasonal = tb.is_seasonal
                current_rule = tb.liturgical_rule_json
            if sb.type == "verse":
                if sb.speaker and current_speaker == "None":
                    current_speaker = sb.speaker
                if not current_cols:
                    current_cols = row_cols
            if sb.cross_ref_section_id and not current_cross_ref:
                current_cross_ref = sb.cross_ref_section_id

            current_blocks.append(sb)

    flush()
    return Stage4ChunkedSection(section_id=semantics.section_id, chunks=chunks)


def assemble_book_package(
    book: BookDto,
    sections: list[SectionPackageDto],
) -> BookPackageDto:
    """Assemble final canonical Book Package v1 with default liturgical variables & church profile."""
    return BookPackageDto(
        schema_version="1.0",
        book=book,
        sections=sections,
        liturgical_variables=default_liturgical_variables(),
        church_profile=default_church_profile(),
    )
