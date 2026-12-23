# External testers

This folder runs four SCIM testers that Doka.Scim did not write against the
repository's reference host and turns their results into HTML reports.
[Run the external conformance testers](../../docs/guides/testing.md#run-the-external-conformance-testers)
describes the commands, the two host profiles, the reports and the update of the
known deviations.

## Layout

| Path | Content |
| --- | --- |
| [compose.yml](compose.yml) | The run: the order of the services, the four testers and the report |
| [fixture.py](fixture.py) | One client, tenant and token per tester, for this run only |
| [check_profile.py](check_profile.py) | Proof that the host profile is in place before the first tester starts |
| [testers/](testers/) | One folder per tester with its pinned image, and `run-tester.sh`, which starts a tester and records its result |
| [report/](report/) | The result reader, the HTML pages and `known-deviations.json`, the judged non-passing results |

[External SCIM testers](../../docs/reference/external-testers.md) explains the
checks that do not pass.

The host itself is not part of this folder. Its image, database, token issuer,
event receiver and readiness check are in
[samples/Doka.Scim.ReferenceHost/Docker/host](../../samples/Doka.Scim.ReferenceHost/Docker/host/compose.yml),
because the [playground](../../samples/Doka.Scim.Playground/README.md) starts the
same host.

## Add a tester

1. Create `testers/<name>/Dockerfile` with the image and the tool pinned by
   digest, commit or hash.
2. Add its client to `fixture.py` and its command to `testers/run-tester.sh`.
3. Add its service to `compose.yml`, between the last tester and `report`.
4. Read its results in `report/tester_results.py`, and judge every non-passing
   result as the guide describes.
5. Add its folder to the `docker` entry of `.github/dependabot-template.yml` and
   its license to the
   [table of third-party tools](../../docs/guides/testing.md#review-the-third-party-tools).
