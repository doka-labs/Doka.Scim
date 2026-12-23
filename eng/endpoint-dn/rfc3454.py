"""Read the tables of RFC 3454 (stringprep) from the text file of the RFC Editor.

Why Python: the scripts that use it need CPython's Unicode 3.2 database.
"""

import re


def table(rfc: str, name: str) -> str:
    """Return the body of one named table, between its start and end markers."""
    return rfc.split(f"----- Start Table {name} -----", 1)[1].split(f"----- End Table {name} -----", 1)[0]


def case_folding(rfc: str) -> list[tuple[str, str]]:
    """Return the hexadecimal source and target code points of each mapping of table B.2, in table order."""
    return [(match[1], match[2]) for match in re.finditer(r"^   ([0-9A-F]+); ([0-9A-F ]+);", table(rfc, "B.2"), re.M)]
