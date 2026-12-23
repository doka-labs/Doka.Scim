"""Build the SCIM request documents of the probe and read values out of the answers.

Why Python: the probe is a SCIM client that shares no code with the .NET implementation; it needs only the standard
library.
"""

import json
from urllib.parse import urlencode

USER = "urn:ietf:params:scim:schemas:core:2.0:User"
GROUP = "urn:ietf:params:scim:schemas:core:2.0:Group"
ASSIGNMENT = "urn:example:scim:schemas:extension:assignment:2.0:User"
PATCH = "urn:ietf:params:scim:api:messages:2.0:PatchOp"
SEARCH = "urn:ietf:params:scim:api:messages:2.0:SearchRequest"

type Json = str | int | float | bool | list[Json] | dict[str, Json] | None
type JsonObject = dict[str, Json]


def parse_object(data: str | bytes) -> JsonObject:
    """Parse a JSON document that must be an object."""
    value: Json = json.loads(data)

    return as_object(value)


def as_object(value: Json) -> JsonObject:
    """Return the value as a JSON object."""
    if not isinstance(value, dict):
        raise TypeError(f"Expected a JSON object, got {value!r}")

    return value


def as_objects(value: Json) -> list[JsonObject]:
    """Return the value as a list of JSON objects."""
    if not isinstance(value, list):
        raise TypeError(f"Expected a JSON array, got {value!r}")

    return [as_object(item) for item in value]


def as_text(value: Json) -> str:
    """Return the value as a string."""
    if not isinstance(value, str):
        raise TypeError(f"Expected a JSON string, got {value!r}")

    return value


def id_of(resource: JsonObject) -> str:
    """Return the ID the service provider assigned to a resource."""
    return as_text(resource["id"])


def version_of(resource: JsonObject) -> str:
    """Return meta.version of a resource, which is also its ETag."""
    return as_text(as_object(resource["meta"])["version"])


def referenced_ids(resource: JsonObject, attribute: str) -> list[str]:
    """Return the IDs a resource references in a multi-valued attribute such as members or groups."""
    return [as_text(reference["value"]) for reference in as_objects(resource[attribute])]


def found_ids(page: JsonObject) -> list[str]:
    """Return the IDs of the resources in a search answer."""
    return [id_of(resource) for resource in as_objects(page["Resources"])]


def search_path(endpoint: str, criteria: str, **parameters: int) -> str:
    """Return the path of a GET search with a filter and further query parameters."""
    return f"{endpoint}?{urlencode({'filter': criteria, **parameters})}"


def patch_body(*operations: JsonObject) -> JsonObject:
    """Return a PATCH message with the operations."""
    return {"schemas": [PATCH], "Operations": [*operations]}


def group_body(name: str, *member_ids: str) -> JsonObject:
    """Return a new group with the given members."""
    return {"schemas": [GROUP], "displayName": name, "members": [{"value": member_id} for member_id in member_ids]}
