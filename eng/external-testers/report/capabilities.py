"""Group the checks of the external testers by the capability of the provider they examine.

Why Python: report_page.py uses it on the results that tester_results.py reads.
"""

from collections.abc import Iterable, Sequence
from dataclasses import dataclass

from tester_results import Check


@dataclass(frozen=True)
class Capability:
    """A capability of the provider with the RFC sections that describe it."""

    title: str
    summary: str
    sections: Sequence[str]


# WHY: The longest matching section decides, so a subsection can belong to another capability than its parent.
CAPABILITIES = (
    Capability(
        "Users and groups",
        "The core User and Group schemas with the enterprise extension, and their creation and deletion.",
        ("7643 4", "7644 3.2", "7644 3.3", "7644 3.6"),
    ),
    Capability(
        "Search, filters and sorting",
        "Filter expressions, sorting, attribute selection and search by POST.",
        ("7644 3.4", "7644 3.9", "7644 3.10"),
    ),
    Capability(
        "Pagination",
        "Pages by index and by cursor.",
        ("7644 3.4.2.4", "9865"),
    ),
    Capability(
        "Replace and PATCH",
        "Full replacement and partial changes: add, replace and remove, also with value filters.",
        ("7644 3.5",),
    ),
    Capability("Bulk", "Several operations in one request, with references between them.", ("7644 3.7",)),
    Capability(
        "Asynchronous requests and security events",
        "Requests that complete later, and events that report changes to receivers.",
        ("9967",),
    ),
    Capability(
        "Discovery and schemas",
        "Service provider configuration, resource types, schemas and extensions.",
        ("7643 5", "7643 6", "7643 7", "7643 8", "7644 4"),
    ),
    Capability(
        "Data model",
        "Data types, multi-valued attributes, common attributes and identifiers.",
        ("7643",),
    ),
    Capability(
        "Protocol, versions and errors",
        "HTTP methods, media types, entity tags, error responses and the /Me alias.",
        ("7644",),
    ),
    Capability(
        "Security", "Authentication, transport security and protection of sensitive data.", ("7644 2", "7644 7")
    ),
)

OKTA = Capability("Okta provisioning", "The requests Okta sends in its own SCIM 2.0 specification test.", ())


OTHER = Capability("Other checks", "Checks that name no RFC section.", ())


def capability_of(check: Check) -> Capability:
    """Return the capability a check belongs to."""
    if check.tool == "okta-spec-test":
        return OKTA

    for reference in check.references:
        section = f"{reference.rfc} {reference.section}".strip()
        matches = [
            (len(prefix), capability)
            for capability in CAPABILITIES
            for prefix in capability.sections
            if f"{section} ".startswith((f"{prefix} ", f"{prefix}."))
        ]
        if matches:
            return max(matches, key=lambda match: match[0])[1]

    return OTHER


def by_capability(checks: Iterable[Check]) -> list[tuple[Capability, list[Check]]]:
    """Return every capability with its checks, in the order of the page."""
    groups: dict[str, list[Check]] = {}
    for check in checks:
        groups.setdefault(capability_of(check).title, []).append(check)

    return [(entry, groups[entry.title]) for entry in (*CAPABILITIES, OKTA, OTHER) if entry.title in groups]
