"""Check that a Bulk request creates related resources in one message.

Why Python: the checks run inside the probe, a SCIM client that is not built on .NET.
"""

from probe_client import BASE, ENABLED, ENTRA, ScimClient
from probe_messages import GROUP, USER, JsonObject, as_object, as_objects, as_text, id_of, referenced_ids

RELATED_CREATIONS: JsonObject = {
    "schemas": ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
    "Operations": [
        {
            "method": "POST",
            "path": "/Users",
            "bulkId": "person",
            "data": {"schemas": [USER], "userName": "bulk-person", "active": True},
        },
        {
            "method": "POST",
            "path": "/Groups",
            "bulkId": "team",
            "data": {"schemas": [GROUP], "displayName": "Bulk team", "members": [{"value": "bulkId:person"}]},
        },
    ],
}


def check_bulk(client: ScimClient) -> str:
    """Check related creations through Bulk and return the ID of the created person."""
    assert as_object(client.get("/ServiceProviderConfig", ENABLED, 200)["bulk"])["supported"] is True
    batch = client.post("/Bulk", ENABLED, RELATED_CREATIONS, 200)
    assert batch["schemas"] == ["urn:ietf:params:scim:api:messages:2.0:BulkResponse"]
    operations = as_objects(batch["Operations"])
    assert len(operations) == 2
    results = {as_text(operation["bulkId"]): operation for operation in operations}
    person_id = check_created(client, results["person"], "/Users/")
    team_id = check_created(client, results["team"], "/Groups/")
    team = client.get("/Groups/" + team_id, ENABLED, 200)
    person = client.get("/Users/" + person_id, ENABLED, 200)
    assert referenced_ids(team, "members") == [person_id]
    assert referenced_ids(person, "groups") == [team_id]
    print("Advertised Bulk endpoint: related creations persisted with source isolation", flush=True)

    return person_id


def check_created(client: ScimClient, result: JsonObject, collection: str) -> str:
    """Check the result of one creation, that a foreign source cannot read the resource, and return its ID."""
    assert result["method"] == "POST" and result["status"] == "201"
    resource_id = id_of(as_object(result["response"]))
    path = collection + resource_id
    assert result["location"] == "https://scim:8443" + BASE + path
    client.get(path, ENTRA, 404)

    return resource_id
