"""Check a custom User extension: typed filters, field grants and the isolation of two tenants.

Why Python: the checks run inside the probe, a SCIM client that is not built on .NET.
"""

from urllib.parse import urlencode

from probe_client import ENABLED, OKTA, ScimClient
from probe_messages import (
    ASSIGNMENT,
    SEARCH,
    USER,
    Json,
    JsonObject,
    as_objects,
    found_ids,
    id_of,
    patch_body,
    search_path,
)

OTHER_TENANT = "other-tenant"


def extension_fields(client: ScimClient, source: str) -> list[tuple[Json, Json]]:
    """Return the name and type of each extension field that the source may discover."""
    schema = client.get("/Schemas/" + ASSIGNMENT, source, 200)

    return [(field["name"], field["type"]) for field in as_objects(schema["attributes"])]


def create_extension_user(client: ScimClient, source: str, extension: JsonObject) -> JsonObject:
    """Create the user that both tenants name alike, with the given extension data."""
    user: JsonObject = {
        "schemas": [USER, ASSIGNMENT],
        "userName": "custom-user",
        "active": True,
        ASSIGNMENT: extension,
    }

    return client.post("/Users", source, user, 201)


def check_custom_extension(client: ScimClient) -> JsonObject:
    """Check typed comparison, atomic update and field grants of the extension and return its user as stored."""
    assert extension_fields(client, ENABLED) == [("level", "integer")]
    client.get("/Schemas/" + ASSIGNMENT, OKTA, 404)
    created = create_extension_user(client, ENABLED, {"level": 9})
    user_path = "/Users/" + id_of(created)
    schemas = created["schemas"]
    assert isinstance(schemas, list) and ASSIGNMENT in schemas and created[ASSIGNMENT] == {"level": 9}
    above_nine = search_path("/Users", f"{ASSIGNMENT}:level gt 9", startIndex=1)
    assert client.get(above_nine, ENABLED, 200)["totalResults"] == 0

    granted = patch_body({"op": "replace", "path": f"{ASSIGNMENT}:level", "value": 10})
    client.patch(user_path, ENABLED, granted, 200, 204)
    page = client.get(above_nine, ENABLED, 200)
    assert page["totalResults"] == 1 and found_ids(page) == [id_of(created)]
    current = client.get(user_path, ENABLED, 200)
    assert current[ASSIGNMENT] == {"level": 10}

    partly_granted = patch_body(
        {"op": "replace", "path": f"{ASSIGNMENT}:level", "value": 11},
        {"op": "add", "path": f"{ASSIGNMENT}:office", "value": "private"},
    )

    # WHY: A field without a grant does not exist for the client, so it answers like an unknown attribute.
    assert client.patch(user_path, ENABLED, partly_granted, 400)["scimType"] == "invalidPath"
    assert client.get(user_path, ENABLED, 200) == current
    client.get(user_path, OKTA, 404)
    print("Custom User extension: typed comparison, atomic update and field grants confirmed", flush=True)

    return current


def check_tenant_isolation(client: ScimClient, custom: JsonObject) -> None:
    """Check that two tenants with identical source and user names stay apart, including field grants."""
    assert extension_fields(client, OTHER_TENANT) == [("office", "string")]
    counterpart_id = id_of(create_extension_user(client, OTHER_TENANT, {"office": "Berlin"}))
    custom_id = id_of(custom)
    assert counterpart_id != custom_id
    check_own_user_only(client, ENABLED, custom_id, counterpart_id)
    check_own_user_only(client, OTHER_TENANT, counterpart_id, custom_id)

    counterpart_path = "/Users/" + counterpart_id
    before = client.get(counterpart_path, OTHER_TENANT, 200)
    assert before[ASSIGNMENT] == {"office": "Berlin"}
    ungranted = patch_body({"op": "replace", "path": f"{ASSIGNMENT}:level", "value": 20})
    assert client.patch(counterpart_path, OTHER_TENANT, ungranted, 400)["scimType"] == "invalidPath"
    assert client.get(counterpart_path, OTHER_TENANT, 200) == before
    assert client.get("/Users/" + custom_id, ENABLED, 200) == custom

    check_field_counts(client, ENABLED, visible="level", hidden="office")
    check_field_counts(client, OTHER_TENANT, visible="office", hidden="level")
    print("Count-only GET and POST searches enforce each tenant's extension field grants", flush=True)
    print("Identical source and user names: tenant-scoped reads, writes, counts and field grants confirmed", flush=True)


def check_own_user_only(client: ScimClient, source: str, own_id: str, foreign_id: str) -> None:
    """Check that a source finds its own user by the shared name and neither reads nor changes the foreign one."""
    page = client.get(search_path("/Users", 'userName eq "custom-user"', startIndex=1), source, 200)
    assert page["totalResults"] == 1 and found_ids(page) == [own_id]
    foreign_path = "/Users/" + foreign_id
    client.get(foreign_path, source, 404)
    client.patch(
        foreign_path, source, patch_body({"op": "replace", "path": "displayName", "value": "cross-tenant"}), 404
    )


def check_field_counts(client: ScimClient, source: str, visible: str, hidden: str) -> None:
    """Check that a source counts users by its granted extension field and learns nothing about the other field."""
    for result in count_users_having(client, source, visible):
        assert result["totalResults"] == 1 and not result.get("Resources")

    for result in count_users_having(client, source, hidden):
        assert result["totalResults"] == 0 and not result.get("Resources")


def count_users_having(client: ScimClient, source: str, field: str) -> tuple[JsonObject, JsonObject]:
    """Return the answers of the count-only GET and POST search for users that have the extension field."""
    criteria: dict[str, str | int] = {"count": 0, "startIndex": 1, "filter": f"{ASSIGNMENT}:{field} pr"}
    get = client.get("/Users?" + urlencode(criteria), source, 200)
    post = client.post("/Users/.search", source, {"schemas": [SEARCH], **criteria}, 200)

    return get, post
