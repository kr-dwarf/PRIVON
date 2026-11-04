# Japan country pack (PRIVON 0.4.1, work package 041-JP-WP01)

This document records what the Japan pack detects, on what official basis, what it deliberately does **not** detect, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing.

## Policy

- **Explicit opt-in, off by default.** Japan detection does not run on a new installation, after an update, or because some other setting is on. The user turns it
  on in Settings → Country Scope → *Japan personal information detection*. Until then the product serves exactly what it served before (the shipped Korean and
  Global pipeline, plus the U.S. pack if the user turned that on).
- **Independent of the United States pack.** Each pack has its own stored choice and its own activation record (country ids `Japan` and `UnitedStates` in the same
  authenticated store files). Turning one on or off never reads, writes or changes the other.
- **Fail toward protection once on.** After an intact activation, only an authenticated *Off* choice stops the pack; a missing, damaged, unauthenticated or
  newer-format choice record keeps it running. An activation record that cannot be verified keeps Japan *off* and the screen says so (it is not shown as a choice
  the user made).
- **No fixed digit-length detection.** A bare run of digits is never treated as a Japanese identifier. Every identifier below needs a Japanese label next to it, the
  exact shape the official source gives, and (for My Number) a valid check digit.
- Korean and Global detection are unchanged. Placeholder labels for the new types are ASCII (`[MY-NUMBER1]`, `[JP-PASSPORT1]`, `[JP-LICENSE1]`,
  `[RESIDENCE-CARD1]`); Japanese phone, address, name and bank values reuse the existing `Phone`, `Address`, `Name` and `BankAccount` types and their labels.

## Detected (IMPLEMENTED)

