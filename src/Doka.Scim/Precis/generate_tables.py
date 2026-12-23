"""Generate Unicode18.txt, the PRECIS and normalization data PrecisUnicodeData embeds.

Usage: python3 -I generate_tables.py <dir>

<dir> mirrors https://www.unicode.org/Public/18.0.0/ucd/ with the files named in HASHES.
The first output line is the Unicode version; the other lines are:

    R <first> <IdentifierClass> <ccc> <bidi> <joining> <script> <cased> <case-ignorable> <FreeformClass> <Zs>
        a run of code points from <first> up to the next R line that share these properties;
        the class values are 0 disallowed, 1 valid and 2 valid under a contextual rule
    L <cp> <scalars>    full lowercase mapping
    W <cp> <scalar>     width mapping of a <wide> or <narrow> decomposition
    D <cp> <scalars>    canonical decomposition
    C <first> <second> <composite>    canonical composition pair that is not excluded

Why Python: the table is derived from the Unicode files by code that shares nothing with the C# PRECIS
implementation, so the normalization tests check it against an independent derivation.
"""

import argparse
from collections.abc import Iterator, MutableSequence
from hashlib import sha256
from itertools import groupby
from pathlib import Path

OUT = Path(__file__).with_name("Unicode18.txt")

# SHA-256 of the exact Unicode 18.0.0 files; any other bytes stop the generation.
HASHES = {
    "UnicodeData.txt": "0736451de439ae7baf1425136617da495e09ee5afbe6e394374db7009ea08950",
    "SpecialCasing.txt": "8538dea57c184f1ef3783885ea79677b10f6efa06423717157e63712f14d1ad2",
    "DerivedNormalizationProps.txt": "98ac7f67d985fe781e317f6182e885e94cabb0c314769e6dd73e48b226931ccd",
    "DerivedCoreProperties.txt": "09c928886a178fcafd93c29e4bd59073a058e5a100b716d425cb563ab50f68c9",
    "HangulSyllableType.txt": "0468ce5e735a6e3f0e9d12ec006410e86cedc515c34706704c756808a6cf740e",
    "extracted/DerivedJoiningType.txt": "e2408ff2c92b175b0f7bf62c989bbb54c7b077528fe31f8d69b96fa09e7d61ed",
    "Scripts.txt": "0071fd81b6aeae25f6e8bce8efec3066a6476a91b49bdb2f52dc76e817862a6a",
}

COUNT = 0x110000

# RFC 5892 section 2.6 exceptions and RFC 8264 section 9.11 ASCII7 override the general categories.
DISALLOWED = (0x0640, 0x07FA, 0x302E, 0x302F, *range(0x3031, 0x3036), 0x303B)
VALID = (*range(0x21, 0x7F), 0x00DF, 0x03C2, 0x06FD, 0x06FE, 0x0F0B, 0x3007)
CONTEXTUAL = (0x200C, 0x200D, 0x00B7, 0x0375, 0x05F3, 0x05F4, 0x30FB, *range(0x0660, 0x066A), *range(0x06F0, 0x06FA))

# Algorithmic Hangul syllables from Unicode chapter 3.12.
HANGUL_BASE, HANGUL_COUNT, TRAILS = 0xAC00, 11172, 28


class Properties:
    """Per-code-point properties and mappings collected from the UCD files."""

    def __init__(self) -> None:
        """Start with every code point disallowed, unmapped and outside the tracked scripts."""
        self.allowed = bytearray(COUNT)
        self.freeform = bytearray(COUNT)
        self.spaces = bytearray(COUNT)
        self.combining = bytearray(COUNT)
        self.bidi = ["ON"] * COUNT
        self.joining = ["U"] * COUNT
        self.script = ["-"] * COUNT
        self.cased = bytearray(COUNT)
        self.ignorable = bytearray(COUNT)
        self.excluded = bytearray(COUNT)
        self.lower: dict[int, list[int]] = {}
        self.width: dict[int, list[int]] = {}
        self.canonical: dict[int, list[int]] = {}


