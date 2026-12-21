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
   in CI. They run in the QA account (see the tiers in `qa-environment.md`). The "Windows managed tests" workflow (automatic on pull requests that change a product input, and on demand; not a required check yet)
   covers the middle tier.
4. A change that affects protection behavior needs the matching QA result before it is merged for a release.

## 3. Merge into `main`  — APPROVAL

- Squash-merge only after review and green required checks, with the Controller's approval.
- `main` is protected; never push to it directly, never force-push, never rewrite history.

## 3a. After the squash merge: what changed between the QA'd commit and `main`

A squash merge creates a **new commit** whose tree can differ from the branch that was reviewed and QA'd (conflict resolutions, a rebased base,
line-ending normalization, files added by other merged work). Before packaging, compare the commit that carries the QA evidence (`<qa>`) with the
merged `main` commit (`<main>`):

```powershell
# 1. Product inputs: byte-identical trees mean the QA evidence for the product code still applies
git rev-parse "<qa>:src" "<main>:src"
git rev-parse "<qa>:extension" "<main>:extension"
git diff --stat <qa> <main> -- PRIVON.slnx Directory.Build.props Directory.Packages.props global.json src extension tools/publish-release.ps1
# 2. Package composition: the files the script will put in the ZIP, and the licence files that ship with it
git diff --stat <qa> <main> -- LICENSE THIRD-PARTY-NOTICES.md
```

Decide by impact; nothing is waived and every decision is written in the PR/Release record:

| What differs | Required |
|---|---|
| Nothing under `src/`, `extension/`, the solution/props files or `publish-release.ps1` | Package from `main`; verify the ZIP (section 6) and its file list against the QA'd candidate. Reuse the earlier QA evidence for the product code. |
| Only documentation, README, CI/workflow or `.github/` files | Same as above; the product evidence is unaffected. |
| `LICENSE` or `THIRD-PARTY-NOTICES.md` | Package from `main` and confirm both files are inside the ZIP with the new text. No product QA needed unless something else differs. |
| Product source, project/package references, or build inputs | Differential QA of the affected areas in the QA account before publishing (the tiers in `qa-environment.md`), plus a build/test run of the merged commit. Reusing evidence is allowed only for areas whose inputs are unchanged. |
| The ZIP's file list, the runtime/native files, or the embedded version rule | Compare the ZIP entries with the QA'd candidate and run an install/upgrade/recovery check of the new ZIP. |

`tools\qa-review.ps1 -ResultDir <out> -CandidateZip <QA zip> -ReleaseZip <release zip>` prints the entry-by-entry comparison; the decision stays with the table above.

If you cannot tell whether an input changed, treat it as changed.

## 4. Version and documents

On the release branch/PR (or the last PR before the release), in one change:
- the version label used for packaging (see step 5) is decided and recorded in the PR description;
- version-controlled files are synchronized: `README.md` and `README.ko.md` (both languages), the changelog if the project keeps one (there is no `CHANGELOG` file at the time of writing; do not invent one for a release), and the license files;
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

- Before packaging, confirm that the version-controlled documents of section 4 already name the version being packaged; a document change after packaging moves `main` and the ZIP and Draft have to be rebuilt.
- Use only `tools/publish-release.ps1`. It refuses a dirty working tree, builds from an isolated detached worktree at the
  exact commit, embeds `<Version>+<commit SHA>` in the executable and verifies it, scans for forbidden artifacts, renames the
  executable to `PRIVON.exe`, creates `release/PRIVON-<Version>-win-x64.zip` and its `.sha256`, and re-verifies the checksum.
  Do not remove or bypass the clean-tree guard.
- A QA candidate built from a commit that is not yet on `main` uses a label such as `0.4.2-beta-qa.1`; it is never published.

## 6. Verify the ZIP

