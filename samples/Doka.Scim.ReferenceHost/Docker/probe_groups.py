"""Check member removal, conditional changes and deletion of groups with and without the Entra binding.

Why Python: the checks run inside the probe, a SCIM client that is not built on .NET.
"""

from dataclasses import dataclass

from probe_client import ENABLED, ENTRA, ScimClient
from probe_messages import (
    USER,
    JsonObject,
    found_ids,
    group_body,
    id_of,
    patch_body,
    referenced_ids,
    search_path,
    version_of,
)


@dataclass(frozen=True)
class MemberRemoval:
    """A PATCH operation that removes one member from a group of a source."""

    source: str
    group_id: str
    member_id: str
    operation: JsonObject

    @property
    def group_path(self) -> str:
        """The path of the group that loses the member."""
        return "/Groups/" + self.group_id

    @property
    def user_path(self) -> str:
        """The path of the member."""
        return "/Users/" + self.member_id


def verify_atomic_remove(client: ScimClient, removal: MemberRemoval) -> None:
    """Check that a member removal followed by an invalid operation changes neither the group nor the user."""
    before_group = client.get(removal.group_path, removal.source, 200)
    before_user = client.get(removal.user_path, removal.source, 200)
    assert version_of(before_group) and version_of(before_user)
    assert removal.member_id in referenced_ids(before_group, "members")
    assert removal.group_id in referenced_ids(before_user, "groups")
    invalid: JsonObject = {"op": "replace", "path": "displayName", "value": 17}
    error = client.patch(removal.group_path, removal.source, patch_body(removal.operation, invalid), 400)
    assert error["scimType"] == "invalidValue"
    assert client.get(removal.group_path, removal.source, 200) == before_group
    assert client.get(removal.user_path, removal.source, 200) == before_user


def remove_with_version_check(client: ScimClient, removal: MemberRemoval) -> None:
    """Check that a removal under a stale version is refused and the same removal under the current one applies."""
    source = removal.source
    original = client.get(removal.group_path, source, 200)
    old_tag = version_of(original)
    new_name = f"{original['displayName']} renamed"
    rename = patch_body({"op": "replace", "path": "displayName", "value": new_name})
    client.patch(removal.group_path, source, rename, 200, 204, if_match=old_tag)
    current = client.get(removal.group_path, source, 200)
    assert current["displayName"] == new_name and version_of(current) != old_tag
    member = client.get(removal.user_path, source, 200)
    assert removal.group_id in referenced_ids(member, "groups")

    body = patch_body(removal.operation)
    error = client.patch(removal.group_path, source, body, 412, if_match=old_tag)
    assert error["status"] == "412"
    assert client.get(removal.group_path, source, 200) == current
    assert client.get(removal.user_path, source, 200) == member

    client.patch(removal.group_path, source, body, 200, 204, if_match=version_of(current))
    updated = client.get(removal.user_path, source, 200)
    assert "groups" not in updated or removal.group_id not in referenced_ids(updated, "groups")
    assert version_of(updated) != version_of(member)


def check_default_member_removal(client: ScimClient, entra_id: str) -> None:
    """Check member removal and field restrictions for a source without the Entra binding."""
    second_id = id_of(client.post("/Users", ENTRA, {"schemas": [USER], "userName": "second@example.test"}, 201))
    group_id = id_of(client.post("/Groups", ENTRA, group_body("Docker fixture", entra_id, second_id), 201))
    group_path = "/Groups/" + group_id
    # WHY: RFC 7644 section 3.5.2.2 removes all values for a path without a filter; only the Entra profile reads the
    # value of the operation as the members to remove.
    unfiltered = patch_body({"op": "Remove", "path": "members", "value": [{"value": second_id}]})
    client.patch(group_path, ENTRA, unfiltered, 200, 204)
    assert "members" not in client.get(group_path, ENTRA, 200)
    members: JsonObject = {"op": "add", "path": "members", "value": [{"value": entra_id}, {"value": second_id}]}
    client.patch(group_path, ENTRA, patch_body(members), 200, 204)
    assert set(referenced_ids(client.get(group_path, ENTRA, 200), "members")) == {entra_id, second_id}

    filtered: JsonObject = {"op": "remove", "path": f'members[value eq "{second_id}"]'}
    removal = MemberRemoval(ENTRA, group_id, second_id, filtered)
    verify_atomic_remove(client, removal)
    remove_with_version_check(client, removal)
    assert referenced_ids(client.get(group_path, ENTRA, 200), "members") == [entra_id]
    print(
        "Default profile: unfiltered removal removed every member; filtered removal changed only its target", flush=True
    )

    restricted = patch_body({"op": "replace", "path": "nickName", "value": "restricted"})
    error = client.patch(removal.user_path, ENTRA, restricted, 400)
    assert error["scimType"] == "invalidPath"
    assert "nickName" not in client.get(removal.user_path, ENTRA, 200)


def check_bound_group_changes(client: ScimClient) -> None:
    """Check member removal and group deletion for the source with the activated Entra binding."""
    first_id = id_of(client.post("/Users", ENABLED, {"schemas": [USER], "userName": "profile-first"}, 201))
    second_id = id_of(client.post("/Users", ENABLED, {"schemas": [USER], "userName": "profile-second"}, 201))
    group_id = id_of(client.post("/Groups", ENABLED, group_body("Bound team", first_id, second_id), 201))
    group_path = "/Groups/" + group_id
    client.get(group_path, ENTRA, 404)
    selected: JsonObject = {"op": "Remove", "path": "members", "value": [{"value": first_id}]}
    removal = MemberRemoval(ENABLED, group_id, first_id, selected)
    verify_atomic_remove(client, removal)
    remove_with_version_check(client, removal)
    assert referenced_ids(client.get(group_path, ENABLED, 200), "members") == [second_id]
    print("activated Entra binding: only the named member was removed; independent source returned 404", flush=True)
    check_group_deletion(client, group_id, second_id)


def check_group_deletion(client: ScimClient, group_id: str, member_id: str) -> None:
    """Check that only the owning source deletes the group and that its member keeps another membership."""
    retained_id = id_of(client.post("/Groups", ENABLED, group_body("Retained group", member_id), 201))
    group_path, retained_path, user_path = "/Groups/" + group_id, "/Groups/" + retained_id, "/Users/" + member_id
    original_user = client.get(user_path, ENABLED, 200)
    original_group = client.get(group_path, ENABLED, 200)
    retained_group = client.get(retained_path, ENABLED, 200)
    assert set(referenced_ids(original_user, "groups")) == {group_id, retained_id}
    search = search_path("/Groups", f'id eq "{group_id}"', startIndex=1)
    page = client.get(search, ENABLED, 200)
    assert page["totalResults"] == 1 and found_ids(page) == [group_id]

    error = client.delete(group_path, ENTRA, 404, if_match=version_of(original_group))
    assert error["status"] == "404"
    assert client.get(group_path, ENABLED, 200) == original_group
    assert client.get(user_path, ENABLED, 200) == original_user

    client.delete(group_path, ENABLED, 204, if_match=version_of(original_group))
    client.get(group_path, ENABLED, 404)
    page = client.get(search, ENABLED, 200)
    assert page["totalResults"] == 0 and not page.get("Resources")
    updated_user = client.get(user_path, ENABLED, 200)
    assert referenced_ids(updated_user, "groups") == [retained_id]
    assert version_of(updated_user) != version_of(original_user)
    assert client.get(retained_path, ENABLED, 200) == retained_group
    print("Group DELETE: foreign source denied; owning source deleted only its selected group", flush=True)