class UnicodeFiles:
    """The pinned Unicode Character Database files of one directory."""

    def __init__(self, root: Path) -> None:
        """Remember the directory that mirrors the ucd folder of unicode.org."""
        self._root = root

    def rows(self, name: str) -> Iterator[list[str]]:
        """Yield the semicolon-separated fields of a file after checking its SHA-256."""
        data = (self._root / name).read_bytes()
        if sha256(data).hexdigest() != HASHES[name]:
            raise ValueError(f"Unexpected Unicode 18.0 data for {name}")

        for line in data.decode().splitlines():
            content = line.partition("#")[0].strip()
            if content:
                yield [field.strip() for field in content.split(";")]

    def having(self, name: str, property_name: str, qualifier: str | None = None) -> Iterator[tuple[int, int]]:
        """Yield the ranges that have a property, optionally with the given property value."""
        for row in self.rows(name):
            if row[1] == property_name and (qualifier is None or row[2] == qualifier):
                yield bounds(row[0])


def require(condition: bool, message: str) -> None:
    """Stop the generation when the Unicode data breaks an assumption of the C# code."""
    if not condition:
        raise ValueError(message)


def bounds(value: str) -> tuple[int, int]:
    """Return the first and last code point of a single value or a first..last interval."""
    first, _, last = value.partition("..")

    return int(first, 16), int(last or first, 16)


def set_range[T](values: MutableSequence[T], begin: int, end: int, value: T) -> None:
    """Assign one value to every code point from begin to end inclusive."""
    values[begin : end + 1] = [value] * (end - begin + 1)


def set_ranges[T](values: MutableSequence[T], ranges: Iterator[tuple[int, int]], value: T) -> None:
    """Assign one value to every code point of the given ranges."""
    for begin, end in ranges:
        set_range(values, begin, end, value)


def hexes(text: str) -> list[int]:
    """Parse a space-separated list of hexadecimal code points."""
    return [int(item, 16) for item in text.split()]


def read_unicode_data(files: UnicodeFiles, data: Properties) -> None:
    """Derive categories, combining classes, bidi classes and mappings from UnicodeData.txt."""
    start: int | None = None
    for row in files.rows("UnicodeData.txt"):
        cp = int(row[0], 16)
        if row[1].endswith(", First>"):
            start = cp
            continue

        low = start if start is not None else cp
        start = None
        set_range(data.allowed, low, cp, int(row[2] in {"Ll", "Lu", "Lo", "Nd", "Lm", "Mn", "Mc"}))
        set_range(data.freeform, low, cp, int(row[2][0] in "LNMSP" or row[2] == "Zs"))
        set_range(data.spaces, low, cp, int(row[2] == "Zs"))
        set_range(data.combining, low, cp, int(row[3]))
        set_range(data.bidi, low, cp, row[4])
        if row[13]:
            data.lower[cp] = hexes(row[13])

        decomposition = row[5]
        if decomposition.startswith(("<wide>", "<narrow>")):
            data.width[cp] = hexes(decomposition.split(">")[1])
            require(len(data.width[cp]) == 1, f"U+{cp:04X} has a width mapping of more than one code point")
        elif decomposition and not decomposition.startswith("<"):
            data.canonical[cp] = hexes(decomposition)


def nfd_length(canonical: dict[int, list[int]], cp: int) -> int:
    """Return how many scalars the full canonical decomposition of one code point has."""
    if HANGUL_BASE <= cp < HANGUL_BASE + HANGUL_COUNT:
        return 3 if (cp - HANGUL_BASE) % TRAILS else 2

    return sum(nfd_length(canonical, item) for item in canonical[cp]) if cp in canonical else 1


def check_runtime_bounds(data: Properties) -> None:
    """Check the limits the C# preparation relies on."""
    # WHY: OpaqueString sizes its buffers for at most four NFD scalars per NFC scalar, Hangul's three included.
    longest = max(3, *(nfd_length(data.canonical, cp) for cp in data.canonical))
    require(longest == 4, f"The longest canonical decomposition has {longest} scalars instead of 4")

    # WHY: Spaces are mapped to ASCII space before NFC, so NFC must not introduce another non-ASCII space.
    for cp, scalars in data.canonical.items():
        if data.spaces[cp]:
            require(len(scalars) == 1, f"The space U+{cp:04X} decomposes to more than one code point")
        else:
            require(not any(data.spaces[item] for item in scalars), f"U+{cp:04X} decomposes to a space")


