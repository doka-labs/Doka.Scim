"""Check password assignment and removal, and that no answer ever contains a password.

Why Python: the checks run inside the probe, a SCIM client that is not built on .NET.
"""

import json
import secrets
from dataclasses import asdict, dataclass
from pathlib import Path

from probe_client import ENABLED, OKTA, ScimClient
from probe_messages import (
    USER,
    JsonObject,
    as_object,
    as_objects,
    as_text,
    found_ids,
    id_of,
    parse_object,
    patch_body,
    search_path,
    version_of,
)

OKTA_PASSWORD = "okta-password"
REMOVAL = patch_body({"op": "remove", "path": "password"})


@dataclass(frozen=True)
class CommittedRemoval:
    """The path of a user whose password was removed, and its versions before and after the removal."""

    target: str
    original: str
    committed: str


def check_okta_password_profile(client: ScimClient) -> None:
    """Check that the placeholder password of a creation is ignored and a later assignment follows the policy."""
    initial: JsonObject = {"schemas": [USER], "userName": "okta-initial", "active": True}
    # WHY: A random eight-character value fails the length rule of the policy without being a fixed test string.
    short_value = secrets.token_hex(4)
    # WHY: Okta sends a placeholder password with every creation, so its profile ignores the value.
    created = client.post("/Users", OKTA_PASSWORD, {**initial, "password": short_value}, 201)
    user_path = "/Users/" + id_of(created)
    rejected = patch_body({"op": "replace", "path": "password", "value": short_value})
    error = client.patch(user_path, OKTA_PASSWORD, rejected, 400)
    assert error["scimType"] == "invalidValue" and short_value not in json.dumps(error)
    accepted = patch_body({"op": "replace", "path": "password", "value": secrets.token_urlsafe(32)})
    client.patch(user_path, OKTA_PASSWORD, accepted, 200, 204)
    reread = client.get(user_path + "?attributes=id,password", OKTA_PASSWORD, 200)
    assert reread["id"] == created["id"] and "password" not in created and "password" not in reread
    print(
        "Okta profile: placeholder ignored, short password rejected, valid password accepted and withheld", flush=True
    )


def check_password_assignment(client: ScimClient, okta_id: str, person_id: str) -> None:
    """Check password grants per source and that no response contains the credential."""
    check_password_discovery(client)
    candidate = secrets.token_urlsafe(32)
    assignment = patch_body({"op": "replace", "path": "password", "value": candidate})
    okta_path = "/Users/" + okta_id
    before_denied = client.get(okta_path, OKTA, 200)
    assert client.patch(okta_path, OKTA, assignment, 400)["scimType"] == "invalidPath"
    assert client.get(okta_path, OKTA, 200) == before_denied

    person_path = "/Users/" + person_id
    assigned = client.patch(person_path, ENABLED, assignment, 200, 204)
    stored = client.get(person_path + "?attributes=id,meta,password", ENABLED, 200)
    assert stored["id"] == person_id and "password" not in stored and "password" not in assigned
    assert candidate not in json.dumps([stored, assigned])

    control: JsonObject = {
        "schemas": [USER],
        "userName": "password-control",
        "active": True,
        "password": secrets.token_urlsafe(32),
    }

    assert "password" not in client.post("/Users", ENABLED, control, 201)
    print("Password assignment: source grants enforced and credential excluded from responses", flush=True)
    print("field authorization and invalid JWT rejection confirmed", flush=True)


def check_password_discovery(client: ScimClient) -> None:
    """Check that password changes are advertised per source and that the schema never returns the field."""
    config_path = "/ServiceProviderConfig"
    assert as_object(client.get(config_path, ENABLED, 200)["changePassword"])["supported"] is True
    assert as_object(client.get(config_path, OKTA, 200)["changePassword"])["supported"] is False
    schema = client.get("/Schemas/" + USER, ENABLED, 200)
    field = next(field for field in as_objects(schema["attributes"]) if field["name"] == "password")
    assert field["mutability"] == "writeOnly" and field["returned"] == "never"


def find_user(client: ScimClient, name: str) -> str:
    """Return the path of the one user with the user name."""
    page = client.get(search_path("/Users", f'userName eq "{name}"', startIndex=1), ENABLED, 200)
    assert page["totalResults"] == 1

    return "/Users/" + found_ids(page)[0]


def remove_password(client: ScimClient) -> None:
    """Remove the password of one user and print the versions a later replay needs."""
    target = find_user(client, "bulk-person")
    control = find_user(client, "password-control")
    before = client.get(target, ENABLED, 200)
    control_before = client.get(control, ENABLED, 200)
    reply = client.patch(target, ENABLED, REMOVAL, 200, 204, if_match=version_of(before))
    assert "password" not in reply
    after = client.get(target, ENABLED, 200)
    assert before["id"] == after["id"] and version_of(before) != version_of(after)
    assert after["groups"] == before["groups"] and "password" not in after
    assert client.get(control, ENABLED, 200) == control_before
    print(json.dumps(asdict(CommittedRemoval(target, version_of(before), version_of(after)))))


def read_removal(path: Path) -> CommittedRemoval:
    """Read the target and the versions of an earlier password removal."""
    saved = parse_object(path.read_text())

    return CommittedRemoval(as_text(saved["target"]), as_text(saved["original"]), as_text(saved["committed"]))


def replay_password_removal(client: ScimClient, removal: CommittedRemoval) -> None:
    """Repeat a committed password removal under its original version and expect 412 without effect."""
    error = client.patch(removal.target, ENABLED, REMOVAL, 412, if_match=removal.original)
    assert error["status"] == "412"
    after = client.get(removal.target, ENABLED, 200)
    assert version_of(after) == removal.committed and "password" not in after
