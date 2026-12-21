"""Private-network SCIM client and static OIDC discovery server for the Docker example.

Why Python: the probe acts as a SCIM client and OIDC issuer that is not built on .NET, which shows that the
reference host works with an independent client; it needs only the standard library.
"""

import hashlib
import http.client
import json
import secrets
import ssl
import sys
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlencode

USER = "urn:ietf:params:scim:schemas:core:2.0:User"
GROUP = "urn:ietf:params:scim:schemas:core:2.0:Group"
PATCH = "urn:ietf:params:scim:api:messages:2.0:PatchOp"
BASE = "/scim/v2"
# WHY: The source whose Entra compatibility binding the run activates; its requests change during the run.
ENABLED = "entra-profile"
PASSWORD_REMOVAL = {"schemas": [PATCH], "Operations": [{"op": "remove", "path": "password"}]}


def oidc():
    """Serve the OIDC discovery document and the signing keys of the test issuer over TLS on port 9443."""
    docs = {
        "/.well-known/openid-configuration": {"issuer": "https://issuer:9443", "jwks_uri": "https://issuer:9443/keys"},
        "/keys": json.loads(Path("/identity/keys.json").read_text()),
    }

    class Handler(BaseHTTPRequestHandler):
        """Answer GET with one of the two static documents and 404 otherwise."""

        def do_GET(self):
            """Send the requested document as JSON."""
            if self.path not in docs:
                self.send_error(404)
                return

            body = json.dumps(docs[self.path]).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, fmt, *args):
            """Keep the request log out of the example output."""
            pass

    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.load_cert_chain("/identity/issuer.crt", "/identity/issuer.key")
    with ThreadingHTTPServer(("0.0.0.0", 9443), Handler) as server:
        server.socket = ctx.wrap_socket(server.socket, server_side=True)
        server.serve_forever()


class ScimClient:
    """A SCIM client that pins the TLS certificate of the reference host and holds the source tokens."""

    def __init__(self, policy, context):
        """Keep the certificate pin, the bearer tokens per source and the TLS context."""
        self._policy = policy
        self._context = context

    def request(self, method, path, status, subject=None, payload=None, if_match=None):
        """Send one SCIM request over the pinned TLS connection and return its JSON body.

        The answer must have one of the expected statuses; a 204 has no body, and a read answer carries
        meta.version as its ETag.
        """

        with_connection = http.client.HTTPSConnection("scim", 8443, context=self._context)
        try:
            with_connection.connect()
            # WHY: The host certificate is issued for the private network only; the pin proves which host answered.
            cert = with_connection.sock.getpeercert(binary_form=True)
            assert hashlib.sha256(cert).hexdigest() == self._policy["pin"], "SCIM TLS certificate differs from pin"
            headers = {"Accept": "application/scim+json"}
            if if_match is not None:
                headers["If-Match"] = if_match

            if subject:
                headers["Authorization"] = "Bearer " + self._policy[subject]

            if payload is not None:
                headers["Content-Type"] = "application/scim+json"

            with_connection.request(method, BASE + path, json.dumps(payload) if payload is not None else None, headers)
            reply = with_connection.getresponse()
            raw = reply.read()
            if reply.status not in status:
                category = json.loads(raw).get("scimType") if raw and raw.startswith(b"{") else None
                raise RuntimeError(
                    f"{method} {path.split('?')[0]} returned {reply.status} ({category}), expected {status}"
                )

            if reply.status == 204:
                assert not raw

            body = json.loads(raw) if raw else {}
            if method == "GET" and reply.status == 200 and "version" in body.get("meta", {}):
                assert reply.getheader("ETag") == body["meta"]["version"]

            return body
        finally:
            with_connection.close()