def read_special_casing(files: UnicodeFiles, data: Properties) -> None:
    """Add the unconditional full lowercase mappings of SpecialCasing.txt."""
    for code, lowercase, _, _, context, *_ in files.rows("SpecialCasing.txt"):
        if not context:
            cp = int(code, 16)
            mapping = hexes(lowercase)
            if mapping != [cp]:
                data.lower[cp] = mapping
        elif context == "Final_Sigma" and code != "03A3":
            # WHY: The C# lowercase step implements only the Final_Sigma context, and only for U+03A3.
            raise ValueError("Unexpected final sigma rule")


def apply_precis_rules(files: UnicodeFiles, data: Properties) -> None:
    """Apply the PRECIS derived property rules of RFC 8264 section 8 on top of the general categories."""
    normalization, core = "DerivedNormalizationProps.txt", "DerivedCoreProperties.txt"
    set_ranges(data.allowed, files.having(normalization, "NFKC_QC", "N"), 0)
    set_ranges(data.freeform, files.having(normalization, "NFKC_QC", "N"), 1)
    set_ranges(data.allowed, files.having(core, "Default_Ignorable_Code_Point"), 0)
    set_ranges(data.freeform, files.having(core, "Default_Ignorable_Code_Point"), 0)
    for kind in ("L", "V", "T"):
        set_ranges(data.allowed, files.having("HangulSyllableType.txt", kind), 0)
        set_ranges(data.freeform, files.having("HangulSyllableType.txt", kind), 0)

    for cp in DISALLOWED:
        data.allowed[cp] = data.freeform[cp] = 0

    for cp in VALID:
        data.allowed[cp] = data.freeform[cp] = 1

    for cp in CONTEXTUAL:
        data.allowed[cp] = data.freeform[cp] = 2


def read_context_properties(files: UnicodeFiles, data: Properties) -> None:
    """Read the properties the PRECIS contextual rules and the casing steps consult."""
    set_ranges(data.cased, files.having("DerivedCoreProperties.txt", "Cased"), 1)
    set_ranges(data.ignorable, files.having("DerivedCoreProperties.txt", "Case_Ignorable"), 1)
    set_ranges(data.excluded, files.having("DerivedNormalizationProps.txt", "Full_Composition_Exclusion"), 1)
    for row in files.rows("extracted/DerivedJoiningType.txt"):
        set_range(data.joining, *bounds(row[0]), row[1])

    # WHY: The contextual rules of RFC 5892 appendix A only ask for these scripts.
    for row in files.rows("Scripts.txt"):
        if row[1] in ("Greek", "Hebrew", "Hiragana", "Katakana", "Han"):
            set_range(data.script, *bounds(row[0]), row[1])


def write_table(data: Properties) -> None:
    """Write the version line, the property runs and the mappings in the format of the module docstring."""
    with OUT.open("w", encoding="ascii", newline="\n") as out:
        print("18.0.0", file=out)
        index = 0
        states = zip(
            data.allowed,
            data.combining,
            data.bidi,
            data.joining,
            data.script,
            data.cased,
            data.ignorable,
            data.freeform,
            data.spaces,
            strict=True,
        )

        for state, group in groupby(states):
            end = index + sum(1 for _ in group)
            print("R", f"{index:X}", *state, file=out)
            index = end

        for mark, mapping in (("L", data.lower), ("W", data.width), ("D", data.canonical)):
            for cp, scalars in sorted(mapping.items()):
                print(mark, f"{cp:X}", *(f"{s:X}" for s in scalars), file=out)

        for cp, scalars in sorted(data.canonical.items()):
            if len(scalars) == 2 and not data.excluded[cp]:
                print("C", *(f"{s:X}" for s in scalars), f"{cp:X}", file=out)


def main() -> None:
    """Build Unicode18.txt from the pinned UCD files."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("directory", type=Path)
    files = UnicodeFiles(parser.parse_args().directory)
    data = Properties()
    read_unicode_data(files, data)
    check_runtime_bounds(data)
    read_special_casing(files, data)
    apply_precis_rules(files, data)
    read_context_properties(files, data)
    write_table(data)


if __name__ == "__main__":
    main()
