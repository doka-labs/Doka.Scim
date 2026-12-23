"""The clients of the reference host and the operations and fields each of them is granted.

Why Python: the grants belong to the Python scripts that write the host settings of the example.
"""

from dataclasses import dataclass

USER = "urn:ietf:params:scim:schemas:core:2.0:User:"
GROUP = "urn:ietf:params:scim:schemas:core:2.0:Group:"
RESOURCE_TYPE = "urn:ietf:params:scim:schemas:core:2.0:ResourceType:"
ASSIGNMENT = "urn:example:scim:schemas:extension:assignment:2.0:User:"


def fields(prefix: str, *names: str) -> tuple[str, ...]:
    """Return the full paths of the named fields of one schema."""
    return tuple(prefix + name for name in names)


BASE_OPERATIONS = ("Read", "Search", "Create", "Patch")
USER_READ = fields(USER, "id", "schemas", "userName", "displayName", "active", "meta", "meta.version")
USER_WRITE = fields(USER, "schemas", "userName", "displayName", "active")
MEMBERSHIP_READ = (
    *fields(GROUP, "schemas", "id", "displayName", "members", "members.value", "members.type", "members.$ref"),
    *fields(GROUP, "meta", "meta.version"),
    *fields(USER, "groups", "groups.value"),
)

GROUP_WRITE = fields(GROUP, "schemas", "displayName", "members", "members.value")


@dataclass(frozen=True)
class ClientGrant:
    """What the bearer of one token subject may do in a tenant and a provisioning source."""

    subject: str
    source: str
    tenant: str = "local"
    operations: tuple[str, ...] = BASE_OPERATIONS
    read: tuple[str, ...] = USER_READ
    write: tuple[str, ...] = USER_WRITE
    resource_types: tuple[str, ...] = ("User", "Group")
    compatibility_profile: str | None = None

    def to_settings(self) -> dict[str, object]:
        """Return the client entry of the host settings; the profile is named only when it is not the default."""
        settings: dict[str, object] = {
            "Subject": self.subject,
            "Tenant": self.tenant,
            "Source": self.source,
            "ResourceTypes": self.resource_types,
            "Operations": self.operations,
            "Read": self.read,
            "Write": self.write,
            # WHY: Several clients of one tenant write the same fields. Equal ranks let the last writer win.
            "Rank": 1,
        }

        if self.compatibility_profile is not None:
            settings["CompatibilityProfile"] = self.compatibility_profile

        return settings


CLIENTS = (
    ClientGrant(
        subject="entra",
        source="entra",
        operations=(*BASE_OPERATIONS, "Delete"),
        read=(*USER_READ, *MEMBERSHIP_READ),
        write=(*USER_WRITE, *GROUP_WRITE),
    ),
    # WHY: The grant names displayName in another case to prove that field grants compare case-insensitively.
    ClientGrant(
        subject="okta",
        source="okta",
        operations=(*BASE_OPERATIONS, "Replace"),
        read=(
            *fields(USER, "id", "schemas", "userName", "active", "meta", "meta.version", "DISPLAYname"),
            GROUP + "partner:displayName",
        ),
        write=fields(USER, "schemas", "userName", "active", "DISPLAYname"),
        resource_types=("User",),
        compatibility_profile="Okta",
    ),
    ClientGrant(
        subject="okta-password",
        source="okta-password",
        read=(*USER_READ, USER + "password"),
        write=(*USER_WRITE, USER + "password"),
        compatibility_profile="Okta",
    ),
    ClientGrant(
        subject="entra-profile",
        source="entra-profile",
        operations=(*BASE_OPERATIONS, "Delete"),
        read=(
            *USER_READ,
            *MEMBERSHIP_READ,
            USER + "password",
            ASSIGNMENT + "level",
            *fields(RESOURCE_TYPE, "schemas", "name", "schema", "endpoint"),
        ),
        write=(*USER_WRITE, *GROUP_WRITE, USER + "password", ASSIGNMENT + "level"),
        compatibility_profile="Entra",
    ),
    # WHY: A second tenant reuses the source name of entra-profile to prove that tenants keep the data apart.
    ClientGrant(
        subject="other-tenant",
        source="entra-profile",
        tenant="second",
        read=(*USER_READ, ASSIGNMENT + "office"),
        write=(*USER_WRITE, ASSIGNMENT + "office"),
    ),
)