def verify_atomic_remove(client, subject, group_id, member_id, removal):
    """Check that a member removal followed by an invalid operation changes neither the group nor the user."""
    group_path = "/Groups/" + group_id
    user_path = "/Users/" + member_id
    before_group = client.request("GET", group_path, [200], subject)
    before_user = client.request("GET", user_path, [200], subject)
    assert before_group["meta"]["version"] and before_user["meta"]["version"]
    assert member_id in {member["value"] for member in before_group["members"]}
    assert group_id in {group["value"] for group in before_user["groups"]}
    invalid = {"op": "replace", "path": "displayName", "value": 17}
    error = client.request("PATCH", group_path, [400], subject, {"schemas": [PATCH], "Operations": [removal, invalid]})
    assert error["scimType"] == "invalidValue"
    assert client.request("GET", group_path, [200], subject) == before_group
    assert client.request("GET", user_path, [200], subject) == before_user


def remove_with_version_check(client, subject, group_id, member_id, removal):
    """Check that a removal under a stale version is refused and the same removal under the current one applies."""
    group_path = "/Groups/" + group_id
    user_path = "/Users/" + member_id
    original = client.request("GET", group_path, [200], subject)
    old_tag = original["meta"]["version"]
    new_name = original["displayName"] + " renamed"
    rename = {"op": "replace", "path": "displayName", "value": new_name}
    client.request("PATCH", group_path, [200, 204], subject, {"schemas": [PATCH], "Operations": [rename]}, old_tag)
    current = client.request("GET", group_path, [200], subject)
    assert current["displayName"] == new_name and current["meta"]["version"] != old_tag
    member = client.request("GET", user_path, [200], subject)
    assert group_id in {group["value"] for group in member["groups"]}
    body = {"schemas": [PATCH], "Operations": [removal]}
    error = client.request("PATCH", group_path, [412], subject, body, old_tag)
    assert error["status"] == "412"
    assert client.request("GET", group_path, [200], subject) == current
    assert client.request("GET", user_path, [200], subject) == member
    client.request("PATCH", group_path, [200, 204], subject, body, current["meta"]["version"])
    updated = client.request("GET", user_path, [200], subject)
    assert group_id not in {group["value"] for group in updated.get("groups", [])}
    assert updated["meta"]["version"] != member["meta"]["version"]


def wait_for_host(client):
    """Wait until the reference host answers discovery and return its public ServiceProviderConfig."""
    # WHY: The host container starts in parallel with the probe. The wait has no time limit, so a slow machine does
    # not fail the run; run.py removes the containers when it ends.
    while True:
        try:
            return client.request("GET", "/ServiceProviderConfig", [200])
        except (ConnectionError, OSError):
            time.sleep(1)


def check_before_activation(client):
    """Check that the configured Entra binding is refused with 503 before its activation."""
    client.request("GET", "/Users?startIndex=1", [503], "entra-profile")
    page = client.request("GET", "/Users?startIndex=1", [200], "okta")
    assert page["totalResults"] == 0
    client.request("POST", "/Users", [503], "entra-profile", {"schemas": [USER], "userName": "preactivation"})
    print("configured Entra binding: 503 before authorized activation", flush=True)

    return


def replay_password_removal(client):
    """Repeat a committed password removal under its original version and expect 412 without effect."""
    saved = json.loads(Path("/client/replay.json").read_text())
    target = saved["target"]
    subject = "entra-profile"
    error = client.request("PATCH", target, [412], subject, PASSWORD_REMOVAL, saved["original"])
    assert error["status"] == "412"
    after = client.request("GET", target, [200], subject)
    assert after["meta"]["version"] == saved["committed"] and "password" not in after

    return


def remove_password(client):
    """Remove the password of one user and print the versions a later replay needs."""
    subject = "entra-profile"

    def find_user(name):
        """Return the path of the one user with the user name."""
        query = urlencode({"filter": 'userName eq "' + name + '"', "startIndex": 1})
        page = client.request("GET", "/Users?" + query, [200], subject)
        assert page["totalResults"] == 1

        return "/Users/" + page["Resources"][0]["id"]

    target = find_user("bulk-person")
    control = find_user("password-control")
    before = client.request("GET", target, [200], subject)
    control_before = client.request("GET", control, [200], subject)
    reply = client.request("PATCH", target, [200, 204], subject, PASSWORD_REMOVAL, before["meta"]["version"])
    assert "password" not in reply
    after = client.request("GET", target, [200], subject)
    assert before["id"] == after["id"] and before["meta"]["version"] != after["meta"]["version"]
    assert after["groups"] == before["groups"] and "password" not in after
    assert client.request("GET", control, [200], subject) == control_before
    print(json.dumps({"target": target, "original": before["meta"]["version"], "committed": after["meta"]["version"]}))

    return


