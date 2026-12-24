# Agent-X - Signed Release Process

Covers QA findings **AX-QA-001** (the public v2.1.1 asset predated the security remediation)
and **AX-QA-007** (distributed binaries are unsigned).

`scripts/build-installers.ps1` publishes Agent-X from current source and compiles the SLIM and
OFFLINE Inno Setup installers. It also enforces a provenance gate, Authenticode-signs and
timestamps the artifacts when it is given a certificate, verifies the signatures, and records
SHA-256 sums.

**Status, December 2026:** the latest published installer is 2.1.1. It was published before either
signing layer below existed. No installer for 2.2.0 or 2.3.0 has been published. This document is the
process for the next one.

## The two signing layers

Agent-X uses **two complementary signatures**, each answering a different question:

| | Layer 1 - Authenticode | Layer 2 - Keyless provenance |
|---|---|---|
| **Answers** | "Can Windows trust this publisher?" | "Is this file the one this repository released, unmodified?" |
| **Tool** | `signtool` (this script) | `cosign` (CI) |
| **Where it runs** | **Locally**, by the maintainer | **GitHub Actions** (`release-provenance.yml`) |
| **Key material** | A real code-signing certificate | **None** - an ephemeral certificate from Fulcio, for the GitHub OIDC identity |
| **Visible to** | Every Windows user (removes SmartScreen "Unknown Publisher") | Anyone who runs `cosign verify-blob` |
| **Recorded in** | The signature + RFC-3161 timestamp | The public **Rekor** transparency log |

They are not substitutes. Authenticode names the publisher to Windows, which the install warning
depends on; cosign/Rekor lets anyone check the released file. The rest of this document
covers Layer 1 (local); Layer 2 is described under
[CI keyless provenance](#layer-2---ci-keyless-provenance-cosign--rekor) below.

> **No cert yet?** A free Authenticode certificate for open-source projects is being pursued through
> the SignPath Foundation - see [`SIGNPATH-APPLICATION.md`](SIGNPATH-APPLICATION.md). The workflow of
> Layer 2 (cosign/Rekor) is in place and needs no certificate.

## Layer 1 - Authenticode (local)

### Prerequisites

- **Inno Setup 6** (`ISCC.exe`) on PATH or in its default install location.
- **Windows SDK signing tools** (`signtool.exe`).
- A **code-signing certificate** - OV, or EV for instant SmartScreen reputation. Either:
  - imported into the Windows certificate store (preferred - reference it by **thumbprint**, so
    no secret appears on the command line), or
  - a **PFX** file + password.

### Build + sign (release)

Using a cert-store certificate (preferred):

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
3. **Signing + timestamp (AX-QA-007).** `AgentX.App.exe` and the installers of this run are signed
   with SHA-256 and an RFC-3161 timestamp, so signatures stay valid after the certificate expires.
4. **Verification.** Every signed file is checked with `Get-AuthenticodeSignature`; any status
   other than `Valid` aborts the build.
5. **Hashes.** `installer-output/SHA256SUMS.txt` records the SHA-256 of each installer this run
   built plus the source commit (and says so when there were uncommitted changes), for the release
   notes. A release needs both installers from one run (`-Profiles both`), because the manifest is
   written anew each time.

`scripts/publish-offline-installer.ps1` uploads the OFFLINE installer to Cloudflare R2. It stops
unless the file has a valid signature and `SHA256SUMS.txt` beside it lists exactly that file, and it
hands the R2 credentials to rclone in its environment, not on the command line. `-DryRun` makes the
checks and uploads nothing.

### Why Authenticode stays local

The signing **certificate must not leave the maintainer's protected environment**, so Authenticode
signing runs in this manual release pipeline rather than a normal CI job. CI covers everything that
does not need the certificate: build, tests, coverage, formatting, dependency + locale audits, the
Android build - and Layer 2 provenance below, which needs **no** secret.

## Release checklist (from the QA audit)

1. Stop distributing the existing unsigned v2.1.1 asset.
2. Build from a clean checkout of current `main` (no `-SkipPublish`), with `-RequireSign`.
3. Confirm the provenance gate passed and signatures verified `Valid`.
4. Publish `SHA256SUMS.txt`, the source commit, and a release note explaining that the prior
   asset did not contain the security remediation.
5. Smoke-test the signed installer on a clean Windows profile and a representative legacy-upgrade
   database before upload.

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
installer (GitHub asset) and the OFFLINE installer (~2 GB, on Cloudflare R2). Signing the one small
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
