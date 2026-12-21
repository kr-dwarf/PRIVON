# Repository and working-area layout

## One development root

All development happens in the single permanent worktree of this repository. Features are developed on `feat/*` branches inside it
and merged through pull requests. No long-lived extra worktrees: a short-lived one for a throw-away experiment is removed
when the experiment ends, and only after every commit and uncommitted file in it has been preserved.

## Tracked (public) layout

| Path | Contents |
|---|---|
| `src/` | product source |
| `tests/` | tests (tiers in [qa-environment.md](qa-environment.md)) |
| `tools/` | official build/packaging script (`publish-release.ps1`), the test tier check (`check-test-tiers.ps1`), the four small QA helpers (`qa-stage.ps1`, `qa-verify.ps1`, `qa-env-check.ps1`, `qa-review.ps1`) and measurement/experiment projects that are not part of the solution |
| `docs/` | product and operating documents (no personal paths, credentials or internal logs) |
| `extension/` | Chrome extension |
| `.github/` | CI, Dependabot, issue/PR templates, CODEOWNERS |

## Local, never tracked: `.privon-local/`

Git-ignored. Never a build input, never in a package, never published.

| Path | Contents |
|---|---|
| `.privon-local/records/` | local operating records (`CLAUDE.md` pointers, `안내.md`, `WORKLOG-v*.md`, `08-PROCEDURES.md`) |
| `.privon-local/artifacts/<version>/` | per-version build outputs: candidate ZIPs and `.sha256`, source archives, reports |
| `.privon-local/evidence/` | required verification evidence (test result files, QA reports) |
| `.privon-local/temp/` | scratch; may be deleted at any time |

`/CLAUDE.md` at the repository root is also local-only (git-ignored) and contains no state snapshots.

## Rules

- Release packages are built only by `tools/publish-release.ps1` from an isolated checkout of an exact commit; the `.privon-local/` folder
  is not part of that checkout.
- Evidence that contains personal data, keys or account data is not kept in `.privon-local/` at all; it stays in a restricted location outside the development area.
- Nothing is deleted to tidy up. Old folders are preserved and verified before any removal is even proposed.
