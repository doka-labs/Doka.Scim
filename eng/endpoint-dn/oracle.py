"""Independent singleton oracle for RFC 4518, based on CPython's Unicode 3.2 normalizer.

Why Python: the oracle must not share code with the C# implementation, and CPython's stringprep module and
Unicode 3.2 normalizer provide an independent reference.
"""

import hashlib
import itertools
import re
import stringprep
import sys
from pathlib import Path
from unicodedata import ucd_3_2_0 as db

from build_tables import table

fold = {
    int(source, 16): "".join(chr(int(c, 16)) for c in target.split())
    for source, target in re.findall(
        r"^   ([0-9A-F]+); ([0-9A-F ]+);", table(Path(sys.argv[1]).read_text(), "B.2"), re.M
    )
}

remove_extra = {0xAD, 0x1806, 0x034F, 0xFFFC, 0x200B, *range(0x180B, 0x180E), *range(0xFE00, 0xFE10)}
prohibit = [
    stringprep.in_table_a1,
    stringprep.in_table_c3,
    stringprep.in_table_c4,
    stringprep.in_table_c5,
    stringprep.in_table_c8,
]


def prepare(text):
    """Prepare a string by RFC 4518 sections 2.2 to 2.6, or return None when it holds a prohibited code point."""
    value = []
    for character in text:
        cp = ord(character)
        if cp in remove_extra:
            continue

        if cp in range(9, 14) or cp == 0x85 or db.category(character).startswith("Z"):
            value.append(" ")
        elif db.category(character) not in ("Cc", "Cf"):
            value.append(fold.get(cp, character))

    normal = db.normalize("NFKC", "".join(value))
    if any(c == "\ufffd" or any(test(c) for test in prohibit) for c in normal):
        return None

    # WHY: RFC 4518 section 2.6.1 keeps a space before a combining mark and reduces other space runs to one gap.
    values = []
    for i, c in enumerate(normal):
        if c == " " and (i == len(normal) - 1 or not db.category(normal[i + 1]).startswith("M")):
            values.append(None)
        else:
            values.append(c)

    parts = ["".join(group) for meaningful, group in itertools.groupby(values, lambda c: c is not None) if meaningful]

    return " " + "  ".join(parts) + " "


# WHY: The digest covers every scalar, so a single differing mapping changes it.
digest = hashlib.sha256()
for cp in range(0x110000):
    if not 0xD800 <= cp <= 0xDFFF:
        value = prepare(chr(cp))
        digest.update(b"\xff" if value is None else value.encode("utf8") + b"\0")

print(digest.hexdigest().upper())
