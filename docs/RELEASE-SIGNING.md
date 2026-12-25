# Agent-X - Signed Release Process

Covers QA findings **AX-QA-001** (the public v2.1.1 asset predated the security remediation)
and **AX-QA-007** (distributed binaries are unsigned).

`scripts/build-installers.ps1` publishes Agent-X from current source and compiles the SLIM and
OFFLINE Inno Setup installers. It also enforces a provenance gate, Authenticode-signs and
timestamps the artifacts when it is given a certificate, verifies the signatures, and records
SHA-256 sums.

**Status, December 2026:** the latest published installer is 2.1.1. It was published before either
signing layer below existed. No installer for a later version has been published. This document is
the process for the next one.

## The two signing layers

Agent-X uses **two complementary signatures**, each answering a different question:

| | Layer 1 - Authenticode | Layer 2 - Keyless provenance |
|---|---|---|
| **Answers** | "Can Windows trust this publisher?" | "Is this file the one this repository released, unmodified?" |
| **Tool** | `signtool` (this script) | `cosign` (CI) |
| **Where it runs** | **GitHub Actions** (`release-installer.yml`), after the maintainer approves it; or on the maintainer's computer | **GitHub Actions** (`release-provenance.yml`) |
| **Key material** | A real code-signing certificate, whose key stays in Azure | **None** - an ephemeral certificate from Fulcio, for the GitHub OIDC identity |
| **Visible to** | Every Windows user (removes SmartScreen "Unknown Publisher") | Anyone who runs `cosign verify-blob` |
| **Recorded in** | The signature + RFC-3161 timestamp | The public **Rekor** transparency log |

