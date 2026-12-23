# Private Docker provisioning example

From a restored checkout, run:

```sh
python3 samples/Doka.Scim.ReferenceHost/Docker/run.py
```

Requirements are Docker for Linux containers, the .NET SDK selected by
`global.json`, the EF CLI 10.0.16 (in the local NuGet cache or as the active CLI), Python 3.13 or later and OpenSSL 3. Docker must
already have the MariaDB 12.3.4, .NET SDK 10.0.405 (ASP.NET Core 10.0.16) and Python 3.13 Alpine image
digests listed in `run.py`. The command checks the local images before starting.
It publishes the actual reference host, checks the migration snapshot and
generates SQL from the host's checked-in EF migrations. It initializes a fresh
MariaDB database in temporary storage for each run.

The SCIM host, MariaDB, a synthetic HTTPS discovery/JWKS service and a Python
HTTP client share an internal Docker network. No ports are published. Each run
generates its own CA, TLS leaf certificates, signing key, tokens and database
credentials. The client verifies the CA, SCIM service hostname and exact leaf
certificate. ASP.NET Core authenticates the synthetic JWT using its configured
issuer and audience. MariaDB requires secure connections and its client uses
`VerifyFull` with the run's CA. Normal exit and test failures clean up the
containers, private network and temporary files. Docker administrators can
inspect running containers; use synthetic data for this example.

## What the assertions cover

- Both the anonymous client and the Okta fixture read the required fields in
  `/ServiceProviderConfig` and the advertised cursor and index support. The
  authenticated fixture sees its allowed User attribute descriptions at
  `/Schemas/{User-schema-URI}`. An anonymous request receives 401 and the
  same Okta fixture receives 404 for the Group schema.
- On `/ResourceTypes` the Okta fixture discovers only User. Its Group lookup
  returns 404 and the anonymous User lookup returns 401. The Entra fixtures
  can discover Group. One has an explicit metadata allowlist and receives
  exactly the four permitted fields.
- Two bearer subjects belong to separate provisioning sources. Each uses an
  opaque user name for a filtered lookup, creates a user, finds it again and
  changes its status. Cross-source reads return 404. Okta's documented OIN
  pathless `replace` with `value.active=false` and the Entra-style `Replace`
  with `path=active` and Boolean `false` are exercised. A SQL query confirms
  both accounts were actually persisted as inactive. The Okta fixture also
  retrieves the existing user and sends the full representation back with
  PUT, first to reactivate and then to deactivate it. Both responses and
  subsequent reads preserve the user ID, user name and display name.
- A separate Okta-profile connection has permission to assign passwords.
  The profile ignores the placeholder password that Okta sends with a
  creation, so a creation with an eight-character value succeeds. A PATCH with
  the same value fails with 400/invalidValue, and a PATCH with a permitted
  password succeeds. The creation response and an explicit password projection
  omit the value. MariaDB checks the Argon2id verifier and one journal entry
  each for the creation and the assignment.
- An email-shaped `userName` filter in a URL returns 403/sensitive for a client
  with the Default profile and is accepted from the Okta fixture. The same
  filter in a POST search is accepted.
- The Assignment extension publishes its integer `level` to the enabled
  fixture and is hidden from the Okta fixture. A user created with level 9
  is not found by `level gt 9`; after a PATCH to 10 the same filter finds
  exactly that user. A PATCH that also writes the ungranted `office` returns
  400/invalidPath, because a field without a grant does not exist for the
  client, and leaves the user unchanged, and the Okta fixture cannot read the user.
- Two tenants bind different bearer subjects to the same source name and
  create the same userName. Each gets its own ID and a single search result.
  The first tenant discovers and writes Assignment.level, the second
  Assignment.office. Cross-tenant reads and PATCH calls on known IDs return
  404. SQL checks the extension records under their tenant and source.
  Count-only GET and POST searches on an allowed extension field return
  one match. The same searches on the other field find nothing, like a
  search on an unknown attribute.
- A wrong token audience and an unauthorized attempt to change `nickName`
  are rejected.
- The first Entra-style connection uses the Default compatibility profile. Microsoft's
  `Remove` on unfiltered `members` with a value removes every member, as
  RFC 7644 section 3.5.2.2 defines for a path without a filter. After both
  members are added again, a standard filtered removal removes exactly the
  selected member. A third, separate source explicitly selects Entra.
  Before its local administrative activation it receives 503 on search
  and creation while the explicitly configured Okta client can search.
  After activation,
  the same Microsoft removal shape removes exactly the requested member.
  In both profiles, combining a valid selective removal with an invalid
  displayName replacement returns 400/invalidValue. Fresh reads verify
  the group, the user's derived membership and both resource versions.
  In each profile a rename with the group's current ETag succeeds. A removal
  using the pre-rename ETag then returns 412. A fresh read confirms both
  resources retain their state. The same removal using the new ETag succeeds
  and updates the member's groups and version.
- Two synthetic sources have Delete permission. A DELETE from the other
  source with the group's real ID and current ETag returns 404. The owning
  source deletes the group with 204 and an empty body. The next GET returns
  404 and the same ID filter changes from one result to zero. The surviving
  user keeps its other membership and that group's version stays stable.
- A client with advertised Bulk support creates a user and a group in one
  request. The group references the user's bulkId. The client checks both
  201 subresults, their locations and the persisted membership in both
  directions. A separate source in the same tenant gets 404 for both IDs.
- The enabled fixture may discover and assign User.password. Its schema
  describes the field as writeOnly and returned never. The Okta fixture
  has no password write grant, sees changePassword.supported=false and
  receives 400/invalidPath on a password PATCH to its own user. The authorized PATCH
  and an explicit GET projection omit the password. SQL confirms baseline Argon2id verifiers
  for all three assigned users. A subsequent conditional PATCH removes the
  password from one user. SQL checks that all its verifier columns are null
  and that the other user's salt and tag still produce the same digest.
  HTTP reads check the target's new version, its retained memberships and
  the control user's complete representation. After a restart of the same SCIM
  host container, the client repeats the removal with the original If-Match.
  It receives 412. A fresh GET confirms the committed ETag and SQL confirms
  the resource revision, journal count and latest journal revision stayed
  unchanged. The database and container filesystem survive this restart.

This run establishes local HTTP, authentication, authorization, TLS and database
behavior for selected payloads. Microsoft Entra and Okta provisioning services
do not participate. The production identity-provider configuration requires
separate qualification. A vendor
tenant, configured connector and a route to the SCIM HTTPS endpoint are
needed to observe what those clients send and accept. The provider and MariaDB
can stay in Docker for that test. For a direct cloud connection, expose only
the authenticated SCIM endpoint through the test environment's HTTPS ingress.
The database stays private. For a private SCIM endpoint, the vendor's
provisioning agent needs network access to that endpoint. Microsoft's agent
runs on Windows Server. Okta documents a Windows or Linux agent and specific
support conditions for on-premises provisioning. This example publishes no
ports and installs neither agent.

See [Microsoft's on-premises SCIM configuration](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/on-premises-scim-provisioning)
and [Okta's on-premises architecture and prerequisites](https://help.okta.com/en-us/Content/topics/provisioning/opp/opp-architecture.htm).

See [Microsoft Entra's SCIM endpoint tutorial](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups),
[Okta's SCIM 2.0 reference](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/)
and [RFC 7644 section 7.5.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5.2).
