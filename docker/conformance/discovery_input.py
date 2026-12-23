"""Write the host's ServiceProviderConfig without the securityEvents attribute, as discovery input for scim2-tester.

Usage: python discovery_input.py <SCIM base URL> <output file>

Exit code 1 says that the host does not advertise the attribute, so the tester can read the document itself. Any
other failure ends with exit code 2.

Why Python: the image of scim2-tester contains Python, and the script needs only the standard library.
"""

import argparse
import json
import os
import sys
import urllib.request
from pathlib import Path
from typing import Any


def main() -> None:
    """Fetch the document, remove the attribute and write the result."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("base_url")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    headers = {"Accept": "application/scim+json", "Authorization": f"Bearer {os.environ['SCIM_AUTH_TOKEN']}"}
    request = urllib.request.Request(args.base_url + "/ServiceProviderConfig", headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            document: dict[str, Any] = json.load(response)
    except (OSError, ValueError) as error:
        print("discovery-input:", error, file=sys.stderr)
        sys.exit(2)

    if document.pop("securityEvents", None) is None:
        sys.exit(1)

    args.output.write_text(json.dumps(document), encoding="utf-8")


if __name__ == "__main__":
    main()
