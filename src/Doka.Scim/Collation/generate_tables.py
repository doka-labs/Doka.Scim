"""Generate the Unicode 18 collation tables and the official non-ignorable test inputs.

Usage: python3 -I generate_tables.py <dir> [--d145-oracle]

<dir> holds allkeys.txt and CollationTest.zip from https://www.unicode.org/Public/18.0.0/uca/ and
CaseFolding.txt, PropList.txt and UnicodeData.txt from https://www.unicode.org/Public/18.0.0/ucd/.
The script writes Weights18.txt and Folds18.txt next to itself and Uca18Cases.txt into the test project.
It prints the vector count and the SHA-256 of the expected weights that ScimStringComparisonTests asserts.

Why Python: the generator and the D145 oracle read the Unicode files with an implementation that shares no
code with the C# collation, so the tests compare two independent derivations.
"""

import re
import sys
import zipfile
from hashlib import sha256
from pathlib import Path

# SHA-256 of the exact Unicode 18.0.0 files; any other bytes stop the generation.
PINS = {
    "allkeys.txt": "9b7539f54715e9b9f6686eee87fd846185e689eef7f182ac23fd5eae1eca5814",
    "CaseFolding.txt": "a004797658a457bec4dc11683e39f69249ea3b595b752dbea6721c4c9f587b0d",
    "PropList.txt": "f438f532e8737bb8a2702126cdf9c4af5e357c58c7acf9d9eb2fc7c1a1d955d6",
    "UnicodeData.txt": "0736451de439ae7baf1425136617da495e09ee5afbe6e394374db7009ea08950",
    "CollationTest.zip": "02af87f32b787fef873eaa9a279420f41c6ea58caa15ed95821e911fc91bf662",
}

ROOT = Path(sys.argv[1])
OUT = Path(__file__).resolve().parent
TEST = OUT.parents[2] / "tests/Doka.Scim.Tests/Collation/Uca18Cases.txt"
HEADER = "# Unicode 18.0.0, Copyright (c) 2026 Unicode, Inc. Unicode License v3 (see Precis/Unicode-License.txt)."
SCALARS = 0x110000

# Hangul syllable constants from Unicode chapter 3.12, conjoining jamo behavior.
HANGUL_BASE, HANGUL_COUNT = 0xAC00, 11172
LEADING_BASE, VOWEL_BASE, TRAILING_BASE = 0x1100, 0x1161, 0x11A7
VOWELS_TIMES_TRAILS, TRAILS = 588, 28


def read(name):
    """Return the bytes of a pinned input file after checking its SHA-256."""
    data = (ROOT / name).read_bytes()
    if sha256(data).hexdigest() != PINS[name]:
        raise ValueError(f"Unexpected Unicode 18 data for {name}")

    return data


def lines(name):
    """Yield the data lines of a pinned UCD-style file without comments and blank lines."""
    for line in read(name).decode().splitlines():
        content = line.partition("#")[0].strip()
        if content:
            yield content


def span(token):
    """Return the code points of a single value or a low..high interval."""
    low, _, high = token.partition("..")

    return range(int(low, 16), int(high or low, 16) + 1)


def assigned_scalars():
    """Mark every assigned code point, including the First/Last ranges of UnicodeData.txt."""
    assigned = bytearray(SCALARS)
    first = None
    for line in lines("UnicodeData.txt"):
        row = line.split(";")
        cp = int(row[0], 16)
        if row[1].endswith(", First>"):
            first = cp
            continue

        low = first if first is not None else cp
        assigned[low : cp + 1] = b"\x01" * (cp + 1 - low)
        first = None

    return assigned


def explicit_and_implicit_weights(assigned):
    """Read the DUCET entries and the implicit weights of the @implicitweights ranges."""
    table = []
    implicit = {}
    bases = {}
    for line in lines("allkeys.txt"):
        if line.startswith("@implicitweights"):
            # WHY: UTS #10 section 10.1.3 derives siniform implicit weights from the offset within the range
            # that shares a base, and only assigned code points receive them.
            interval, base = line.split(" ", 1)[1].split(";")
            members = span(interval.strip())
            primary = int(base.strip(), 16)
            offset = bases.setdefault(primary, members.start)
            for cp in members:
                if assigned[cp]:
                    implicit[cp] = (primary, (cp - offset) | 0x8000)
        elif not line.startswith("@"):
            chars, weights = line.split(";")
            items = re.findall(r"\[[*.]([A-F0-9]+)\.([A-F0-9]+)\.([A-F0-9]+)\]", weights)
            if not items:
                raise ValueError(line)

            table.append(chars.strip() + ";" + " ".join(".".join(item) for item in items))

    for line in lines("PropList.txt"):
        interval, prop = [part.strip() for part in line.split(";")]
        if prop != "Unified_Ideograph":
            continue

        # WHY: UTS #10 section 10.1.3 gives core Han ideographs base FB40 and all other unified ideographs FB80.
        for cp in span(interval):
            core = 0x4E00 <= cp <= 0x9FFF or 0xF900 <= cp <= 0xFAFF
            base = 0xFB40 if core else 0xFB80
            implicit[cp] = (base + (cp >> 15), (cp & 0x7FFF) | 0x8000)

    return table, implicit