They are not substitutes. Authenticode names the publisher to Windows, which the install warning
depends on; cosign/Rekor lets anyone check the released file. The rest of this document
covers Layer 1; Layer 2 is described under
[CI keyless provenance](#layer-2---ci-keyless-provenance-cosign--rekor) below.

> **Where the certificate comes from.** Agent-X signs with Azure Artifact Signing (formerly Trusted
> Signing). [`SIGNPATH-APPLICATION.md`](SIGNPATH-APPLICATION.md) describes another way, a free
> certificate for open-source projects. Layer 2 (cosign/Rekor) needs no certificate.

## Layer 1 - Authenticode

### Make a release on GitHub

`.github/workflows/release-installer.yml` builds and signs the SLIM installer on a fresh Windows
machine, installs it there, starts the app, removes it, and drafts the release.

1. Put a tag `vX.Y.Z` on `main`. It must be the version in `Directory.Build.props`, and
   `docs/vX.Y.Z-RELEASE-NOTES.md` must exist.
2. Start **Release Installer (signed)** for that tag: on the Actions page, or with
   `gh workflow run release-installer.yml --ref vX.Y.Z`. Started from `main` it is a rehearsal and
   drafts nothing.
3. Approve the run. Until then the job waits and cannot sign.
4. Look at the picture of the first start, which the run keeps, and at the draft. Publish the draft.
   That starts Layer 2.

**What guards the signing.** The job runs in the GitHub environment `release`, which only the
maintainer approves and only `main` and `v*` tags may use. Azure trusts the short-lived identity that
GitHub gives a job of that environment, so there is no password or key to steal. The identity
(`agentx-github-release`, a managed identity) has one right: to sign with this one certificate
profile. The job cannot write to the repository, and every action it runs is pinned to a commit.

The rest of this section is for a build on a computer of your own, which the OFFLINE installer needs.

### Prerequisites

- **Inno Setup 6** (`ISCC.exe`) on PATH or in its default install location.
- **`signtool.exe`**, from the Windows SDK or from the build tools package that every build of the app
  restores. The script finds either.
- A **code-signing certificate**, one of:
  - **Azure Artifact Signing** (what Agent-X uses): the key stays in Azure, and no secret is stored on
    the computer or typed on the command line;
  - a certificate in the Windows certificate store, referenced by its **thumbprint**;
  - a **PFX** file + password.

### Set up Azure Artifact Signing (once per computer)

1. Install the add-on for `signtool` and the Azure CLI. The add-on needs the .NET 8 runtime.

   ```powershell
   winget install -e --id Microsoft.Azure.ArtifactSigningClientTools
   winget install -e --id Microsoft.AzureCLI
   ```

2. Sign in with `az login`. The account needs the role **Artifact Signing Certificate Profile Signer**
   on the signing account or its certificate profile.
3. Write a JSON file outside the repository. The endpoint must be the one of the region the signing
   account is in; a wrong one ends in "403 Forbidden".

   ```json
   {
     "Endpoint": "https://<region>.codesigning.azure.net",
     "CodeSigningAccountName": "<signing account>",
     "CertificateProfileName": "<certificate profile>"
   }
   ```

### Build + sign (release)

Using Azure Artifact Signing:

```powershell
scripts/build-installers.ps1 -Profiles both -RequireSign `
    -AzureSigningMetadata C:\path\to\agentx-signing.json
```

The script then uses Microsoft's time stamp server. These certificates are valid for three days, and
the time stamp is what keeps a signature valid after that.

Using a cert-store certificate:

```powershell
scripts/build-installers.ps1 -Profiles both -RequireSign `
    -CertificateThumbprint <THUMBPRINT> `
    -TimestampUrl http://timestamp.digicert.com
```

Using a PFX file:

```powershell
scripts/build-installers.ps1 -Profiles both -RequireSign `
    -CertificatePath C:\path\to\codesign.pfx -CertificatePassword <PWD>
```

`-RequireSign` makes a missing certificate a hard error, so a release run can never silently
produce unsigned artifacts. It also refuses `-SkipPublish`, because nobody can say which source an
existing publish folder came from. Omit the certificate parameters for an unsigned **dev** build (a
loud warning is printed and the artifacts must not be published).

### What the script enforces

1. **Only this run's files.** The publish folder is emptied before publishing, so no file of an
   earlier publish is packed. Only the installers this run compiled are signed and listed; those
   of earlier runs stay in `installer-output` as they are.
2. **Provenance (AX-QA-001).** After publishing, it asserts the published `AgentX.Core.dll`
   contains the security types `LocalApiSecurity` and `ResolveContainedPath`. If they are absent
   the build aborts - this is exactly the regression that shipped in the public v2.1.1 asset,
   which was built from stale source. The source commit is printed.
3. **Signing + timestamp (AX-QA-007).** `AgentX.App.exe`, the two libraries that hold the program
   (`AgentX.App.dll`, `AgentX.Core.dll`) and the installers of this run are signed with SHA-256 and an
   RFC-3161 timestamp, so signatures stay valid after the certificate expires.
4. **Verification.** Every signed file is checked with `Get-AuthenticodeSignature`; any status
   other than `Valid`, or a signature without a time stamp, aborts the build.
5. **Hashes.** `installer-output/SHA256SUMS.txt` records the SHA-256 of each installer this run
   built plus the source commit (and says so when there were uncommitted changes), for the release
   notes. A release that offers both installers needs both from one run (`-Profiles both`), because
   the manifest is written anew each time.

`scripts/publish-offline-installer.ps1` uploads the OFFLINE installer to Cloudflare R2. It stops
unless the file has a valid signature and `SHA256SUMS.txt` beside it lists exactly that file, and it
hands the R2 credentials to rclone in its environment, not on the command line. `-DryRun` makes the
checks and uploads nothing.

### What CI does without the certificate

Build, tests, coverage, formatting, the dependency and locale audits, the Android build, and Layer 2
below. None of these can sign as the publisher.

## Release checklist (from the QA audit)

1. Stop distributing the existing unsigned v2.1.1 asset.
2. Build with `release-installer.yml`, or from a clean checkout of current `main` (no `-SkipPublish`)
   with `-RequireSign`.
3. Confirm the provenance gate passed and signatures verified `Valid`.
4. Publish `SHA256SUMS.txt`, the source commit, and a release note explaining that the prior
   asset did not contain the security remediation.
5. Smoke-test the signed installer on a clean Windows profile (`release-installer.yml` does, with
   `scripts/test-installer.ps1`) and on a representative legacy-upgrade database before upload.

## Layer 2 - CI keyless provenance (cosign + Rekor)

`.github/workflows/release-provenance.yml` adds supply-chain provenance **in CI, with no secret and
no long-lived key**. When a GitHub Release is published (or via manual `workflow_dispatch` for a
tag), the workflow:

1. Downloads `SHA256SUMS.txt` from the release (written by `build-installers.ps1`).
2. Runs `cosign sign-blob` on it using GitHub's **ambient OIDC token** (`id-token: write`). Sigstore
   **Fulcio** issues an ephemeral certificate bound to the workflow identity
   (`https://github.com/Git-Rocky-Stack/Agent-X/.github/workflows/release-provenance.yml@<ref>`), and
   the signature is recorded in the public **Rekor** transparency log.
3. Self-verifies the signature, then uploads `SHA256SUMS.txt.sig` and `SHA256SUMS.txt.pem` back to
   the release as assets.

**Why sign the manifest, not each installer.** `SHA256SUMS.txt` lists the SHA-256 of both the SLIM
installer (GitHub asset) and the OFFLINE installer (on Cloudflare R2). Signing the one small
manifest transitively proves the integrity of **every** artifact - including the R2-hosted one CI
never downloads - and keeps the job fast. The chain is: *cosign proves that the manifest is authentic,
and the manifest's hash proves that your download is authentic.*

This layer needs no certificate, so it does not depend on Layer 1. It needs a release that carries
`SHA256SUMS.txt`: a release without any files has nothing to sign and the workflow stops there, and a
release with files but without the manifest fails.

## Verifying a download

For a release that carries the manifest and its signature, anyone can prove that a downloaded
installer is one the manifest lists, unmodified. The published 2.1.1 installer predates this. The check
needs [`cosign`](https://docs.sigstore.dev/cosign/installation/) and the GitHub CLI (`gh`):

```bash
# 1) Fetch the manifest and its signature + certificate from the release
gh release download <TAG> -R Git-Rocky-Stack/Agent-X \
  --pattern 'SHA256SUMS.txt' --pattern 'SHA256SUMS.txt.sig' --pattern 'SHA256SUMS.txt.pem'

# 2) Prove the manifest was signed by this repo's release-provenance workflow
cosign verify-blob \
  --certificate SHA256SUMS.txt.pem \
  --signature SHA256SUMS.txt.sig \
  --certificate-identity-regexp '^https://github.com/Git-Rocky-Stack/Agent-X/\.github/workflows/release-provenance\.yml@' \
  --certificate-oidc-issuer 'https://token.actions.githubusercontent.com' \
  SHA256SUMS.txt

# 3) Check your downloaded installer's hash against the now-trusted manifest
sha256sum -c SHA256SUMS.txt --ignore-missing
```

A `Verified OK` from step 2 plus an `OK` from step 3 means the installer you hold is byte-for-byte
the one in the manifest this repository's CI signed. On Windows without `sha256sum`, use
`Get-FileHash <installer> -Algorithm SHA256` and compare against the matching line in
`SHA256SUMS.txt`.

> **Authenticode (Layer 1) vs. this (Layer 2).** Windows checks the Authenticode signature by itself;
> this cosign check is independent of it and recorded in a public transparency log. Verifying either
> is optional for users. A release made with this process carries both.
