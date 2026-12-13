from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from import_kiahk_psalmody import (
    decode_kiahk_arabic,
    decode_kiahk_coptic_char,
    decode_kiahk_coptic_line,
    detect_kiahk_section_rule,
)


def test_kiahk_coptic_width_ratio_disambiguation():
    # Shai (0.720) vs Sima (0.460)
    assert decode_kiahk_coptic_char("s", 0.72) == "ϣ"
    assert decode_kiahk_coptic_char("s", 0.46) == "ⲥ"
    # Cheema uppercase (0.900) vs Khai lowercase (0.560)
    assert decode_kiahk_coptic_char("q", 0.90) == "Ϭ"
    assert decode_kiahk_coptic_char("q", 0.56) == "ϧ"
    # Eksi (0.550) vs Hori (0.580)
    assert decode_kiahk_coptic_char("x", 0.55) == "ⲝ"
    assert decode_kiahk_coptic_char("x", 0.58) == "ϩ"
    # Comma (0.278) vs Kei (0.720)
    assert decode_kiahk_coptic_char(",", 0.278) == ","
    assert decode_kiahk_coptic_char(",", 0.72) == "ⲭ"

    # Full line with jenkim (8) and Shai vs Sima
    line = {
        "spans": [
            {
                "font": "CSAvvaShenouda",
                "size": 12.0,
                "chars": [
                    {"c": "A", "bbox": (0, 0, 10, 12)},
                    {"c": "f", "bbox": (10, 0, 16, 12)},
                    {"c": "s", "bbox": (16, 0, 24.64, 12)},  # 8.64/12 = 0.72 -> ϣ
                    {"c": "a", "bbox": (25, 0, 31, 12)},
                    {"c": "i", "bbox": (31, 0, 34, 12)},
                    {"c": " ", "bbox": (34, 0, 37, 12)},
                    {"c": "8", "bbox": (37, 0, 37, 12)},
                    {"c": "s", "bbox": (37, 0, 42.52, 12)},  # 5.52/12 = 0.46 -> ⲥ
                ],
            }
        ]
    }
    assert decode_kiahk_coptic_line(line) == "Ⲁϥϣⲁⲓ ⲥ̀"


def test_kiahk_arabic_restores_kaf_while_preserving_alef_madda():
    # Raw U+0622 is Kaf (آﻞ -> كل), Presentation Form U+FE81 is real Alef-Madda (ﺁﻣﻴﻦ -> آمين)
    raw = "اﻵن و آﻞ ﺁوان و إﻟﻰ دهﺮ اﻟﺪاهﺮﻳﻦ ﺁﻣﻴﻦ"
    decoded = decode_kiahk_arabic(raw)
    assert "كل" in decoded
    assert "آمين" in decoded
    assert "آوان" in decoded
    assert "الآن" in decoded


def test_kiahk_section_day_of_week_and_tune_rules():
    assert detect_kiahk_section_rule("Monday’s Theotokia") == {"daysOfWeek": ["Monday"], "priority": 30}
    assert detect_kiahk_section_rule("Tuesday’s Lobsh") == {"daysOfWeek": ["Tuesday"], "priority": 30}
    assert detect_kiahk_section_rule("Wednesday’s Psali") == {"daysOfWeek": ["Wednesday"], "priority": 30}
    assert detect_kiahk_section_rule("Thursday’s Theotokia") == {"daysOfWeek": ["Thursday"], "priority": 30}
    assert detect_kiahk_section_rule("Friday’s Theotokia") == {"daysOfWeek": ["Friday"], "priority": 30}
    assert detect_kiahk_section_rule("Saturday’s Theotokia") == {"daysOfWeek": ["Saturday"], "priority": 30}
    assert detect_kiahk_section_rule("Sunday’s Theotokia") == {"daysOfWeek": ["Sunday"], "priority": 30}
    assert detect_kiahk_section_rule("Interpretation - Part 3") == {"daysOfWeek": ["Sunday"], "priority": 30}
    assert detect_kiahk_section_rule("Praise on Aikoty") == {"daysOfWeek": ["Sunday"], "priority": 30}
    assert detect_kiahk_section_rule("Conclusion of the ADAM Theotokia") == {"tune": "Adam", "priority": 20}
    assert detect_kiahk_section_rule("Conclusion of the Watos Theotokia") == {"tune": "Watos", "priority": 20}
    assert detect_kiahk_section_rule("The First Canticle") is None
    assert detect_kiahk_section_rule("The Orthodox Creed") is None
