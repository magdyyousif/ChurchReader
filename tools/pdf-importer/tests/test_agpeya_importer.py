from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from import_agpeya import (
    decode_cs_coptic,
    estimate_block_px,
    extract_arabic_line_from_rawdict,
    pack_blocks_into_chunks,
)


def test_decode_cs_coptic_restores_unicode_and_jenkim():
    raw = "Marensep`hmot `ntotf `mpireferpe;nanef ouoh `nnayt@ Vnou] Viwt `mPen[oic"
    decoded = decode_cs_coptic(raw)
    assert decoded.startswith("Ⲙⲁⲣⲉⲛϣⲉⲡϩ̀ⲙⲟⲧ ⲛ̀ⲧⲟⲧϥ")
    assert "Ⲫⲛⲟⲩϯ Ⲫⲓⲱⲧ ⲙ̀Ⲡⲉⲛϭⲟⲓⲥ" in decoded
    assert "`" not in decoded
    assert "@" not in decoded

    assert "Ⲯⲁⲗⲙⲟⲥ" in decode_cs_coptic('"almoc')
    assert "Ⲑⲉⲟⲥ" in decode_cs_coptic(":eoc")
    assert "Ⲭⲉⲣⲉ" in decode_cs_coptic("<ere")
    assert "Ϯⲛⲟⲩ" in decode_cs_coptic("}nou")
    assert "ⲋ" in decode_cs_coptic("]ajp ^")


def test_extract_arabic_line_restores_lam_alef_and_allah_ligatures():
    # Simulated rawdict for "صالة" (zero-width Alef before Lam) -> "صلاة"
    line_salah = {
        "spans": [
            {
                "chars": [
                    {"c": "ص", "bbox": (321.8, 0, 332.6, 14)},
                    {"c": "ا", "bbox": (321.8, 0, 321.8, 14)},
                    {"c": "ل", "bbox": (314.2, 0, 321.8, 14)},
                    {"c": "ة", "bbox": (309.4, 0, 314.2, 14)},
                ]
            }
        ]
    }
    assert extract_arabic_line_from_rawdict(line_salah) == "صلاة"

    # Simulated rawdict for "الله" (positive-width Alef + trailing zero-width ل ل ه)
    line_allah = {
        "spans": [
            {
                "chars": [
                    {"c": "ا", "bbox": (530.0, 0, 541.1, 14)},
                    {"c": "ل", "bbox": (541.1, 0, 541.1, 14)},
                    {"c": "ل", "bbox": (541.1, 0, 541.1, 14)},
                    {"c": "ه", "bbox": (541.1, 0, 541.1, 14)},
                ]
            }
        ]
    }
    assert extract_arabic_line_from_rawdict(line_allah) == "الله"


def test_agpeya_chunks_are_non_seasonal_and_fit_10_inch_screen():
    long_block = {
        "type": "verse",
        "speaker": "C",
        "isInaudible": False,
        "en": " ".join(["Blessed is the man who walks in the law of the Lord."] * 10),
        "cop": " ".join(["Ⲟⲩⲙⲁⲕⲁⲣⲓⲟⲥ ⲡⲉ ⲡⲓⲣⲱⲙⲓ ⲉ̀ⲧⲉ ⲙ̀ⲡⲉϥϣⲉ ϧⲉⲛ ⲡ̀ⲥⲟϭⲛⲓ."] * 10),
        "ar": " ".join(["طوبى للرجل الذي لم يسلك في مشورة المنافقين."] * 10),
    }
    chunks = pack_blocks_into_chunks("agpeya-psalm-1", [long_block])
    assert len(chunks) >= 2
    for ch in chunks:
        assert ch["is_seasonal"] == 0
        assert ch["liturgical_rule_json"] is None
        import json
        blocks = json.loads(ch["blocks_json"])
        cols = json.loads(ch["columns_json"])
        assert sum(estimate_block_px(b, len(cols)) for b in blocks) <= 440.0
