# PRIVON Chrome extension, 0.3.x line

`extension/` is 0.5.1 and is not published. This folder is the maintenance line of the **published** extension (0.3.2), so it can be
fixed without shipping the unpublished 0.5.x features or their permissions.

## 0.3.3 against the published 0.3.2

Two files differ: `manifest.json` (version only) and `src/session.js`. The other eight packaged files are the same bytes
(`docs/release-0.3.2-store-provenance.md`).

- The browser timers are called as free functions, so a lost connection is retried (0.3.2 fails with "Illegal invocation").
- A greeting PRIVON does not answer within 10 s is given up and the connection is made again.
- A tab or window event (a switch, or a page finishing loading) asks for a lost connection at once (at most every 5 s).
- When a question's answer differs from the state PRIVON was last told, the state is told again.

No new permission, no protocol change.

## What an extension update cannot fix

With the published app v0.5.1-beta, the **first** copy brought to a supported site right after Chrome or PRIVON is started can still be
left as it is: the app refuses that question and does not ask again for the same copy; the copy after a refused question is processed.
An app that asks again is on `main` and not released.

A copy brought to a site before the connection exists is not asked about at all, with either app, so more than one can be left. That
includes the time after PRIVON was off: Chrome may stop an idle worker and its retry timer with it, and the connection is then made on
the next tab, page or window event. In isolated QA with PRIVON off for 12 minutes the worker was still running and reconnected by its
retry.

## Package

Build from the exact commit on `main` (no line-ending conversion, fixed time):

```powershell
git -c core.autocrlf=false -c core.eol=lf archive --format=zip --mtime="2026-12-24T00:00:00Z" -o PRIVON-Chrome-WebStore-0.3.3.zip <commit>:extension-0.3 manifest.json src icons
```

`test/`, `package.json` and this file are not packaged. Publishing to the Chrome Web Store needs the owner's approval.