def check_discovery(client, public_config):
    """Check the advertised capabilities and pagination of the public and the Okta-bound discovery."""
    for config in [public_config, client.request("GET", "/ServiceProviderConfig", [200], "okta")]:
        assert config["schemas"] == ["urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig"]
        for field in ("patch", "bulk", "filter", "changePassword", "sort", "etag"):
            assert isinstance(config[field]["supported"], bool)

        assert config["bulk"]["maxOperations"] == 1000
        assert config["bulk"]["maxPayloadSize"] == 10 * 1024 * 1024
        assert config["filter"]["maxResults"] == 1000
        assert any(
            scheme["type"] == "oauthbearertoken" and scheme["name"] and scheme["description"]
            for scheme in config["authenticationSchemes"]
        )

        assert config["pagination"]["cursor"] is True and config["pagination"]["index"] is True
        assert config["pagination"]["defaultPaginationMethod"] == "cursor"

    print("public and Okta-bound discovery: required capabilities and pagination verified", flush=True)


def check_schema_discovery(client):
    """Check that schemas and resource types are filtered per source and denied anonymously."""
    client.request("GET", "/Schemas/" + USER, [401])
    user_schema = client.request("GET", "/Schemas/" + USER, [200], "okta")
    assert user_schema["id"] == USER
    names = {field["name"] for field in user_schema["attributes"]}
    assert {"userName", "displayName", "active"} <= names
    assert {"password", "nickName", "emails"}.isdisjoint(names)
    client.request("GET", "/Schemas/" + GROUP, [404], "okta")
    client.request("GET", "/ResourceTypes/User", [401])
    user_type = client.request("GET", "/ResourceTypes/User", [200], "okta")
    assert (user_type["name"], user_type["schema"], user_type["endpoint"]) == ("User", USER, "/Users")
    client.request("GET", "/ResourceTypes/Group", [404], "okta")
    catalog = client.request("GET", "/ResourceTypes", [200], "okta")
    assert [entry["schema"] for entry in catalog["Resources"]] == [USER]
    assert client.request("GET", "/ResourceTypes/Group", [200], "entra")["schema"] == GROUP
    restricted = client.request("GET", "/ResourceTypes/Group", [200], "entra-profile")
    assert set(restricted) == {"schemas", "name", "schema", "endpoint"}
    print("ResourceTypes: per-source catalog, anonymous denial and explicit metadata grants verified", flush=True)
    print("authenticated schema discovery: allowed User fields present, private fields and Group hidden", flush=True)


