"""Unicode script restoration & cleanup for Coptic (Athanasius-Plain), Arabic, and English."""
from __future__ import annotations

import re
import unicodedata
from typing import Any

# Legacy Athanasius-Plain (CS-compatible) -> Unicode Coptic (U+2C80..U+2CFF / U+03E2..U+03EF)
ATHANASIUS_MAP: dict[str, str] = {
    "A": "\u2C80", "B": "\u2C82", "G": "\u2C84", "D": "\u2C86", "E": "\u2C88",
    "Z": "\u2C8C", "H": "\u2C8E", "Q": "\u2C90", "I": "\u2C92", "K": "\u2C94",
    "L": "\u2C96", "M": "\u2C98", "N": "\u2C9A", "O": "\u2C9E", "P": "\u2CA0",
    "R": "\u2CA2", "C": "\u2CA4", "T": "\u2CA6", "U": "\u2CA8", "V": "\u2CAA",
    "X": "\u2CAC", "Y": "\u2CAE", "W": "\u2CB0",
    "}": "\u03E2", "F": "\u03E4", '"': "\u03E6", "|": "\u03E8", "J": "\u03EA",
    "S": "\u03EC", ":": "\u03EE",
    "a": "\u2C81", "b": "\u2C83", "g": "\u2C85", "d": "\u2C87", "e": "\u2C89",
    "z": "\u2C8D", "h": "\u2C8F", "q": "\u2C91", "i": "\u2C93", "k": "\u2C95",
    "l": "\u2C97", "m": "\u2C99", "n": "\u2C9B", "[": "\u2C9D", "o": "\u2C9F",
    "p": "\u2CA1", "r": "\u2CA3", "c": "\u2CA5", "t": "\u2CA7", "u": "\u2CA9",
    "v": "\u2CAB", "x": "\u2CAD", "y": "\u2CAF", "w": "\u2CB1",
    "]": "\u03E3", "f": "\u03E5", "'": "\u03E7", "\\": "\u03E9", "j": "\u03EB",
    "s": "\u03ED", ";": "\u03EF",
    ">": ":", "#": " / ",
}

COPTIC_STRIP_CHARS = set("\u2018\u2019\u201a\u201c\u201d\u00bb")
COMBINING_JENKIM = "\u0300"
COMBINING_OVERLINE = "\u0305"

ARABIC_CMAP_FIXES = (
    ("\x95", "لمج"),
    ("\x9d", "نه"),
    ("\u00c9", "به"),
    ("\u00b0", "ته"),
)

ARABIC_SINGLE_WORD_DOTS = {
    "الم.طانية": "المطانية",
    "المل.ك": "الملك",
    "إ.رحمنا": "إرحمنا",
    "ال.رب": "الرب",
    "صن.عوها": "صنعوها",
    "صن.عونها": "صنعوها",
    "الم.سيح": "المسيح",
    "ال.قدوس": "القدوس",
    "ال.سماوات": "السماوات",
    "ال.سموات": "السموات",
    "ا.لرب": "الرب",
}


def convert_athanasius_to_unicode(raw: str) -> str:
    """Convert Athanasius-Plain legacy ASCII Coptic text to true Unicode Coptic."""
    out: list[str] = []
    pending_jenkim = False
    i = 0
    n = len(raw)

    while i < n:
        ch = raw[i]
        if ch in COPTIC_STRIP_CHARS:
            i += 1
            continue
        if ch in ("`", "~"):
            pending_jenkim = True
            i += 1
            continue
        if ch == "_":
            if pending_jenkim and out:
                out[-1] = out[-1] + COMBINING_JENKIM
                pending_jenkim = False
            out.append("\u03ED" + COMBINING_OVERLINE)
            out.append("\u2CA5" + COMBINING_OVERLINE)
            i += 1
            continue
        if ch == "/":
            if out and not out[-1].endswith(COMBINING_OVERLINE):
                out[-1] = out[-1] + COMBINING_OVERLINE
            i += 1
            continue
        if ch == "?":
            if len(out) >= 2 and not out[-2].endswith(COMBINING_OVERLINE) and out[-2].strip() and out[-1].strip():
                prev2 = out[-2][0]
                prev1 = out[-1][0]
                if "\u2C80" <= prev1 <= "\u2CFF" or "\u03E2" <= prev1 <= "\u03EF":
                    out[-1] = out[-1] + COMBINING_OVERLINE
                    if "\u2C80" <= prev2 <= "\u2CFF" or "\u03E2" <= prev2 <= "\u03EF":
                        out[-2] = out[-2] + COMBINING_OVERLINE
            elif out and out[-1].strip():
                out[-1] = out[-1] + COMBINING_OVERLINE
            i += 1
            continue

        mapped = ATHANASIUS_MAP.get(ch, ch)
        if pending_jenkim and mapped.strip() and mapped not in "():.,-…/ ":
            mapped = mapped + COMBINING_JENKIM
            pending_jenkim = False
        out.append(mapped)
        i += 1

    text = "".join(out)
    text = re.sub(r"\s+", " ", text).strip()
    text = re.sub(r"\s+([:\.,])", r"\1", text)
    text = re.sub(r"\(\s+", "(", text)
    text = re.sub(r"\s+\)", ")", text)
    return text


