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
from pathlib import Path


def subtag_range(value):
    """Expand a registry range such as "qaa..qtz" into its subtags; a single subtag is returned as it is."""
    if ".." not in value:
        return [value]

    start, end = value.split("..")

    def ordinal(code):
        """Read a lowercase letter code as a base-26 number."""
        number = 0
        for char in code.lower():
            number = number * 26 + ord(char) - ord("a")

        return number

    def code(number):
        """Write a base-26 number as a letter code as long as the range start."""
        result = []
        for _ in start:
            number, digit = divmod(number, 26)
            result.append(chr(ord("a") + digit))

        return "".join(reversed(result))

    return [code(n) for n in range(ordinal(start), ordinal(end) + 1)]


def collect(registry, extensions, tzdata):
    """Return the registry date, the tzdata version and the values of each subtag type and of the time zones."""
    groups = defaultdict(set)
    blocks = registry.read_text(encoding="utf-8").split("%%")
    for record in blocks[1:]:
        fields = dict(line.split(": ", 1) for line in record.splitlines() if ": " in line and not line.startswith(" "))
        kind = fields["Type"]

        # WHY: A redundant entry names a whole tag that its own subtags already allow; it adds no subtag.
        if kind == "redundant":
            continue

        # WHY: An extended language subtag is only valid after its prefix, so the pair is stored.
        if kind == "extlang":
            groups[kind].add(fields["Prefix"] + "-" + fields["Subtag"])
        else:
            groups[kind].update(subtag_range(fields.get("Subtag") or fields["Tag"]))

    extension_entries = extensions.read_text(encoding="utf-8").splitlines()
    groups["singleton"].update(
        line.removeprefix("Identifier: ") for line in extension_entries if line.startswith("Identifier: ")
    )

    with tarfile.open(tzdata, "r:gz") as archive:
        version = archive.extractfile("version").read().decode().strip()
        regions = (
            "africa antarctica asia australasia europe northamerica southamerica etcetera factory backward backzone"
        )

        # WHY: Zone lines name canonical zones and Link lines their aliases; both are valid zone identifiers.
        for name in regions.split():
            for line in archive.extractfile(name):
                parts = line.decode().partition("#")[0].split()
                if parts and parts[0] in ("Zone", "Link"):
                    groups["timezone"].add(parts[1 if parts[0] == "Zone" else 2])

    return blocks[0].strip(), version, groups


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("language_registry", type=Path)
    parser.add_argument("extension_registry", type=Path)
    parser.add_argument("tzdata", type=Path)
    args = parser.parse_args()
    date, version, groups = collect(args.language_registry, args.extension_registry, args.tzdata)
    target = Path(__file__).resolve().parents[1] / "src/Doka.Scim.Protocol/Resources/Registries/iana-locales.txt"
    text = [f"# IANA Language Subtag Registry {date}; IANA TZDB {version}"]
    for kind in sorted(groups):
        text.append(kind + " " + " ".join(sorted(groups[kind])))

    target.write_text("\n".join(text) + "\n", encoding="ascii")
