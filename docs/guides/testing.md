# Test the application against an isolated host

Use the .NET 10 package `Doka.Scim.Testing` in application integration tests. Start an isolated Kestrel
instance with `ScimTestHost.StartAsync(configureServices, configurePipeline, cancellationToken)`. The host
listens on a loopback port over plain HTTP, without TLS. Every SCIM endpoint refuses a connection without TLS
with HTTP 403, also when the pipeline does not call `UseScimTransportSecurity()`. Register
an `IScimProxyTransportAuthority` in the test services that accepts the loopback connection, or test the
production TLS path with a host of your own that listens over HTTPS. Supply the application's own
authentication, channels, optional access resolver, database and SCIM route registrations. Allocate a separate database
or schema per test. The test owns credentials and the lifetime of externally supplied connections.

`ScimTestRequests.User()` creates a synthetic User with a unique userName. Pass it to
`ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user)`.
Send the authenticated request through `host.Client` and use
`ScimTestRequests.ReadAsync(response, HttpStatusCode.Created, cancellationToken)` to check the HTTP result.
Open a new scope through `host.Services.CreateAsyncScope()` to assert the committed local account,
field ownership and effective rights. Dispose the host with `await using`.

## External SCIM conformance runs of this repository

Three independent SCIM testers check the repository's reference host from the outside. The run needs a
checkout and Docker with Compose for Linux containers; the host, its MariaDB schema and every tester are built
in containers. From the repository root:

```sh
docker compose -f docker/conformance/compose.yml run --build --rm report
docker compose -f docker/conformance/compose.yml down --volumes
```

The first command creates a CA, TLS certificates, a token signing key and one bearer token per tester for this
run, starts MariaDB, a test token issuer and the reference host in an internal network without published ports,
and checks TLS, authentication and the field grants before the first tester starts. Each tester has its own
tenant with every operation and field of Users and Groups. The testers run one after another. Results land in
`artifacts/conformance/<CONFORMANCE_RUN>/standard/` (`local` by default): the raw output of each tester,
`summary.txt` and the two public reports under `html/`. `DOKA_SCIM_COMMIT` and `DOKA_SCIM_VERSION` name the
tested commit and version in the reports.

| Report | Content |
|---|---|
| `scim-compliance.html` | The interactive report of scim2/test-suite: its requirements of RFC 7642, 7643 and 7644 with the RFC text. |
| `scim-conformance-checks.html` | Every check of scim-validator and scim2-tester with its result and RFC reference. |

The testers are diagnostic. Their failures appear in the reports and do not fail the run or a release. The run
fails when a tester leaves no result, a result belongs to another run, or a report would contain a token or key.
A tester that stops before its first check is shown as aborted in the reports and fails the run. SKIP means a tester did not evaluate a check; it
is no decision that the requirement does not apply. The tools count in different units, so their numbers are not
added up. Only the standard profile of the reference host runs; it advertises neither asynchronous requests nor
security events, so the RFC 9967 checks are skipped.

CI runs the testers for every pull request that is not documentation-only, outside the required gate. The
release candidate runs them as `product-reports`, and the release qualification binds both reports to the
release; the quality dashboard shows them under Quality > Reports.

### Third-party tools of the run

Each tool is pinned by version or commit; each image by version and multi-platform digest in
`docker/conformance/`. The tools run only in CI and in local containers; none ships in a package.

| Tool | Version | License | Source |
|---|---|---|---|
| scimsandbox/scim-validator | commit 0f626c5a42d8 (0.1.7-SNAPSHOT) | Apache-2.0 | https://github.com/scimsandbox/scim-validator |
| scim2/test-suite | commit 3d80a46970a0 | Apache-2.0 | https://github.com/scim2/test-suite |
| scim2-tester | 0.6.6 | Apache-2.0 | https://github.com/python-scim/scim2-tester |
| scim2-cli | 0.8.0 | Apache-2.0 | https://github.com/python-scim/scim2-cli |
| scim2-client | 0.14.1 | Apache-2.0 | https://github.com/python-scim/scim2-client |
| scim2-models | 0.12.7 | Apache-2.0 | https://github.com/python-scim/scim2-models |
| Python image | python 3.13.18-slim-trixie | PSF-2.0 (Python), Debian package licenses | https://hub.docker.com/_/python |
| Maven image | maven 3.9.11-eclipse-temurin-25 | Apache-2.0 (Maven), GPL-2.0 with Classpath Exception (Temurin JDK) | https://hub.docker.com/_/maven |
| Go image | golang 1.27.4-bookworm | BSD-3-Clause | https://hub.docker.com/_/golang |
| .NET SDK and ASP.NET Core images | 10.0.405 and 10.0.16 | MIT | https://mcr.microsoft.com/en-us/artifact/mar/dotnet/sdk |
| MariaDB image | 12.3.4, the `mariadb123` test target | GPL-2.0 | https://hub.docker.com/_/mariadb |

The licenses of the tools' dependencies at their pinned versions, read from the package metadata (Python), the
module license files (Go) and the POM files of the resolved Maven repository (Java): MIT, BSD-2-Clause,
BSD-3-Clause, 0BSD, ISC, Apache-2.0, EPL-2.0 (JUnit, JaCoCo), PSF-2.0, the Unlicense, public domain (XZ for
Java), LGPL-2.1-or-later or Apache-2.0 at the user's choice (JavaParser, JNA), and public domain with BSD and GPL
parts (docutils). `scim2-tester.requirements.txt` lists every Python wheel by hash; the Go modules are checked
against the suite's `go.sum`; the Maven dependencies come from Maven Central at the versions of the validator's
`pom.xml`.
