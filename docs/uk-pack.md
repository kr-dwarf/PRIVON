# United Kingdom country pack (PRIVON 0.4.2, work package 042-UK-WP01)

This document records what the UK pack detects, on what official basis, what it deliberately does **not** detect, what could not be verified against a primary text, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing. The pack is in development on `feat/0.4.2-uk`; no release contains it yet.

## Policy

- **Explicit opt-in, off by default.** UK detection does not run on a new installation, after an update, or because another country's setting is on. The user turns it on in Settings → Country Scope → *United Kingdom personal information detection*. Until then the product serves exactly what it served before.
- **Not retroactive.** Turning it on does not re-check text copied earlier. The Settings note says so.
- **Independent of the United States and Japan packs.** Each pack has its own stored choice and its own activation record (separate per-country entries, ids `UnitedStates`, `Japan` and `UnitedKingdom`, in the same two authenticated store files). The UK owner is layered over the Japan owner, which is layered over the U.S. owner; before a UK activation exists it returns exactly what the Japan owner returns.
- **Fail toward protection once on; fail closed before.** After an intact activation, only an authenticated *Off* stops the pack. A missing, damaged, unauthenticated or newer-format *choice* record keeps it running. An *activation* record that cannot be verified keeps the UK off and the screen says so (never shown as a choice the user made). If the shared activation file is damaged, every country's gate reads *cannot be verified* and every pack stays off until re-enabled (the existing store semantics, see `japan-pack.md`, cross-pack finding 4); Korean and Global detection are never affected.
- **No fixed digit-length detection.** A bare run of digits is never treated as a UK identifier. NHS/H&C numbers, CHI numbers, UTRs, passports, Northern Ireland licence numbers and account numbers need a label next to the value; the identifiers whose official shape is distinctive on its own (NINO with its prefix rules, a GB driving licence number with a real birth-date part, a GB IBAN with a valid mod-97 check, a +44/07 phone number) are also found without a label, at the lower level the table below gives where the shape alone is weaker evidence.
- **Turning the UK off does not promise that a UK value stays unchanged.** Another detector that reads the same shape still protects it: with the U.S. pack on, a `UK passport number:` value and a `Full name:` value are read by the U.S. detectors, and a CHI number that begins like a Korean mobile number (the example `0101011237`) is read by the shipped phone detector whatever the country settings are.
- **Dates and times are not numbers (fixed before release, `4365d92`).** `uk.phone` finds a number candidate (exact length, prefix, boundaries) on the raw text and then judges it against the written dates and times it overlaps. (1) It may not start inside one or stop in the middle of one; the exception is a year after a number whose own last four digits look like day and month (`020 7946 01 23 2026`). (2) It may not start with a date; it may start with a clock time (`01.21 234 5678`) only when no whole number stands after the time (`Call 01.30 020 7946 0123` stays a time and a number). (3) Further in, a clock time is part of the number (`020 7946 01.23`); a date is part of it behind a phone label, after `+44`/`0044`, or in a `02x` number (`020 30 10 2045`), and is otherwise a field of its own (`012 01-12-2026`, `Ref 0123 01-01-26`). A number is read at its exact length, so a following time, day or short count does not hide it. Still read as a number: `01 12 26 1030`, `01-12 103000`, `0730 08.45 100` — strings that cannot be told apart from numbers written with blanks, hyphens or dots, which the pack supports. A ten-digit `01` number followed by a single digit is covered together with that digit. A colon is not a number separator.
- **After a damaged activation record.** All country packs read *cannot be verified* and stay off. Turning one pack on again writes a new activation file, so **the other packs stay off until each is turned on again**; check all three country switches. The Settings note says that saving over a damaged file replaces it as a whole.
- **Label and value must be close.** Between a label and its value there may be a few blanks, one separator, a tab, or **one** line break. A blank line, another field or more than 6 blanks breaks the link.
- **The UK cannot take Korean, Global, U.S. or Japanese protection down with it.** Every pattern is bounded and linear, tests scan hostile inputs of 100,000+ characters in bounded time, and tests require the other packs' candidates to be identical with the UK on and off on text that has no UK value.
- **Spans and canonical values.** The pack works on raw UTF-16 (no folding, because every identifier is ASCII), so a span can never split a surrogate pair; canonical values are valid Unicode scalar sequences (an unpaired surrogate becomes U+FFFD in the canonical value only). Letters, digits, underscores, hyphens, slashes or at-signs glued to a bare identifier block the match.
- **Language-neutral internals.** The internal identifiers (`UkNationalInsurance`, `uk.nino`, …) are ASCII and language-neutral. The *country scope* of protection and the *language of the placeholder text* are separate: the five new types use ASCII stems (`[NI-NUMBER1]`, `[HEALTH-NUMBER1]`, `[UTR1]`, `[UK-PASSPORT1]`, `[UK-LICENCE1]`); phone, address, name and bank values reuse the existing `Phone`, `Address`, `Name` and `BankAccount` types and their existing stems (which are Korean today, as for Japan and the United States).

