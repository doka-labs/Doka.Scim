"""Build the settings document of the reference host: its clients with their field grants, limits and endpoints.

Why Python: the scripts that create the test material are Python; the document needs only the standard library.
"""

import json
from collections.abc import Sequence
from dataclasses import dataclass
from pathlib import Path

from material import AUDIENCE, ISSUER

USER = "urn:ietf:params:scim:schemas:core:2.0:User"
GROUP = "urn:ietf:params:scim:schemas:core:2.0:Group"
ENTERPRISE = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"
ASSIGNMENT = "urn:example:scim:schemas:extension:assignment:2.0:User"

# WHY: The data protection key ring seals accepted asynchronous requests and stored SETs; the host user owns this
# directory, and the playground keeps it on a volume.
KEY_DIRECTORY = "/home/app/keys"

# WHY: The provider's default search budget (10 requests, 5 more per second) answers the bursts of a tester with
# 429, which turns a run's counts into a matter of timing. These budgets admit 1000 searches per second for each
# client and for the installation.
SEARCH_RATE = {
    "Client": {"Capacity": 1000, "Replenishment": 1000, "Period": "00:00:01"},
    "Aggregate": {"Capacity": 1000, "Replenishment": 1000, "Period": "00:00:01"},
}

# WHY: scim-validator probes the Bulk 413 answer only up to a payload limit of 8 MiB and the tooMany answer only
# up to filter.maxResults 250, so the host publishes and enforces smaller limits than its defaults.
LIMITS = {"BulkMaxOperations": 1000, "BulkMaxPayloadBytes": 1048576, "DefaultPageSize": 100, "MaxPageSize": 200}

# WHY: The host grants every field explicitly. These lists name every attribute and sub-attribute of the
# reference host's resource types (ScimIdentitySchemas plus the Assignment extension), so a tester sees the
# full profile instead of a fixture's narrow grant. The gate compares them with the served /Schemas.
MULTI = ["value", "display", "type", "primary"]
USER_FIELDS = [
    "externalId",
    "userName",
    "name",
    *(
        "name." + part
        for part in ["formatted", "familyName", "givenName", "middleName", "honorificPrefix", "honorificSuffix"]
    ),
    "displayName",
    "nickName",
    "profileUrl",
    "title",
    "userType",
    "preferredLanguage",
    "locale",
    "timezone",
    "active",
    "password",
    *(
        name + suffix
        for name in ["emails", "phoneNumbers", "ims", "photos", "entitlements", "roles", "x509Certificates"]
        for suffix in ["", *("." + part for part in MULTI)]
    ),
    "addresses",
    *(
        "addresses." + part
        for part in ["formatted", "streetAddress", "locality", "region", "postalCode", "country", "type", "primary"]
    ),
]

USER_READ_ONLY = ["groups", "groups.value", "groups.$ref", "groups.display", "groups.type"]
ENTERPRISE_FIELDS = [
    "employeeNumber",
    "costCenter",
    "organization",
    "division",
    "department",
    "manager",
    "manager.value",
    "manager.$ref",
]

ENTERPRISE_READ_ONLY = ["manager.displayName"]
GROUP_FIELDS = [
    "externalId",
    "displayName",
    "members",
    "members.value",
    "members.$ref",
    "members.type",
    "members.display",
]

ASSIGNMENT_FIELDS = ["level", "office"]

# WHY: Both profiles mount the TestResource type of scim2/test-suite with its required extension
# (ReferenceConformanceTypes.cs), so its type checks run. Only the extended profile also requires an extension on
# Group, which the minimal Group creation of scim2/test-suite does not send. The grants name their fields in every
# profile; a schema the host does not mount grants nothing.
GROUP_EXTENSION = "urn:example:scim:schemas:extension:conformance:2.0:Group"
TEST_RESOURCE = "urn:ietf:params:scim:schemas:test:2.0:TestResource"
TEST_EXTENSION = "urn:ietf:params:scim:schemas:extension:test:2.0:TestResource"
TEST_FIELDS = [
    "externalId",
    "identifier",
    "caseExactString",
    "caseInsensitiveString",
    "integerAttr",
    "booleanAttr",
    "dateTimeAttr",
    "binaryAttr",
    "referenceAttr",
    "immutableAttr",
    "writeOnlyAttr",
    "requestOnlyAttr",
    "alwaysReturnedAttr",
    "multiStrings",
    "complexAttr",
    "complexAttr.sub1",
    "complexAttr.sub2",
    "complexAttr.sub3",
    "multiComplex",
    "multiComplex.value",
    "multiComplex.type",
    "multiComplex.primary",
    "uniqueString",
]