def implicit_ranges(implicit):
    """Merge consecutive implicit weights with a shared base and a continuous trail into ranges."""
    ranges = []
    for cp, (primary, trail) in sorted(implicit.items()):
        if (
            ranges
            and cp == ranges[-1][1] + 1
            and primary == ranges[-1][2]
            and trail == cp - ranges[-1][0] + ranges[-1][3]
        ):
            ranges[-1][1] = cp
        else:
            ranges.append([cp, cp, primary, trail])

    return ranges


def case_folds():
    """Return the common and full case foldings of CaseFolding.txt, the mapping D145 uses."""
    folds = {}
    for line in lines("CaseFolding.txt"):
        cp, status, mapping, _ = [part.strip() for part in line.split(";")]
        if status in {"C", "F"}:
            folds[cp] = mapping

    return folds


def write_test_vectors():
    """Copy the official non-ignorable vectors and hash their expected primary to tertiary weights."""
    read("CollationTest.zip")
    digest = sha256()
    count = 0
    with zipfile.ZipFile(ROOT / "CollationTest.zip") as archive, TEST.open("w") as fixture:
        fixture.write(HEADER + "\n")
        for raw in archive.read("CollationTest/CollationTest_NON_IGNORABLE.txt").decode().splitlines():
            if raw.startswith("#") or not raw.strip():
                continue

            text, description = raw.split(";", 1)

            # WHY: Lone surrogates are no Unicode scalar values, so a .NET string cannot carry them as text.
            if any(0xD800 <= int(cp, 16) <= 0xDFFF for cp in text.split()):
                continue

            # WHY: The sort key uses tertiary strength; the quaternary and identical levels are not compared.
            levels = description.rsplit("[", 1)[1].rstrip("]").split("|")[:3]
            for level in levels:
                for weight in level.split():
                    digest.update(int(weight, 16).to_bytes(2, "big"))

                digest.update(b"\0\0")

            fixture.write(text.strip() + "\n")
            count += 1

    print(count, digest.hexdigest())


def generate():
    """Write Weights18.txt, Folds18.txt and the test vectors."""
    table, implicit = explicit_and_implicit_weights(assigned_scalars())
    ranges = implicit_ranges(implicit)
    (OUT / "Weights18.txt").write_text(
        "\n".join([HEADER] + ["I " + " ".join(f"{n:X}" for n in r) for r in ranges] + table) + "\n"
    )

    folds = [cp + " " + mapping for cp, mapping in case_folds().items()]
    (OUT / "Folds18.txt").write_text("\n".join([HEADER] + folds) + "\n")

    write_test_vectors()


def verify_d145_oracle():
    """Print the digest of the D145 key of every scalar for ScimStringComparisonTests.

    The keys come from the pinned UnicodeData.txt and CaseFolding.txt alone, so the oracle does not depend on the
    Unicode version of the Python runtime and shares no code with the C# implementation.
    """

    canonical, combining = {}, {}
    for line in lines("UnicodeData.txt"):
        row = line.split(";")
        cp = int(row[0], 16)
        if row[3] != "0":
            combining[cp] = int(row[3])

        if row[5] and not row[5].startswith("<"):
            canonical[cp] = [int(item, 16) for item in row[5].split()]

    folds = {int(cp, 16): [int(item, 16) for item in mapping.split()] for cp, mapping in case_folds().items()}

    def decompose(cp, out):
        """Append the full canonical decomposition of one code point, including algorithmic Hangul."""
        if HANGUL_BASE <= cp < HANGUL_BASE + HANGUL_COUNT:
            index = cp - HANGUL_BASE
            out.append(LEADING_BASE + index // VOWELS_TIMES_TRAILS)
            out.append(VOWEL_BASE + index % VOWELS_TIMES_TRAILS // TRAILS)
            if index % TRAILS:
                out.append(TRAILING_BASE + index % TRAILS)
        elif cp in canonical:
            for item in canonical[cp]:
                decompose(item, out)
        else:
            out.append(cp)

    def nfd(scalars):
        """Return NFD: full decomposition followed by the canonical ordering algorithm of Unicode 3.11."""
        out = []
        for cp in scalars:
            decompose(cp, out)

        changed = True
        while changed:
            changed = False
            for i in range(1, len(out)):
                if combining.get(out[i], 0) and combining.get(out[i - 1], 0) > combining[out[i]]:
                    out[i - 1], out[i] = out[i], out[i - 1]
                    changed = True

        return out

    # WHY: Unicode chapter 3 D145 defines canonical caseless matching as NFD(toCasefold(NFD(X))).
    digest = sha256()
    for cp in range(SCALARS):
        if 0xD800 <= cp <= 0xDFFF:
            continue

        folded = [item for scalar in nfd([cp]) for item in folds.get(scalar, [scalar])]
        encoded = "".join(map(chr, nfd(folded))).encode()
        digest.update(len(encoded).to_bytes(4, "big"))
        digest.update(encoded)

    print("D145 scalar oracle:", digest.hexdigest())


if __name__ == "__main__":
    generate()
    if "--d145-oracle" in sys.argv:
        verify_d145_oracle()
