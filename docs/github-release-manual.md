# GitHub release manual

How a PRIVON version goes from a feature branch to a published GitHub Release. This is the only supported path.
It describes the process; it does not approve any release. A release needs the Controller's explicit approval at the
two points marked **APPROVAL**.

## Roles

- **Controller** approves the merge into `main` and the publication of the Release.
- **Sonnet** (development account) implements, runs the packaging, and prepares the Release draft.
- **Opus** reviews the final change set independently.
- **QA** is done in the separate QA account (see [qa-environment.md](qa-environment.md)); results come back as a report.

## 1. Develop on `feat/*`

- One feature or fix per branch, named `feat/<topic>` (or `fix/<topic>`), created from the current `main`.
- Work in the single permanent development worktree. Do not create long-lived extra worktrees; a short-lived one for a
  throw-away experiment is removed when the experiment ends.
- Product source, tests and tracked documents only. Local records, evidence and temp files stay under `.privon-local/` (never tracked).
- Never commit real personal data, `master.key`, credentials, browser/account data or diagnostic logs.

## 2. Pull request and CI

1. Open a PR from the branch into `main`. Use the PR template.
2. The **CI** workflow must pass (it is the required check): Windows Release build of the whole solution, the safe unit tests
   (pure managed projects) and the browser-extension tests. CodeQL runs as configured.
3. Tests that touch the real clipboard, DPAPI, the registry, native hooks, a real composition or any user storage are **not**
   in CI. They run in the QA account (see the tiers in `qa-environment.md`). The manual "Windows managed tests" workflow
   covers the middle tier on demand.
4. A change that affects protection behavior needs the matching QA result before it is merged for a release.

## 3. Merge into `main`  — APPROVAL

- Squash-merge only after review and green required checks, with the Controller's approval.
- `main` is protected; never push to it directly, never force-push, never rewrite history.

## 4. Version and documents

On the release branch/PR (or the last PR before the release), in one change:
- the version label used for packaging (see step 5) is decided and recorded in the PR description;
- `README.md` and `README.ko.md`: supported scope, known limitations, install steps and the release links match the actual
  build (nothing is advertised that was not verified);
- `docs/release-gate.md` status table is updated to the real, evidenced state (no item is marked passed without evidence);
- the license files are in place and unchanged unless the Controller approved a license change.

## 5. Package from the exact `main` commit

```powershell
git checkout main
git pull --ff-only
powershell -ExecutionPolicy Bypass -File tools\publish-release.ps1 -Version <X.Y.Z-beta>
```

- Use only `tools/publish-release.ps1`. It refuses a dirty working tree, builds from an isolated detached worktree at the
  exact commit, embeds `<Version>+<commit SHA>` in the executable and verifies it, scans for forbidden artifacts, renames the
  executable to `PRIVON.exe`, creates `release/PRIVON-<Version>-win-x64.zip` and its `.sha256`, and re-verifies the checksum.
  Do not remove or bypass the clean-tree guard.
- A QA candidate built from a commit that is not yet on `main` uses a label such as `0.4.2-beta-qa.1`; it is never published.

## 6. Verify the ZIP

- `Get-FileHash` of the ZIP equals the value in the `.sha256` file.
- The ZIP contains exactly `PRIVON.exe` and the native runtime DLLs the script staged — no PDB, test, tool, log or key file.
- `(Get-Item .\PRIVON.exe).VersionInfo.ProductVersion` equals `<Version>+<main commit SHA>` exactly.
- Record the ZIP size and SHA-256 in the Release notes.

## 7. Release notes (standard body)

```markdown
## PRIVON <Version>

**Pre-release (beta).** Not a security guarantee; see the known limitations below.

### What changed
- ...

### Supported
- Windows 11 x64. Targets: <as in README>.

### Known limitations and open items
- <copy from docs/release-gate.md; nothing omitted, nothing marked as resolved without evidence>

### Install
1. Download `PRIVON-<Version>-win-x64.zip` and `PRIVON-<Version>-win-x64.zip.sha256`.
2. Verify: `(Get-FileHash .\PRIVON-<Version>-win-x64.zip -Algorithm SHA256).Hash.ToLower()` must equal the value in the `.sha256` file.
3. Extract to a new folder and run `PRIVON.exe`. There is no installer and no automatic updater.

### Upgrade and recovery
- Upgrade: close PRIVON from the tray, extract the new version to a new folder, run it. Settings are kept in `%LOCALAPPDATA%\PRIVON`.
- Recovery: close PRIVON, rename `%LOCALAPPDATA%\PRIVON` (do not delete it) and start PRIVON for a fresh store; rename it back to return.
  Damaged settings fall back to protective defaults.

### Integrity
- Built from commit `<main SHA>`; ZIP SHA-256 `<hash>`; size `<bytes>`.

### License
- <as in LICENSE for this version>. Earlier releases keep the license they were published under.
```

## 8. Draft, then publish  — APPROVAL

1. Create the Release as a **Draft** with the tag on the exact `main` commit, the ZIP and the `.sha256` attached, marked
   **pre-release** while the version is beta.
2. Check the draft: tag target SHA, attached file names, sizes and hashes, release notes.
3. The Controller approves publication. Only then is the Draft published. Never publish on the strength of a successful
   build alone.

## 9. After publication

- Download the published ZIP once and verify its SHA-256 against the notes.
- Update the CURRENT status record and the release history; keep open risks open.
- Delete nothing: earlier tags, releases and local artifacts are preserved.