TEST_READ_ONLY = ["readOnlyAttr"]
TEST_EXTENSION_FIELDS = ["extString", "extRequired", "extInteger"]

type JsonObject = dict[str, object]


@dataclass(frozen=True)
class HostClient:
    """A client of the host with its own tenant and source, every operation and every field."""

    subject: str
    compatibility_profile: str = "Default"

    def document(self) -> JsonObject:
        """Return the client's entry of the Scim:Clients section."""
        return {
            "Subject": self.subject,
            "Tenant": self.subject,
            "Source": self.subject,
            "CompatibilityProfile": self.compatibility_profile,
            "Operations": ["Read", "Search", "Create", "Replace", "Patch", "Delete"],
            "Read": grants(read=True),
            "Write": grants(read=False),
        }


@dataclass(frozen=True)
class HostSettings:
    """The values of the host settings that differ between runs.

    security_events is the Scim:SecurityEvents section; None leaves asynchronous requests and events off.
    conformance_types is the Scim:ConformanceTypes value: True mounts both types with required extensions,
    "TestResource" only the TestResource type of scim2/test-suite, False none.
    """

    pfx_password: str
    database_password: str
    service_base: str
    clients: Sequence[HostClient]
    security_events: JsonObject | None = None
    conformance_types: bool | str = False

    def document(self) -> JsonObject:
        """Return the content of the host's appsettings.json."""
        connection = (
            f"Server=db;Database=scim;User ID=fixture;Password={self.database_password};SslMode=VerifyFull;"
            "SslCa=/config/ca.crt"
        )

        certificate = {"Path": "/config/server.pfx", "Password": self.pfx_password}

        return {
            "Logging": {"LogLevel": {"Default": "Warning"}},
            "ConnectionStrings": {"Scim": connection},
            "Authentication": {"Authority": ISSUER, "Audience": AUDIENCE},
            "Scim": self._scim_section(),
            "Kestrel": {"Endpoints": {"Https": {"Url": "https://0.0.0.0:8443", "Certificate": certificate}}},
        }

    def write(self, material: Path) -> None:
        """Write the settings for the host and the password file for the database into the material directory."""
        (material / "app/appsettings.json").write_text(json.dumps(self.document()))
        password = material / "database/password"
        password.write_text(self.database_password)
        password.chmod(0o644)

    def _scim_section(self) -> JsonObject:
        """Return the Scim section; optional parts are left out when they are not configured."""
        section: JsonObject = {
            "ServiceBase": self.service_base,
            "Clients": [client.document() for client in self.clients],
            "SearchRate": SEARCH_RATE,
            "Limits": LIMITS,
        }

        if self.security_events:
            section["SecurityEvents"] = self.security_events
            section["DataProtection"] = {"KeyDirectory": KEY_DIRECTORY}

        if self.conformance_types:
            section["ConformanceTypes"] = self.conformance_types

        return section


def grants(*, read: bool) -> list[str]:
    """Return the schema-qualified field grants for reading or writing."""
    paths = {
        USER: USER_FIELDS + (USER_READ_ONLY if read else []),
        ENTERPRISE: ENTERPRISE_FIELDS + (ENTERPRISE_READ_ONLY if read else []),
        ASSIGNMENT: ASSIGNMENT_FIELDS,
        GROUP: GROUP_FIELDS,
        GROUP_EXTENSION: ["costCenter"],
        TEST_RESOURCE: TEST_FIELDS + (TEST_READ_ONLY if read else []),
        TEST_EXTENSION: TEST_EXTENSION_FIELDS,
    }

    return [f"{schema}:{path}" for schema, names in paths.items() for path in names]
