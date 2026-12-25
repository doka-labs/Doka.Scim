# Verify a release

## Prerequisites

- `git` 2.34 or later, for SSH signature verification, with OpenSSH 8.8 or
  later.
- `gh` 2.81.0 or later, for `gh attestation verify`, `gh release verify` and
  `gh release verify-asset`, signed in with `gh auth login`; any GitHub account
  is enough.
- `dotnet` 10, for `dotnet nuget verify`.
- `curl` and `unzip`.

## Verify the source identity

The commands of this and the following sections read the version from `VERSION`
and run in the cloned directory.

```sh
VERSION=10.0.0
git clone https://github.com/doka-labs/Doka.Scim.git
cd Doka.Scim
git fetch --tags origin
git show "v$VERSION^{commit}:.github/allowed_signers" > allowed_signers
git -c gpg.ssh.allowedSignersFile=allowed_signers verify-tag "v$VERSION"
```

Expected:

```text
Good "git" signature for 54367198+kdominic89@users.noreply.github.com with ED25519 key SHA256:...
```

A key that is not in the list prints `No principal matched.` and the command
fails.

## Download the release assets

```sh
mkdir release && gh release download "v$VERSION" --repo doka-labs/Doka.Scim --dir release
```

Expected in `release`:

- nine `.nupkg` and nine `.snupkg` files and an `.spdx.json` SBOM for each
  package;
- `candidate.json`, `release-notes.md`, `symbol-probes.json`,
  `coverage-evidence.json` and `quality-evidence.json`;
- the conformance reports `scim-compliance.html`,
  `scim-conformance-checks.html`, `scim-compliance-extended.html`,
  `scim-conformance-checks-extended.html` and `scim-expected-deviations.html`.

## Verify build provenance

| Expectation | Value |
| --- | --- |
| Source repository | `doka-labs/Doka.Scim` |
| Workflow and builder identity | `doka-labs/workflows/.github/workflows/release-candidate.yml`, called by `.github/workflows/release-candidate.yml` |
| Tag | `v$VERSION` |
| Commit | the commit of the tag |

```sh
for asset in release/*.nupkg release/*.snupkg release/candidate.json; do
  gh attestation verify "$asset" -R doka-labs/Doka.Scim \
    --signer-workflow doka-labs/workflows/.github/workflows/release-candidate.yml \
    --source-digest "$(git rev-parse "v$VERSION^{commit}")"
done
for package in release/*.nupkg; do
  gh attestation verify "$package" -R doka-labs/Doka.Scim \
    --signer-workflow doka-labs/workflows/.github/workflows/release-candidate.yml \
    --predicate-type https://spdx.dev/Document/v2.2
done
```

Expected: `Verification succeeded!` for each asset.

## Verify the NuGet packages

```sh
mkdir nuget
for id in Doka.Scim Doka.Scim.Protocol Doka.Scim.Testing Doka.AspNetCore.Scim \
  Doka.EntityFrameworkCore.Scim Doka.EntityFrameworkCore.Scim.MySql \
  Doka.EntityFrameworkCore.Scim.PostgreSql Doka.EntityFrameworkCore.Scim.Sqlite \
  Doka.EntityFrameworkCore.Scim.SqlServer; do
  curl --fail --location --output "nuget/$id.$VERSION.nupkg" \
    "https://www.nuget.org/api/v2/package/$id/$VERSION"
  dotnet nuget verify --all "nuget/$id.$VERSION.nupkg"
  unzip -p "nuget/$id.$VERSION.nupkg" "$id.nuspec" | grep '<repository'
done
```

Expected: for each package, `Signature type: Repository` with the subject
`CN=NuGet.org Repository by Microsoft` and no error. Also expected is a
repository element with `url="https://github.com/doka-labs/Doka.Scim"` and the
commit of the tag as `commit`.

## Verify the GitHub release

```sh
gh release verify "v$VERSION" --repo doka-labs/Doka.Scim
gh release view "v$VERSION" --repo doka-labs/Doka.Scim --json isImmutable --jq .isImmutable
for asset in release/*; do gh release verify-asset "v$VERSION" "$asset" --repo doka-labs/Doka.Scim; done
```

Expected: `Release v$VERSION verified!`, `true`, and a verified line for each
asset.

## Accept the release only when

- the tag carries a good signature of a key in `.github/allowed_signers` of its
  commit ([source identity](#verify-the-source-identity));
- every listed asset was downloaded from the release
  ([download](#download-the-release-assets));
- every package, symbol package and the manifest has provenance from the release
  workflow at the commit of the tag. Every package has an SBOM ([build
  provenance](#verify-build-provenance));
- the packages on nuget.org carry a valid repository signature and name the
  repository and commit of the tag ([NuGet
  packages](#verify-the-nuget-packages));
- the release is immutable and holds exactly the verified assets ([GitHub
  release](#verify-the-github-release)).

## Primary sources

- [GitHub CLI: gh attestation
  verify](https://cli.github.com/manual/gh_attestation_verify)
- [GitHub CLI: gh release
  verify](https://cli.github.com/manual/gh_release_verify)
- [NuGet: dotnet nuget
  verify](https://learn.microsoft.com/dotnet/core/tools/dotnet-nuget-verify)
- [SLSA 1.2: Verifying
  artifacts](https://slsa.dev/spec/v1.2/verifying-artifacts)