def check_sensitive_filter(client):
    """Check that an email-shaped userName filter is refused in a URL but accepted in a search body."""
    client.request("GET", "/Users", [401, 403], "invalid")
    email_filter = 'userName eq "fixture@example.test"'
    denied = client.request("GET", "/Users?" + urlencode({"filter": email_filter}), [403], "okta")
    assert denied.get("scimType") == "sensitive"
    page = client.request(
        "POST",
        "/Users/.search",
        [200],
        "okta",
        {"schemas": ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"], "filter": email_filter, "startIndex": 1},
    )

    assert not page.get("Resources")
    print("email-shaped GET filter: 403 sensitive; POST search accepted", flush=True)


def check_wire_replays(client):
    """Replay the Entra and Okta request shapes for lookup, creation and deactivation and return the user IDs."""
    ids = {}
    for actor in ["entra", "okta"]:
        subject = actor + "-fixture"
        search = "/Users?" + urlencode({"filter": f'userName eq "{subject}"', "startIndex": 1, "count": 100})
        page = client.request("GET", search, [200], actor)
        assert not page.get("Resources"), "unexpected existing resource"
        body = {"schemas": [USER], "userName": subject, "active": True, "displayName": actor.title()}
        user = client.request("POST", "/Users", [201], actor, body)
        uid = user["id"]
        ids[actor] = uid
        assert client.request("GET", "/Users/" + uid, [200], actor)["active"] is True
        assert client.request("GET", search, [200], actor)["Resources"][0]["id"] == uid
        client.request("GET", "/Users/" + uid, [404], "okta" if actor == "entra" else "entra")
        operation = (
            {"op": "Replace", "path": "active", "value": False}
            if actor == "entra"
            else {"op": "replace", "value": {"active": False}}
        )

        edit = {"schemas": [PATCH], "Operations": [operation]}
        result = client.request("PATCH", "/Users/" + uid, [200], actor, edit)
        assert result["active"] is False
        assert client.request("GET", "/Users/" + uid, [200], actor)["active"] is False
        print(f"{actor} wire replay: lookup, creation, reread, source isolation, deactivation confirmed", flush=True)

    return ids


def check_okta_full_put(client, ids):
    """Replay the Okta full PUT that reactivates and deactivates a user and return the user path."""
    okta_user = "/Users/" + ids["okta"]
    for active in (True, False):
        snapshot = client.request("GET", okta_user, [200], "okta")
        assert snapshot["active"] is not active
        snapshot["active"] = active
        updated = client.request("PUT", okta_user, [200], "okta", snapshot)
        stored = client.request("GET", okta_user, [200], "okta")
        for representation in (updated, stored):
            assert representation["id"] == ids["okta"]
            assert representation["active"] is active
            assert representation["userName"] == snapshot["userName"]
            assert representation["displayName"] == snapshot["displayName"]

    print("Okta AIW wire replay: GET and full PUT reactivated and deactivated the existing user", flush=True)

    return okta_user


def check_okta_password_profile(client):
    """Check the Okta password policy for the initial assignment and that the password is withheld."""
    password_actor = "okta-password"
    initial = {"schemas": [USER], "userName": "okta-initial", "active": True}
    # WHY: A random eight-character value fails the length rule of the policy without being a fixed test string.
    short_value = secrets.token_hex(4)
    error = client.request("POST", "/Users", [400], password_actor, {**initial, "password": short_value})
    assert error["scimType"] == "invalidValue" and short_value not in json.dumps(error)
    lookup = "/Users?" + urlencode({"filter": 'userName eq "okta-initial"', "startIndex": 1})
    assert client.request("GET", lookup, [200], password_actor)["totalResults"] == 0
    created = client.request(
        "POST", "/Users", [201], password_actor, {**initial, "password": secrets.token_urlsafe(32)}
    )

    reread = client.request("GET", "/Users/" + created["id"] + "?attributes=id,password", [200], password_actor)
    assert reread["id"] == created["id"] and "password" not in created and "password" not in reread
    assert client.request("GET", lookup, [200], password_actor)["totalResults"] == 1
    print(
        "Okta profile: rejected short initial assignment, accepted valid assignment and withheld password", flush=True
    )


def check_default_member_removal(client, ids):
    """Check member removal and field restrictions for a source without the Entra binding."""
    user = client.request("POST", "/Users", [201], "entra", {"schemas": [USER], "userName": "second@example.test"})
    group = client.request(
        "POST",
        "/Groups",
        [201],
        "entra",
        {
            "schemas": [GROUP],
            "displayName": "Docker fixture",
            "members": [{"value": ids["entra"]}, {"value": user["id"]}],
        },
    )

    members = "/Groups/" + group["id"]
    client.request(
        "PATCH",
        members,
        [400],
        "entra",
        {"schemas": [PATCH], "Operations": [{"op": "Remove", "path": "members", "value": [{"value": user["id"]}]}]},
    )

    assert {member["value"] for member in client.request("GET", members, [200], "entra")["members"]} == {
        ids["entra"],
        user["id"],
    }

    filtered = {"op": "remove", "path": 'members[value eq "' + user["id"] + '"]'}
    verify_atomic_remove(client, "entra", group["id"], user["id"], filtered)
    remove_with_version_check(client, "entra", group["id"], user["id"], filtered)
    assert [member["value"] for member in client.request("GET", members, [200], "entra")["members"]] == [ids["entra"]]
    print(
        "Default profile: ambiguous Entra member removal rejected; filtered removal changed only its target", flush=True
    )

    client.request(
        "PATCH",
        "/Users/" + user["id"],
        [403, 404],
        "entra",
        {"schemas": [PATCH], "Operations": [{"op": "replace", "path": "nickName", "value": "restricted"}]},
    )

    assert "nickName" not in client.request("GET", "/Users/" + user["id"], [200], "entra")


def check_bound_group_changes(client):
    """Check member removal and group deletion for the source with the activated Entra binding."""
    first = client.request("POST", "/Users", [201], ENABLED, {"schemas": [USER], "userName": "profile-first"})["id"]
    second = client.request("POST", "/Users", [201], ENABLED, {"schemas": [USER], "userName": "profile-second"})["id"]
    group = client.request(
        "POST",
        "/Groups",
        [201],
        ENABLED,
        {"schemas": [GROUP], "displayName": "Bound team", "members": [{"value": first}, {"value": second}]},
    )

    members = "/Groups/" + group["id"]
    client.request("GET", members, [404], "entra")
    selected = {"op": "Remove", "path": "members", "value": [{"value": first}]}
    verify_atomic_remove(client, ENABLED, group["id"], first, selected)
    remove_with_version_check(client, ENABLED, group["id"], first, selected)
    assert [member["value"] for member in client.request("GET", members, [200], ENABLED)["members"]] == [second]
    print("activated Entra binding: only the named member was removed; independent source returned 404", flush=True)
    retained = client.request(
        "POST",
        "/Groups",
        [201],
        ENABLED,
        {"schemas": [GROUP], "displayName": "Retained group", "members": [{"value": second}]},
    )

    user_path = "/Users/" + second
    original_user = client.request("GET", user_path, [200], ENABLED)
    original_group = client.request("GET", members, [200], ENABLED)
    retained_path = "/Groups/" + retained["id"]
    retained_group = client.request("GET", retained_path, [200], ENABLED)
    assert {row["value"] for row in original_user["groups"]} == {group["id"], retained["id"]}
    query = "/Groups?" + urlencode({"filter": 'id eq "' + group["id"] + '"', "startIndex": 1})
    page = client.request("GET", query, [200], ENABLED)
    assert page["totalResults"] == 1 and [row["id"] for row in page["Resources"]] == [group["id"]]
    error = client.request("DELETE", members, [404], "entra", if_match=original_group["meta"]["version"])
    assert error["status"] == "404"
    assert client.request("GET", members, [200], ENABLED) == original_group
    assert client.request("GET", user_path, [200], ENABLED) == original_user
    client.request("DELETE", members, [204], ENABLED, if_match=original_group["meta"]["version"])
    client.request("GET", members, [404], ENABLED)
    page = client.request("GET", query, [200], ENABLED)
    assert page["totalResults"] == 0 and not page.get("Resources")
    updated_user = client.request("GET", user_path, [200], ENABLED)
    assert [row["value"] for row in updated_user["groups"]] == [retained["id"]]
    assert updated_user["meta"]["version"] != original_user["meta"]["version"]
    assert client.request("GET", retained_path, [200], ENABLED) == retained_group
    print("Group DELETE: foreign source denied; owning source deleted only its selected group", flush=True)


def check_custom_extension(client):
    """Check a custom User extension and return the extension, the user, its path and its current state."""
    extension = "urn:example:scim:schemas:extension:assignment:2.0:User"
    schema = client.request("GET", "/Schemas/" + extension, [200], ENABLED)
    assert [(field["name"], field["type"]) for field in schema["attributes"]] == [("level", "integer")]
    client.request("GET", "/Schemas/" + extension, [404], "okta")
    custom = client.request(
        "POST",
        "/Users",
        [201],
        ENABLED,
        {"schemas": [USER, extension], "userName": "custom-user", "active": True, extension: {"level": 9}},
    )

    custom_path = "/Users/" + custom["id"]
    assert extension in custom["schemas"] and custom[extension] == {"level": 9}

    def levels_above_nine():
        """Return the page of users whose extension level is above nine."""
        query = urlencode({"filter": extension + ":level gt 9", "startIndex": 1})

        return client.request("GET", "/Users?" + query, [200], ENABLED)

    assert levels_above_nine()["totalResults"] == 0
    client.request(
        "PATCH",
        custom_path,
        [200, 204],
        ENABLED,
        {"schemas": [PATCH], "Operations": [{"op": "replace", "path": extension + ":level", "value": 10}]},
    )

    page = levels_above_nine()
    assert page["totalResults"] == 1 and [row["id"] for row in page["Resources"]] == [custom["id"]]
    current = client.request("GET", custom_path, [200], ENABLED)
    assert current[extension] == {"level": 10}
    client.request(
        "PATCH",
        custom_path,
        [403],
        ENABLED,
        {
            "schemas": [PATCH],
            "Operations": [
                {"op": "replace", "path": extension + ":level", "value": 11},
                {"op": "add", "path": extension + ":office", "value": "private"},
            ],
        },
    )

    assert client.request("GET", custom_path, [200], ENABLED) == current
    client.request("GET", custom_path, [404], "okta")
    print("Custom User extension: typed comparison, atomic update and field grants confirmed", flush=True)

    return extension, custom, custom_path, current


def check_tenant_isolation(client, extension, custom, custom_path, current):
    """Check that two tenants with identical source and user names stay apart, including field grants."""
    other = "other-tenant"
    schema = client.request("GET", "/Schemas/" + extension, [200], other)
    assert [(field["name"], field["type"]) for field in schema["attributes"]] == [("office", "string")]
    counterpart = client.request(
        "POST",
        "/Users",
        [201],
        other,
        {"schemas": [USER, extension], "userName": "custom-user", "active": True, extension: {"office": "Berlin"}},
    )

    assert counterpart["id"] != custom["id"]
    counterpart_path = "/Users/" + counterpart["id"]
    query = "/Users?" + urlencode({"filter": 'userName eq "custom-user"', "startIndex": 1})
    for actor, own, foreign in [(ENABLED, custom, counterpart_path), (other, counterpart, custom_path)]:
        page = client.request("GET", query, [200], actor)
        assert page["totalResults"] == 1 and [row["id"] for row in page["Resources"]] == [own["id"]]
        client.request("GET", foreign, [404], actor)
        client.request(
            "PATCH",
            foreign,
            [404],
            actor,
            {"schemas": [PATCH], "Operations": [{"op": "replace", "path": "displayName", "value": "cross-tenant"}]},
        )

    before = client.request("GET", counterpart_path, [200], other)
    assert before[extension] == {"office": "Berlin"}
    client.request(
        "PATCH",
        counterpart_path,
        [403],
        other,
        {"schemas": [PATCH], "Operations": [{"op": "replace", "path": extension + ":level", "value": 20}]},
    )

    assert client.request("GET", counterpart_path, [200], other) == before
    assert client.request("GET", custom_path, [200], ENABLED) == current
    for actor, visible, hidden in [(ENABLED, "level", "office"), (other, "office", "level")]:
        for field in [visible, hidden]:
            predicate = extension + ":" + field + " pr"
            criteria = {"count": 0, "startIndex": 1, "filter": predicate}
            status = 200 if field == visible else 403
            get = client.request("GET", "/Users?" + urlencode(criteria), [status], actor)
            post = client.request(
                "POST",
                "/Users/.search",
                [status],
                actor,
                {"schemas": ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"], **criteria},
            )

            for result in [get, post]:
                if field == visible:
                    assert result["totalResults"] == 1 and not result.get("Resources")
                else:
                    assert result["status"] == "403" and "totalResults" not in result and "Resources" not in result

    print("Count-only GET and POST searches enforce each tenant's extension field grants", flush=True)
    print("Identical source and user names: tenant-scoped reads, writes, counts and field grants confirmed", flush=True)


def check_bulk(client):
    """Check related creations through Bulk and return the ID of the created person."""
    bulk_config = client.request("GET", "/ServiceProviderConfig", [200], ENABLED)["bulk"]
    assert bulk_config["supported"] is True
    payload = {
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

    batch = client.request("POST", "/Bulk", [200], ENABLED, payload)
    assert batch["schemas"] == ["urn:ietf:params:scim:api:messages:2.0:BulkResponse"]
    assert len(batch["Operations"]) == 2
    results = {op["bulkId"]: op for op in batch["Operations"]}
    for key, collection in (("person", "Users"), ("team", "Groups")):
        op = results[key]
        assert op["method"] == "POST" and op["status"] == "201"
        resource_id = op["response"]["id"]
        assert op["location"] == "https://scim:8443" + BASE + "/" + collection + "/" + resource_id
        client.request("GET", "/" + collection + "/" + resource_id, [404], "entra")

    person_id = results["person"]["response"]["id"]
    team_id = results["team"]["response"]["id"]
    team = client.request("GET", "/Groups/" + team_id, [200], ENABLED)
    person = client.request("GET", "/Users/" + person_id, [200], ENABLED)
    assert [row["value"] for row in team["members"]] == [person_id]
    assert [row["value"] for row in person["groups"]] == [team_id]
    print("Advertised Bulk endpoint: related creations persisted with source isolation", flush=True)

    return person_id


def check_password_assignment(client, okta_user, person_id):
    """Check password grants per source and that no response contains the credential."""
    config_path = "/ServiceProviderConfig"
    assert client.request("GET", config_path, [200], ENABLED)["changePassword"]["supported"] is True
    assert client.request("GET", config_path, [200], "okta")["changePassword"]["supported"] is False
    schema = client.request("GET", "/Schemas/" + USER, [200], ENABLED)
    field = next(field for field in schema["attributes"] if field["name"] == "password")
    assert field["mutability"] == "writeOnly" and field["returned"] == "never"
    candidate = secrets.token_urlsafe(32)
    assignment = {"schemas": [PATCH], "Operations": [{"op": "replace", "path": "password", "value": candidate}]}
    before_denied = client.request("GET", okta_user, [200], "okta")
    client.request("PATCH", okta_user, [403], "okta", assignment)
    assert client.request("GET", okta_user, [200], "okta") == before_denied
    person_path = "/Users/" + person_id
    assigned = client.request("PATCH", person_path, [200, 204], ENABLED, assignment)
    stored = client.request("GET", person_path + "?attributes=id,meta,password", [200], ENABLED)
    assert stored["id"] == person_id and "password" not in stored and "password" not in assigned
    assert candidate not in json.dumps([stored, assigned])
    control = client.request(
        "POST",
        "/Users",
        [201],
        ENABLED,
        {"schemas": [USER], "userName": "password-control", "active": True, "password": secrets.token_urlsafe(32)},
    )

    assert "password" not in control
    print("Password assignment: source grants enforced and credential excluded from responses", flush=True)
    print("field authorization and invalid JWT rejection confirmed", flush=True)


def exercise():
    """Run the scenario the command line selects, or every check of the reference host by default."""
    policy = json.loads(Path("/client/settings.json").read_text())
    context = ssl.create_default_context(cafile="/client/ca.crt")
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    client = ScimClient(policy, context)
    public_config = wait_for_host(client)
    mode = sys.argv[1:]
    if mode == ["before-activation"]:
        check_before_activation(client)
        return

    if mode == ["replay-password-removal"]:
        replay_password_removal(client)
        return

    if mode == ["remove-password"]:
        remove_password(client)
        return

    check_discovery(client, public_config)
    check_schema_discovery(client)
    check_sensitive_filter(client)
    ids = check_wire_replays(client)
    okta_user = check_okta_full_put(client, ids)
    check_okta_password_profile(client)
    check_default_member_removal(client, ids)
    check_bound_group_changes(client)
    extension, custom, custom_path, current = check_custom_extension(client)
    check_tenant_isolation(client, extension, custom, custom_path, current)
    person_id = check_bulk(client)
    check_password_assignment(client, okta_user, person_id)


if __name__ == "__main__":
    if sys.argv[1:] == ["issuer"]:
        oidc()
    else:
        exercise()