- `Get-FileHash` of the ZIP equals the value in the `.sha256` file.
- The ZIP contains `PRIVON.exe`, the five native runtime DLLs the script staged (checked against `third-party/dotnet/native-dlls.sha256`), `LICENSE` at the root and the .NET runtime notices under `licenses\` — no PDB, test, tool, log or key file. After a .NET SDK/runtime update the script stops until `third-party/dotnet` is refreshed from the new runtime pack on purpose.
- `(Get-Item .\PRIVON.exe).VersionInfo.ProductVersion` equals `<Version>+<main commit SHA>` exactly.
- The ZIP carries `LICENSE` and, under `licenses\`, `MICROSOFT-COMPONENTS.txt`, `dotnet-library-license.txt`, `windows-sdk-license.txt`, `dotnet-runtime-LICENSE.txt` and `dotnet-runtime-THIRD-PARTY-NOTICES.txt`. `publish-release.ps1` requires all of them and stops if one is missing or a native DLL hash differs. (The MIT/`THIRD-PARTY-NOTICES.md` change is on hold and not part of this check.)
- Record the ZIP size and SHA-256 in the Release notes.

## 7. Release notes (standard body)

Use exactly these sections, in this order:

```markdown
## PRIVON <Version>

**Pre-release (beta).** Not a security guarantee; see Known Issues.

### Highlights
- ...

### Changes
- ...

### Supported Environment
- Windows 11 x64. Targets: <as in README>. Portable ZIP: no installer, no automatic updater.

### Installation
1. Download `PRIVON-<Version>-win-x64.zip` and `PRIVON-<Version>-win-x64.zip.sha256`.
2. Verify: `(Get-FileHash .\PRIVON-<Version>-win-x64.zip -Algorithm SHA256).Hash.ToLower()` must equal the value in the `.sha256` file.
3. Extract to a new folder and run `PRIVON.exe`.
Upgrade: close PRIVON from the tray, extract the new version to a new folder, run it; settings stay in `%LOCALAPPDATA%\PRIVON`.
Recovery: close PRIVON, rename `%LOCALAPPDATA%\PRIVON` (do not delete it) and start PRIVON for a fresh store; rename it back to return.

### Security & Privacy
- Processing is local; clipboard content is not sent anywhere. Scope and limits as in the README ("What PRIVON Does Not Guarantee").

### Known Issues
- <copy from docs/release-gate.md; nothing omitted, nothing marked as resolved without evidence>

### Verification
- Built from commit `<main SHA>` by `tools/publish-release.ps1`; embedded ProductVersion `<Version>+<main SHA>`.
- What was tested and what was not (managed tests, QA results, NOT_RUN/BLOCKED items) — facts only.

### Release Assets
- `PRIVON-<Version>-win-x64.zip` — <bytes> bytes — SHA-256 `<hash>`; `PRIVON-<Version>-win-x64.zip.sha256`.

### License
- <as in LICENSE for this version>. Earlier releases keep the license they were published under.
- Microsoft components in the ZIP (.NET runtime, WPF native DLLs) keep their own terms. Link them in the notes so they can be read
  before downloading: license-information-windows.md (dotnet/core), the .NET Library License, the Windows SDK License and
  `third-party/dotnet/MICROSOFT-COMPONENTS.txt`.
```

## 8. Draft, then publish  — APPROVAL

1. Create the Release as a **Draft** with the tag on the exact `main` commit, the ZIP and the `.sha256` attached, marked
   **pre-release** while the version is beta.
2. Check the draft: tag target SHA, attached file names, sizes and hashes, release notes.
   Before publication the Controller also confirms the Microsoft component terms and the end-user terms they require
   (`licenses\MICROSOFT-COMPONENTS.txt`, the two Microsoft license texts, and the indemnification obligation they carry).
3. The Controller approves publication. Only then is the Draft published. Never publish on the strength of a successful
   build alone.
4. Published version tags (`v*`) are protected by the repository ruleset "Protect release tags": a new tag can be created (publishing the Draft
   creates it), but an existing `v*` tag cannot be moved, force-updated or deleted. Correcting a published tag is a Controller decision: the
   ruleset is disabled for that one change, the reason is recorded in the release record, and the ruleset is enabled again.

## 9. After publication

- Download the published ZIP once and verify its SHA-256 against the notes.
- Update the CURRENT status record and the release history; keep open risks open.
- Delete nothing: earlier tags, releases and local artifacts are preserved.
