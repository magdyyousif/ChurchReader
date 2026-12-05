from __future__ import annotations

from typing import Literal
from pydantic import BaseModel, ConfigDict, Field


def _to_camel(value: str) -> str:
    parts = value.split("_")
    return parts[0] + "".join(p.capitalize() for p in parts[1:])


class CamelModel(BaseModel):
    model_config = ConfigDict(
        alias_generator=_to_camel,
        populate_by_name=True,
    )


# ---------- Canonical Book Package v1 (matches ChurchReader.Server BookPackageDto) ----------

class ChunkBlock(CamelModel):
    type: Literal["heading", "subheading", "rubric", "verse", "refrain", "cross_ref"] = "verse"
    speaker: str | None = None
    is_inaudible: bool = False
    en: str | None = None
    cop: str | None = None
    ar: str | None = None
    el: str | None = None
    cross_ref_section_id: str | None = None


class ChunkPackageDto(CamelModel):
    id: str
    canonical_order: int
    label: str | None = None
    speaker_role: str = "None"
    is_inaudible: bool = False
    is_seasonal: bool = False
    liturgical_rule_json: str | None = None
    cross_ref_section_id: str | None = None
    columns: list[str] = Field(default_factory=lambda: ["en", "cop", "ar"])
    blocks: list[ChunkBlock] = Field(default_factory=list)


class SectionPackageDto(CamelModel):
    id: str
    parent_section_id: str | None = None
    title_en: str
    title_ar: str | None = None
    title_cop: str | None = None
    canonical_order: int
    slot_key: str | None = None
    liturgical_rule_json: str | None = None
    is_pinned_quick_jump: bool = False
    source_page_range: str | None = None
    chunks: list[ChunkPackageDto] = Field(default_factory=list)


class BookDto(CamelModel):
    id: str
    title_en: str
    title_ar: str | None = None
    title_cop: str | None = None
    book_type: Literal["Liturgical", "DailyReadings"] = "Liturgical"
    canonical_order: int = 10
    default_columns: list[str] = Field(default_factory=lambda: ["en", "cop", "ar"])


class LiturgicalVariableOptionDto(CamelModel):
    id: str
    priority: int = 0
    liturgical_rule_json: str | None = None
    value_en: str | None = None
    value_cop: str | None = None
    value_ar: str | None = None


class LiturgicalVariablePackageDto(CamelModel):
    key: str
    description: str | None = None
    category: str = "Seasonal"
    options: list[LiturgicalVariableOptionDto] = Field(default_factory=list)


class ChurchProfileEntry(CamelModel):
    key: str
    value_en: str | None = None
    value_cop: str | None = None
    value_ar: str | None = None


class BookPackageDto(CamelModel):
    schema_version: str = "1.0"
    book: BookDto
    sections: list[SectionPackageDto] = Field(default_factory=list)
    liturgical_variables: list[LiturgicalVariablePackageDto] | None = None
    church_profile: list[ChurchProfileEntry] | None = None


# ---------- Multi-Stage Pipeline Intermediate Schemas ----------

class TocSectionEntry(CamelModel):
    id: str
    parent_id: str | None = None
    title_en: str
    title_ar: str | None = None
    title_cop: str | None = None
    canonical_order: int
    slot_key: str | None = None
    source_pdf_index: int = 0
    start_page: int
    end_page: int
    is_pinned_quick_jump: bool = False


class Stage1BookStructure(CamelModel):
    book: BookDto
    sections: list[TocSectionEntry]


class ExtractedPageBlock(CamelModel):
    type: Literal["heading", "subheading", "rubric", "verse", "refrain", "cross_ref"] = "verse"
    speaker: str | None = None
    is_inaudible: bool = False
    is_seasonal: bool = False
    columns: list[str] = Field(default_factory=lambda: ["en", "cop", "ar"])
    en: str | None = None
    cop: str | None = None
    ar: str | None = None
    el: str | None = None
    margin_bar: Literal["none", "grey", "teal"] = "none"


class Stage2PageExtraction(CamelModel):
    pdf_index: int
    page_number: int
    detected_columns: list[str] = Field(default_factory=lambda: ["en", "cop", "ar"])
    running_header: str | None = None
    blocks: list[ExtractedPageBlock] = Field(default_factory=list)


class Stage3TaggedBlock(CamelModel):
    block: ChunkBlock
    is_seasonal: bool = False
    liturgical_rule_json: str | None = None
    detected_variables: list[str] = Field(default_factory=list)
    referenced_page_number: int | None = None


class Stage3SectionSemantics(CamelModel):
    section_id: str
    section_liturgical_rule_json: str | None = None
    slot_key: str | None = None
    blocks: list[Stage3TaggedBlock] = Field(default_factory=list)
    discovered_variables: list[LiturgicalVariablePackageDto] = Field(default_factory=list)


class Stage4ChunkedSection(CamelModel):
    section_id: str
    chunks: list[ChunkPackageDto] = Field(default_factory=list)


class QaIssue(CamelModel):
    chunk_id: str
    severity: Literal["error", "warning", "info"] = "warning"
    code: str
    message: str


class ChunkQaReview(CamelModel):
    chunk_id: str
    confidence: float = Field(ge=0.0, le=1.0)
    flagged: bool = False
    issues: list[QaIssue] = Field(default_factory=list)


class Stage5QaReport(CamelModel):
    book_id: str
    total_chunks: int
    flagged_chunks: int
    reviews: list[ChunkQaReview] = Field(default_factory=list)
