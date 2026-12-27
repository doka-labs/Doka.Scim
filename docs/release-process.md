# Release process

## Release identity

A version and an SSH-signed annotated tag on a commit of a release line identify
a release. Examples are the version `10.0.0` and the tag `v10.0.0`. It consists
of the nine packages that `release.packages` of `.github/release-policy.json`
lists, with their symbol packages on nuget.org, and the immutable GitHub release
of the tag. That release holds the same packages, their SBOMs, the SCIM
conformance reports, the release notes and the candidate manifest.

## Qualification stages

Before the first stage, the maintainer refreshes the sources:

- the binding RFCs and their errata at the RFC Editor, as
  [D-049](decisions/D-049-apply-verified-errata-and-adopt-others-only-by-explicit-decision.md)
  requires;
- the pages of Microsoft, Okta and the database vendors that the documentation
  and the decision records cite.

The decision record that cites a source carries the date of the check. A changed
source is resolved before the public API is frozen and before the release
starts.

The stages run in this order:

1. **Preflight** (`release-preflight.yml`, called by
   `.github/workflows/release-candidate.yml`): checks that the run is on the
   head of a line that may publish the version. It also checks that
   `CHANGELOG.md` has its dated section and that tag and version are unused. It
   resumes with the publication when a complete draft exists. Started by
   `workflow_dispatch` with the version.
2. **Tests, pack and reports** (`.github/workflows/tests-*.yml`,
   `.github/workflows/pack.yml`, `.github/workflows/conformance.yml`): run every
   test project and database target with TRX results, with one workflow per
   database family. They pack the nine packages with the version and check them
   with a fresh consumer. They run the external SCIM testers against every
   profile of the reference host. The coverage gate measures the reports of
   these test jobs. Started by the preflight.
3. **Qualification** (`release-qualification.yml`): checks the TRX results of
   every test project, the toolchain of the line and the conformance reports. It
   checks the gates of `.github/release-policy.json`, here `required / Required`
   of the pull request that produced the commit and `coverage / Gate` of this
   run. It attests the qualified commit. Started after the jobs of the previous
   stage.
4. **Candidate as draft release** (`release-candidate.yml` of
   `doka-labs/workflows`): checks identity and source binding of the packages
   and the exact pins between packages that share internals. It restores each in
   an isolated consumer and verifies the Portable PDBs. It generates and
   validates an SBOM per package. It attests provenance and SBOMs and stores
   everything as a draft release. Started after the qualification.
5. **Check before the tag** (`Tag check` job of the same workflow): checks the
   changelog section, the unused tag and version again. It also checks that the
   draft holds this run's candidate and passes the publish verification. Started
   after the SBOM attestations. The maintainer runs `./eng/pre-tag-check.sh`
   twice for the same commit: before the run starts, and again right before the
   tag. The script runs the same checks without the draft, plus the pull request
   qualification and the local signing setup.
6. **Tag**: the maintainer creates the SSH-signed annotated tag of the version
   on the candidate commit in the checkout of the line. The maintainer verifies
   it with `git tag -v` and, after reading the result, pushes only that tag in a
   separate step.
7. **Approval**: a reviewer of the `nuget` environment approves the publish job.
   The job then rechecks candidate, authority, environment, release workflow and
   the signed tag and attests the admission.
8. **Publication and readback** (`release-publish` action of
   `doka-labs/workflows`): pushes the packages to nuget.org with Trusted
   Publishing. It reads them back signed with their symbols and restores them in
   an isolated consumer. It then publishes the immutable GitHub release.
   Afterwards `api-reference.yml` publishes the API reference site.

## Attestation

The first three rows exist before the tag. The release admission follows after
the tag and the approval.

| Subject | Attestation | Created by |
| --- | --- | --- |
| Qualified commit | release qualification, release line snapshot | `release-qualification.yml` |
| Each `.nupkg` and `.snupkg`, and `candidate.json` | build provenance (`https://slsa.dev/provenance/v1`) | `release-candidate.yml` |
| Each `.nupkg` | SBOM (`https://spdx.dev/Document/v2.2`) | `release-candidate.yml` |
| `candidate.json` | release admission | the publish job of `.github/workflows/release-candidate.yml` |

## Publication boundary

Everything up to the draft release is private to the repository and can be
deleted. The pushed tag is the first public and permanent step: the version
cannot be reused. The push to nuget.org is irreversible. Before it stands the
approval in the `nuget` environment. The publish job checks everything again
right before the first push.

## Recovery

- A failed preflight, test, qualification or candidate leaves at most a draft
  release; see
  [Candidate failed or draft incomplete](operations/release-publication.md#candidate-failed-or-draft-incomplete).
- A publish job that ends with the readback pending leaves the packages on
  nuget.org and the release a draft. See [Publication waits for the nuget.org
  readback](operations/release-publication.md#publication-waits-for-the-nugetorg-readback).
- A pushed tag whose publication cannot complete leaves the version taken;
  see [Tag pushed, publication not possible](operations/release-publication.md#tag-pushed-publication-not-possible).
- A published version with a defect stays on nuget.org; see
  [Faulty version on nuget.org](operations/release-publication.md#faulty-version-on-nugetorg).

## Evidence limits

- The attestations prove which workflow built which bytes from which commit,
  not that the code is free of defects.
- The tests prove the behavior of the platform matrix, not of other engines
  or operating systems.
- The external SCIM testers do not pass every check. A non-passing check that is
  not listed as a [known deviation](reference/external-testers.md) stops a
  release; a listed one appears in the reports.
- The SBOM lists the packages that the isolated consumer restored, not
  dependencies an application adds.
- The release admission proves the approval in the environment, not a review
  of the code by a second person.
