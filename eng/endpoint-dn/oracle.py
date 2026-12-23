"""Print the digest an independent RFC 4518 implementation gives for every single-character string.

Usage: python3 oracle.py <rfc3454.txt>

Why Python: the oracle must not share code with the C# implementation, and CPython's stringprep module and
Unicode 3.2 normalizer provide an independent reference.
"""

import argparse
import hashlib
import itertools
import stringprep
from pathlib import Path
from unicodedata import ucd_3_2_0 as unicode32

from rfc3454 import case_folding

REMOVED = {0xAD, 0x1806, 0x034F, 0xFFFC, 0x200B, *range(0x180B, 0x180E), *range(0xFE00, 0xFE10)}
PROHIBITED = (
    stringprep.in_table_a1,
    stringprep.in_table_c3,
    stringprep.in_table_c4,
    stringprep.in_table_c5,
    stringprep.in_table_c8,
)


def read_folds(path: Path) -> dict[int, str]:
    """Return the case folding of table B.2 as a string per code point."""
    return {
        int(source, 16): "".join(chr(int(code, 16)) for code in target.split())
        for source, target in case_folding(path.read_text())
    }


def map_characters(text: str, folds: dict[int, str]) -> str:
    """Apply the mapping step of RFC 4518 section 2.2: remove, replace by a space or fold each character."""
    mapped: list[str] = []
    for character in text:
        cp = ord(character)
        if cp in REMOVED:
            continue

        if cp in range(9, 14) or cp == 0x85 or unicode32.category(character).startswith("Z"):
            mapped.append(" ")
        elif unicode32.category(character) not in ("Cc", "Cf"):
            mapped.append(folds.get(cp, character))

    return "".join(mapped)


def is_gap(text: str, index: int) -> bool:
    """Return whether the character is a space that belongs to no combining mark."""
    if text[index] != " ":
        return False

    return index == len(text) - 1 or not unicode32.category(text[index + 1]).startswith("M")


def prepare(text: str, folds: dict[int, str]) -> str | None:
    """Prepare a string by RFC 4518 sections 2.2 to 2.6, or return None when it holds a prohibited code point."""
    normal = unicode32.normalize("NFKC", map_characters(text, folds))
    if any(c == "\ufffd" or any(test(c) for test in PROHIBITED) for c in normal):
        return None

    # WHY: RFC 4518 section 2.6.1 keeps a space before a combining mark and reduces other space runs to one gap.
    runs = itertools.groupby(range(len(normal)), lambda index: is_gap(normal, index))
    parts = ["".join(normal[index] for index in run) for gap, run in runs if not gap]

    return " " + "  ".join(parts) + " "


def main() -> None:
    """Prepare every Unicode scalar value and print the digest of the results."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("rfc3454", type=Path)
    folds = read_folds(parser.parse_args().rfc3454)

    # WHY: The digest covers every scalar, so a single differing mapping changes it.
    digest = hashlib.sha256()
    for cp in range(0x110000):
        if not 0xD800 <= cp <= 0xDFFF:
            value = prepare(chr(cp), folds)
            digest.update(b"\xff" if value is None else value.encode("utf8") + b"\0")

    print(digest.hexdigest().upper())


if __name__ == "__main__":
    main()