| Detector id | Rank | Level | What it needs | Official basis |
|---|---|---|---|---|
| `jp.my_number` | 35 | 3 | label (マイナンバー / 個人番号 / My Number) + 12 digits (4-4-4 groups allowed) + **valid check digit** | Sōmu-shō order No. 85 of 2014, art. 5: Qn = n+1 (n = 1..6), n−5 (n = 7..11), remainder ≤ 1 gives 0 ([e-Gov text](https://elaws.jp/view/426M60000008085)). The individual number is an "individual identification code" under art. 1 of the Cabinet Order for the Act on the Protection of Personal Information (PPC). |
| `jp.passport` | 160 | 3 | Japanese label (旅券番号 / パスポート番号) + 2 letters + 7 digits | PPC "individual identification code" list names the passport number. The 2+7 shape is confirmed from secondary sources only (see *Not verified against a primary text*). |
| `jp.driver_license` | 36 | 3 | label (運転免許証番号 / 免許証番号 …) + 12 digits | PPC list names the driver's licence number. The 12-digit structure (committee code, year, serial, check digit, reissue count) follows the National Police Agency document "運転免許証の番号の形式及び内容について" as quoted by secondary sources; its check digit is **not** public, so none is checked. |
| `jp.residence_card` | 180 | 3 | label (在留カード番号 / Residence Card No.) + 2 letters + 8 digits + 2 letters | Immigration Services Agency specimen card ("AB12345678CD"). |
| `jp.bank_account` | 190 | 3 | `口座番号` + 7 digits, or `普通/当座/貯蓄` + 7 digits | Zengin transfer format: 7-digit account number (bank code 4, branch 3). |
| `jp.phone` | 315 | 2 | mobile `070/080/090` and IP `050` (3-4-4, separators optional), `060` + 1..9, `+81` forms, and **hyphenated** fixed-line numbers (`0A-BBBB-CCCC` for 03/06; 3-3-4, 4-2-4, 5-1-4 elsewhere); toll-free and other service prefixes are excluded | Sōmu-shō numbering plan: 070/080/090/050 are 11 digits, fixed-line numbers 10 digits, 060 added by the December 2024 plan change. |
| `jp.address` | 335 | 2 | one of the 47 prefectures + a municipality designator (市 区 町 村 郡) + a house-number element (丁目/番地/番/号, kanji numerals, or hyphen-joined numbers); a preceding `〒` postal code and a building/room tail are included | Japan Post postal-code data lists the 47 prefectures; no postal-code authority snapshot is embedded. |
| `jp.name` | 355 | 2 (specific label) / 1 (generic) | label + Japanese-script value (family and given name separated by at most one blank); Latin-script values only after a Japanese specific label. Specific labels: 氏名, お名前, フルネーム, 本名, 姓, 名, ふりがな …; generic: 名前, `Name:` | Context only; no official name list exists. |

Level 3 values always ask for the user's decision, as Korean and U.S. Level 3 values do; Level 2 values are protected without asking.

## Deferred (DEFERRED — not implemented, on purpose)

| Item | Why |
|---|---|
| My Number **without** a label (bare 12 digits, or 4-4-4 groups) | The check digit passes for about 1 in 10 random numbers; a bare digit run is not evidence. Needs a Controller policy on false positives versus false negatives. |
| 住民票コード (11 digits), 基礎年金番号 (10 digits), health-insurance card symbol/number, 特別永住者証明書番号 | Named by the PPC list, but no verified format or checksum was found in a primary source in this work package. |
| Postal code alone | Identifies an area, not a dwelling; it is included only when it prefixes an address. |
| Municipality-only addresses (no prefecture), prefecture + municipality with no house number | Needs the full municipal list; an area is not a dwelling. |
| Honorific patterns (山田様, 田中さん) and names without a label | Too ambiguous without a name authority. |
| English-label passport and driver's licence | The same shapes exist in other countries' documents. |
| Hiragana-only names without an explicit separator | Indistinguishable from prose. |
| Contiguous 10-digit fixed-line numbers | A bare digit run. |
| ゆうちょ銀行 記号・番号 | Different structure; no verified source in this work package. |
| Tray readiness line for Japan | The U.S. pack has a readiness line because it depends on official-source data; Japan has none. Settings states the Japan gate. Candidate for the next work package. |
| Corporate number (法人番号) | An organisation identifier, not personal information. |

## Not verified against a primary text (reported, not hidden)

- The passport number shape (2 letters + 7 digits), the driver's licence structure, the Zengin 7-digit account number and the 060 numbering change were confirmed
  from secondary or bank-manual sources; the primary MOFA, NPA, Zengin and Sōmu-shō documents were not opened in this work package. The detectors only fire with a
  label, so a wrong shape would cost recall, not precision.
- The My Number rule was read from the e-Gov text of the Sōmu-shō order (the formula image itself could not be extracted; the Qn definition and the remainder rule
  were), and the published worked example (123456789018) reproduces under it.

## Cross-pack findings

1. **070-XXXX-XXXX is both a Korean VoIP number and a Japanese mobile number.** With Japan on, `kr.phone` (rank 300) and `jp.phone` (rank 315) find the same span; the
   frozen resolver keeps the lower rank, so Korean behaviour is unchanged and the value is protected as a phone number either way. (`JpOwnerTests`)
2. **The shipped Korean detectors find none of the Japanese identifiers** (including 090/080 numbers): with Japan off they are not protected at all. This is why the
   pack exists; it is also why the opt-in matters. (`JpOwnerTests`)
3. **Ranks 35 and 36** (`jp.my_number`, `jp.driver_license`) sit just below `kr.bank_account` (40) so a labelled, valid My Number or licence number is not
   mislabelled as a generic Korean bank account when a Korean account keyword is nearby. No Korean or U.S. rank changed.
4. Both packs' activation records live in one authenticated file (`country-activation.bin`, a list keyed by country id, like the choice file). If that file is
   damaged, **both** gates read *cannot be verified* and both packs stay off until re-enabled; this is the existing store semantics, not a Japan rule.

## Architecture changes (all append-only)

- `CountryPack.Japan = 1`; the country-ownership table lists the eight `jp.*` ids; the registry's closed id/rank table gains eight entries (the original 26 are
  unchanged); `PiiType` gains four members at ordinals 21..24 (`JpMyNumber`, `JpPassport`, `JpDriverLicense`, `JpResidenceCard`) with stable ids and alias stems.
  Tests that pinned the closed counts (21 types, 26 ids) were updated and now also pin the originals (`JapanPackAppendTests`, `BridgeSemanticTypeTests`).
- New assembly `Privon.JpProductIntegration` (detectors, gate, owner). It is layered over the U.S. owner: `UsOptInPipeline` gained an optional `additionalScopes`
  parameter so one pipeline can serve both packs.
- `Privon.App`: `CountryChoiceService` (Japan choice + activation), `SettingsViewState.JapanChoice`, `ISettingsSurface.JapanToggleRequested`, the Settings
  checkbox, and `PrivonAppComposition.CreateProduction` composes both owners over the one store.
