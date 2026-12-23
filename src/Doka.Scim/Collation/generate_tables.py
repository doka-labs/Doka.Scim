"""Generate the Unicode 18 collation tables and the official non-ignorable test inputs.

Usage: python3 -I generate_tables.py <dir> [--d145-oracle]

<dir> holds allkeys.txt and CollationTest.zip from https://www.unicode.org/Public/18.0.0/uca/ and
CaseFolding.txt, PropList.txt and UnicodeData.txt from https://www.unicode.org/Public/18.0.0/ucd/.
The script writes Weights18.txt and Folds18.txt next to itself and Uca18Cases.txt into the test project.
It prints the vector count and the SHA-256 of the expected weights; with --d145-oracle also the SHA-256 of the
canonical caseless matching key of every scalar.

Why Python: the generator and the D145 oracle read the Unicode files with an implementation that shares no
code with the C# collation, so the tests compare two independent derivations.
"""

import argparse
import re
import zipfile
from collections.abc import Iterator
from dataclasses import dataclass
from hashlib import sha256
from io import BytesIO
from pathlib import Path

# SHA-256 of the exact Unicode 18.0.0 files; any other bytes stop the generation.
PINS = {
    "allkeys.txt": "9b7539f54715e9b9f6686eee87fd846185e689eef7f182ac23fd5eae1eca5814",
    "CaseFolding.txt": "a004797658a457bec4dc11683e39f69249ea3b595b752dbea6721c4c9f587b0d",
    "PropList.txt": "f438f532e8737bb8a2702126cdf9c4af5e357c58c7acf9d9eb2fc7c1a1d955d6",
    "UnicodeData.txt": "0736451de439ae7baf1425136617da495e09ee5afbe6e394374db7009ea08950",
    "CollationTest.zip": "02af87f32b787fef873eaa9a279420f41c6ea58caa15ed95821e911fc91bf662",
}

OUT = Path(__file__).resolve().parent
TEST = OUT.parents[2] / "tests/Doka.Scim.Tests/Collation/Uca18Cases.txt"
HEADER = "# Unicode 18.0.0, Copyright (c) 2026 Unicode, Inc. Unicode License v3 (see Precis/Unicode-License.txt)."
SCALARS = 0x110000

# Hangul syllable constants from Unicode chapter 3.12, conjoining jamo behavior.
HANGUL_BASE, HANGUL_COUNT = 0xAC00, 11172
LEADING_BASE, VOWEL_BASE, TRAILING_BASE = 0x1100, 0x1161, 0x11A7
VOWELS_TIMES_TRAILS, TRAILS = 588, 28


@dataclass
class ImplicitRange:
    """Consecutive code points whose implicit weights share a primary weight and count up from a trail weight."""

    first: int
    last: int
    primary: int
    trail: int

    def continues(self, cp: int, primary: int, trail: int) -> bool:
        """Return whether a code point with these weights extends the range by one."""
        return cp == self.last + 1 and primary == self.primary and trail == cp - self.first + self.trail


class UnicodeFiles:
    """The pinned Unicode input files of one directory."""

    def __init__(self, root: Path) -> None:
        """Remember the directory with the downloaded files."""
        self._root = root

    def read(self, name: str) -> bytes:
        """Return the bytes of a file after checking its SHA-256."""
        data = (self._root / name).read_bytes()
        if sha256(data).hexdigest() != PINS[name]:
            raise ValueError(f"Unexpected Unicode 18 data for {name}")

        return data

    def lines(self, name: str) -> Iterator[str]:
        """Yield the data lines of a UCD-style file without comments and blank lines."""
        for line in self.read(name).decode().splitlines():
            content = line.partition("#")[0].strip()
            if content:
                yield content


def hexes(text: str) -> list[int]:
    """Parse a space-separated list of hexadecimal code points."""
    return [int(item, 16) for item in text.split()]


def span(token: str) -> range:
    """Return the code points of a single value or a low..high interval."""
    low, _, high = token.partition("..")

    return range(int(low, 16), int(high or low, 16) + 1)


def assigned_scalars(files: UnicodeFiles) -> bytearray:
    """Mark every assigned code point, including the First/Last ranges of UnicodeData.txt."""
    assigned = bytearray(SCALARS)
    first: int | None = None
    for line in files.lines("UnicodeData.txt"):
        row = line.split(";")
        cp = int(row[0], 16)
        if row[1].endswith(", First>"):
            first = cp
            continue

        low = first if first is not None else cp
        assigned[low : cp + 1] = b"\x01" * (cp + 1 - low)
        first = None

    return assigned


def han_weights(files: UnicodeFiles) -> dict[int, tuple[int, int]]:
    """Return the implicit primary and trail weight of every unified ideograph."""
    weights: dict[int, tuple[int, int]] = {}
    for line in files.lines("PropList.txt"):
        interval, prop = [part.strip() for part in line.split(";")]
        if prop != "Unified_Ideograph":
            continue

        # WHY: UTS #10 section 10.1.3 gives core Han ideographs base FB40 and all other unified ideographs FB80.
        for cp in span(interval):
            core = 0x4E00 <= cp <= 0x9FFF or 0xF900 <= cp <= 0xFAFF
            base = 0xFB40 if core else 0xFB80
            weights[cp] = (base + (cp >> 15), (cp & 0x7FFF) | 0x8000)

    return weights


