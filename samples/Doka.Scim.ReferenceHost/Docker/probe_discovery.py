"""Check what the reference host advertises to anonymous callers and to each source.

Why Python: the checks run inside the probe, a SCIM client that is not built on .NET.
"""

from probe_client import ENABLED, ENTRA, OKTA, ScimClient
from probe_messages import GROUP, USER, JsonObject, as_object, as_objects, as_text


def check_discovery(client: ScimClient, public_config: JsonObject) -> None:
    """Check the advertised capabilities and pagination of the public and the Okta-bound discovery."""
    for config in (public_config, client.get("/ServiceProviderConfig", OKTA, 200)):
        assert config["schemas"] == ["urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig"]
        for field in ("patch", "bulk", "filter", "changePassword", "sort", "etag"):
            assert isinstance(as_object(config[field])["supported"], bool)

        bulk = as_object(config["bulk"])
        assert bulk["maxOperations"] == 1000
        assert bulk["maxPayloadSize"] == 10 * 1024 * 1024
        assert as_object(config["filter"])["maxResults"] == 1000
        assert any(
            scheme["type"] == "oauthbearertoken" and scheme["name"] and scheme["description"]
            for scheme in as_objects(config["authenticationSchemes"])
        )

        pagination = as_object(config["pagination"])
        assert pagination["cursor"] is True and pagination["index"] is True
        assert pagination["defaultPaginationMethod"] == "cursor"

    print("public and Okta-bound discovery: required capabilities and pagination verified", flush=True)


def check_schema_discovery(client: ScimClient) -> None:
    """Check that schemas and resource types are filtered per source and denied anonymously."""
    client.get("/Schemas/" + USER, None, 401)
    user_schema = client.get("/Schemas/" + USER, OKTA, 200)
    assert user_schema["id"] == USER
    names = {as_text(field["name"]) for field in as_objects(user_schema["attributes"])}
    assert {"userName", "displayName", "active"} <= names
    assert {"password", "nickName", "emails"}.isdisjoint(names)
    client.get("/Schemas/" + GROUP, OKTA, 404)

    client.get("/ResourceTypes/User", None, 401)
    user_type = client.get("/ResourceTypes/User", OKTA, 200)
    assert (user_type["name"], user_type["schema"], user_type["endpoint"]) == ("User", USER, "/Users")
    client.get("/ResourceTypes/Group", OKTA, 404)
    catalog = client.get("/ResourceTypes", OKTA, 200)
    assert [entry["schema"] for entry in as_objects(catalog["Resources"])] == [USER]
    assert client.get("/ResourceTypes/Group", ENTRA, 200)["schema"] == GROUP
    restricted = client.get("/ResourceTypes/Group", ENABLED, 200)
    assert set(restricted) == {"schemas", "name", "schema", "endpoint"}
    print("ResourceTypes: per-source catalog, anonymous denial and explicit metadata grants verified", flush=True)
    print("authenticated schema discovery: allowed User fields present, private fields and Group hidden", flush=True)