## Official sources: what was read, what could not be

Read on 2026-12-10 by an automated reader. The reader is **not** to circumvent bot protection: where a site answered with a bot challenge (HTTP 403 / Cloudflare), the page was not retrieved and nothing was done to get around it. On 2026-12-14 a second AI reader (not the implementer) read the NHS Digital, Welsh Data Dictionary and Ofcom pages, and the project owner relayed what they state; those rows are marked *second reading*. The implementer compared the relayed rules with the code and did not retrieve the text itself.

| Source named in the work package | Result | Used for |
|---|---|---|
| HMRC National Insurance Manual NIM39110 (gov.uk) | **Read** | NINO: 2 letters + 6 digits + suffix A–D; first letter never D F I Q U V; second letter never D F I Q U V O; prefixes BG GB KN NK NT TN ZZ not used; no check digit; `QQ 12 34 56 A` is "an example only" (and is itself invalid under the prefix rules) |
| GOV.UK *Find your UTR number* | **Read** | UTR is a 10-digit number; no check digit is documented there |
| HM Passport Office *Basic passport checks* (gov.uk) | **Read** | UK passport number is 9 digits, printed on page 1; no check digit documented |
| [NHS Digital *NHS number*](https://digital.nhs.uk/services/personal-demographics-service/nhs-number) | **Second reading** 2026-12-14 (the implementer's requests got a bot challenge, HTTP 403; not circumvented) | NHS and Northern Ireland H&C numbers use the same modulus 11: weights 10 down to 2, a result of 11 becomes 0, a result of 10 is invalid. `uk.nhs_number` matches |
| [Welsh NHS Data Dictionary, `nhsnumber.htm`](https://www.datadictionary.wales.nhs.uk/WordDocuments/nhsnumber.htm) | **Second reading** 2026-12-14 (no response to the implementer's plain request) | the same check rule as the row above |
| Public Health Scotland `phsmethods::chi_check` and *CHI operations* article | **Read** | CHI: 10 digits, first six DDMMYY, ninth digit odd/even, tenth a check digit; Mod-11 steps (weights 10..2, 11 minus remainder, 11 becomes 0); from August 2026 a CHI is also valid when its ten digits pass the Luhn (Mod-10) check; example `0101011237` |
| GOV.UK *ADI online services user guide* | **Read** | GB driving licence number: "the 16 characters shown on your licence, for example, ABCDE123456AB9QZ" |
| nidirect *Photocard driving licence explained* | **Read** | NI: "your unique eight digit NI driver number" |
| nhs.uk *Find your NHS number* (alternative official page) | **Read** | "a 10-digit number, for example 485 777 3456" (that example does not satisfy the modulus-11 rule as implemented here, so it is read as a format example, not as a valid number) |
| [Ofcom *numbering data*](https://www.ofcom.org.uk/phones-and-broadband/phone-numbers/numbering-data) | **Second reading** 2026-12-14 (the implementer's requests got a bot challenge, HTTP 403; not circumvented) | mobile numbers are 071–075 and 077–079. `uk.phone` reads `07` numbers except 070 and 076, which matches. The second reading covered the mobile ranges only; the other phone rules remain structural |
| Pay.UK (`wearepay.uk`) | **Not retrieved** (bot challenge) | — no modulus-checking table is embedded or applied |
| ICO (`ico.org.uk`) | **Not retrieved** (bot challenge) | replaced by the legislation text below |
| UK GDPR Articles 4 and 9 (legislation.gov.uk, alternative official source) | **Read** | "personal data": any information relating to an identified or identifiable natural person, including by an identification number; Article 9 special categories (health, biometric, genetic, …) |
| Scottish CHI specification (National Data Catalogue) | Page found but **retired and archived** | superseded by the PHS pages above |
| DVLA date-of-birth structure of the GB licence number | Not stated on the pages above | the month/day meaning of the middle digits is the widely documented layout; used only for **unlabelled** matches |

Consequences, stated exactly: the NINO, UTR, passport, CHI, GB/NI licence-number and NHS-number-length rules above come from primary pages read in this work package. The **NHS/H&C modulus-11 check and the Ofcom mobile ranges rest on the second reading of 2026-12-14**, not on a retrieval by the implementer; the check rule is also the Mod-11 that Public Health Scotland documents for CHI numbers, and is tested against an independent restatement and two synthetic numbers. The **rest of the UK phone structure (01/02/03, lengths, the 08/09 exclusion), the postcode format, the date structure of the GB licence number and the IBAN rule were not read from a primary text** (IBAN: ISO 13616, checked against the published example). They are implemented as *label-required shapes* where a wrong shape would otherwise cost precision (a wrong shape costs recall). Where no check digit is documented, none is applied (UTR, passport, licence).

## Detected (IMPLEMENTED)

| Detector id | Rank | Level | What it needs | Basis |
|---|---|---|---|---|
| `uk.nino` | 37 | 3 with a label (National Insurance / NINO / NI number), 2 without | the NIM39110 prefix and suffix rules; blanks allowed between pairs | NIM39110 (read) |
| `uk.nhs_number` | 38 | 3 | label (NHS number/no/ID, H&C number, Health and Care number; bare `NHS`/`H&C` needs a real separator) + 10 digits (3-3-4 or contiguous) + modulus-11 check digit | nhs.uk (10 digits, read); check rule: NHS Digital and Welsh Data Dictionary (second reading) |
| `uk.chi_number` | 39 | 3 | label (CHI / Community Health Index) + 10 digits whose first six are a real DDMMYY day and month, and a check digit that passes **modulus 11 or (from August 2026) the Luhn modulus 10** | Public Health Scotland `chi_check` and CHI-operations pages (read) |
| `uk.utr` | 155 | 3 (confidence Medium) | label (UTR / Unique Taxpayer Reference / tax reference) + 10 digits (5-5 allowed); no check digit | GOV.UK (read) |
| `uk.passport` | 165 | 3 | `passport` label + 9 digits (a bare "passport" needs a real separator; `UK`/`British`/`GB` qualifies the label and raises confidence) | HM Passport Office (read) |
| `uk.driving_licence` | 166 | GB: 3 with a label, **1 without** (Controller policy 2026-12-10: the user is asked until false positives are measured); NI: 3 | GB with a label: the official shape (5 letters/9s, 6 digits, 2 letters/9s, a digit, 2 letters, the official example `ABCDE123456AB9QZ` passes). GB **without** a label: the same shape **plus** the documented date structure (month 01–12 or 51–62, day 01–31, 9 only as padding, first initial a letter). NI: 8 digits next to a driving-licence label | GOV.UK ADI guide and nidirect (read); the date structure is the widely documented DVLA layout, **not stated on the official page** |
| `uk.bank_account` | 195 | 3 / 2 | a labelled 8-digit account number (3), a labelled sort code (2), a hyphenated sort code followed by an 8-digit account number as one value (3), and a GB IBAN with a valid ISO 13616 mod-97 check (3, found without a label) | IBAN: ISO 13616 mod-97 (published example `GB82 WEST 1234 5698 7654 32`); account/sort-code shapes from Pay.UK conventions, **page not retrieved**; no modulus-check table is embedded |
| `uk.phone` | 316 | 2 | `+44`/`0044` forms; `07` + 9 digits (070 personal numbering and 076 pagers excluded); 01/02/03 numbers written with a separator, or contiguous next to a phone label; dates and clock times are set aside first; 08/09 service numbers are **not** read | mobile ranges: Ofcom (second reading); the rest structural |
| `uk.address` | 336 | 2 | on one line: a house number (optionally `Flat N,`), one to four capitalised words ending in a street designator (Road, Street, Avenue, Lane, Close, Drive, …), up to four locality words and a UK postcode | postcode format widely documented; **no Royal Mail PAF data embedded** |
| `uk.name` | 356 | 2 (specific label), 1 (generic `name:` or an honorific) | label (full name, first/last/family/given/middle name, forename, surname, patient, customer name, account holder) + a real separator + 1–4 capitalised words; or an honorific (Mr, Mrs, Ms, Miss, Mx, Dr, Prof, Sir, Dame, Lord, Lady, Rev) + capitalised words; a name ends before the label of the next field | structural |

Level 3 values are protected at once, together with every other value the policy protects or asks about in the same copy (the 0.4.1 O-3 revision applies unchanged); the decision prompt remains the fallback when the automatic rewrite cannot be confirmed. Level 1 values (generic `name:` and honorific forms) follow the existing decision-prompt policy.

## Deferred (DEFERRED — not implemented, on purpose)

| Item | Why |
|---|---|
| Immigration identifiers (BRP number, share codes, Home Office references, UAN) | No official primary page with a verifiable format was reachable; guessing a shape would only add false positives |
| NHS/CHI/H&C numbers **without** a label | A bare 10-digit run passes the modulus-11 rule about 1 time in 11; not evidence |
| Modulus check of sort code + account number (Pay.UK tables) | Third-party data and a page that could not be retrieved; redistribution terms not examined (nothing is embedded) |
| Bare postcode | An area, not a dwelling (a postcode covers a small group of properties); included only as the tail of an address |
| Addresses without a street designator (a named house, a farm, a flat block name) and addresses split over several lines | Needs a name list or Royal Mail PAF data |
| Names without a label or an honorific; surnames only in prose | Indistinguishable from prose without a name authority |
| 08/09 service numbers, 070 personal numbering, 076 pagers | Organisations or non-personal routing, not people |
| Check digit of the UTR | Not documented on the GOV.UK page |
| Company registration numbers, VAT numbers | Organisation identifiers, not personal information |
| Re-checking text copied before the UK pack was turned on | No automatic re-evaluation of an earlier clipboard generation |
| Special-category content (health conditions, ethnicity, religion, …) | The product detects identifiers and contact data, not meaning; see "UK GDPR" below |

## UK GDPR: what the product can and cannot see

UK GDPR Article 4(1) defines personal data as any information relating to an identified or identifiable natural person, including by reference to an identifier such as a name or an identification number; Article 9 adds special categories (for example data concerning health). PRIVON's detectors recognise **identifiers and contact details** by their shape and context (the table above). They do not understand meaning: an NHS number is detected as an identifier, a sentence describing a diagnosis is not detected. Passing a text through PRIVON is not a determination that it is free of personal data and is not a compliance control.

## Third-party data and redistribution terms

No third-party data set is embedded or redistributed by the UK pack: no Royal Mail PAF (postcode address file), no Ofcom number-range list, no Pay.UK modulus-checking weights, no NHS or ONS data. Everything is code written for this repository from the structural rules above. The ZIP's existing third-party notices (the Microsoft components) are unchanged. If a later version embeds any of those data sets, its licence and redistribution terms must be read and recorded first.

## Cross-pack findings (observed by tests, `UkCrossPackTests`)

1. **UK mobile numbers** are one Level 2 phone candidate whichever packs are on; with the UK pack off the shipped Korean detectors do not read them at all (this is why the pack exists).
2. **`UK passport number: 123456789` with the U.S. pack on** yields one Level 3 candidate (the same span is read by `uk.passport` and `us.passport`; the shared resolver keeps one, the value is protected either way).
3. **`12-34-56 12345678`** (a sort code and an account number) is one Level 3 candidate even for digit strings that also pass the card Luhn check.
4. **Names**: with the U.S. pack on, `Full name: Alice Smith` is read by both `uk.name` and `us.name`; one candidate remains. Turning the UK off while the U.S. pack is on can only hand such a span to the U.S. detector, never drop a value another pack already protects.
5. **Ranks 37, 38, 39** sit just below `kr.bank_account` (40) so a labelled, valid NINO or health number is not mislabelled as a generic Korean bank account; 155, 165, 166 and 195 sit between the U.S./Japan identifiers and email; 316, 336 and 356 follow the existing phone/address/name ranks. No existing rank changed.
6. The Korean registration-number and card detectors, the Global detectors and the U.S./Japan packs return identical candidates with the UK pack on and off on text that contains no UK value (`UkOwnerTests`).

## Architecture changes (all append-only)

- `CountryPack.UnitedKingdom = 2`; the country-ownership table lists the ten `uk.*` ids; the registry's closed id/rank table gains ten entries (the 34 earlier ones are unchanged); `PiiType` gains five members at ordinals 25..29 (`UkNationalInsurance`, `UkHealthNumber`, `UkUtr`, `UkPassport`, `UkDrivingLicence`) with stable ids and ASCII alias stems. Tests that pinned the closed counts (25 types, 34 ids, 2 packs) were updated and now also pin the earlier values (`UkPackAppendTests`, `BridgeSemanticTypeTests`, `JapanPackAppendTests`).
- New assembly `Privon.UkProductIntegration` (cores, detectors, gate, owner). `UkGatedOptInOwner` is layered over `JpGatedOptInOwner` (itself over `UsGatedOptInOwner`) and builds a pipeline for any combination of the three packs through the same composer the U.S. owner uses; the pipeline is rebuilt only when the combination changes.
- `Privon.App`: `CountryChoiceService` (UK choice + activation, country id `UnitedKingdom`), `SettingsViewState.UkChoice`, `ISettingsSurface.UkToggleRequested`, the Settings checkbox and note, `SettingsCoordinator.HandleUkToggle` (the same failed-save discipline as the other packs: one announcement after the redraw, never an exception to the UI), `UkReadiness` / `IUkReadinessSurface` (a read-only tray line of the **saved** state, never a claim that detectors are running), and `PrivonAppComposition` layering the UK owner. No composer, send-guard, target-authorization or platform support changed.

## Tests

- `Privon.UkProductIntegration.Tests` (pure managed, part of the safe CI step): detector rules and boundaries for every detector, the NHS rule against an independent restatement on 1,000 random prefixes, IBAN/NINO/licence validity functions, Unicode (surrogates, no-break spaces, other-script neighbours), hostile 120,000-character inputs, the gate and owner built from fake sources (every combination of the three packs, independence, FAIL_TOWARD_PROTECTION, caching), and the cross-pack findings.
- `Privon.Detection.Tests`: the append tests above.
- `Privon.App.Tests` (T1: real store files and DPAPI; disposable runner or QA account only): `UkShippedOptInTests` (activation records, restart, corrupt activation/choice records, the three-pack independence in the store, the settings coordinator and its failed-save path, the tray line, and the **real processor's replacement text** carrying only ASCII stems and no raw UK value); `UkCompositionTests` (T2: the real composition graph; isolated QA account only).
- All values are synthetic. The Ofcom drama ranges (`07700 900xxx`, `020 7946 0xxx`, `0161 496 0xxx`) are used for phone fixtures.

## Policy decisions applied (Controller, 2026-12-10)

- An unlabelled NINO that meets the strict official format is **Level 2** (protected at once).
- An unlabelled GB driving licence number is **Level 1** (the user is asked) until its false-positive rate has been measured; a labelled one needs only the official shape and is Level 3. In the candidate policy Level 1 is only a *decision* when the detector's confidence is Medium (Level 1 + Low is a Bypass), so the Level 1 detections of this pack (unlabelled GB licence, generic `name:` and honorific names) use Medium.
- A generic `passport number` label is accepted; the overlap with other countries' 9-digit passports is checked by tests (one candidate, one placeholder, never left raw) rather than avoided.
- Names stay label- or honorific-based.

## Compatibility with the shared store and earlier versions

The store code is **unchanged** by 0.4.2: the UK is one more country id (`UnitedKingdom`, 1–32 ASCII letters) inside the same two authenticated files, whose format version stays 1, so an earlier version reads the same files and keeps entries it does not know when it saves its own country (`UkSharedStoreCompatibilityTests`, real store). An upgrade finds no UK record and reads it as *Missing* (neither on nor off). The shared-file semantics documented for Japan are unchanged: a save over a missing, damaged or stale file replaces that file as a whole, and a damaged activation file takes every country's gate down while Korean and Global protection continue.

## Verification status (2026-12-14)

- Development account, pure managed code only: Core 36, Detection 1,083, UsSsn 350, UsMbiSevis 242, UkProductIntegration 226; 0 failures; the solution builds with 0 errors and no warning in a product project.
- GitHub (branch `feat/0.4.2-uk`, head `8848ca5`): CI (product build, safe unit tests incl. the 226 UK tests, extension tests) **success**; the manual disposable-runner workflow (Storage 139, Japan integration 478, U.S. integration 1,145, App tests without the native classes 2,493 incl. `UkShippedOptInTests`) **success**. A first managed run found two real policy defects (Level 1 + Low confidence is a Bypass) and three pinned source-structure assertions to update; all were fixed in the same work package. One timing-based test (`Bug002AutonomousRetryTests.Red004...`) failed once on the first run and passed on the next; it is an existing test, unrelated to the UK code, and is recorded as a flaky candidate.
- **Isolated QA account, candidate `c6f7013`, 2026-12-14:** Storage 139, UkProductIntegration 226, U.S. integration 1,145, Japan integration 478, App 2,989 (incl. the 3 `UkCompositionTests`), Windows integration 566 passed and 1 skipped (W1b). On the real machine, with synthetic values and the ChatGPT desktop path: off by default, immediate protection after turning on, the decision prompt for the two Level 1 cases, bare digits and a bare postcode unchanged, independence of the three packs, persistence across a restart, fail-closed on a damaged activation record with Korean protection continuing, and the store opened and saved by a 0.4.1 candidate build without losing the UK setting. No synthetic raw value appeared in the diagnostic logs.
- Together with the pure managed projects run in CI (Core, Detection, UsSsn, UsMbiSevis), each test counted once: **7,254 passed, 1 skipped (W1b)**; the browser extension's tests are not in this count.
- **Not verified on a real machine:** other supported apps and browser paths with UK values, the tray line after the user turns the UK off, an officially released 0.4.1 package, CPU and memory use. These results are not a release approval.
