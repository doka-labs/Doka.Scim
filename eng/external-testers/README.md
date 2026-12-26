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
| [compose.published.yml](compose.published.yml) | The published scim-validator image, which CI uses instead of a build |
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

## Publish the scim-validator image

Maven Central [limits clients that download the same artifacts
repeatedly](https://central.sonatype.org/faq/429-error/) and then answers with
status 429. The workflow `.github/workflows/scim-validator-image.yml` therefore
builds this image once and publishes it as a private package. CI uses the
package. A local run builds the image from its Dockerfile.

1. Change `testers/scim-validator/Dockerfile` and commit the change.
2. Push a tag `scim-validator-image-v<number>` with the next free number on that
   commit.
3. Copy the image reference with its digest from the summary of the run to
   `compose.published.yml`.
4. Update `testers/scim-validator/published.sha256` from the repository root:

   ```sh
   shasum -a 256 eng/external-testers/testers/scim-validator/Dockerfile \
     > eng/external-testers/testers/scim-validator/published.sha256
   ```

CI builds the image itself while the Dockerfile differs from that checksum, or
when the package is not available.

The workflow builds the image for amd64 and arm64. It publishes an image only
after the suite has compiled in it without a network. It refuses a number that
is already published.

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
