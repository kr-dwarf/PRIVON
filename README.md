[English](./README.md) | [한국어](./README.ko.md)

---

# PRIVON

**PRIVON — turn on privacy protection before you use AI.**

[![CI](https://github.com/kr-dwarf/PRIVON/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/kr-dwarf/PRIVON/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/kr-dwarf/PRIVON?include_prereleases&label=release)](https://github.com/kr-dwarf/PRIVON/releases)
[![License](https://img.shields.io/github/license/kr-dwarf/PRIVON)](./LICENSE)

### At a glance

- **What:** a local-first privacy utility for Windows that protects personal information in text you copy, before you manually paste it into a supported AI target.
- **Runs on:** Windows 11 x64. Portable ZIP: no installer, no automatic updater, no account. Everything is processed on your PC.
- **Scope:** clipboard-first. You paste and send yourself; PRIVON does not block sending and does not guarantee what ends up in an AI app's input box.
- **Not supported / known limits:** see [What PRIVON Does Not Guarantee](#what-privon-does-not-guarantee) and [Verification Status](#verification-status). Examples: secret/token detection needs a recognized key name; Claude Desktop must be the Anthropic-signed desktop application (in v0.4.7-beta and earlier only the non-packaged build, so an MSIX installation is not protected there); an original may remain on the clipboard if the protecting write fails.
- **Country packs:** U.S., Japan, United Kingdom, Brazil, India, Canada and Australia detection are optional and off until you turn them on. The Brazil pack is new in v0.4.3-beta; v0.4.2-beta and earlier have none. The India pack is new in v0.4.4-beta; v0.4.3-beta and earlier have none. The Canada pack is new in v0.4.5-beta; v0.4.4-beta and earlier have none. The Australia pack is new in v0.4.6-beta; v0.4.5-beta and earlier have none. v0.4.7-beta adds no pack; it changes [rules the packs share](#changes-shared-by-the-country-packs-v047-beta). v0.4.8-beta adds no pack and changes no detection rule. v0.4.9-beta adds no pack; values written with [no-break spaces or zero-width characters](#no-break-spaces-and-zero-width-characters-v049-beta) are no longer left unread. v0.5.0-beta adds [restore and undo](#restore-undo-and-pause-v050-beta). v0.6.0-beta adds no pack and changes no detection rule; it adds control over [how long original values stay](#how-long-original-values-stay-v060-beta). v0.6.1-beta adds no pack; it adds Korean names and addresses that stand behind a label to the [default categories](#supported-personal-information-categories).
- **Status:** beta. This document describes the v0.6.1-beta line, published as a **pre-release** on January 1, 2027 (KST). See [Release provenance](#release-provenance) and [Verification Status](#verification-status) for what is and is not verified; the badges above show the live state of CI and of the latest published release.

> PRIVON is a public beta, distributed for real-world validation. It does not claim
> 1.0-level stability. This document describes the v0.6.1-beta release line, published as a
> pre-release whose release verification is incomplete (see
> [Verification Status](#verification-status)). The earlier
> v0.3.2-beta, v0.4.0-beta, v0.4.1-beta, v0.4.2-beta, v0.4.3-beta, v0.4.4-beta, v0.4.5-beta, v0.4.6-beta, v0.4.7-beta, v0.4.8-beta, v0.4.9-beta, v0.5.0-beta, v0.5.1-beta and v0.6.0-beta have already been published on GitHub (see
> [Release provenance](#release-provenance)). The
> [GitHub Releases](https://github.com/kr-dwarf/PRIVON/releases) page lists the releases that are
> actually published, and [Release provenance](#release-provenance) records the verified
> release state.

---

## What PRIVON Is

PRIVON is a local-first privacy protection utility for Windows.

- If text you copy to the clipboard contains a supported personal-information pattern
  (such as a phone number or a Korean resident registration number), PRIVON detects and
  protects it locally, in the clipboard, **before** you manually paste it into a supported
  AI target. This includes the authorized ChatGPT and Claude desktop identities and the
  exact Chrome websites listed under [Supported Scope](#supported-scope).
- All processing happens on your own PC. Clipboard content is never sent to an external
  server.
- PRIVON continues to prioritize the **Korean (KR) usage environment** and the
  **clipboard path**. Desktop and browser identities are authenticated narrowly; a
  similarly named executable or an unapproved website is not accepted. Unsupported or
  uncertain identities fail closed, and PRIVON aims not to interfere with ordinary
  clipboard use outside the supported paths.

---

## Quick Start (30 seconds)

No development tools or command line needed — just these steps.

1. Download the latest `PRIVON-*-win-x64.zip` package from the GitHub Releases page.
2. Right-click the downloaded zip file → **Extract All**.
3. Double-click `PRIVON.exe` in the extracted folder to run it.
4. You'll know it's running correctly when the PRIVON icon appears in the notification
   area (system tray) at the bottom right of your screen.
5. Use a supported desktop target as usual. For supported Chrome websites, install the
   approved PRIVON Chrome extension and open **Settings** to complete **Connect Chrome**
   when offered. Connection changes are always an explicit user action.

> PRIVON acts only when the current foreground identity is an authorized desktop target or
> an authenticated Chrome tab at an exact supported origin. Other applications and browser
> sites are not authorized.

---

## Example

The example below uses **synthetic, made-up data** — not real personal information.

**Original text you copy**

```
문의 전화 010-1234-5678
```

**Clipboard content after PRIVON protects it**

```
문의 전화 [전화번호1]
```

The clipboard itself is changed before you paste, so ChatGPT receives the protected form,
not the original phone number.

> Note for English-speaking readers: the bracketed placeholder label itself
> (`[전화번호1]`, "phone number 1") is in Korean, regardless of the language of the
> surrounding text you copy — this is current behavior, not a translation gap in this
> README. Some types added by the country packs use ASCII labels instead (for example
> `[NI-NUMBER1]`). From v0.4.9-beta you can choose English or Japanese labels in Settings (see
> [Replacement language](#replacement-language-v049-beta)); Korean stays the default.

---

## Supported Scope

- Windows 11 (64-bit, win-x64) — the QA target for v0.6.1-beta (its release verification
  is incomplete; see Verification Status). Earlier beta releases documented Windows 10 / 11; no new
  Windows 10 verification is claimed for v0.6.1-beta.
- Desktop targets: the currently authorized **ChatGPT Windows Desktop Microsoft Store
  package identity** and the **Claude Desktop** application in either official installation
  form, non-packaged (non-MSIX / non-Store) or MSIX package. In both, the running executable must
  carry a trusted Authenticode signature of "Anthropic, PBC" and be the desktop application; an
  MSIX package also needs its exact package family name. The Claude Code command line, signed by
  the same publisher, is not a target in either form. In v0.4.7-beta and earlier a Claude Desktop installed as
  an MSIX package is not accepted (see [desktop-target-identity.md](docs/desktop-target-identity.md)).
  An unsigned or differently signed build and name-only lookalikes are not accepted, and unrecognized
  identities are not accepted; copies made while such an app is in front are not processed.
  **Verification state:** the ChatGPT desktop path was observed on a real
  machine for v0.4.1-beta, v0.4.2-beta, v0.4.3-beta, v0.4.4-beta, v0.4.5-beta and the v0.4.6-beta, v0.4.7-beta, v0.4.8-beta and v0.4.9-beta candidates (several of the earlier ones including UK, Brazil, India, Canada and Australia values).
  Claude Desktop was observed on a real machine for the v0.4.8-beta candidate, in both forms, with
  phone-number and e-mail values and no country pack on; it is **not verified** with country-pack values
  or in other windows the app opens. The v0.4.9-beta candidate, started the ordinary way, was observed again
  in both forms with phone-number and e-mail values, and in the MSIX form with one U.S. Social Security number
  with the U.S. pack on. The v0.5.0-beta candidate was observed in the MSIX form of Claude Desktop only (synthetic
  values, including restore and undo); the ChatGPT desktop app and non-packaged Claude Desktop were not observed for it.
  The v0.6.1-beta candidate was observed with the ChatGPT desktop app only (synthetic values); Claude Desktop was not tried with it.
  With a newly started PRIVON the first protection in front of the MSIX app took about 1 s in QA
  (once 2.2 s, and once more than 3 s on the first copy after a start); text pasted before it finishes is the original.
- Chrome Web targets: only `https://chatgpt.com`, `https://claude.ai`,
  `https://gemini.google.com`, `https://grok.com`, and `https://chat.deepseek.com`, through
  the approved PRIVON Chrome extension and an authenticated local connection. Substituted,
  malformed, or other origins are not supported. **Verification state:** the extension and its
  authorization logic are covered by automated tests; the path has **not been verified on a real
  browser for v0.4.1-beta, v0.4.2-beta, v0.4.3-beta, v0.4.4-beta, v0.4.5-beta, v0.4.6-beta, v0.4.7-beta, v0.4.8-beta, v0.4.9-beta, v0.5.0-beta, v0.5.1-beta or v0.6.0-beta**, with UK, Brazil, India, Canada or Australia values or any other — treat it as implemented,
  not verified. For v0.6.1-beta, isolated QA tried one synthetic Korean phone number on each of the five addresses in real Chrome, signed
  out (claude.ai and chat.deepseek.com at their sign-in pages), with an unpublished QA copy of extension 0.5.1. No published extension was
  tried, so with the store extension the path is not verified.
- **How to read the verification states above:** they say what has been verified and what this project claims. They are
  not an on/off switch. The product does not disable the Chrome web path, or Claude Desktop with values that were not observed: when the
  foreground identity or the authenticated Chrome tab meets the conditions listed here, PRIVON processes the copy even
  where that is not verified on a real device.
- Microsoft Edge integration is unavailable and deferred.
- Antigravity is unsupported.
- Korean (KR) usage prioritized
- Clipboard path (clipboard-first) prioritized, now including content you copied before
  switching to ChatGPT
- All processing performed locally
- No signup required

---

## Supported Personal Information Categories

PRIVON currently attempts to detect and protect the following categories:

- Phone numbers
- Email addresses
- Korean resident registration numbers (주민등록번호)
- Card numbers
- Bank account numbers
- Secret/token-like values that appear next to a recognized key name or header (for example
  `password=`, `api_key=`, `client_secret=`, `Authorization: Bearer ...`). A bare
  vendor-format key or token with no such key name in front of it (for example a lone
  `sk-...`, `ghp_...` or `AKIA...` string) is **not** detected in v0.4.9-beta and earlier.
  v0.5.0-beta detects a few formats that identify themselves on their own (AWS `AKIA`/`ASIA`, GitHub,
  `sk-ant-`, `sk-proj-`, long `sk-`, Google `AIza`, Slack `xox…`, Stripe live keys, GitLab `glpat-`,
  JSON Web Tokens and private key blocks); any other bare string is **not** detected.
- IP addresses
- MAC addresses
- GPS/location coordinates
- Korean names and addresses that stand behind a label such as `이름:` or `주소:` (from v0.6.1-beta; what is and is not read is
  described below)

The U.S., Japan and United Kingdom categories are separate and optional; see
[U.S.](#us-personal-information-detection-optional-off-by-default),
[Japan](#japan-personal-information-detection-optional-off-by-default) and
[United Kingdom](#united-kingdom-personal-information-detection-optional-off-by-default) detection.
v0.4.3-beta adds a fourth,
[Brazil](#brazil-personal-information-detection-optional-off-by-default).
v0.4.4-beta adds a fifth,
[India](#india-personal-information-detection-optional-off-by-default).
v0.4.5-beta adds a sixth,
[Canada](#canada-personal-information-detection-optional-off-by-default).
v0.4.6-beta adds a seventh,
[Australia](#australia-personal-information-detection-optional-off-by-default).

> **Changes in v0.6.1-beta.** v0.6.0-beta and earlier do not have them.
>
> - **Korean names and addresses behind a label.** Only what stands after a label such as `이름: …`, `성함: …`, `예약자: …` or `주소: …` is
>   read. A name behind `:`, `=` or a bracketed label, and an address that names a province, city or district, are protected at once. A weaker
>   form asks first: a label followed only by a blank, a tab, a table cell or a line break (`성함 …`, `| 이름 | … |`), a sentence such as
>   `이름은 …입니다`, or an address that gives only a road and number. A label such as `성함` or `예약자` followed by a name and a phone number
>   is protected at once. **Where the same copy holds something else that is protected at once** (a phone number, an e-mail address), a
>   weakly labelled name or address is protected with it instead of being asked about, so that nothing waits for the answer.
> - **What these two do not read.** A name or address with no label, a name inside a longer sentence, and a region with no number. Names are
>   judged by a closed list of family names and a list of excluded words, so a rare family name or a foreign name is missed and an ordinary
>   word can be read as a name. In a list after one label, only further full names of three or more characters are read (a new line needs a
>   list mark). After an address, building, floor, unit, `101-1203` and bracketed parts are read; other text (a gate, a landmark, a note)
>   stays as it is, so check the result before you send it.
> - An e-mail address with a phone number written right after it (`a@example.com010-…`) is read as both. Up to v0.6.0-beta the address stayed in clear.
> - A value holding a soft hyphen (U+00AD) or a word joiner (U+2060) is read.
> - The Settings window has four tabs (**Protection / Lifetime / Connections / Language & other**); the tray menu starts with **What remains,
>   and how long…** and folds the country status lines under **Country detection**, marked **(check)** when one of them needs looking at.

> Even for these categories, detection can miss or misjudge values depending on context.
> PRIVON does not aim for "perfect detection" — please also read
> [What PRIVON Does Not Guarantee](#what-privon-does-not-guarantee)
> below.

---

## When Confirmation Is Needed (NeedsDecision)

Values judged to carry the highest sensitivity (Level 3) are protected at once: when a copy
contains one, PRIVON protects, in one verified write and without waiting for you, every value
its policy would protect or ask about in that copy (Level 1, 2 and 3 alike; 0.4.1; only while a
supported AI app is the foreground app). Values the policy leaves alone stay as they are:
anything you switched off in Settings, anything you trusted or excepted, and low-confidence
Level 1 matches.

PRIVON never writes the original text to disk. Up to v0.4.9-beta it offers no way to restore it;
v0.5.0-beta can put it back on your request from memory (see
[Restore, undo and pause](#restore-undo-and-pause-v050-beta)). Neither offers to "use the original
once". While a copy is being processed the original exists in memory, and during the protecting
write PRIVON briefly holds a rollback copy of it so that a failed write can put the clipboard
back as it was. If PRIVON cannot build the protected text safely (for example a value that has to
be protected has no canonical form), it writes nothing and shows an error status: the original
text then stays on the clipboard and the tray status says so.

Values that still need your confirmation (Level 1 on its own) are not replaced immediately.
Instead, PRIVON shows you a confirmation window and lets you decide. The same window is the
fallback when the automatic protection could not write the protected text (for example the
clipboard was busy for part of the retry period) and the copy is provably still the same: the
original text is then still on the clipboard until you protect it, and the tray status says so.
The "provably the same" check is a fresh read of the clipboard after the last retry. If the
clipboard is still busy at that moment (for example another program holds it for longer than the
retry period), the copy cannot be proven, so nothing is offered: the original text stays on the
clipboard and the tray status shows that it was not protected. The same applies if the copy
changed, the foreground app changed or PRIVON was stopped.

This confirmation window offers exactly one action: **Protect All**. Clicking it
protects every item that needed a decision, then closes the window.

The window reads "Personal information detected. Select Protect All to protect the
clipboard content." PRIVON's on-screen text (Settings, tray menu, this window) is English;
from v0.5.0-beta Settings can switch it to Korean.

---

## Settings

Right-click the PRIVON tray icon → **Settings** to open the Settings window. Currently
live:

- Turn Phone protection on or off
- Turn Email protection on or off
- Add or remove an exact-value exception for a Phone number or Email address (a specific
  value you never want protected)
- Reset protection scope back to the default (every category on)
- Reset your exception list
- Turn U.S., Japan or United Kingdom personal information detection on or off (each is off until
  you turn it on; see below). v0.4.3-beta adds the same switch for Brazil, v0.4.4-beta for India, v0.4.5-beta for Canada and v0.4.6-beta for Australia.
- Choose the language of the placeholder labels (v0.4.9-beta; see below)
- Your choices are saved locally and persist across restarts
- If PRIVON's encrypted local storage is currently unavailable, Settings honestly shows
  this degraded state rather than silently pretending your changes were saved

Not yet live: outside the optional country packs, Company has no working detector, and Name and Address are read
only as Korean values behind a label (from v0.6.1-beta), so none of the three has a Settings control of its own. Settings has
no Undo/Restore for a change you already made; a reset restores defaults, it does not step
back through history.

### Restore, undo and pause (v0.5.0-beta)

v0.5.0-beta changes what a placeholder looks like and
adds commands to the tray menu. The full rules are in [docs/restoration.md](docs/restoration.md).

- **Placeholders** carry six letters drawn at random for the session: `[전화번호1-KRTWMB]`. The same
  value keeps the same placeholder until the session ends. A session ends when you lock Windows,
  sign out, exit PRIVON, choose **Forget session values now**, or after four hours without use. For what v0.6.0-beta adds, see
  [how long original values stay](#how-long-original-values-stay-v060-beta).
- **Restore an AI answer…** — copy the answer, open the command, check the preview, then copy the
  restored text. Only placeholders made in this session are filled in. Placeholders inside links and
  code, and Level 3 values, stay as written unless you tick them. Korean particles after a restored
  value are fitted to it. An AI that swaps two placeholders cannot be detected by PRIVON: check the
  preview.
- **Undo last protection…** — puts back the text as copied, if the clipboard still holds the
  protected text.
- **A copy that holds original values** is kept out of Windows clipboard history and cloud sync, is
  written only while PRIVON's own window is in front, and is replaced with the protected text after
  60 seconds or when the session ends. Other clipboard tools may still have kept it, and pasting it
  somewhere cannot be undone. Bringing a supported AI app to the front protects it again; pasting at
  once, before that happens, sends the original.
- **Protect the copied text** — adds a name or an address you copied (one line) for this session, for
  values no detector reads, such as a name with no label.
- **Pause protection for 10 minutes** — nothing is checked while paused; the tray says so.
- Original values are kept in memory only. They are never written to disk, a log or a notification.

### App connections (v0.5.1-beta)

v0.5.1-beta adds three ways to use PRIVON besides the clipboard, under
**AI tools and files** in the tray menu. The full rules and limits are in [docs/app-connections.md](docs/app-connections.md).

- **Protected copy of a folder** — a copy in which detected values are placeholders, for an AI tool to work in. The original is only
  read. Files that cannot be checked (not text, too large, links, `.git`, `.claude`, names holding a value) are left out.
- **Export** — writes the AI tool's work to an empty folder you choose, with your values read back from the unchanged originals.
  Highest-sensitivity values and values inside links stay placeholders unless you tick them.
- **Claude Code connection** (2.1.352 or later) — official hooks meant to block prompts, `@` files and the Read, Grep, Write and Edit
  tools when a value would be exposed. **Not protected:** output of shell commands, MCP and web tools, skills that run commands, and files
  Claude Code loads by itself. **Versions:** only 2.1.352 and 2.1.358 were tried; other versions are not guaranteed. (The connect
  screen of v0.6.1-beta still says 2.1.299 or later.) **Attachments are not guaranteed to be checked**, with any version: do not rely
  on the connection for them. Claude Code 2.1.295, 2.1.296 and 2.1.299 did not show the hook documents or pictures attached to a
  message sent by a program, so their values reached the model request while connected; 2.1.352 and 2.1.358 showed them and they were
  blocked. Nothing pasted into the interactive screen has been tried. **Tried** only with a test version of the hook (not the shipped
  `PRIVON.exe`), real Claude Code and a stand-in model on a build server: prompts, `@` files, Read, Grep, writing a placeholder, Edit,
  one command each in Bash and PowerShell, attachments and a failing hook. NotebookEdit was seen only up to 2.1.299, which is no longer
  supported (2.1.352 and 2.1.358 did not give the model that tool). MultiEdit has not been tried.
- **Chrome paste check** (extension option, off by default, **experimental, not available yet**) — meant to allow a paste on a supported
  site only when PRIVON has checked that text. It needs extension 0.5.1, which is **not published**; the store extension does not have it.
  Tried only on a local test page, not on the AI sites themselves; do not rely on it.

**Found after the v0.5.1-beta release** (fixed in v0.6.0-beta). With v0.5.1-beta:
choose a folder on this computer's own drives for a protected copy and for an export (a mapped network drive or a `subst` drive is
not refused); do not let another program write into that folder while PRIVON is writing it; and a file Claude Code's hook cannot
open for lack of rights is not blocked.

**Web copies in the published releases: protection can fail** (v0.5.1-beta and v0.6.0-beta with the store extension 0.3.2; found in isolated QA with
real Chrome after the release; v0.6.1-beta was not retried with it, so expect the same). Right after Chrome or PRIVON starts, a value copied elsewhere and brought to a supported site can be
left as it is: the original stays on the clipboard, and PRIVON does not show it as protected. With 0.3.2 this can affect several copies
in a row, and switching tabs does not always help. After PRIVON is restarted, 0.3.2 does not retry by itself: it can
stay disconnected for minutes, until Chrome restarts the extension's worker; restarting Chrome, or turning the extension off and on in
`chrome://extensions`, forces it.

Extension 0.3.3 (`extension-0.3/`, **not published**) retries while its worker is running, and otherwise connects again on the next
tab, page or window event; it also reports a focus change the browser did not report. Fixing the first copy needs both the change in
PRIVON (in v0.6.0-beta) and a new extension; with v0.5.1-beta it does not fix it. Even with both, a value brought to a site before the connection
exists (for example after PRIVON was off for some minutes) is not protected. **Do not rely on the web path: paste into a plain editor
and look before you send.**

### Replacement language (v0.4.9-beta)

**Replacement Language** in Settings chooses the labels written in place of protected values: Korean (default,
`[전화번호1]`), English (`[PHONE1]`) or Japanese (`[電話番号1]`). It changes only those labels. It does not change what
is detected, and it is separate from the country switches. Country identifiers keep their own abbreviation in every
language (`[SSN1]`, `[MY-NUMBER1]`, `[CPF1]`). Text copied before you change it is not rewritten again.

### No-break spaces and zero-width characters (v0.4.9-beta)

Text copied from web pages and documents often holds no-break spaces. v0.4.8-beta and earlier could leave a value
written with them in the clear (names, identifiers and account numbers in the country packs, and some shared
patterns). From v0.4.9-beta they are read like ordinary spaces. v0.4.8-beta and earlier could also miss a value with
a zero-width character inside it in the U.S., U.K., Brazil, India, Canada and Australia packs; from v0.4.9-beta those
packs read through it, as the other detectors do. Up to v0.6.0-beta, other invisible characters (a soft hyphen, a word
joiner) are not removed by any detector; from v0.6.1-beta those two are read through as well.
**One case is still missed, in every version so far:** a zero-width character between a digit and the value right after
it (`1`, zero-width space, `900101-…`) can make the value be read as part of a longer number and left as it is.

### U.S. personal information detection (optional, off by default)

U.S. detection is **not enabled automatically** -- not on a new installation and not when you
update. To enable it, open Settings, find **Country Scope**, and check **United States
personal information detection**. Until you do, the tray menu shows "U.S. Detection: Not
Enabled (Korean and Global detection remain active)" and no U.S. detector runs. Once enabled,
PRIVON also looks for U.S. SSN/ITIN/ATIN, MBI, SEVIS, passport, A-Number, I-94, driver's
license / state ID, bank account, phone, address and name values. How the highest-sensitivity
values of a copy are handled is described under "When Confirmation Is Needed" above. Uncheck
the box to turn it off again; Korean and Global detection are not affected either way, and
your choice is kept across restarts.

- "U.S. Detection: 13/13 Ready (Verified Official Sources)" means the detectors and their
  official-source data are ready to run. It is not protection of anything you copied, and it
  does not mean a send is safe. "Verified" in that line refers to the official-source data;
  it is unrelated to the protection status "Last rewrite to protected form verified".
- If PRIVON cannot verify the saved enablement record, or cannot verify the official-source
  data, U.S. detection stays off and Settings and the tray say so ("enablement record
  unverified" / "Unavailable"). That is not a choice you made; you can enable it again in
  Settings.
- The placeholder labels PRIVON writes are Korean for U.S. values too by default (for example
  `[전화번호1]` for a phone number) unless you choose another replacement language.

### Japan personal information detection (optional, off by default)

Japan detection is **not enabled automatically** -- not on a new installation and not when you update. To enable it, open Settings, find **Country Scope**, and check
**Japan personal information detection**. It has its own setting, separate from the U.S. setting and from Korean and Global detection; turning it on or off does not change those settings, except as described below for a missing or damaged shared settings file. Once enabled, PRIVON also
looks for Japanese My Number (with a valid check digit), passport, driver's licence and residence card numbers, bank account numbers, mobile / IP / fixed-line phone
numbers, postal addresses and labelled personal names. Numbers of these kinds are recognized only next to a Japanese label (for example マイナンバー or 口座番号) and in the
exact shape the official source gives; a bare run of digits is never treated as an identifier. Values of the highest sensitivity (Level 3) are protected at once, together with
every other value the policy protects or asks about in the same copy (see [When Confirmation Is Needed](#when-confirmation-is-needed-needsdecision)); the confirmation prompt
is only the fallback when that automatic write fails. Uncheck the box to turn it off again; your choice is kept across restarts. If PRIVON cannot verify the saved enablement record, Japan detection stays
off, and both Settings and the tray menu's "Japan Detection" line say so (the line was added in v0.4.1-beta; the states "Not Enabled", "On (configured)" and "Off (enablement record unverified)" were observed in isolated QA of the v0.4.2-beta candidate). The line reports saved settings only, for
example "Not Enabled", "Off (your setting)", "On (configured)", "On (saved setting unverified)" or "Off (enablement record unverified)"; it does not show that detectors are running, that
anything you copied was protected, or that a send is safe. "Not Enabled" means that no verified enablement record was found, which is not proof that it was never enabled. Enablement
records and on/off settings of different countries are kept in shared files: saving a setting over a missing or damaged file replaces that file as a whole, which can discard another
country's saved entry. PRIVON does not repair or re-enable anything automatically. What is and is not covered is listed in [docs/japan-pack.md](docs/japan-pack.md).

### United Kingdom personal information detection (optional, off by default)

UK detection is **not enabled automatically** -- not on a new installation and not when you
update. To enable it, open Settings, find **Country Scope**, and check **United Kingdom
personal information detection**. It has its own setting, separate from the U.S. and Japan
settings and from Korean and Global detection. It does not re-check text you copied earlier.

| Value | What PRIVON needs to recognize it |
|---|---|
| National Insurance number | the official prefix and suffix rules; found with or without a label |
| NHS number, Health and Care number | a label and a valid check digit |
| Scottish CHI number | a label, a date at the start and a valid check digit |
| Unique Taxpayer Reference (UTR) | a label |
| UK passport number | a `passport` label |
| Driving licence number | Great Britain: protected at once with a label; without one you are asked first. Northern Ireland: a label |
| Bank details | a labelled account number or sort code, a hyphenated sort code followed by an account number, or a GB IBAN |
| Phone number | `+44` forms, `07` mobile numbers, and `01` / `02` / `03` numbers (a landline written without separators needs a label) |
| Address | a house number, street and postcode on one line |
| Name | a name label, or a title such as Mr or Dr (you are asked first for a title or a bare `name:`) |

**Not detected:** NHS, CHI, Health and Care, UTR and account numbers without a label; a
postcode on its own; immigration identifiers; names without a label or title; company or VAT
numbers; the meaning of text (for example a description of a health condition).

**Basis and its limits:** the structure of `01` / `02` / `03` numbers, the postcode format, the
date layout used for an unlabelled Great Britain licence number, the account and sort code
shapes and the IBAN rule were not checked against a primary source here. The NHS / Health and
Care check digit and the mobile ranges rest on a second reading of the official pages. See
[docs/uk-pack.md](docs/uk-pack.md).

**Things to know:**

- Written dates and clock times are not read as phone numbers, and a number whose digits happen
  to look like one is still read behind a phone label, with `+44`, or as a `02x` number. Without
  any of these, digits after another prefix that look like a date are treated as a date. A few
  unusual strings are still read as numbers: `01 12 26 1030`, `01-12 103000`, `0730 08.45 100`.
  A date, a time or a count written after a number stays in your text (`01632 96012 1 Dec`,
  `01632 96012 2 people`). Where a single digit after a ten-digit `01` number could be part of
  the number (nothing follows it, or it is joined with a hyphen or a dot), it is covered with
  the number. A number written with its last digit standing alone before a word
  (`01632 96012 1 please`), which is not a usual UK form, leaves that digit in the text.
- Turning UK detection off does not mean a UK-looking value stays unchanged. Another detector
  that reads the same shape still protects it: the U.S. pack (passport number, full name), or
  the Korean phone rule (a CHI number that starts like a Korean mobile number). This is extra
  protection, not a failure.
- The three countries' records share files. If a record is damaged, all country packs turn off.
  Turning one on again leaves the others off, so **check all three switches**.
- The tray menu's "UK Detection" line reports saved settings only; it does not show that anything
  you copied was protected.

### Brazil personal information detection (optional, off by default)

> **New in v0.4.3-beta** (work package BR-WP01), published as a pre-release. v0.4.2-beta and
> earlier do not contain it.

Brazil detection is **not enabled automatically** -- not on a new installation and not when you
update. To enable it, open Settings, find **Country Scope**, and check **Brazil personal
information detection**. It has its own setting, separate from the U.S., Japan and UK settings and
from Korean and Global detection. It does not re-check text you copied earlier. No digit run is
read as an identifier because of its length alone.

| Value | What PRIVON needs to recognize it |
|---|---|
| CPF | valid check digits. Protected at once with a label (CPF, CIN, Pix, ...) or in the `NNN.NNN.NNN-NN` form; **eleven digits standing alone with no label: you are asked first** |
| CNPJ (numeric or alphanumeric) | valid check digits, and either the capital-letter mask `XX.XXX.XXX/XXXX-NN` or a label |
| CNS (health card), PIS/PASEP/NIS | a label and a valid check digit |
| CNH (driving licence), RG, passport | a label |
| Pix key | a UUID next to a Pix label, or a whole "copia e cola" payload |
| Bank details | a labelled account or branch (agência), or the two written together |
| Phone number | `+55`, `(DD)` or `DD NNNNN-NNNN`; without an area code only behind a phone label |
| Address | a street type, name and number on one line; a CEP alone next to "CEP" asks first |
| Name | a name label or role words (a bare "Nome" or an honorific asks first) |

**Not detected:** CNPJ or phone numbers written as a bare run of digits with no label; labelled
identifiers repeated elsewhere without their label (only eleven-digit values are followed); names
without a label or honorific; lower-case addresses; the Brazilian IBAN, voter and work-card numbers;
the meaning of text.

**Things to know:**

- **A bare CPF asks.** About 1 % of arbitrary eleven-digit numbers (order numbers, phone numbers
  written together) happen to pass the CPF check digits and are asked about; a copy with ten
  unrelated eleven-digit numbers asks about once in ten times. That rate comes from synthetic
  numbers; the rate in real use is not known. If the copy holds no Level 3 value, **nothing in it is
  rewritten until you decide**, a phone number included. If it does hold one, everything is
  protected at once, the bare CPF included (this is the existing behaviour, see
  [When Confirmation Is Needed](#when-confirmation-is-needed-needsdecision)).
- **Basis and its limits:** the CPF, PIS and CNS check digits come from a validation routine of the
  health-plan regulator (ANS), not from the issuing agencies; the CNH check-digit rule is not
  published and is not applied. See [docs/br-pack.md](docs/br-pack.md).
- The four countries' records share files. If a record is damaged, all country packs turn off.
  Turning one on again leaves the others off, so **check all four switches**.
- The tray menu's "Brazil Detection" line reports saved settings only; it does not show that
  anything you copied was protected.

### India personal information detection (optional, off by default)

> **New in v0.4.4-beta** (work package IN-WP01), published as a pre-release. v0.4.3-beta and
> earlier do not contain it.

India detection is **not enabled automatically** -- not on a new installation and not when you update. To enable it, open Settings, find **Country Scope**, and check **India
personal information detection**. It has its own setting, separate from the other countries'. It does not re-check text you copied earlier. Latin-script labels and ASCII digits
only: Hindi and other Indian-language labels, digits and names are **not supported** (text in those scripts is left unchanged).

| Value | What PRIVON needs to recognize it |
|---|---|
| Aadhaar number | a label (Aadhaar, UID …) and twelve digits: protected at once. **Twelve digits in groups of four with no label** that pass the (second-hand) check are asked about first. A Masked Aadhaar is left as written |
| Virtual ID (VID) | a label and sixteen digits |
| PAN | the ten-character shape, with or without a label (an individual's PAN is highest sensitivity) |
| GSTIN, TAN | GSTIN: the fifteen-character shape (one value, its PAN included); TAN: a label |
| Voter ID (EPIC), passport, driving licence, UPI ID, bank account | a label and the usual shape (not confirmed by an official text for passport and driving licence); the public IFSC code is not replaced |
| Phone number | `+91` and ten digits; ten mobile digits behind a phone label; `NNNNN NNNNN` with a first digit 6-9 |
| Address | a house token (Flat, House, Plot …), the parts after it and a six-digit PIN; a PIN alone behind the word PIN/Pincode is asked about |
| Name | a name label, a relation word (S/o, D/o, W/o, C/o) or, as a question, an honorific |

**Things to know:**

- About 8 % of random twelve-digit numbers written in groups of four pass the Aadhaar check, so such a number is **asked about**, not replaced on that evidence alone. The check rule is
  second-hand: no UIDAI page that could be read states it. Twelve digits written together with no label are not read.
- A landline written with an STD code and no `+91` is not read, so that another country's number is not read twice.
- **E-mail addresses.** A highest-sensitivity value (Aadhaar, PAN, UPI ID …) that lies in or touches an e-mail address replaces the **whole address** with the value's placeholder, whatever the
  E-mail setting is. A value of lower sensitivity (a phone number, an address line) that only partly overlaps an address is protected whole and the rest of the address follows the E-mail
  setting (with E-mail off, `CNPJ: 11.222.333/0001-81@mail.test` becomes `CNPJ: [CNPJ1]@mail.test`); one that lies wholly inside an address follows the E-mail setting. The same rules apply to the Brazil
  pack (its behaviour in this respect changes from v0.4.3-beta). **Known limits up to v0.4.6-beta** ([changed in v0.4.7-beta](#changes-shared-by-the-country-packs-v047-beta)): when the address values of two countries are glued to one e-mail-like text, a host fragment such as `@a.in.` can stay;
  the U.S. and U.K. packs do not widen a value that overlaps an address (the value itself is replaced; the rest of the address is not).
- **Status:** isolated QA on a real machine (QA candidates `in4` and `in5`, synthetic data, ChatGPT Desktop) found the cases above as described; the first protection after switching a country on can take a few seconds (shortened in v0.4.7-beta, see below).
- If the copy holds no highest-sensitivity value, **nothing in it is rewritten until you decide** when a question is pending (the existing behaviour, see
  [When Confirmation Is Needed](#when-confirmation-is-needed-needsdecision)).
- **Changed in v0.4.5-beta:** the India name reading no longer takes the sentence that follows a name after a full stop (v0.4.4-beta did: `Full Name: Rahul Sharma. Thanks` replaced `Rahul Sharma. Thanks`). A full stop belongs to a name inside a token (`R.K.`), after an abbreviation of one or two letters or after a short closed list of name abbreviations (Mohd, Smt, Geo, Chas, Ste, Mme …). Two capitalised words with no separator after a name label are still read as one name.
- The seven countries' records share files. If a record is damaged, all country packs turn off; **check all seven switches**. The tray menu's "India Detection" line reports saved
  settings only. What is and is not covered, and the official basis, is in [docs/in-pack.md](docs/in-pack.md).

### Canada personal information detection (optional, off by default)

> **New in v0.4.5-beta** (work package CA-WP01), published as a pre-release. v0.4.4-beta and
> earlier do not contain it.

Canada detection is **not enabled automatically** -- not on a new installation and not when you update. To enable it, open Settings, find **Country Scope**, and check **Canada
personal information detection**. It has its own setting, separate from the other countries'. It does not re-check text you copied earlier. English and French labels (with accents) and ASCII
digits only: labels, digits and names in other scripts are **not supported** (text in those scripts is left unchanged).

| Value | What PRIVON needs to recognize it |
|---|---|
| Social Insurance Number (SIN) | a label (SIN, Social Insurance Number, NAS …) and nine digits: protected at once. **Nine digits in groups of three with no label** that pass the (second-hand) check are asked about first |
| Passport, provincial health card, driver's licence | a label and a wide shape (no provincial format is claimed: no official text with a format could be read) |
| Bank account | a label and 5 to 20 digits; the public transit, institution and routing numbers are not replaced |
| Phone number | the North American shape with one of the 58 Canadian geographic area codes (non-geographic and toll-free numbers are not read) |
| Address | a civic number (or a box, rural route …), the parts after it and a **valid postal code**; a postal code alone is asked about |
| Name | a name label (English or French) or, as a question, an honorific |

**Things to know:**

- About one in ten random nine-digit numbers written in groups of three passes the SIN check, so such a number is **asked about**, not replaced on that evidence alone; nine digits written together with no label are not read.
- **The text next to a value is kept.** A date, a time, a count, an order number or a word of the sentence next to a value stays as written (`On 12 March, 123 Main St, Toronto ON M5V 2T6` replaces only the address). When an input is ambiguous it is protected rather than cut, so a little too much can be replaced (for example `12 people` after a blank-written health number); the limits are listed in [docs/ca-pack.md](docs/ca-pack.md).
- **E-mail addresses** follow the same rules as the India and Brazil packs: a highest-sensitivity value in or touching an address replaces the whole address; the other values follow the E-mail setting.
- If the copy holds no highest-sensitivity value, **nothing in it is rewritten until you decide** when a question is pending (see [When Confirmation Is Needed](#when-confirmation-is-needed-needsdecision)).
- The seven countries' records share files. If a record is damaged, all country packs turn off; **check all seven switches**. The tray menu's "Canada Detection" line reports saved settings only. What is and is not covered, and the official basis, is in [docs/ca-pack.md](docs/ca-pack.md).

### Australia personal information detection (optional, off by default)

> **New in v0.4.6-beta** (work package AU-WP01), published as a pre-release. v0.4.5-beta and earlier do not contain it.

Australia detection is **not enabled automatically** -- not on a new installation and not when you update. To enable it, open Settings, find **Country Scope**, and check **Australia personal information detection**. It has its own setting, separate from the other countries'. It does not re-check text you copied earlier. English labels and ASCII digits only: other scripts are **not supported**.

| Value | What PRIVON needs to recognize it |
|---|---|
| Tax file number (TFN) | a label (TFN, tax file number) and 8 or 9 digits: protected at once. **Nine digits in groups of three with no label** that pass the (second-hand) check are asked about first |
| Medicare number | a label and ten digits (with an optional reference digit): protected at once; the same shape with no label and a passing (second-hand) check is asked about |
| Passport, driver licence | a label and a wide shape (no state format is claimed: no official text with a format could be read) |
| Bank account | a label and 5 to 20 digits; a BSB is **not** replaced |
| Phone number | a mobile (`04…`, `+61 4…`) or a geographic number (`02`, `03`, `07`, `08`); freephone, `13`/`1300` and `190` numbers are not read |
| Address | a street number, the parts after it, and a **state with a postcode that belongs to it**; a postcode alone is asked about |
| Name | a name label or, as a question, an honorific |

**Things to know:**

- ABN, ACN, ARBN and BSB are public business and branch identifiers and are **not protected** in this version.
- The TFN and Medicare checks are second-hand (the official algorithms could not be read), so they are used only to decide whether to **ask** about a number with no label; nine or ten digits written together with no label are not read.
- **The text next to a value is kept.** A date, a time, a count or a word of the sentence next to a value stays as written; when an input is ambiguous it is protected rather than cut.
- With every country on, a shape another country's pack also reads (a passport or licence label, say) may carry that pack's placeholder; the original is covered either way.
- A name written with a particle such as `van der Berg` is protected whole when Australia is on. With Australia off, v0.4.6-beta could replace only the first name; [v0.4.7-beta](#changes-shared-by-the-country-packs-v047-beta) protects the whole name.
- The seven countries' records share files. If a record is damaged, all country packs turn off; **check all seven switches**. Details and the official basis: [docs/au-pack.md](docs/au-pack.md).

### Changes shared by the country packs (v0.4.7-beta)

> **New in v0.4.7-beta** (work package COMMON-WP01), published as a pre-release. v0.4.6-beta and earlier do not contain these changes. No new pack, setting or placeholder type.

- **Names with a particle.** With the U.S., United Kingdom, India, Canada or Australia pack on, `Full name: Jane van der Berg` is protected whole (in v0.4.6-beta, with Australia off and the United Kingdom, India or Canada pack on, only `Jane` could be replaced). A surname that starts with a particle is read after a surname label (`Surname: van der Berg`). Without such a label a lower-case surname (`Full name: van der Berg`) is not read by the United Kingdom, India, Canada and Australia packs; with the U.S. pack on it is replaced or asked about.
- **E-mail addresses, U.S. and U.K. values.** A highest-sensitivity value that overlaps an address replaces the whole address. A lower-sensitivity value that partly overlaps a longer address is protected whole, and that replacement covers the address too, even with the E-mail setting off (`Tel: 020 7946 0123@mail.test` becomes `Tel: [전화번호1]`). Parts of an address that no value covers follow the E-mail setting, including a host fragment such as `@a.in.` left when two countries' address values are glued together.
- **Remaining e-mail limit.** A U.K. phone number that overlaps an `(at)`-style address which itself holds another phone number is not widened: with the E-mail setting on, part of the number (`020 7946`) stays; with it off, both numbers stay. The Japan pack was not changed.
- **A name before a National Insurance number.** `NI` or `NINO` ends a name only after its first word and only before a colon or a value shaped like the number. **Limit:** when `NI` is followed by a non-breaking space (with Australia or every pack on), or the text is glued together, the name can absorb `NI` and the number can be left unprotected.
- **Speed and memory.** The first protection with every pack on took about 0.36 s in isolated QA (about 4.2 s with v0.4.6-beta on the same PC). Repeated and very large scans are somewhat slower, and working memory was about 158 to 205 MB, above the project's 150 MB investigation threshold though lower than with v0.4.6-beta.

### Chrome connection and reconnection

- **Not connected:** On a fresh installation, PRIVON performs one read-only readiness
  check and may show **Connect Chrome**. Starting PRIVON or merely opening Settings does
  not create registry or manifest entries. Choose **Connect Chrome** explicitly to connect.
- **Connected:** The owned Native Messaging registration and manifest match the current
  PRIVON executable and approved extension.
- **Connection needs updating:** Moving the portable PRIVON executable can leave an owned
  registration pointing to its old path. PRIVON may notify you, but clicking the
  notification or opening Settings does not repair anything. Choose **Reconnect Chrome**
  explicitly after confirming the current PRIVON location.
- **Blocked or unavailable:** PRIVON does not take over another program's registration and
  does not silently adopt an ambiguous leftover manifest. An inspection failure is not
  shown as connected. Resolve the conflicting owner/file first; do not delete unfamiliar
  registrations merely to force a connection.

Chrome connection actions apply only to Chrome. Edge remains unavailable.

**Known limit of the published extension 0.3.2:** it does not reconnect by itself after the connection drops (for example when PRIVON is
restarted): until the browser restarts the extension, copies made on the web sites are not processed. Reload the extension on
`chrome://extensions` or restart Chrome. The fix is in the unpublished 0.5.1 extension.

---

## How long original values stay (v0.6.0-beta)

This is how PRIVON works from v0.6.0-beta. v0.5.1-beta and earlier do not have it.

- **Session values** (which placeholder stands for which value, in memory only) are dropped at the first of: a lock, a user switch or remote
  disconnect, logoff, sleep, exiting PRIVON, "Forget session values now", four hours unused, or the **session limit (12 hours by default; 8, 12 or 24)**.
- The original text kept for **Undo** is held for 10 minutes. A restored copy is taken back after 30, 60 or 120 seconds (60 by default). If it
  cannot be taken back as the computer goes to sleep, it is tried again after waking, so **the original values may still be there for a moment
  right after waking.**
- **PRIVON does not rewrite or clear an original left on the clipboard by itself.** Windows does not say whether text was copied or cut, so doing
  that could lose text you cut. Instead the tray has **"Replace the clipboard with protected text"** (it asks first: only the text stays, formatting and
  pictures are lost, and the text can be undone for 10 minutes), and you can turn on a **reminder** (2, 5, 10 or
  30 minutes; off by default). Checking copies made outside AI apps is a separate choice (off by default).
- **PRIVON does not delete from Windows clipboard history (Win+V)**: it cannot tell which items you pinned. Turn history off or clear it in Windows
  settings.
- A copy with a very large number of values to ask about (more than 5,000, for example) is not kept item by item: PRIVON only asks
  **"Protect All"** for the whole copy. A very long text cannot be undone.
- The tray's **"What remains, and how long..."** screen shows the current state and the choices: counts and times, never values.
- **Known issue:** if the question window appears while that screen is open, it can cover the "Forget session values now" button. Move
  the window to reach it.

---

## What PRIVON Does Not Guarantee

PRIVON does not claim or guarantee any of the following:

- Protection for arbitrary applications or websites. Only the exact desktop identities
  and Chrome origins in [Supported Scope](#supported-scope) are authorized.
- Protection in Edge or Antigravity; both are outside the current supported scope.
- Full anonymization.
- Regulatory/privacy-law compliance certification.
- Detection of every possible identifier beyond the categories explicitly listed above.
- Interception or monitoring of ChatGPT's network traffic.
- Automatic sending of messages — PRIVON never sends anything on your behalf; you still
  paste and send manually.
- Protection for text typed directly into the composer (direct composer typing), or any
  blocking of a send. PRIVON's officially supported and guaranteed path is the
  **clipboard path**. PRIVON does not intercept or block Enter, a mouse click on a Send
  button, a paste, or any other way of sending text, and the released application
  contains no code that tries to. The only experiments in that direction are research
  spikes in this repository (`tools/UiaInspector`) that are not part of the released
  product; in testing they did not reliably block sending (see
  [docs/threat-model.md](docs/threat-model.md)).
- That a paste, or a send, actually occurred. PRIVON protects clipboard content; it does
  not track or confirm what you subsequently did with it.
- Any persistent "safe" or "verified" state. The tray icon's tooltip shows the state of
  the LAST clipboard text PRIVON handled, and it changes with the next clipboard change
  (for example "PRIVON — Scanning, not yet protected", "PRIVON — Awaiting your decision,
  not yet protected", "PRIVON — Last rewrite to protected form verified" or "PRIVON —
  Protection unconfirmed, original may remain"). A "verified" status means only that
  PRIVON rewrote that clipboard text and read it back; it never means that a paste or a
  send was blocked or is safe, and it says nothing about what you typed or will paste. If
  a protection step fails and the failure lasts more than a couple of seconds, PRIVON
  shows one warning notification that the protection is unconfirmed and the original text
  may still be on the clipboard; it does not block anything. PRIVON checks clipboard text
  only when it is copied in a supported application. A copy made anywhere else (or one
  that is not text) is NOT checked, and the tooltip says so ("PRIVON — Copied from
  unsupported app, not scanned") instead of reporting a finished check; before anything
  has been copied it says "PRIVON — Running, nothing scanned yet". "Not scanned" and "not
  blocked" are separate facts, and PRIVON blocks nothing in either case. When you choose
  to keep an item as the original, the tooltip says "PRIVON — Original kept by choice,
  item not protected"; it never calls that finished, protected or verified, and it does
  not claim that the one-time permission was used. The tray status is a display, not a
  guarantee.
- That pasted content in the ChatGPT composer definitely matches the protected clipboard
  text. An internal capability exists to verify that the Windows clipboard write itself
  succeeded and can be read back correctly — but that is a narrower guarantee than
  confirming what ultimately ends up in the ChatGPT composer after a manual paste. PRIVON
  does not read a composer; an unused internal comparison that earlier versions carried was
  removed in v0.6.1-beta.
- That automatic Level 3 protection always completes. If the automatic write fails, no
  protected text is claimed: the tray status shows "PRIVON — Protection not fully
  confirmed" or "PRIVON — Protection unconfirmed, original may remain", and the original
  text may remain on the clipboard. After the last retry of a retryable failure that did
  not change the clipboard, and only if the same copy is proven still present, PRIVON may
  offer the confirmation prompt instead ("PRIVON — Awaiting your decision, not yet
  protected"); the original text then stays on the clipboard until you decide. Original
  text can also persist outside PRIVON's control (for example Windows clipboard history,
  cloud or sync features, phone-link or remote-clipboard tools, and third-party clipboard
  managers); PRIVON does not remove it from those places. This residual exposure (known
  internally as O-3) remains open.
- A "verified" state that includes the composer. In v0.4.1-beta, v0.4.2-beta, v0.4.3-beta, v0.4.4-beta, v0.4.5-beta, v0.4.6-beta, v0.4.7-beta, v0.4.8-beta, v0.4.9-beta, v0.5.0-beta, v0.5.1-beta, v0.6.0-beta and v0.6.1-beta the status named
  "verified" covers the clipboard rewrite and its read-back only. PRIVON does not report
  that the text in a composer was read back or matched, and a composer-level check is not
  part of the released status.

---

## Privacy Design

The statements below describe the current source code; see [Verification Status](#verification-status) for what was tested.

- All detection and protection processing is performed locally.
- No telemetry is sent by PRIVON's own code. One exception outside PRIVON's code: the .NET runtime embedded in the
  single-file release adds extra runtime telemetry to **Windows Error Reporting crash reports** (per Microsoft's
  license information for .NET on Windows). Windows, not PRIVON, decides whether a crash report is sent, according to
  your Windows diagnostic and error-reporting settings. See `licenses\MICROSOFT-COMPONENTS.txt` in the release ZIP.
- No usage analytics are collected.
- No third-party crash-reporting SDK is used.
- Diagnostic logs never record raw personal information (raw PII), and diagnostic logging
  itself is **off by default**. Running PRIVON normally creates no log file at all. For
  explicit QA/troubleshooting purposes only, diagnostics can be turned on by setting the
  environment variable `PRIVON_ENABLE_DIAGNOSTICS=1` before launching PRIVON — even then,
  logs remain metadata-only (no raw clipboard text, detected values, or protected
  replacement text).
- Local state (trusted-value list, exception list, etc.) is stored encrypted under
  `%LocalAppData%\PRIVON`.
- From v0.5.0-beta PRIVON keeps, in memory only, what it replaced in the current session so that you
  can restore it; it is dropped on lock, sign-out, exit, on request and after four idle hours.
- Within its currently implemented scope, PRIVON discards sensitive in-progress memory
  state (such as a pending confirmation decision) immediately on Windows session lock
  (Win+L).

---

## Windows SmartScreen Warning

PRIVON is not yet code-signed. Because of this, Windows may show a SmartScreen
warning about an "unknown publisher." This is expected behavior, and is common for
software that isn't code-signed yet.

If you obtained the file from the **official GitHub Release**, you can proceed as follows:

1. Click **More info** in the warning dialog.
2. Click **Run anyway**.

You do not need to, and should not, disable Windows Defender or SmartScreen itself.

---

## Exiting PRIVON

Right-click the PRIVON tray icon in the notification area, then select **Exit** to close
the program. **Exit only closes PRIVON; it is not an uninstall or cleanup action.**

### Removing a portable copy and persistent state

Before deleting the extracted folder, use the tray menu to turn **Auto-start** off. The
current UI does not provide a general removal action for the Chrome Native Messaging
registration. Do not delete an unfamiliar registry entry or manifest that PRIVON reports
as foreign or conflicting.

Deleting `PRIVON.exe` or its folder alone may leave Windows Auto-start registration, the
Chrome Native Messaging registration and manifest, encrypted product-local state under
`%LocalAppData%\PRIVON`, opt-in diagnostic logs if diagnostics were enabled, and the
installed Chrome extension and its browser-managed state. Browser extension removal is
performed in Chrome. Product-local files and any remaining owned registration may require
manual cleanup. There is no installer or uninstaller in the v0.4.0-beta line (nor in v0.3.2-beta).

---

## Auto-start (Optional)

PRIVON can optionally launch automatically when you log in to Windows.

- This is **off by default** — PRIVON does not add itself to Windows startup unless you
  explicitly turn it on.
- You can turn it on or off from the PRIVON tray icon menu at any time.
- When enabled, it is registered only for your current Windows user account — no
  administrator privileges are required, and no other user account on the machine is
  affected.
- If you later move or rename the extracted PRIVON folder while Auto-start is enabled,
  PRIVON will not falsely report Auto-start as still working — it fails closed and shows
  Auto-start as off. Simply turn it back on from the new location to re-register it.
- From v0.4.9-beta the tray menu also says why it is off: the registration points to another
  copy (for example the previous version's folder) or to a file that no longer exists, and
  PRIVON shows one notification about it at startup. Nothing is changed until you click.
- PRIVON does not overwrite or delete a `PRIVON` startup entry that does not look like one it writes (one quoted
  path to PRIVON as plain text). The tray item then reads "startup entry not recognized"; remove the `PRIVON` value
  under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` yourself to use Auto-start again.
- A copy running from a temporary folder (for example started from inside the ZIP) is not
  registered for Auto-start, and does not connect Chrome. Extract it to a permanent folder first.

**Updating:** exit the running PRIVON from its tray menu, extract the new ZIP, and start the new
`PRIVON.exe`. If you use Auto-start or the Chrome connection from a different folder than before,
turn Auto-start on again and choose **Reconnect Chrome**. Your settings and exception list are kept.

Native Messaging and Auto-start store separate absolute executable paths. After moving
PRIVON, use **Reconnect Chrome** for the Chrome connection and explicitly toggle
Auto-start from the new location. Neither path repairs itself silently.

Running PRIVON a second time while it's already running does not start a duplicate copy —
the newer launch closes, and your original PRIVON instance (tray icon, clipboard protection)
keeps running unchanged. From v0.4.9-beta the newer launch first says that PRIVON is already
running, so that an updated copy is not mistaken for the running one.

---

## Beta Status & Feedback

PRIVON is a **public beta** distributed for real-world validation. It does not
yet guarantee 1.0-level stability, and unexpected behavior may occur. If you find a
problem, please let us know via a GitHub Issue or the Discussions tab.

---

## Building From Source

> The steps below are not for ordinary users — they're for developers who want to build
> PRIVON themselves.

### Requirements

- Windows 11 x64 (the intended QA target for v0.6.1-beta; earlier releases documented
  Windows 10/11)
- .NET 10 SDK

### Restore / Build / Test

```powershell
dotnet restore PRIVON.slnx
dotnet build PRIVON.slnx -c Release
dotnet test PRIVON.slnx -c Release
```

### Publishing a build (ordinary developer publish)

```powershell
dotnet publish src/Privon.App/Privon.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:PublishReadyToRun=false `
  -p:DebugType=None `
  -o publish/win-x64
```

This produces a **self-contained** win-x64 build — end users do not need to separately
install the .NET runtime to run it. This is an ordinary local developer publish, distinct
from certified release packaging below — it performs no clean-source check, no provenance
verification, and produces no ZIP/checksum.

### Certified release packaging

`tools/publish-release.ps1` is the hardened, certified release packaging path: it verifies
the working tree is clean, builds exclusively from an isolated detached worktree pinned to
an exact Git commit, verifies the built executable actually embeds both the requested
version and that exact commit's SHA, scans for forbidden artifacts (test binaries, PDBs,
local user data files), and only then produces a ZIP + SHA-256 checksum. `-Version` is
required — there is no default:

```powershell
.\tools\publish-release.ps1 -Version "0.6.1-beta"
```

(The command above shows the invocation shape; published packages are made this
way, see [Release provenance](#release-provenance). The script produces a ZIP and a SHA-256
checksum only; it performs no code
signing, and this release line has no automatic updater.)

---

## Verification Status

- PRIVON's release gate requires the full automated test suite
  (Core/Detection/Windows/Storage/App) to pass with no failures, and the shipped product
  projects to build with 0 warnings and 0 errors, before a release candidate is packaged.
  The solution build also compiles the test projects, which build with no
  warnings from v0.5.0-beta. GitHub Actions runs the product build, the
  pure-managed unit tests and the browser-extension tests on every pull request to `main`
  (required checks), together with CodeQL. Tests that touch the real clipboard, DPAPI, the
  registry or native hooks run only on a manual disposable runner or in an isolated QA
  account (see [docs/qa-environment.md](docs/qa-environment.md)). A passing CI run is not a
  security verification. (Exact, dated pass counts belong in release evidence/release
  notes, not this evergreen document.)
- 320 real trials writing to the actual Windows clipboard: lower/medium-risk personal
  information was automatically protected and verified in every case that required it;
  higher-risk (NeedsDecision) values were correctly left for manual confirmation rather
  than silently auto-protected. (That measurement predates the 0.4.1 revision above, which
  protects Level 3 values at once.)
- Real Windows + real ChatGPT Windows Desktop clipboard-protection smoke test: passed,
  including copying content in another application before switching to ChatGPT.
- Historical desktop smoke checks confirmed that unsupported applications were not
  interfered with. Chrome Web support has its own extension and authorization tests.
- Windows session lock (Win+L) behavior smoke test: passed.
- Optional Auto-start, tested through an actual Windows restart/login with it turned on,
  and again with it turned off: passed both ways.
- Running PRIVON a second time while already running (no duplicate instance): passed.
- Release publish artifact launch smoke test: passed.

This verification reflects results within the tested scope and conditions — it does not
mean "works perfectly in every environment."

> **v0.6.1-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `8f84e0d94987117df018f72aefaaf081540354f6` (pull request #51); its product source differs from the QA candidate `061co1` (`69225c9`) only in the Claude Code connect screen's sentence about attachments; tests and documents also changed after it. The build, the safe tests, CodeQL and the managed suites passed in GitHub Actions, and the tests that use the real clipboard also ran on disposable runners.
> Isolated QA of the candidate on one computer, with synthetic values and the ChatGPT desktop app as the target: labelled Korean names and addresses, an e-mail address with a phone number after it, the Brazil, India and Canada packs on and off, an upgrade from v0.6.0-beta with the United Kingdom and Australia packs on, the Settings and tray screens, restoring one answer, and the five web addresses with an unpublished copy of the extension.
> **Not verified:** the published ZIP itself on a real device, the new connect screen on a device, Claude Desktop, a Claude Code session with a real account, the published extension and signed-in sites, the paste check on the AI sites, how long values stay on a device with this code, protection speed compared with v0.6.0-beta, exit during processing and Windows 10. On the QA computer the working set was about 150 MB (v0.6.0-beta about 146 MB); the cause is not established (see [release-gate.md](docs/release-gate.md)).

> **v0.6.0-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `3b663c31c770c3237ee91afdb5f51973a7e521a7` (pull request #47); its `src`, `extension` and `third-party` trees and `LICENSE` are identical to the QA candidate `060co4` (`181b99d`); only documents changed after it. The build, the safe tests, CodeQL and the managed suites passed in GitHub Actions, and the tests that use the real clipboard also ran on disposable runners.
> Isolated QA on one computer, with synthetic values and Claude Desktop (MSIX) as the target app: the direct clean-up and its question, the reminder, undo, taking a restored copy back, dropping the session at lock, user switch and sleep, "Forget session values now", the clean-up of old copy records and diagnostic logs, and protecting a whole copy with more than 5,000 values. After sleep the take-back was not immediate (still there at the moment of waking, gone at the check 8 seconds later).
> **Not verified:** the published ZIP itself on a real device, a remote disconnect, logoff, the session limits (8, 12 and 24 hours), the four-hour idle expiry with the 0.6.0 code, speed and memory, the ChatGPT desktop app, non-packaged Claude Desktop, the Chrome web path, the Claude Code connection and Windows 10 (see [release-gate.md](docs/release-gate.md)).

> **v0.5.1-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `0598bf19b9a1559e853ad6259d6b2ed035ddab78` (pull request #41); its `src` and `third-party` trees and `LICENSE` are identical to the QA candidate `co4` (`bb530e5`, the same `src` as `co3`); tests, CI and documents changed after it. The build, the safe tests, CodeQL and the managed suites passed in GitHub Actions.
> Isolated QA on one computer, with synthetic values: the protected copy and export, the Claude Code hook program with connect and disconnect, and, on a local test page with a QA copy of the unpublished extension, the Chrome paste check (after a defect found there was fixed). Real Claude Code was tried only against a stand-in model. The restore and undo items of v0.5.0-beta were not repeated on the device.
> **Not verified:** the published ZIP itself on a real device, a Claude Code session with a real account, Edit, NotebookEdit, MultiEdit, PowerShell and attachments with Claude Code, the paste check on the AI sites and with a published extension, the ChatGPT desktop app, non-packaged Claude Desktop, the Chrome web path and Windows 10 (see [release-gate.md](docs/release-gate.md)).

> **v0.5.0-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `aa4a21b75a7aecef1e58e60dfe68ab3baab904ca` (pull request #39); its `src`, `extension` and `third-party` trees and `LICENSE` are identical to the QA candidate `co1` (`48dfa8e`); tests, CI and documents changed after it. The build, the safe tests, CodeQL and the managed suites passed in GitHub Actions.
> Isolated QA on one computer, with synthetic values and Claude Desktop (MSIX) as the target app: 32 real-device items of restore, undo, take-back, pause and labels passed; the Windows integration and native composition tests passed in the QA account; a window switch right after a restore left no original 75 seconds later. The first QA run had 8 automated test failures and the second had 2, all caused by the tests; they were fixed and the first results are kept.
> **Not verified:** the published ZIP itself on a real device, the four-hour idle expiry on a real device (unit tests only), the ChatGPT desktop app, non-packaged Claude Desktop, the Chrome web path and Windows 10. The target app in QA was signed in with an account in ordinary use, not a dedicated test account (see [release-gate.md](docs/release-gate.md)).

> **v0.4.9-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `b654f7699abddcf25bae3954f94f4986dbb908b5` (pull request #37); its `src`, `extension` and `third-party` trees and `LICENSE` are identical to the QA candidate `co2` (`0323b5b70c4edebe852e3b8310d07ba7c22ff16c`); documents and QA scripts changed after it. The build, the safe tests, CodeQL and the managed suites passed in GitHub Actions.
> Isolated QA on one computer, with synthetic values: replacement language (Korean, English, Japanese), no-break spaces, zero-width characters, AutoStart including sign-in, a second launch and a temporary folder; with PRIVON started the ordinary way, protection in both Claude Desktop forms and in the ChatGPT Store app, settings kept across a restart, and Notepad left unchanged.
> **Not verified:** the published ZIP itself on a real device, the Chrome web path, Windows 10, how often the startup notice is shown, and the unverified items of earlier releases that this one does not touch. Where an earlier QA round reported that the PRIVON data folder was preserved and restored, that was observed inside a packaged app's view of the disk (see [release-gate.md](docs/release-gate.md)).

> **v0.4.8-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `495a6888478f75620a5682c4a115a060b83fddac` (pull request #35, documents and one README contract test; the product change is pull request #34, Claude Desktop identity for both installation forms); its `src` and `extension` trees are identical to the QA candidate `co3` (`5125977d2d5d8ed07234494ff9c4ee9c9e1a29b2`; documents and one README contract test differ). For the pull-request head, the build, safe tests, CodeQL and the managed suites passed in GitHub Actions (9 of 9 checks).
> Isolated QA of `co3` on one computer ran the named Windows integration tests (13 of 13) and real-device cases with synthetic values and no country pack on: Claude Desktop was protected in both forms (MSIX 4.23118.1.0 and 19.39161.4.0, non-packaged 19.39161.4), as was the ChatGPT Store app; the standalone Claude Code command line 2.1.356, ChatGPT Classic, Antigravity and Notepad were left unchanged; all 11 expected values matched. The managed suites were not repeated in the QA account.
> **Not verified:** the published ZIP itself on a real device, country-pack values in Claude Desktop, other windows the MSIX app opens, restarting the MSIX app on its own, the Chrome web path, Windows 10, and the v0.4.7-beta unverified items that this release does not touch.
> O-3 remains open (see [release-gate.md](docs/release-gate.md)).

> **v0.4.7-beta verification status: partial — published as a pre-release, the release gate is not complete.** The released commit is `c6ab28a79dcac8307a6719772e212bba0a8c58e8` (pull request #31, documents only; the product changes are those of pull request #30); its `src`, `extension`, `tests`, `tools`, `.github` and
> `third-party` trees and `LICENSE` are identical to the QA candidate `co2` (`4e4b74039f5e6aed1cc6f6dd7dd3bac8353ad680`; only documents differ). For the pull-request head, the build, safe tests, CodeQL and the managed suites passed in GitHub Actions (9 of 9 checks).
> Isolated QA of `co2` ran 13 managed test projects on a QA account (9,071 tests, 0 failures) and the real-machine cases (synthetic values, ChatGPT desktop path): no mismatch where an expected value existed, all 62 expected values required by the QA instructions matched, and the earlier regression tables (Australia alone 41, every pack on 42) gave the same output.
> **Not verified:** the published ZIP itself on a real device, exit during processing, the first protection immediately after switching packs on in Settings, the repeated 2 KB scan time on a real device, pasting very long text in the ChatGPT input box, the Chrome web path, non-packaged Claude Desktop, Windows 10.
> The dedicated-test-account condition rests on the Controller's answer. O-3 remains open (see [release-gate.md](docs/release-gate.md)).

> **v0.4.6-beta verification status: partial — published as a pre-release, the release gate is
> not complete.** The released commit is `b2cd5803da0d15592a56bccfa2069f3c395b67e2` (the squash merge of pull request #28); its `src`
> and `extension` trees are identical to the QA'd commit `b1706b5` (`tools`, `.github` and `third-party` are unchanged since it; only the README files, `docs/release-gate.md` and one test file differ). For the last
> pull-request head, the build, safe tests, CodeQL and the managed suites pass in GitHub Actions (9 of 9 checks, 0 failures).
> Isolated QA of candidate `au2` ran the managed suites on a QA account (12 projects passed; `Privon.App.Tests` had one failure caused by a test that still held Canadian values, fixed in
> the test only; the corrected test source passed all 3,301 App tests in a follow-up run) and the real-machine cases (synthetic values, ChatGPT desktop path) behaved as expected: Australia alone 41 of 41,
> every country pack on 42 of 42, Australia off, restart, damaged-record recovery and the fresh-install tray line. Three protection omissions found before QA (a labelled eight-digit TFN written 2-3-3, a licence with a blank after
> its letters, a name with `van der`) were fixed with reproduction tests first. **Not verified:** the published ZIP itself on a real device (the QA candidate was built from the same product sources), exit during processing,
> pasting very long text in the ChatGPT input box, the Chrome web path, non-packaged Claude Desktop, CPU and memory use, Windows 10, the real-use rate of the unlabelled grouped-number question, and the accuracy of the second-hand TFN and Medicare checks
> (the ATO and Services Australia pages could not be read). O-3 remains open and also applies to Australia's highest-sensitivity values. Known limit kept for 0.4.7: with Australia off, the other packs' name reading
> replaces only the first name of `Jane van der Berg` (the same code as v0.4.5-beta). The U.S. and U.K. packs do not widen a value that overlaps an e-mail address, and a host fragment can stay when two countries' address values are glued
> to one e-mail-like text (see [release-gate.md](docs/release-gate.md)).

> **v0.4.5-beta verification status: partial — published as a pre-release, the release gate is
> not complete.** The released commit is `5941a662a65f0196d93bc7aaa6419fde0b2a4b0d`; its `src`,
> `tests`, `extension`, `tools`, `.github` and `third-party` trees and `LICENSE` are identical to the QA candidate `ca3`
> (`d64185cefd3146ab91d9ac0c418a0dc64c114ece`; only two documents differ). For the pull-request head, the build, safe tests,
> CodeQL and the managed suites pass in GitHub Actions (disposable runner, 0 failures). Three isolated QA rounds (candidates
> `ca1`, `ca2`, `ca3`) ran the managed suites on a QA account (the last round: Canada 484, India 443, Detection 1,159, Brazil 408 and App 3,173
> tests, 0 failures) and the real-machine cases (synthetic values, ChatGPT desktop path) behaved as expected: the Canada
> cases, the sentence-boundary cases, every country pack on, Canada off, restart, damaged-record recovery and a round trip with
> v0.4.4-beta, and a 400,007-character input (replaced in 1.0 to 1.4 seconds, the next copy protected in 15 to 28 ms). One first
> observation (a name followed by a capitalised word with no separator, `Rafi Thanks`) was compared with v0.4.4-beta and is the same existing,
> known ambiguity. **Not verified:** exit during processing on a real device (the 159 to 205 ms exit was measured after the processing
> had finished), pasting very long text in the ChatGPT input box, the Chrome web path, non-packaged Claude Desktop, CPU and memory
> use, and the real-use rate of the unlabelled grouped SIN question. The QA account was treated as a dedicated test account on the
> Controller's answer; on screen it showed a name and recent conversations and could not be confirmed. The first protection after
> changing a country setting or restarting took up to about 3.0 seconds in QA (under investigation). **Known defect fixed in this release:**
> the India name reading of v0.4.4-beta took the sentence that follows a name (`Rahul Sharma. Thanks`). O-3 remains open and also applies to
> Canada's highest-sensitivity values. Known limits: the U.S. and U.K. packs do not widen a value that overlaps an e-mail address, and a host fragment can
> stay when two countries' address values are glued to one e-mail-like text (see [release-gate.md](docs/release-gate.md)). The published ZIP
> itself was not run on a real device (its contents, hash and version stamp were verified).

> **v0.4.4-beta verification status: partial — published as a pre-release, the release gate is
> not complete.** The released commit is `56218b660756f15c2c29545d064130f19f902e7c`; its `src`,
> `tests` and `extension` trees are identical to the QA candidate `b2e33dc5248f62cebec822231b44181ee12d43cb`
> (only README and four documents differ). For the pull-request head, the build, safe tests, CodeQL and
> the managed suites pass in GitHub Actions (disposable runner, 0 failures), and an isolated QA account ran the whole
> automated suite twice (candidates `in4` and `in5`: 7,830 and 7,865 tests, 0 failures). On a real machine, with
> synthetic values and the ChatGPT desktop path, the India cases (41 of 41), the e-mail cases with the
> E-mail setting on and off (16 of 16) and a 400,000-character chained input (replaced in 1.6 seconds, the next copy
> protected in 22 ms) behaved as expected. **Not verified:** exit during processing on a real device (the 227 ms
> exit was measured after the processing had finished), pasting very long text in the ChatGPT input box (blocked),
> the Chrome web path, non-packaged Claude Desktop, CPU and memory use, and the real-use rate of the grouped Aadhaar
> question. The QA account was treated as a dedicated test account on the Controller's answer; it was not confirmed on
> screen. The first protection after changing a country setting or restarting took up to 2.6 seconds in QA (under
> investigation). **Known defect fixed in this release:** with a very large number of detected values in one copy
> (for example 400,000 characters of e-mail addresses) the scan took 17 seconds, or 34 with the country packs on, and
> exit failed on its stop timeout; **v0.4.3-beta and earlier have it.** O-3 remains open and also applies to India's
> highest-sensitivity values. Known limits: the U.S. and U.K. packs do not widen a value that overlaps an e-mail
> address, and a host fragment can stay when two countries' address values are glued to one e-mail-like text (see
> [release-gate.md](docs/release-gate.md)). The published ZIP itself was not run on a real device (its contents,
> hash and version stamp were verified). Brazil's handling of values that overlap an e-mail address differs from
> v0.4.3-beta.

> **v0.4.3-beta verification status: partial — published as a pre-release, the release gate is
> not complete.** The released commit is `0feff91cd8747cc85ecd16870e5d1201d46d46ee`; its product
> source is identical to the QA candidate `137581462265776f60f30f94cdc7a27ca20d4b8c` (only
> README and two documents differ). For that candidate, the build, safe
> tests, CodeQL and the managed suites pass in GitHub Actions (disposable runner, 0 failures), and an
> isolated QA account ran the whole automated suite (7,280 tests, 0 failures). On a real machine,
> with synthetic values and the ChatGPT desktop path, 30 of 30 Brazil cases and 4 of 4 e-mail
> cases behaved as expected, along with Brazil off by default, four packs on together, restart,
> a damaged activation record, a store shared with v0.4.2-beta, and diagnostic logs without raw
> values. **Not verified:** pasting very long text on a real device (the ChatGPT input box turns a
> long paste into an attachment, so that case was blocked), the Chrome web path, non-packaged
> Claude Desktop, CPU and memory use, and the false-positive rate of the bare CPF in real use. The
> first protection after changing a country setting or restarting took 0.5 to 1.3 seconds in QA.
> **Known defect fixed in this release:** the e-mail detector's time grew with the square of the
> length of a long run of text without spaces (about 12 seconds for 20,000 characters), which
> delayed protecting the next copy; **v0.4.2-beta has it too**. O-3 remains open and also applies
> to Brazil's highest-sensitivity values. The published ZIP itself was not run on a real device
> (its contents, hash and version stamp were verified). The detection rules for Korean, Global,
> U.S., Japan and UK values are unchanged, but the shared e-mail matching engine used by Global
> e-mail detection changed. See [release-gate.md](docs/release-gate.md).

> **v0.4.2-beta verification status: partial — published as a pre-release, the release gate is
> not complete.** For the released product code, the build, the safe unit tests and the
> extension tests pass in GitHub Actions, and the managed integration suites ran with zero
> failures on a disposable runner and in an isolated Windows QA account (one Windows test
> skipped). On a real machine, with synthetic values and the ChatGPT desktop path, the QA
> observed UK detection off by default and on, independence of the three country packs,
> persistence across a restart, a damaged activation record, a store shared with a 0.4.1
> candidate build, and diagnostic logs without raw values. The UK phone detector was corrected
> after that round; its tests and the affected phone cases were run again on the final candidate,
> and all required checks pass. **Not verified:** the Chrome web path
> and non-packaged Claude Desktop (with UK values or any other), the tray line after turning UK
> detection off, CPU and memory use for this version, and the released ZIP itself (its contents
> and version stamp were verified, but it was not run on a real device). O-3 (below)
> remains open and also applies to the UK's highest-sensitivity values. See
> [release-gate.md](docs/release-gate.md).

> **v0.4.1-beta verification status: partial — this is not release approval.** The results
> listed above were obtained on earlier release lines or revisions. For the v0.4.1-beta
> candidate itself: the product build and the safe unit tests pass in GitHub Actions; a
> disposable runner and an isolated Windows QA account ran the managed integration suites
> with zero failures; clipboard protection, the decision prompt, session lock and a clean
> exit were observed on a real machine with synthetic data. Install, upgrade, recovery and
> performance results come from the preceding QA round of the same product code (one
> settings-window display file differs). **Not verified:** the Chrome web path on a real browser and Claude
> Desktop in its supported (non-packaged) installation. **Not explained:** in earlier QA,
> pressing Protect All twice left an earlier, unrelated protected text on the clipboard; a
> QA tool that itself writes the clipboard reproduced a change of that shape and PRIVON's
> own writes were all accounted for, but the earlier cause is not established. **Open
> limit (O-3):** if another program holds the clipboard busy for about 0.9 seconds or
> longer, the original text can remain and no prompt appears. The release gate obligations
> remain incomplete. For v0.4.1-beta, the approved scope is clipboard-first
> with manual paste and send; Verified refers only to clipboard write/read-back, not composer
> validation or send blocking. The supported-target checks, required PII protection, corpus,
> stale-result rejection, raw-data logging restrictions, performance, session cleanup and
> corrupted-store checks still require evidence. Automatic updater-specific gates may be
> excluded only after absence of that feature is verified in the actual artifact; manual
> release integrity, installation, upgrade and recovery checks remain required. Open risks
> remain open. See [release-gate.md](docs/release-gate.md). This is not release approval.

---

## Release provenance

<!-- FIRST_PUBLIC_RELEASE_TIMESTAMP: 2026-08-22T18:24:41+09:00 -->

**v0.1.0-beta** — first public release

- Published: August 22, 2026
- First public source commit: `98a5c2d`
- Tagged commit: `1380d44`
- Release ZIP SHA-256: `d1417848847f5f2140bbf619662973ef69c86dff65ecd45607db8acf7699281f`

**v0.2.0-beta**

- Tagged: August 23, 2026
- Tagged commit: `358c990`

**v0.2.1**

- Historical candidate; retained here as an earlier provenance record.

**v0.3.2-beta**

- Published on GitHub Releases on September 14, 2026 (pre-release).
- Tagged commit: `a575b49`
- The Chrome Web Store 0.3.2 package was submitted for review with auto-publish disabled.
- Exact submitted-package provenance is recorded in
  [`docs/release-0.3.2-store-provenance.md`](./docs/release-0.3.2-store-provenance.md).

**v0.4.0-beta**

- Published on GitHub Releases as a pre-release on November 5, 2026 (KST).
- Tagged commit: `10ecd36`
- Release ZIP `PRIVON-0.4.0-beta-win-x64.zip` (69,607,912 bytes) SHA-256:
  `3a1aab4b6a751da5bad9f73133c63614158fa44091f688f3d0da83675507bfb3`
- The release was not marked as passing the full release gate.
<!-- PROVENANCE_CHECKED 2026-12-09: the v0.4.0-beta values above were compared with the public GitHub Release (publication date, prerelease, target main), the annotated tag (peels to commit 10ecd36) and the release ZIP asset (name, 69,607,912 bytes, SHA-256 digest 3a1aab4b...bfb3). The content of the separate .sha256 asset was not re-read. -->

**v0.4.1-beta**

- Published on GitHub Releases as a pre-release on December 11, 2026 (KST) (2026-12-10T15:07:42Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.1-beta>
- Tagged commit: `4328c45a6bff8f6024280156175724e1f35a9642` (a `main` commit)
- Release ZIP `PRIVON-0.4.1-beta-win-x64.zip` (69,682,244 bytes) SHA-256:
  `77fa74ab409ff0fb285eb25e9e4fcbde8697cf49c19b190f0c4879a87daa0a94`
- The release was not marked as passing the full release gate. The Release Gate is incomplete; the open and unverified
  items (including the Chrome web path and non-packaged Claude Desktop, which are implemented but not verified on a real
  device) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-11: the v0.4.1-beta values above were compared with the public GitHub Release (publication time, prerelease, target main), the tag (commit 4328c45) and a fresh download of the release ZIP (69,682,244 bytes, SHA-256 77fa74ab...0a94) against the .sha256 asset content. -->

**v0.4.2-beta**

- Published on GitHub Releases as a pre-release on December 15, 2026 (KST) (2026-12-15T00:42:00Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.2-beta>
- Tagged commit: `7a75ffaa969b561f16b78cc8d5f5dd4df6cc1052` (a `main` commit)
- Release ZIP `PRIVON-0.4.2-beta-win-x64.zip` (69,699,545 bytes) SHA-256:
  `2d810f190206d601b65b072d5b58c4bf60c9ba10630d2cf7728353358667bf60`
- The release was not marked as passing the full release gate. The open and unverified items (including the Chrome web
  path and non-packaged Claude Desktop, which are implemented but not verified on a real device) are listed in the release
  notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-15: the v0.4.2-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 7a75ffa) and a fresh download of the release ZIP (69,699,545 bytes, SHA-256 2d810f19...bf60) against the .sha256 asset content. -->

**v0.4.3-beta**

- Published on GitHub Releases as a pre-release on December 16, 2026 (KST) (2026-12-16T07:47:19Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.3-beta>
- Tagged commit: `0feff91cd8747cc85ecd16870e5d1201d46d46ee` (a `main` commit)
- Release ZIP `PRIVON-0.4.3-beta-win-x64.zip` (69,722,724 bytes) SHA-256:
  `a64d0ff51751539392a1106fcbe70a25347347fca1939aedd4b16e3d8ff1102b`
- The release was not marked as passing the full release gate. The open and unverified items (including the Chrome web
  path and non-packaged Claude Desktop, which are implemented but not verified on a real device, and a long paste on a
  real device) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-16: the v0.4.3-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 0feff91) and a fresh download of the release ZIP (69,722,724 bytes, SHA-256 a64d0ff5...102b) against the .sha256 asset content. -->

**v0.4.4-beta**

- Published on GitHub Releases as a pre-release on December 17, 2026 (KST) (2026-12-17T06:20:59Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.4-beta>
- Tagged commit: `56218b660756f15c2c29545d064130f19f902e7c` (a `main` commit)
- Release ZIP `PRIVON-0.4.4-beta-win-x64.zip` (69,762,986 bytes) SHA-256:
  `78ca70cf504a2b5214e613f16c2962515e00443f3aa2c1fe14134c8a2c7b0e42`
- The release was not marked as passing the full release gate. The open and unverified items (including exit during
  processing on a real device, the Chrome web path and non-packaged Claude Desktop, which are implemented but not
  verified on a real device) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-17: the v0.4.4-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 56218b6) and a fresh download of the release ZIP (69,762,986 bytes, SHA-256 78ca70cf...0e42) against the .sha256 asset content. -->

**v0.4.9-beta**

- Published on GitHub Releases as a pre-release on December 23, 2026 (KST) (2026-12-23T14:52:28Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.9-beta>
- Tagged commit: `b654f7699abddcf25bae3954f94f4986dbb908b5` (a `main` commit)
- Release ZIP `PRIVON-0.4.9-beta-win-x64.zip` (69,839,291 bytes) SHA-256:
  `e109796bdb86e00fdaca7b62cd374f00f3d1d54a9761fb2be4f334d7f00d538c`
- The release was not marked as passing the full release gate. The open and unverified items (including the published
  ZIP itself on a real device, the Chrome web path and Windows 10) are listed in the release notes and in
  [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-23: the v0.4.9-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit b654f76) and a fresh download of the release ZIP (69,839,291 bytes, SHA-256 e109796b...538c) against the .sha256 asset content. -->

**v0.5.0-beta**

- Published on GitHub Releases as a pre-release on December 24, 2026 (KST) (2026-12-24T03:33:39Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.5.0-beta>
- Tagged commit: `aa4a21b75a7aecef1e58e60dfe68ab3baab904ca` (a `main` commit)
- Release ZIP `PRIVON-0.5.0-beta-win-x64.zip` (69,876,697 bytes) SHA-256:
  `621387fecea38249915763c8cc70c893dfd3a5004fc522552d108b12f0d6d3c0`
- The release was not marked as passing the full release gate. The open and unverified items (including the published
  ZIP itself on a real device, the ChatGPT desktop app and non-packaged Claude Desktop for this version, the Chrome web
  path and Windows 10) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-24: the v0.5.0-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit aa4a21b) and a fresh download of the release ZIP (69,876,697 bytes, SHA-256 621387fe...d3c0) against the .sha256 asset content. -->

**v0.5.1-beta**

- Published on GitHub Releases as a pre-release on December 24, 2026 (KST) (2026-12-24T07:27:09Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.5.1-beta>
- Tagged commit: `0598bf19b9a1559e853ad6259d6b2ed035ddab78` (a `main` commit)
- Release ZIP `PRIVON-0.5.1-beta-win-x64.zip` (69,930,074 bytes) SHA-256:
  `cad857730c45190ea63d0d878b102b7b5632e116c5b141e439485bb8aa93726c`
- The release was not marked as passing the full release gate. The open and unverified items (including the published
  ZIP itself on a real device, a Claude Code session with a real account, the paste check on the AI sites, the Chrome web
  path and Windows 10) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-24: the v0.5.1-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 0598bf1) and a fresh download of the release ZIP (69,930,074 bytes, SHA-256 cad85773...726c) against the .sha256 asset content. -->

**v0.6.0-beta**

- Published on GitHub Releases as a pre-release on December 30, 2026 (KST) (2026-12-30T08:51:29Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.6.0-beta>
- Tagged commit: `3b663c31c770c3237ee91afdb5f51973a7e521a7` (a `main` commit)
- Release ZIP `PRIVON-0.6.0-beta-win-x64.zip` (69,972,107 bytes) SHA-256:
  `72d61443d7de8f09cd935b77a1c9dcaf718af89ba07ca62697c69caa41f5a9f1`
- The release was not marked as passing the full release gate. The open and unverified items (including the published
  ZIP itself on a real device, a remote disconnect, logoff and the session limits, the paste check on the AI sites, the
  Chrome web path and Windows 10) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-30: the v0.6.0-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 3b663c3) and a fresh download of the release ZIP (69,972,107 bytes, SHA-256 72d61443...a9f1) against the .sha256 asset content. -->

**v0.6.1-beta**

- Published on GitHub Releases as a pre-release on January 1, 2027 (KST) (2027-01-01T09:32:48Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.6.1-beta>
- Tagged commit: `8f84e0d94987117df018f72aefaaf081540354f6` (a `main` commit)
- Release ZIP `PRIVON-0.6.1-beta-win-x64.zip` (69,975,875 bytes) SHA-256:
  `8c60ef0a3367510d6a497a3453c6dd7f5cb0c9b6f59c9d1ced2b818c980d4cfe`
- The release was not marked as passing the full release gate. The open and unverified items (including the published
  ZIP itself and the new connect screen on a real device, Claude Desktop, the paste check on the AI sites, the web path with
  the published extension and Windows 10) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2027-01-01: the v0.6.1-beta values above were compared with the public GitHub Release read without sign-in (publication time, prerelease, asset sizes and the digests GitHub reports) and with the tag (commit 8f84e0d). The ZIP was not downloaded again. -->

**v0.4.8-beta**

- Published on GitHub Releases as a pre-release on December 23, 2026 (KST) (2026-12-23T08:59:41Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.8-beta>
- Tagged commit: `495a6888478f75620a5682c4a115a060b83fddac` (a `main` commit)
- Release ZIP `PRIVON-0.4.8-beta-win-x64.zip` (69,832,638 bytes) SHA-256:
  `aadca49a7954b9f662c53eda3c32a86b5eff598fe1213cba31efc0fc19aff332`
- The release was not marked as passing the full release gate. The open and unverified items (including the published
  ZIP itself on a real device, country-pack values in Claude Desktop, other windows the MSIX app opens and the Chrome
  web path) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-23: the v0.4.8-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 495a688) and a fresh download of the release ZIP (69,832,638 bytes, SHA-256 aadca49a...f332) against the .sha256 asset content. -->

**v0.4.7-beta**

- Published on GitHub Releases as a pre-release on December 21, 2026 (KST) (2026-12-21T05:49:42Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.7-beta>
- Tagged commit: `c6ab28a79dcac8307a6719772e212bba0a8c58e8` (a `main` commit)
- Release ZIP `PRIVON-0.4.7-beta-win-x64.zip` (69,828,304 bytes) SHA-256:
  `89381e209df10d96fdc5a61d59d454961cfb6c327490342f5cef45e6875eddfb`
- The release was not marked as passing the full release gate. The open and unverified items (including exit during
  processing on a real device, the Chrome web path and non-packaged Claude Desktop, which are implemented but not
  verified on a real device) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-21: the v0.4.7-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit c6ab28a) and a fresh download of the release ZIP (69,828,304 bytes, SHA-256 89381e20...ddfb) against the .sha256 asset content. -->

**v0.4.6-beta**

- Published on GitHub Releases as a pre-release on December 20, 2026 (KST) (2026-12-20T12:50:36Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.6-beta>
- Tagged commit: `b2cd5803da0d15592a56bccfa2069f3c395b67e2` (a `main` commit)
- Release ZIP `PRIVON-0.4.6-beta-win-x64.zip` (69,821,963 bytes) SHA-256:
  `26b64c7bab5f95546410d0fd4f966f2e766c0af2437030c362a5e7872bff7225`
- The release was not marked as passing the full release gate. The open and unverified items (including exit during
  processing on a real device, the Chrome web path and non-packaged Claude Desktop, which are implemented but not
  verified on a real device) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-20: the v0.4.6-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit b2cd580) and a fresh download of the release ZIP (69,821,963 bytes, SHA-256 26b64c7b...7225) against the .sha256 asset content. -->

**v0.4.5-beta**

- Published on GitHub Releases as a pre-release on December 20, 2026 (KST) (2026-12-19T15:20:39Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.5-beta>
- Tagged commit: `5941a662a65f0196d93bc7aaa6419fde0b2a4b0d` (a `main` commit)
- Release ZIP `PRIVON-0.4.5-beta-win-x64.zip` (69,795,528 bytes) SHA-256:
  `063ea1f129a21f9efc8f92486cbed48d0305ec9c0f3abd0fafa7c6b7dfbab807`
- The release was not marked as passing the full release gate. The open and unverified items (including exit during
  processing on a real device, the Chrome web path and non-packaged Claude Desktop, which are implemented but not
  verified on a real device) are listed in the release notes and in [docs/release-gate.md](docs/release-gate.md).
<!-- PROVENANCE_CHECKED 2026-12-20: the v0.4.5-beta values above were compared with the public GitHub Release (publication time, prerelease), the tag (commit 5941a66) and a fresh download of the release ZIP (69,795,528 bytes, SHA-256 063ea1f1...b807) against the .sha256 asset content. -->


---

## Documentation and releases

- [GitHub Releases](https://github.com/kr-dwarf/PRIVON/releases) — published versions, ZIP files and SHA-256 checksums
- [Release gate](docs/release-gate.md) — what is and is not verified, open risks
- [Lifetime contract](docs/lifetime.md) — where original values stay, and for how long
- [Threat model](docs/threat-model.md) · [Architecture](docs/architecture.md) · [Japan pack](docs/japan-pack.md) · [UK pack](docs/uk-pack.md) · [Brazil pack](docs/br-pack.md) · [India pack](docs/in-pack.md) · [Canada pack](docs/ca-pack.md) · [Australia pack](docs/au-pack.md)
- [GitHub release manual](docs/github-release-manual.md) — how a version is built, verified and published
- [QA environment](docs/qa-environment.md) — how real-device QA is run safely
- [Contributing](CONTRIBUTING.md) · [Security policy](SECURITY.md)

---

## License

PRIVON's source code is publicly visible on GitHub and is distributed under the
**PolyForm Shield 1.0.0** license.

- This is **not** an OSI-approved open-source license — it is a **source-available**
  license. Describing PRIVON as "open source" would not be accurate.
- Ordinary use, source inspection, modification, and GitHub-style collaboration (forks,
  pull requests, etc.) are permitted to the extent the license allows.
- However, using PRIVON to provide a product or service that **competes** with PRIVON (or
  with another product the licensor provides using PRIVON) is restricted by the license.
- **Microsoft component terms can be read before you download anything.** They are linked here and also in the release notes:
  [License information for .NET on Windows](https://github.com/dotnet/core/blob/main/license-information-windows.md),
  [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm),
  [Windows SDK License](https://learn.microsoft.com/legal/windows-sdk/license), and PRIVON's own mapping
  [`third-party/dotnet/MICROSOFT-COMPONENTS.txt`](third-party/dotnet/MICROSOFT-COMPONENTS.txt). If you do not accept those terms
  for the Microsoft components, do not download or use the release ZIP.
- The release ZIP also contains Microsoft components (the .NET runtime and WPF native libraries) that keep their own terms
  (.NET Library License, Windows SDK License, MIT). The ZIP carries those texts and a mapping under `licenses\`; using PRIVON
  includes complying with them for those components (see `licenses\MICROSOFT-COMPONENTS.txt`).
- For the exact, binding terms, always refer to the [`LICENSE`](./LICENSE) file at the
  repository root. This section is a summary only — the `LICENSE` text governs.
