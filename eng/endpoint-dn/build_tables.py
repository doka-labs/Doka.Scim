"""Regenerate the pinned RFC 4518 X.509 directory-name preparation tables.

Usage: python3 build_tables.py <rfc3454.txt> <rfc4518.txt> <output>

The first output line is the Unicode version; the other lines are:

    F <cp> <scalars>           case folding of RFC 3454 table B.2
    R <first> <flags> <ccc>    a run of code points sharing flags and canonical combining class; the flags are
                               1 prohibited, 2 combining mark of RFC 4518 appendix A, 4 space, 8 removed
    D <cp> <scalars>           compatibility decomposition (NFKD)
    C <first> <second> <cp>    canonical composition pair

Why Python: CPython ships the Unicode 3.2 database (unicodedata.ucd_3_2_0) that RFC 4518 and stringprep pin;
.NET has no Unicode 3.2 tables.
"""

import argparse
import hashlib
import re
from pathlib import Path
from unicodedata import ucd_3_2_0 as unicode32


def verified_text(path, expected):
    """Return the ASCII text of an RFC file after checking that its bytes match the pinned SHA-256."""
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"Unexpected RFC bytes: {path}")

    return data.decode("ascii")


def table(rfc, name):
    """Return the body of one named table of RFC 3454, between its start and end markers."""
    return rfc.split(f"----- Start Table {name} -----", 1)[1].split(f"----- End Table {name} -----", 1)[0]


def mark_range(flags, spec, mask):
    """Set a flag bit on a single code point or on every code point of a first-last range."""
    endpoints = [int(value, 16) for value in spec.split("-")]
    for index in range(endpoints[0], endpoints[-1] + 1):
        flags[index] |= mask


def main():
    """Read both RFCs, derive the flags and mappings and write the table."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rfc3454", type=Path)
    parser.add_argument("rfc4518", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    folding = verified_text(args.rfc3454, "eb722fa698fb7e8823b835d9fd263e4cdb8f1c7b0d234edf7f0e3bd2ccbb2c79")
    preparation = verified_text(args.rfc4518, "a12b9a04e49cf778f7a26e59d32a2bda02d6d4ab4d4151b6a8cc9db21070a068")
    if unicode32.unidata_version != "3.2.0":
        raise ValueError("Unicode 3.2.0 data required.")

    # WHY: RFC 4518 section 2.4 prohibits the code points of RFC 3454 tables A.1, C.3, C.4, C.5 and C.8.
    flags = bytearray(0x110000)
    for name in ("A.1", "C.3", "C.4", "C.5", "C.8"):
        for spec in re.findall(r"^   ([0-9A-F]{4,6}(?:-[0-9A-F]{4,6})?)(?:;|$)", table(folding, name), re.M):
            mark_range(flags, spec, 1)

    # WHY: RFC 4518 section 2.4 also prohibits the replacement character U+FFFD.
    flags[0xFFFD] |= 1
    marks = preparation.split("Appendix A.  Combining Marks")[-1].split("Appendix B.")[0]
    for line in marks.splitlines():
        if re.fullmatch(r"\s+[0-9A-F -]+", line):
            for spec in line.split():
                mark_range(flags, spec, 2)

    # WHY: RFC 4518 section 2.2 maps these code points to SPACE and removes the others listed in that section.
    spaces = "0009-000D 0085 0020 00A0 1680 2000-200A 2028-2029 202F 205F 3000"
    removed = (
        "00AD 1806 034F 180B-180D FE00-FE0F FFFC 0000-0008 000E-001F 007F-0084 0086-009F "
        "06DD 070F 180E 200B-200F 202A-202E 2060-2063 206A-206F FEFF FFF9-FFFB 1D173-1D17A E0001 E0020-E007F"
    )

    for spec in spaces.split():
        mark_range(flags, spec, 4)

    for spec in removed.split():
        mark_range(flags, spec, 8)

    rows = ["3.2.0"]
    for source, target in re.findall(r"^   ([0-9A-F]+); ([0-9A-F ]+);", table(folding, "B.2"), re.M):
        rows.append(f"F {source} {target}")

    last = None
    for cp, field in enumerate(flags):
        char = chr(cp)
        current = (field, unicode32.combining(char))
        if current != last:
            rows.append(f"R {cp:X} {field:X} {current[1]:X}")
            last = current

        # WHY: Hangul syllables decompose algorithmically, so the table does not list them.
        if not (0xAC00 <= cp <= 0xD7A3):
            decomposed = unicode32.normalize("NFKD", char)
            if decomposed != char:
                rows.append(f"D {cp:X} " + " ".join(f"{ord(c):X}" for c in decomposed))

        canonical = unicode32.decomposition(char).split()
        if len(canonical) == 2 and not canonical[0].startswith("<"):
            pair = "".join(chr(int(code, 16)) for code in canonical)
            if unicode32.normalize("NFC", pair) == char:
                rows.append(f"C {' '.join(canonical)} {cp:X}")

    args.output.write_text("\n".join(rows) + "\n", encoding="ascii")


if __name__ == "__main__":
    main()