def clean_arabic_text(raw: str) -> str:
    """Repair PDF CMap ligatures, strip kashidas, normalize Presentation Forms, and fix Arabic punctuation."""
    if not raw:
        return ""
    s = raw
    for bad, good in ARABIC_CMAP_FIXES:
        s = s.replace(bad, good)
    s = unicodedata.normalize("NFKC", s)
    s = s.replace("\u0640", "")
    s = re.sub(r"[\u200b-\u200f\u202a-\u202e\ufeff]", "", s)
    s = re.sub(r"ا+لله", "الله", s)
    s = re.sub(r"(افرحوا\s+وتهللوا\s+يا)\s+آل\b", r"\1 كل", s)
    s = re.sub(r"\s+([\u064B-\u065F])", r"\1", s)
    s = re.sub(r"(?:^|\s)([\u064B-\u065F]+)(?=[\u0621-\u064A])", " ", s)
    s = re.sub(r"\)([\.\…\s]{2,10})\(", r"(\1)", s)
    s = re.sub(r"\)(أتيت|وُلدت|ولدت|اعتمدت|صلبت|قمت)\(", r"(\1)", s)
    for bad, good in ARABIC_SINGLE_WORD_DOTS.items():
        s = s.replace(bad, good)
    s = re.sub(r"\s*،\s*", "، ", s)
    s = re.sub(r"([\u0600-\u06FF])،([\u0600-\u06FF])", r"\1، \2", s)
    s = re.sub(r"\s+\.([\u0600-\u06FF])", r". \1", s)

    def _fix_mid_dot(m: re.Match[str]) -> str:
        left, right = m.group(1), m.group(2)
        if len(left) <= 2 and left not in ("يا", "في", "فى", "من", "عن", "مع", "هو", "هي", "ما", "لا", "له", "به", "كل", "رب", "أب"):
            return left + right
        if len(right) <= 1:
            return left + right
        return f"{left} {right}"

    s = re.sub(r"([\u0600-\u06FF]+)\.([\u0600-\u06FF]+)", _fix_mid_dot, s)
    s = re.sub(r"\s+", " ", s).strip()
    return s


def fix_arabic_line_punct(line: str) -> str:
    """Move RTL visual-order leading punctuation (e.g., '.صل') to sentence end ('صل.')."""
    s = line.strip()
    if not s:
        return s
    m = re.match(r"^([\.:\!\؟،]+)\s*([\u0600-\u06FF].*)$", s)
    if m:
        punct, rest = m.group(1), m.group(2).strip()
        return (rest + punct) if not rest.endswith(tuple(".:!؟،")) else rest
    return s


def is_arabic_final_or_isolated_form(ch: str) -> bool:
    name = unicodedata.name(ch, "")
    return "ARABIC LETTER" in name and ("FINAL FORM" in name or "ISOLATED FORM" in name)


def join_spans_rtl(spans: list[dict[str, Any]]) -> str:
    """Join Arabic PDF spans in true right-to-left visual order (sorted by right edge x1 descending)."""
    if not spans:
        return ""
    ordered = sorted(spans, key=lambda s: (-s["bbox"][2], -s["bbox"][0]))
    parts: list[str] = [ordered[0]["text"]]
    prev_x0 = ordered[0]["bbox"][0]
    prev_raw = ordered[0]["text"]
    non_connecting_end = set("\u0627\u0623\u0625\u0622\u062F\u0630\u0631\u0632\u0648\u0624\uFE8D\uFE8E\uFE83\uFE84\uFE87\uFE88\uFE81\uFE82\uFEA9\uFEAA\uFEAB\uFEAC\uFEAD\uFEAE\uFEAF\uFEB0\uFEED\uFEEE")

    for sp in ordered[1:]:
        gap = prev_x0 - sp["bbox"][2]
        txt = sp["text"]
        prev_stripped = prev_raw.rstrip()
        txt_stripped = txt.lstrip()
        need_space = False
        if not parts[-1].endswith(" ") and not txt.startswith(" "):
            if gap > 1.6:
                need_space = True
            elif (
                gap > 0.2
                and prev_stripped
                and txt_stripped
                and is_arabic_final_or_isolated_form(prev_stripped[-1])
                and txt_stripped[0] not in ".,:؛،!؟)\u064B\u064C\u064D\u064E\u064F\u0650\u0651\u0652"
                and prev_stripped[-1] not in non_connecting_end
            ):
                need_space = True
        if need_space:
            parts.append(" ")
        parts.append(txt)
        prev_x0 = min(prev_x0, sp["bbox"][0])
        prev_raw = txt
    return "".join(parts)


def clean_english_text(raw: str) -> str:
    if not raw:
        return ""
    s = re.sub(r"([A-Za-z])-\s+([a-z])", r"\1\2", raw)
    s = re.sub(r"\s+", " ", s).strip()
    s = re.sub(r"\s+([,.;:!?])", r"\1", s)
    return s
