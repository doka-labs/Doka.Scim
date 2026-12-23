"""Check in MariaDB what the requests of the probe have stored.

Why Python: it queries the database container from outside the .NET build, independently of the host's own data
access, and needs only the standard library.
"""

import json

from commands import capture
from containers import Network
from services import Services

SQL_CLIENT = 'MYSQL_PWD="$MARIADB_PASSWORD" exec mariadb --user=fixture --database=scim --batch --skip-column-names'

DURABLE_STATE = """SELECT VERSION(), @@require_secure_transport;
    SELECT COUNT(*) FROM Reference_ScimUsers WHERE Active=0;
    SELECT COUNT(*), COUNT(DISTINCT CASE WHEN UserName IN ('bulk-person','password-control','okta-initial')
        AND PasswordVerifier_Algorithm='argon2id' AND PasswordVerifier_AlgorithmVersion=19
        AND PasswordVerifier_MemoryKiB=19456 AND PasswordVerifier_Iterations=2 AND PasswordVerifier_Lanes=1
        AND OCTET_LENGTH(PasswordVerifier_Salt)=16 AND OCTET_LENGTH(PasswordVerifier_Tag)=32
        THEN UserName END)
    FROM Reference_ScimUsers WHERE PasswordVerifier_Algorithm IS NOT NULL;"""

INITIAL_PASSWORD_JOURNAL = """SELECT r.SourceId,r.Revision,COUNT(j.Revision) FROM Reference_ScimResources r
    JOIN Reference_ScimUsers u ON r.StorageKey=u.StorageKey
    JOIN Reference_ScimJournalEntries j ON j.StorageKey=r.StorageKey
    WHERE u.UserName='okta-initial' GROUP BY r.StorageKey,r.SourceId,r.Revision;"""

EXTENSION_ROWS = """SELECT r.TenantId,r.SourceId,a.AttributePath,
        COALESCE(a.NumberLexeme,'-'),COALESCE(OCTET_LENGTH(a.NumberOrder)>0,0)
    FROM Reference_ScimAttributeValues a JOIN Reference_ScimUsers u ON u.StorageKey=a.StorageKey
    JOIN Reference_ScimResources r ON r.StorageKey=u.StorageKey
    WHERE u.UserName='custom-user' AND a.SchemaId='urn:example:scim:schemas:extension:assignment:2.0:User'
        AND a.AttributePath IN ('level','office') ORDER BY r.TenantId;"""

CONTROL_VERIFIER = """SELECT SHA2(CONCAT(PasswordVerifier_Salt,PasswordVerifier_Tag),256)
    FROM Reference_ScimUsers WHERE UserName='password-control';"""

REMOVAL_JOURNAL = """SELECT r.Revision, COUNT(j.Revision), MAX(j.Revision)
    FROM Reference_ScimResources r JOIN Reference_ScimUsers u ON r.StorageKey=u.StorageKey
    JOIN Reference_ScimJournalEntries j ON j.StorageKey=r.StorageKey
    WHERE u.UserName='bulk-person' GROUP BY r.StorageKey,r.Revision;"""

REMOVED_VERIFIERS = """SELECT COUNT(*) FROM Reference_ScimUsers WHERE UserName='bulk-person'
    AND PasswordVerifier_Algorithm IS NULL AND PasswordVerifier_AlgorithmVersion IS NULL
    AND PasswordVerifier_RecordVersion IS NULL AND PasswordVerifier_Preparation IS NULL
    AND PasswordVerifier_Iterations IS NULL AND PasswordVerifier_Lanes IS NULL
    AND PasswordVerifier_MemoryKiB IS NULL
    AND PasswordVerifier_PepperReference IS NULL AND PasswordVerifier_PepperContext IS NULL
    AND PasswordVerifier_Salt IS NULL AND PasswordVerifier_Tag IS NULL;"""


def sql(database: str, query: str) -> str:
    """Run a query as the fixture user in the database container and return its tab-separated output."""
    output = capture("docker", "exec", "-i", database, "sh", "-ec", SQL_CLIENT, data=query.encode())

    return output.decode().strip()


def verify_stored_state(database: str) -> str:
    """Check deactivations, password verifiers, the journal and extension rows; return the MariaDB version."""
    server, inactive, verifiers = sql(database, DURABLE_STATE).splitlines()
    if not server.endswith("\t1") or inactive != "2":
        raise RuntimeError("MariaDB durable state differs")

    if verifiers != "3\t3":
        raise RuntimeError("Expected baseline verifiers on all three authorized fixture users")

    if sql(database, INITIAL_PASSWORD_JOURNAL) != "okta-password\t2\t2":
        raise RuntimeError("Expected one journal entry each for the creation and the password assignment")

    if sql(database, EXTENSION_ROWS).splitlines() != [
        "local\tentra-profile\tlevel\t10\t1",
        "second\tentra-profile\toffice\t-\t0",
    ]:
        raise RuntimeError("Unexpected tenant-scoped extension rows")

    return server.split()[0]


def verify_password_removal(network: Network, services: Services) -> None:
    """Remove a password, replay the removal after a host restart and check that only that user changed."""
    database = services.database
    control = sql(database, CONTROL_VERIFIER)
    if len(control) != 64:
        raise RuntimeError("Expected a stored verifier for the control user")

    replay: object = json.loads(network.capture_probe("remove-password"))
    (network.directory / "client/replay.json").write_text(json.dumps(replay))
    journal = sql(database, REMOVAL_JOURNAL)
    revision, entries, latest = map(int, journal.split())
    if entries <= 1 or revision != latest:
        raise RuntimeError("The journal does not end with the revision of the password removal")

    # WHY: The replay runs after a restart, so the host must answer it from stored evidence, not from memory.
    capture("docker", "restart", services.host)
    network.run_probe("replay-password-removal")
    if sql(database, REMOVAL_JOURNAL) != journal:
        raise RuntimeError("Restart replay changed the resource or its journal")

    if sql(database, REMOVED_VERIFIERS) != "1":
        raise RuntimeError("The removed password left verifier columns behind")

    if sql(database, CONTROL_VERIFIER) != control:
        raise RuntimeError("The other user's verifier changed during removal")
