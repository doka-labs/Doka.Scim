"""Generate offline SCIM validation data from the IANA registry and a tzdata release.

Usage: python3 generate-locale-registries.py <language-subtag-registry> <extension-registry> <tzdata.tar.gz>

The script writes src/Doka.Scim.Protocol/Resources/Registries/iana-locales.txt: a header with the registry date and
the tzdata version, then one line per subtag type with all its values, sorted.

Why Python: a standard-library-only generator that runs only when the IANA registry or tzdata is refreshed;
it stays outside the build and adds no dependency to the product.
"""

import argparse
import tarfile
from collections import defaultdict
from collections.abc import Iterator
from dataclasses import dataclass
from pathlib import Path

TARGET = Path(__file__).resolve().parents[1] / "src/Doka.Scim.Protocol/Resources/Registries/iana-locales.txt"
REGIONS = "africa antarctica asia australasia europe northamerica southamerica etcetera factory backward backzone"


@dataclass(frozen=True)
class SubtagRegistry:
    """The date of the IANA Language Subtag Registry and the values of each subtag type."""

    date: str
    values: dict[str, set[str]]


@dataclass(frozen=True)
class TimeZones:
    """The version of a tzdata release and its zone identifiers."""

    version: str
    names: set[str]


def letter_ordinal(code: str) -> int:
    """Read a letter code as a base-26 number."""
    number = 0
    for char in code.lower():
        number = number * 26 + ord(char) - ord("a")

    return number


def letter_code(number: int, length: int) -> str:
    """Write a base-26 number as a letter code of the given length."""
    letters: list[str] = []
    for _ in range(length):
        number, digit = divmod(number, 26)
        letters.append(chr(ord("a") + digit))

    return "".join(reversed(letters))


def subtag_range(value: str) -> list[str]:
    """Expand a registry range such as "qaa..qtz" into its subtags; a single subtag is returned as it is."""
    start, separator, end = value.partition("..")
    if not separator:
        return [value]

    return [letter_code(number, len(start)) for number in range(letter_ordinal(start), letter_ordinal(end) + 1)]


def read_subtags(path: Path) -> SubtagRegistry:
    """Read the subtags of the Language Subtag Registry."""
    header, *records = path.read_text(encoding="utf-8").split("%%")
    values: defaultdict[str, set[str]] = defaultdict(set)
    for record in records:
        fields = dict(line.split(": ", 1) for line in record.splitlines() if ": " in line and not line.startswith(" "))
        kind = fields["Type"]

        # WHY: A redundant entry names a whole tag that its own subtags already allow; it adds no subtag.
        if kind == "redundant":
            continue

        # WHY: An extended language subtag is only valid after its prefix, so the pair is stored.
        if kind == "extlang":
            values[kind].add(fields["Prefix"] + "-" + fields["Subtag"])
        else:
            values[kind].update(subtag_range(fields.get("Subtag") or fields["Tag"]))

    return SubtagRegistry(header.strip(), dict(values))


def read_singletons(path: Path) -> set[str]:
    """Read the singletons of the Language Tag Extensions Registry."""
    lines = path.read_text(encoding="utf-8").splitlines()

    return {line.removeprefix("Identifier: ") for line in lines if line.startswith("Identifier: ")}


def archive_lines(archive: tarfile.TarFile, name: str) -> Iterator[str]:
    """Yield the lines of a text file in the archive."""
    member = archive.extractfile(name)
    if member is None:
        raise ValueError(f"{name} is no regular file in the tzdata archive")

    for line in member:
        yield line.decode()


def read_time_zones(path: Path) -> TimeZones:
    """Read the version and the zone identifiers of a tzdata release archive."""
    names: set[str] = set()
    with tarfile.open(path, "r:gz") as archive:
        version = "".join(archive_lines(archive, "version")).strip()

        # WHY: Zone lines name canonical zones and Link lines their aliases; both are valid zone identifiers.
        for region in REGIONS.split():
            for line in archive_lines(archive, region):
                parts = line.partition("#")[0].split()
                if parts and parts[0] in ("Zone", "Link"):
                    names.add(parts[1 if parts[0] == "Zone" else 2])

    return TimeZones(version, names)


def main() -> None:
    """Read the registries and write the combined table."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("language_registry", type=Path)
    parser.add_argument("extension_registry", type=Path)
    parser.add_argument("tzdata", type=Path)
    args = parser.parse_args()
    subtags = read_subtags(args.language_registry)
    zones = read_time_zones(args.tzdata)
    groups = {**subtags.values, "singleton": read_singletons(args.extension_registry), "timezone": zones.names}
    rows = [kind + " " + " ".join(sorted(groups[kind])) for kind in sorted(groups)]
    header = f"# IANA Language Subtag Registry {subtags.date}; IANA TZDB {zones.version}"
    TARGET.write_text("\n".join([header, *rows]) + "\n", encoding="ascii")


if __name__ == "__main__":
    main()
