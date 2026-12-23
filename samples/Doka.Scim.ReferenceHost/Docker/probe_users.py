"""Replay the user requests of Entra and Okta: lookup, creation, deactivation and full replacement.

Why Python: the checks run inside the probe, a SCIM client that is not built on .NET.
"""

from probe_client import ENTRA, OKTA, ScimClient
from probe_messages import SEARCH, USER, JsonObject, found_ids, id_of, patch_body, search_path


def check_sensitive_filter(client: ScimClient) -> None:
    """Check that an email-shaped userName filter is refused in a URL, except for Okta, but accepted in a body."""
    client.get("/Users", "invalid", 401, 403)
    email_filter = 'userName eq "fixture@example.test"'
    denied = client.get(search_path("/Users", email_filter), ENTRA, 403)
    assert denied.get("scimType") == "sensitive"
    assert client.get(search_path("/Users", email_filter, startIndex=1), OKTA, 200)["totalResults"] == 0
    search: JsonObject = {"schemas": [SEARCH], "filter": email_filter, "startIndex": 1}
    page = client.post("/Users/.search", ENTRA, search, 200)
    assert not page.get("Resources")
    print("email-shaped GET filter: 403 sensitive by default, accepted from Okta; POST search accepted", flush=True)


def replay_entra_user(client: ScimClient) -> str:
    """Replay the Entra request shapes, whose deactivation names the path, and return the user ID."""
    return replay_user(client, ENTRA, OKTA, {"op": "Replace", "path": "active", "value": False})


def replay_okta_user(client: ScimClient) -> str:
    """Replay the Okta request shapes, whose deactivation has no path, and return the user ID."""
    return replay_user(client, OKTA, ENTRA, {"op": "replace", "value": {"active": False}})


def replay_user(client: ScimClient, source: str, foreign_source: str, deactivation: JsonObject) -> str:
    """Look up, create and deactivate a user of the source and check that the foreign source cannot read it."""
    name = source + "-fixture"
    search = search_path("/Users", f'userName eq "{name}"', startIndex=1, count=100)
    page = client.get(search, source, 200)
    assert not page.get("Resources"), "unexpected existing resource"
    body: JsonObject = {"schemas": [USER], "userName": name, "active": True, "displayName": source.title()}
    user_id = id_of(client.post("/Users", source, body, 201))
    user_path = "/Users/" + user_id
    assert client.get(user_path, source, 200)["active"] is True
    assert found_ids(client.get(search, source, 200))[0] == user_id
    client.get(user_path, foreign_source, 404)

    result = client.patch(user_path, source, patch_body(deactivation), 200)
    assert result["active"] is False
    assert client.get(user_path, source, 200)["active"] is False
    print(f"{source} wire replay: lookup, creation, reread, source isolation, deactivation confirmed", flush=True)

    return user_id


def check_okta_full_put(client: ScimClient, user_id: str) -> None:
    """Replay the Okta full PUT that reactivates and then deactivates the user."""
    user_path = "/Users/" + user_id
    for active in (True, False):
        snapshot = client.get(user_path, OKTA, 200)
        assert snapshot["active"] is not active
        snapshot["active"] = active
        updated = client.put(user_path, OKTA, snapshot, 200)
        stored = client.get(user_path, OKTA, 200)
        for representation in (updated, stored):
            assert representation["id"] == user_id
            assert representation["active"] is active
            assert representation["userName"] == snapshot["userName"]
            assert representation["displayName"] == snapshot["displayName"]

    print("Okta AIW wire replay: GET and full PUT reactivated and deactivated the existing user", flush=True)
