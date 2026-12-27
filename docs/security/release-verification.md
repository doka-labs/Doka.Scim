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

Two chains of trust exist. The publish job reads the allowed signers and the
release policy from the current head of the protected branch `main`, not from
the tagged commit. This protects the project from publishing with a key it
withdrew. A consumer cannot rely on that check alone, because it runs in the
same GitHub account that the consumer wants to verify. The following steps are
the consumer's own chain.

The tag proves who made the release only when the signer list comes from a
source you already trust. The file `.github/allowed_signers` in the release
under test does not prove it, because whoever could replace the release could
replace the file as well. Two pages of the same GitHub account do not confirm
each other either.

Keep your own signer list outside the clone, for example in
`~/.config/doka-scim/allowed_signers`:

1. **First release.** Print the key of the repository and its fingerprint:

   ```sh
   VERSION=10.0.0-rc.1
   git clone https://github.com/doka-labs/Doka.Scim.git
   cd Doka.Scim
   git fetch --tags origin
   git show "v$VERSION^{commit}:.github/allowed_signers" | grep -v '^#' > candidate_signers
   cut -d' ' -f2- candidate_signers | ssh-keygen -lf -
   ```

   Ask the maintainer to confirm the fingerprint over a path that does not
   depend on the GitHub account, such as a contact you already know. Only then
   copy the confirmed line into your list. If you have no such path, the tag
   shows only that the holder of the listed key signed it, not who that is.
2. **Every later release.** Use your list and never replace it with the file of
   the release.
3. **New or withdrawn key.** When the file of a release differs from your list,
   stop. Confirm the change over the same separate path before you edit your
   list. A signature with the old key does not confirm it when that key may be
   compromised. Remove a withdrawn key, so that it no longer counts.

Verify the tag against your list:

```sh
git -c gpg.ssh.allowedSignersFile="$HOME/.config/doka-scim/allowed_signers" verify-tag "v$VERSION"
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
    --source-digest "$(git rev-parse "v$VERSION^{commit}")" \
    --predicate-type https://spdx.dev/Document/v2.2
done
```

Expected: `Verification succeeded!` for each asset.

## Verify the qualification and the admission

| Attestation | Artifact | Signing workflow | Made |
| --- | --- | --- | --- |
| Release qualification | `git-tree-<tree>.txt`, which holds the ID of the Git tree of the commit | `doka-labs/workflows/.github/workflows/release-qualification.yml` | before the candidate |
| Release line snapshot | the same file | the same workflow | before the candidate |
| Release admission | `candidate.json` | `doka-labs/Doka.Scim/.github/workflows/release-candidate.yml` | after the tag and the approval, before the first package is pushed |

The file of the first two is not a release asset. The commands create it from
the tag, so a match proves that the qualification covers this source:

```sh
commit="$(git rev-parse "v$VERSION^{commit}")"
tree="$(git rev-parse "v$VERSION^{tree}")"
predicates=https://github.com/doka-labs/workflows/blob/main/docs/predicates
printf '%s\n' "$tree" > "git-tree-$tree.txt"

gh attestation verify "git-tree-$tree.txt" -R doka-labs/Doka.Scim \
  --signer-workflow doka-labs/workflows/.github/workflows/release-qualification.yml \
  --source-digest "$commit" --predicate-type "$predicates/release-qualification-v1.md" \
  --format json --jq '.[].verificationResult.statement.predicate
    | {repository, version, commit, tree, qualificationOnly: .snapshot.qualificationOnly}'
gh attestation verify "git-tree-$tree.txt" -R doka-labs/Doka.Scim \
  --signer-workflow doka-labs/workflows/.github/workflows/release-qualification.yml \
  --source-digest "$commit" --predicate-type "$predicates/release-line-snapshot-v1.md" \
  --format json --jq '.[].verificationResult.statement.predicate
    | {repository, sourceRef, channel, stateAtQualification, qualificationOnly}'
gh attestation verify release/candidate.json -R doka-labs/Doka.Scim \
  --signer-workflow doka-labs/Doka.Scim/.github/workflows/release-candidate.yml \
  --source-digest "$commit" --predicate-type "$predicates/release-admission-v1.md" \
  --format json --jq '.[].verificationResult.statement.predicate
    | {repository, version, tag, tagObject, commit, tree}'
git rev-parse "v$VERSION"
```

Expected: every command ends without an error, and

- the qualification has one entry with your version, the commit and tree of the
  tag, and `"qualificationOnly":false`. An entry with `true` comes from a run
  that may not publish and does not count;
- the snapshot has an entry with `"sourceRef":"refs/heads/main"`,
  `"stateAtQualification":"active"` and `"qualificationOnly":false`;
- the admission names the version, the tag, the commit and the tree, and its
  `tagObject` equals the last line, the ID of the signed tag itself.

An attestation proves which workflow made a statement about which artifact and
commit. It does not replace the signature of the tag.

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

- the tag carries a good signature of a key in your own signer list, whose
  fingerprint was confirmed over a separate path ([source
  identity](#verify-the-source-identity));
- every listed asset was downloaded from the release
  ([download](#download-the-release-assets));
- every package, symbol package and the manifest has provenance from the release
  workflow at the commit of the tag. Every package has an SBOM ([build
  provenance](#verify-build-provenance));
- the qualification names this version, commit and tree, the release line
  snapshot names `refs/heads/main` as an active line, and the admission names
  this version, tag, commit and tree. Neither the qualification nor the snapshot
  names the tag ([qualification and
  admission](#verify-the-qualification-and-the-admission));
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
