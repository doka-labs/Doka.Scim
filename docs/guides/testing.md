# Test the application against an isolated host

Use the .NET 10 package `Doka.Scim.Testing` in application integration tests.
Start an isolated Kestrel instance with
`ScimTestHost.StartAsync(configureServices, configurePipeline,
cancellationToken)`. The host listens on a loopback port over plain HTTP,
without TLS. Every SCIM endpoint refuses a connection without TLS, also when the
pipeline does not call `UseScimTransportSecurity()`; see [Transport
security](../reference/client-authentication.md#transport-security). Register an
`IScimProxyTransportAuthority` in the test services that accepts the loopback
connection. To test the production TLS path, use a host of your own that listens
over HTTPS. Supply the application's own authentication, channels, optional
access resolver, database and SCIM route registrations. Allocate a separate
database or schema per test. The test owns credentials and the lifetime of
externally supplied connections.

`ScimTestRequests.User()` creates a synthetic User with a unique userName. Pass
it to `ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users",
UriKind.Relative), user)`. Send the authenticated request through `host.Client`
and use `ScimTestRequests.ReadAsync(response, HttpStatusCode.Created,
cancellationToken)` to check the HTTP result. Open a new scope through
`host.Services.CreateAsyncScope()` to assert the committed local account, field
ownership and effective rights. Dispose the host with `await using`.

`eng/package-consumer/AccountUsage.cs` is a complete example. It changes
`active` and a group membership over SCIM and checks the local account after
each answer. A security lock and a local override outlast an activation. The
application keeps its own right when the group right ends. The package check
runs it on each engine a second time with an account host that ignores the
status. SCIM still answers 200 there, and the check of the local account fails.

The package builds requests, checks the HTTP status and returns the body. It
does not read the application's database, does not know its account rules and
does not compare a SCIM answer with the local state. These expectations belong
in the application's own test.

## Run the external conformance testers

Four external SCIM testers check the repository's reference host from the
outside. The run needs a checkout and Docker with Compose for Linux containers;
the host, its MariaDB schema and every tester are built in containers. From the
repository root:

```sh
docker compose -f eng/external-testers/compose.yml run --build --rm report
docker compose -f eng/external-testers/compose.yml down --volumes
CONFORMANCE_PROFILE=extended docker compose -f eng/external-testers/compose.yml run --build --rm report
CONFORMANCE_PROFILE=extended docker compose -f eng/external-testers/compose.yml down --volumes
CONFORMANCE_PROFILE=entra docker compose -f eng/external-testers/compose.yml run --build --rm report
CONFORMANCE_PROFILE=entra docker compose -f eng/external-testers/compose.yml down --volumes
```

The run creates a CA, TLS certificates, the signing keys and one bearer token
per tester for this run. It starts MariaDB, a test token issuer, a SET receiver
and the reference host in an internal network without published ports. It checks
TLS, authentication and the field grants before the first tester starts. Each
tester has its own tenant with every operation and field of Users and Groups.
The testers run one after another against one of three profiles of the same
host image:

| Profile | Host settings | Profile check before the testers |
|---|---|---|
| `standard` (default) | No `Scim:SecurityEvents`; `Scim:ConformanceTypes` `TestResource` mounts the TestResource type of scim2/test-suite; `Scim:Limits` with a Bulk payload of 1 MiB and a maximum page size of 200 | Discovery advertises no `securityEvents`; a POST with `Prefer: respond-async` returns 201 and the user is stored. |
| `extended` | `AsyncRequest` `request`, one push feed for the checker's tenant, the same `Scim:Limits`, and `Scim:ConformanceTypes` `true`: Group with a required extension and the TestResource type of scim2/test-suite | Discovery advertises `asyncRequest` `request` and the feed's event types. The POST returns 202 with `Set-Txn` and `Location`. The requester fetches the signed completion and the stored user. A client of another tenant gets 404 and an anonymous caller 401 at the `Location`. The receiver acknowledged and verified the create notice of that user. |
| `entra` | The settings of `standard`; scim-validator, scim2-tester and scim2/test-suite use clients with the Entra compatibility profile, which `activate-entra` activates before the first request | The checks of `standard`. |

A failed profile check fails the run, because the counts of the testers say
nothing about a profile that is not in place. Each profile is its own compose
project. Results land in
`artifacts/conformance/<CONFORMANCE_RUN>/<CONFORMANCE_PROFILE>/` (`local` by
default). They are the raw output of each tester, the profile check, and
`summary.json` with every non-passing, skipped and untested check and its
reason. `summary.txt` holds the counts and the deviations nobody has judged yet,
and `html/` the three public reports. `DOKA_SCIM_COMMIT` and `DOKA_SCIM_VERSION`
name the tested commit and version in the reports.

| Report | Content |
|---|---|
| `scim-compliance.html` | The interactive report of scim2/test-suite: its requirements of RFC 7642, 7643 and 7644 with the RFC text. |
| `scim-conformance-checks.html` | The results of every tester, grouped by capability, with the explanation of each check that does not pass. Then the profile checks and every check with its result and RFC reference. |
| `scim-expected-deviations.html` | Why checks do not pass: every reason with its RFC text and the checks it explains, for every profile. |

The release publishes the first two reports of the standard and the extended
profile; the extended ones carry the suffix `-extended`. The third report covers
every profile and is published once. The reports of the entra profile stay with
the raw results of the run. [External SCIM testers](../reference/external-testers.md) shows
the same reasons in this documentation.

A non-passing check that is listed as a known deviation does not fail the run.
The run fails when a non-passing check is not listed or a tester leaves no
result. It also fails when a check that
`eng/external-testers/report/passing-checks.json` lists as passing leaves no
result. The same holds when a result belongs to another run, or a report would
contain a token or key. A tester that stops before its first check is shown as
aborted in the reports and fails the run. SKIP means a tester did not evaluate a
check; it is no decision that the requirement does not apply. The tools count in
different units, so their numbers are not added up. The standard profile
advertises neither asynchronous requests nor security events. There,
scim-validator skips its RFC 9967 checks. The extended profile runs them, and
`summary.json` names the reason of every check that a tester still skips. In the
extended profile a Group needs the required conformance extension. A tester that
creates groups without it therefore receives 400 for those writes. scim2-tester
gets the host's ServiceProviderConfig without `securityEvents` as its discovery
input. Its scim2-models version rejects that RFC 9967 attribute. Its own
ServiceProviderConfig check still reads the full document, and the report notes
the change.

The Okta spec test is the SCIM 2.0 test file Okta publishes for the BlazeMeter
Runscope service. The run downloads the file at build time, checks its SHA-256
and sends its 12 requests with
`eng/external-testers/testers/okta-spec-test/okta_spec_test.py`, so it needs no
account. Its client uses the Okta compatibility profile in every run, because
the test looks users up by email address through GET. The other testers use no
compatibility profile in the `standard` and `extended` runs, and the Entra
profile in the `entra` run. The
script creates the one user Okta asks for and leaves out the pauses between the
requests. It does not run the JavaScript of the Groups request, which only logs.
A passing run shows that the published test passes; it does not replace a test
with an Okta organization.

### Update the known deviations

`eng/external-testers/report/known-deviations.json` lists every non-passing
result that is expected, so a red check of a tester is either explained there or
is a defect of Doka.Scim. Each entry names the tester, the check ID, the
profiles, the expected result (FAIL, WARN or SKIP) and the ID of a reason.
`reasons` states each reason once, with a title and a category. A reason quotes
the RFC lines with their exact text and lists further sources with their
retrieval date. `measurement` states what was measured for its checks. A reason
also names the decision record where one applies, and the upstream issue once it
exists. The check ID is the requirement ID for scim-validator (for example
`RFC7644-3.14-d7fe9f`). It is the check name for scim2-tester (for example
`check_add_attribute[User][locale]`) and the request note for the Okta spec
test. For scim2/test-suite it is the requirement ID (for example
`RFC7643-3.1-L940`).

| Category | Meaning |
|---|---|
| `tester-defect` | The tester or its client library has a bug. |
| `invalid-test-data` | The tester sends values the RFC forbids; the rejection is the correct answer. |
| `tester-assumption` | The tester expects behavior the RFC does not require or that contradicts it. |
| `tester-limit` | The tester cannot reach a feature the host offers, for example an attribute outside User and Group. |
| `may-not-used` | The check needs an optional feature that the profile does not use. |
| `adr-decision` | The RFC leaves the behavior open and a decision record chooses it. |
| `environment-tradeoff` | The conformance environment deliberately differs from a production host. |

How to read the reports: `scim-conformance-checks.html` shows the results of
every tester, then the checks by capability: the passed ones first, then the
others. Each check that did not pass is marked "Explained", with a link to its
explanation, or "Not explained". `scim-expected-deviations.html` holds the
reason, the quoted RFC text and the sources of each listed row.
`scim-compliance.html` is the unchanged report of scim2/test-suite, so it shows
its listed rows as failed. A red banner in `scim-conformance-checks.html` names
every non-passing result that the file does not list. It also names every entry
that no longer matches the run, because its check passed, returned another
result, or did not run. `summary.txt` ends with the line `known deviations: <n>
non-passing rows listed as expected, <n> not listed, <n> stale entries` followed
by one `UNLISTED` or `STALE` line per finding; `summary.json` carries the same
lists under `knownDeviations`. An `UNLISTED` row fails the run with exit code 1,
after the reports are written. A `STALE` entry does not.

How to update the file after a run:

1. Investigate every `UNLISTED` row before anything else. Fix Doka.Scim when the
   RFC requires the behavior the check expects. Add an entry only when the
   tester is wrong, sends invalid data, cannot reach the feature, or checks an
   optional feature. Quote the RFC lines that say so.
2. Remove an entry reported as `STALE` because its check passed, and re-examine
   one whose check returned another result.
3. Keep one entry per check and result. List every profile in `profiles` when
   the reason is the same, and add a separate entry when the reason differs per
   profile. Use an existing reason when it applies; a reason without an entry
   stops the report.
4. Set `issue` of the reason to the upstream issue once it is filed, and rerun
   the profile to confirm the counts.
5. Run `python3 eng/external-testers/report/reason_page.py`, which writes
   [External SCIM testers](../reference/external-testers.md) again, and commit
   the page with the file.

CI runs the testers for every pull request that is ready for review and not
documentation-only, outside the required gate. The release candidate runs them
as `product-reports`, and the release qualification binds the five reports to
the release. The quality dashboard shows them under Quality > Reports.

A pull request that changes only the Python files in
`eng/external-testers/report`, the report titles or their order in
`.github/quality-dashboard.json`, or documentation next to them skips the
product tests and packages. `reduced` in `.github/change-scope.json` names these
files. A change of `known-deviations.json` or `passing-checks.json` runs the
full checks.

A link in a report opens on the site only when `reportLinkHosts` in
`.github/quality-dashboard.json` lists its host. Add the host when a reason
links to a new one.

### Update the passing checks

`eng/external-testers/report/passing-checks.json` lists the checks that pass,
per tester and profile. A tester that stops running a check reports nothing
about it, so only this list shows the loss. `summary.txt` then names the check
as `MISSING`, and the run fails. A passing check that is not in the list yet
does not fail the run; `summary.txt` counts these checks. Repeat the runs after
a change of a tester or of the listed deviations. Run all three profiles with
the same `CONFORMANCE_RUN` and write the file again:

```sh
python3 eng/external-testers/report/passing_checks.py artifacts/conformance/local
```

### Prove that the testers find a defect

A green run counts only when the testers catch wrong answers. Repeat this
counter-proof after a new version of a tester, in a copy of the repository:

1. Break one behavior of the provider, for example return 200 instead of 201 for
   a created resource.
2. Run the standard profile. It must end with exit code 1 and name `UNLISTED`
   rows of each tester that checks the behavior.
3. Discard the copy.

Last run on 2026-12-24 with a created resource answered 200, standard profile,
exit code 1:

| Tester | Passed | Rows named `UNLISTED` | Checks that passed before and gave no result |
| --- | --- | --- | --- |
| scim-validator | 132 of 474 | 272 | 0 |
| scim2-tester | 38 of 89 | 25 | 76 |
| scim2-test-suite | 45 of 137 | 87 | 6 |
| okta-spec-test | stopped at its setup | 0 | 12 |

### Review the third-party tools

Each tool is pinned by version or commit; each image by version and
multi-platform digest in `eng/external-testers/`. The tools run only in CI and
in local containers; none ships in a package.

| Tool | Version | License | Source |
|---|---|---|---|
| scimsandbox/scim-validator | commit 0f626c5a42d8 (0.1.7-SNAPSHOT) | Apache-2.0 | https://github.com/scimsandbox/scim-validator |
| scim2/test-suite | commit 3d80a46970a0 | Apache-2.0 | https://github.com/scim2/test-suite |
| scim2-tester | 0.6.6 | Apache-2.0 | https://github.com/python-scim/scim2-tester |
| scim2-cli | 0.8.0 | Apache-2.0 | https://github.com/python-scim/scim2-cli |
| scim2-client | 0.14.1 | Apache-2.0 | https://github.com/python-scim/scim2-client |
| scim2-models | 0.12.7 | Apache-2.0 | https://github.com/python-scim/scim2-models |
| Okta SCIM 2.0 spec test | SHA-256 688d2a0528c3 | No license stated; downloaded at build time, not redistributed | https://developer.okta.com/docs/guides/scim-provisioning-integration-prepare/main/ |
| Python image | python 3.13.18-slim-trixie | PSF-2.0 (Python), Debian package licenses | https://hub.docker.com/_/python |
| Maven image | maven 3.9.11-eclipse-temurin-25 | Apache-2.0 (Maven), GPL-2.0 with Classpath Exception (Temurin JDK) | https://hub.docker.com/_/maven |
| Go image | golang 1.27.4-bookworm | BSD-3-Clause | https://hub.docker.com/_/golang |
| .NET SDK and ASP.NET Core images | 10.0.405 and 10.0.16 | MIT | https://mcr.microsoft.com/en-us/artifact/mar/dotnet/sdk |
| MariaDB image | 12.3.4, the `mariadb123` test target | GPL-2.0 | https://hub.docker.com/_/mariadb |

These are the licenses of the tools' dependencies at their pinned versions. They
were read from the package metadata (Python), the module license files (Go) and
the POM files of the resolved Maven repository (Java): The licenses are MIT,
BSD-2-Clause, BSD-3-Clause, 0BSD, ISC, Apache-2.0, EPL-2.0 (JUnit, JaCoCo),
PSF-2.0 and the Unlicense. Some parts are in the public domain (XZ for Java).
JavaParser and JNA are under LGPL-2.1-or-later or Apache-2.0 at the user's
choice. Docutils is in the public domain with BSD and GPL parts.
`scim2-tester.requirements.txt` lists every Python wheel by hash. The Go modules
are checked against the suite's `go.sum`. The Maven dependencies come from Maven
Central at the versions of the validator's `pom.xml`.

## Create a local coverage report

Every test project can measure which lines and branches of the shipped packages
its tests run. `tests/Shared/testconfig.json` names the measured assemblies and
the format. An ordinary test run measures nothing; only the switch `--coverlet`
starts the measurement:

```sh
dotnet test --project tests/Doka.Scim.Tests --configuration Release \
  --results-directory artifacts/coverage/core -- --coverlet
dotnet tool restore
dotnet reportgenerator '-reports:artifacts/coverage/*/coverage.cobertura.*.xml' \
  '-targetdir:artifacts/coverage-report' '-reporttypes:Html'
```

Open `artifacts/coverage-report/index.html`. It shows the covered lines and
branches of each class in its source.

Measure further projects before the last command, each with its own results
directory below `artifacts/coverage`. The report then combines them. Delete
`artifacts/coverage` before a new measurement, because the report reads every
file it finds there.

A covered line was executed, which does not prove that a test checks its result.
CI does not use this report. It checks the thresholds in
`.github/coverage-policy.json`; [Contributing](../../CONTRIBUTING.md) names the
command.

## Check the Python scripts

The conformance run, the package qualification and the table generators are
Python scripts. CI checks every one of them with the linter and formatter ruff
and the type checker pyright in strict mode. The same check runs locally with
Python 3.13 or later and Node.js:

```sh
eng/python-checks/run.sh
```

`pyproject.toml` holds the settings. The script installs both tools at their
pinned versions into `artifacts/python-checks` and nothing globally; neither
ships in a package.

| Tool | Version | License | Source |
|---|---|---|---|
| ruff | 0.17.8 | MIT | https://github.com/astral-sh/ruff |
| pyright | 1.1.414 | MIT | https://github.com/microsoft/pyright |