def explicit_and_implicit_weights(files: UnicodeFiles) -> tuple[list[str], dict[int, tuple[int, int]]]:
    """Return the DUCET entries as table rows and the implicit primary and trail weight per code point."""
    assigned = assigned_scalars(files)
    table: list[str] = []
    implicit: dict[int, tuple[int, int]] = {}
    bases: dict[int, int] = {}
    for line in files.lines("allkeys.txt"):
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
            items = [match[1] for match in re.finditer(r"\[[*.]([A-F0-9]+\.[A-F0-9]+\.[A-F0-9]+)\]", weights)]
            if not items:
                raise ValueError(f"allkeys.txt has an entry without weights: {line}")

            table.append(chars.strip() + ";" + " ".join(items))

    return table, implicit | han_weights(files)


def implicit_ranges(implicit: dict[int, tuple[int, int]]) -> list[ImplicitRange]:
    """Merge consecutive implicit weights with a shared base and a continuous trail into ranges."""
    ranges: list[ImplicitRange] = []
    for cp, (primary, trail) in sorted(implicit.items()):
        if ranges and ranges[-1].continues(cp, primary, trail):
            ranges[-1].last = cp
        else:
            ranges.append(ImplicitRange(cp, cp, primary, trail))

    return ranges


def case_folds(files: UnicodeFiles) -> dict[str, str]:
    """Return the common and full case foldings of CaseFolding.txt, the mapping D145 uses."""
    folds: dict[str, str] = {}
    for line in files.lines("CaseFolding.txt"):
        cp, status, mapping, _ = [part.strip() for part in line.split(";")]
        if status in {"C", "F"}:
            folds[cp] = mapping

    return folds


def write_test_vectors(files: UnicodeFiles) -> None:
    """Copy the official non-ignorable vectors and hash their expected primary to tertiary weights."""
    archived = BytesIO(files.read("CollationTest.zip"))
    digest = sha256()
    count = 0
    with zipfile.ZipFile(archived) as archive, TEST.open("w") as fixture:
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


def write_tables(files: UnicodeFiles) -> None:
    """Write Weights18.txt and Folds18.txt."""
    table, implicit = explicit_and_implicit_weights(files)
    ranges = [f"I {r.first:X} {r.last:X} {r.primary:X} {r.trail:X}" for r in implicit_ranges(implicit)]
    (OUT / "Weights18.txt").write_text("\n".join([HEADER, *ranges, *table]) + "\n")

    folds = [f"{cp} {mapping}" for cp, mapping in case_folds(files).items()]
    (OUT / "Folds18.txt").write_text("\n".join([HEADER, *folds]) + "\n")


class CanonicalCaseless:
    """The canonical caseless matching key of Unicode chapter 3, definition D145.

    The mappings come from the pinned UnicodeData.txt and CaseFolding.txt alone, so the key does not depend on the
    Unicode version of the Python runtime and shares no code with the C# implementation.
    """

    def __init__(self, files: UnicodeFiles) -> None:
        """Read the canonical decompositions, the combining classes and the case foldings."""
        self._canonical: dict[int, list[int]] = {}
        self._combining: dict[int, int] = {}
        for line in files.lines("UnicodeData.txt"):
            row = line.split(";")
            cp = int(row[0], 16)
            if row[3] != "0":
                self._combining[cp] = int(row[3])

            if row[5] and not row[5].startswith("<"):
                self._canonical[cp] = hexes(row[5])

        self._folds = {int(cp, 16): hexes(mapping) for cp, mapping in case_folds(files).items()}

    def key(self, cp: int) -> str:
        """Return the matching key of one code point."""
        # WHY: Unicode chapter 3 D145 defines canonical caseless matching as NFD(toCasefold(NFD(X))).
        folded = [item for scalar in self._nfd([cp]) for item in self._folds.get(scalar, [scalar])]

        return "".join(map(chr, self._nfd(folded)))

    def _decompose(self, cp: int) -> Iterator[int]:
        """Yield the full canonical decomposition of one code point, including algorithmic Hangul."""
        if HANGUL_BASE <= cp < HANGUL_BASE + HANGUL_COUNT:
            index = cp - HANGUL_BASE
            yield LEADING_BASE + index // VOWELS_TIMES_TRAILS
            yield VOWEL_BASE + index % VOWELS_TIMES_TRAILS // TRAILS
            if index % TRAILS:
                yield TRAILING_BASE + index % TRAILS
        elif cp in self._canonical:
            for item in self._canonical[cp]:
                yield from self._decompose(item)
        else:
            yield cp

    def _nfd(self, scalars: list[int]) -> list[int]:
        """Return NFD: full decomposition followed by the canonical ordering algorithm of Unicode 3.11."""
        out = [item for cp in scalars for item in self._decompose(cp)]
        changed = True
        while changed:
            changed = False
            for i in range(1, len(out)):
                if 0 < self._combining.get(out[i], 0) < self._combining.get(out[i - 1], 0):
                    out[i - 1], out[i] = out[i], out[i - 1]
                    changed = True

        return out


def print_d145_digest(files: UnicodeFiles) -> None:
    """Print the digest of the D145 key of every scalar."""
    matching = CanonicalCaseless(files)
    digest = sha256()
    for cp in range(SCALARS):
        if 0xD800 <= cp <= 0xDFFF:
            continue

        encoded = matching.key(cp).encode()
        digest.update(len(encoded).to_bytes(4, "big"))
        digest.update(encoded)

    print("D145 scalar oracle:", digest.hexdigest())


def main() -> None:
    """Write the tables and the test vectors; print the D145 digest on request."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--d145-oracle", action="store_true")
    args = parser.parse_args()
    files = UnicodeFiles(args.directory)
    write_tables(files)
    write_test_vectors(files)
    if args.d145_oracle:
        print_d145_digest(files)


if __name__ == "__main__":
    main()
