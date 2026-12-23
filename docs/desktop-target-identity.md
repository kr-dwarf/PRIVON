# Desktop Target Identity Matrix

Which installation forms PRIVON acts on, on what evidence, and what is deliberately left alone. The code is `TargetGate` (desktop apps) and `WebBrowserGate` / `ReleaseBrowserSupportPolicy` (browsers); `Privon.Windows` only reports facts (process name, package identity, signer). Anything not listed as supported is not processed: the tray says the copy came from an unsupported app and was not scanned, and PRIVON never claims protection for it. This table states what the code authorizes; whether a form has been verified on a real device is a separate column, and an unverified form is not advertised as verified.

## Rules

- A packaged (MSIX / Microsoft Store) app needs its **exact package family name** (ordinal comparison). The family name contains a hash of the publisher, so another publisher cannot produce it for a signed package. No version or install path is compared, so app updates do not change the decision.
- **The family name is inherited**, by every process started inside the package context (for the Claude package: MCP servers from the user's configuration, the Claude Code command line, the package's helpers). So for the Claude package the family name alone is **not** enough. The ChatGPT package rule checks the family name only and has this property (unchanged since 0.2.1).
- **Claude, in both forms** (MSIX and unpackaged): the running executable needs a trusted signature of `Anthropic, PBC` **and** the product name `Claude`, which the desktop application signs into itself. The Claude Code command line has the same signer and the same process name but signs `Claude Code`, and is excluded; the package's helpers carry no product name.
- The product name is parsed from the version resource **inside the verified file**, through the handle that was verified. The Windows version-information functions are not used, because they may take the strings from a separate `.mui` file that the signature does not cover. Bytes in the certificate table (not covered by the signature) are not accepted, and if a file's tables name different products it has no product name.
- Anything not definitely established (package identity, signature, signer, product name) is unsupported. A guarded clipboard read or write, and the composer read, capture the same facts again and compare every one of them.
- An unpackaged app is identified by a **valid, trusted Authenticode signature with the exact signer organization** (checked offline against cached revocation data; anything not definitively trusted is unsupported). Path and file version are not compared, so an update into a new `app-<version>` folder does not change the decision. An update that renamed the desktop application's product name would make it unsupported (fail-closed), not misidentified.
- The process name is only a pre-filter and is never sufficient.
- Known residual (ChatGPT package rule): a process started inside the package context, or, on a computer with Windows developer mode enabled, a locally registered unsigned package claiming the family name, is accepted if it is named `ChatGPT`. The effect is that PRIVON rewrites the clipboard (and reads the composer for verification) while that window is in front; it sends nothing anywhere and needs code already running as the same user. For Claude the signature and product name checks close this: what is left is a process that is itself Anthropic's signed desktop executable.

## Desktop apps

| App and installation form | Process | Package family | Signer | Decision | Real-device evidence |
|---|---|---|---|---|---|
| ChatGPT from the Microsoft Store (also enterprise deployment of the Store app and the offline MSIX) | `ChatGPT` | `OpenAI.Codex_2p2nqsd0c76g0` | (not compared) | Supported | Verified in earlier releases; protected again with the 0.4.8-beta candidate and with the 0.4.9-beta candidate started the ordinary way |
| ChatGPT Classic (previous desktop app) | `ChatGPT Classic` | `OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0` | executable not signed | **Not supported** | Left unchanged (1.2026.190.0) |
| Claude, unpackaged (installer that places `claude.exe` under `AnthropicClaude\app-<version>`) | `claude` | none | `Anthropic, PBC`, product name `Claude` | Supported | Protected: 19.39161.4 (0.4.8-beta candidate); 19.56994.1 (0.4.9-beta candidate, started the ordinary way) |
| Claude, MSIX package (download MSIX, enterprise deployment, machine-wide provisioning). A Microsoft Store installation has not been observed; it is covered only if it carries the same family name | `claude` (compared without case) | `Claude_pzs8sxrjxfjjc` | `Anthropic, PBC`, signed product name `Claude` | Supported from 0.4.8 | Protected: 4.23118.1.0 and 19.39161.4.0 (0.4.8-beta candidate); 19.39161.4.0 (0.4.9-beta candidate, started the ordinary way) |
| Claude Code command line (`claude.exe`, signed by Anthropic, product name `Claude Code`) | `claude` | any | `Anthropic, PBC` | **Not supported** (0.4.8: excluded in both forms, also when it owns a classic console window) | Left unchanged: standalone 2.1.356 in a classic console |
| Antigravity (Google) | `Antigravity` | none | `Google LLC` | **Not supported** (identity could be checked the same way; adding a new AI target is a separate product decision) | Left unchanged (2.42.0) |

Real-device evidence is from isolated QA on one computer with synthetic phone-number and e-mail values and no country pack on; the details and what was not run are in [release-gate.md](release-gate.md). Not observed: other windows the MSIX app opens (console or SSH prompts, a command line inside the package).

## Browsers

| Browser | Identity | Decision | Why |
|---|---|---|---|
| Google Chrome | `chrome`, unpackaged, `Google LLC`, with the PRIVON extension | Supported | Implemented; not verified on a real browser |
| Microsoft Edge | `msedge`, unpackaged, `Microsoft Corporation`, with the PRIVON extension | **Not supported** | The add-on published in the Edge store is version 0.1.0 while the current extension is 0.3.2, and the browser path has not been verified on a real browser. Support needs a republished add-on and real-browser verification first |
| Other browsers | — | Not supported | — |

## Sources

Installed-package and signature facts were read on a development computer on 2026-12-21 (package names, family names, signer organizations, product names; the desktop builds 19.39161.1 and 19.39161.4 (unpackaged) and 4.23118.1.0 (MSIX) all name `Claude`; no user data). Distribution forms: Anthropic, "Deploy Claude Desktop for Windows" (<https://support.claude.com/en/articles/12622703-deploy-claude-desktop-for-windows>); OpenAI, Windows app deployment (<https://learn.chatgpt.com/docs/enterprise/windows-deployment>); Edge add-on listing (<https://microsoftedge.microsoft.com/addons/detail/privon/fmdcgbjednllpjlogkcjmlocpnpbpljn>).
