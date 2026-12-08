# Japan country pack (PRIVON 0.4.1, work packages 041-JP-WP01, 041-JP-WP01R, 041-JP-WP01R2 and 041-JP-WP01R2.1)

This document records what the Japan pack detects, on what official basis, what it deliberately does **not** detect, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing.

## Policy

- **Explicit opt-in, off by default.** Japan detection does not run on a new installation, after an update, or because some other setting is on. The user turns it
  on in Settings → Country Scope → *Japan personal information detection*. Until then the product serves exactly what it served before (the shipped Korean and
  Global pipeline, plus the U.S. pack if the user turned that on).
- **Not retroactive.** Turning Japan detection on does not re-check what was copied before: text already on the clipboard stays as it was until it is copied again.
  The Settings note says so.
- **Independent of the United States pack.** Each pack has its own stored choice and its own activation record (separate per-country entries, ids `Japan` and
  `UnitedStates`, in the same two authenticated store files). Turning one on or off does not write the other's entry while the shared file is intact. A save over
  a missing, damaged, unauthenticated or stale file replaces that file as a whole and discards the other country's entry in it (see Cross-pack findings, item 4).
- **Fail toward protection once on.** After an intact activation, only an authenticated *Off* choice stops the pack; a missing, damaged, unauthenticated or
  newer-format choice record keeps it running. An activation record that cannot be verified keeps Japan *off* and the screen says so (it is not shown as a choice
  the user made). The 0.4.1 candidate also shows this saved state as one tray menu line (see "Not done" below); it reports saved settings only.
- **No fixed digit-length detection.** A bare run of digits is never treated as a Japanese identifier. Every identifier below needs a Japanese label next to it, the
  exact shape the official source gives, and (for My Number) a valid check digit.
- **Label and value must be close.** Between a label and its value there may be a few blanks, one separator (`: = # | , 、` or the particle は/が), a tab, or **one**
  line break (then only blanks or table pipes). A blank line, another field, or more than 6 blanks breaks the link. Tabs, pipes and one line break are real separators,
  so TSV rows (`マイナンバー<TAB>123456789018`), a label on its own line, and markdown rows (`| 口座番号 | 1234567 |`) are read. A header row is **not** paired with a value
  row (`| マイナンバー | 氏名 |` above `| 123456789018 | 山田 |`): that is a column-alignment problem and is listed as deferred.
- **Japan cannot take Korean and Global protection down with it.** An exception from any detector fails the whole scan, so every Japan pattern is bounded (no
  unbounded blank runs, no unbounded line breaks) and the overlap bookkeeping is linear. Tests scan hostile inputs of 100,000+ characters and require both a bounded time
  and that Korean / Global candidates are identical with Japan on and off.
- **Neighbouring values keep their own spans.** An address ends at its own house number: a house-number chain starts at a digit boundary, never starts with `0`, and has at most
  8 digits, so a phone number (`03-1234-5678`, `010-1234-5678`, `+81 3-...`), a resident registration number or a card number that follows an address is never absorbed into it. (WP01
  let the address swallow a following phone number, which hid it when Address was OFF, and let an adjacent Level 3 value suppress the address.) A name ends before the label of the next
  field on the line (住所, 電話, 生年月日 …). After `丁目` the house number is short (up to three elements of at most three digits, set off from what follows), so a card
  `4111-1111-1111-1111`, an account `110-123-456789`, an SSN `123-45-6789` or a phone `202-555-0123` after `…2丁目` is an independent value and the address ends at `丁目`
  (WP01R2 still took a fragment of it, which suppressed the address next to a Level 3 value). The house-number elements of one address follow each other with blanks only:
  an address is never extended across another field's label, a name or a sentence (`…2-8-1 氏名 山田太郎 電話 1234-5678` is an address, a name and a field label), and the text
  between the municipality and the first house-number element must be a town name, not other fields. The tail of a preceding phone number (`…555-0123`) is not a postal code.
- **Malformed Unicode cannot fail the scan.** The shared resolver rejects a candidate whose canonical value is not a valid scalar sequence, and a rejection fails the whole scan
  (Korean and Global protection included). Japan canonical values are therefore sanitized (an unpaired surrogate becomes U+FFFD in the canonical value only; the raw span is
  untouched and never split). This was a defect introduced by WP01 (the address and name canonical values were raw text); the shipped Korean/Global detectors did not fail on the
  same inputs in the probes run for WP01R2 (not an exhaustive proof).
- **Character forms.** The Japan detectors fold their own copy of the text (full-width letters, digits and punctuation, the ideographic space, half-width katakana with
  voiced marks and U+FF70, compatibility ideographs, zero-width characters) and map every span back to exact raw UTF-16 positions. A surrogate-pair kanji is one character and
  a span never splits it. The shared `TextNormalizer` is not used or changed, and no global NFKC is applied.
- Korean and Global detection are unchanged. Placeholder labels for the new types are ASCII (`[MY-NUMBER1]`, `[JP-PASSPORT1]`, `[JP-LICENSE1]`,
  `[RESIDENCE-CARD1]`); Japanese phone, address, name and bank values reuse the existing `Phone`, `Address`, `Name` and `BankAccount` types and their labels.

## Detected (IMPLEMENTED)

| Detector id | Rank | Level | What it needs | Official basis |
|---|---|---|---|---|
| `jp.my_number` | 35 | 3 | label (マイナンバー / 個人番号 / My Number) + 12 digits (4-4-4 groups allowed) + **valid check digit** | Sōmu-shō order No. 85 of 2014, art. 5: Qn = n+1 (n = 1..6), n−5 (n = 7..11), remainder ≤ 1 gives 0 ([e-Gov text](https://elaws.jp/view/426M60000008085)). The individual number is an "individual identification code" under art. 1 of the Cabinet Order for the Act on the Protection of Personal Information (PPC). |
| `jp.passport` | 160 | 3 | Japanese label (旅券 / パスポート, with or without 番号 / No.) + 2 letters + 7 digits | PPC "individual identification code" list names the passport number. The 2+7 shape is confirmed from secondary sources only (see *Not verified against a primary text*). |
| `jp.driver_license` | 36 | 3 | label with 番号 / No. (運転免許証番号, 免許証番号 …) + 12 digits; the short labels (免許証, 運転免許証, 免許) need a real separator (`:`, `\|`, tab, line break), not just a blank | PPC list names the driver's licence number. The 12-digit structure (committee code, year, serial, check digit, reissue count) follows the National Police Agency document "運転免許証の番号の形式及び内容について" as quoted by secondary sources; its check digit is **not** public, so none is checked. |
| `jp.residence_card` | 180 | 3 | label (在留カード番号 / Residence Card No.) + 2 letters + 8 digits + 2 letters | Immigration Services Agency specimen card ("AB12345678CD"). |
| `jp.bank_account` | 190 | 3 | `口座番号`, or `口座` / `預金口座` with a real separator, or `普通/当座/貯蓄` + exactly 7 digits that are **not an amount** (no 円 / 万 / ドル … after them, no decimal, and no thousands group such as `1234567,000` after a plain label). In a delimited row the next cell is not a thousands group: `普通,1234567,0312345678` and `普通,1234567,001` give the account `1234567` exactly (the bare ten-digit phone run is still not claimed) | Zengin transfer format: 7-digit account number (bank code 4, branch 3). |
| `jp.phone` | 315 | 2 | mobile `070/080/090` and IP `050` (3-4-4, separators optional), `060` + 1..9 (see below), `+81` forms, and **hyphenated** fixed-line numbers (`0A-BBBB-CCCC` for 03/04/06; 3-3-4, 4-2-4, 5-1-4 elsewhere); toll-free and other service prefixes are excluded | Sōmu-shō numbering plan: 070/080/090/050 are 11 digits, fixed-line numbers 10 digits. Two-digit area codes are 03, 04 and 06 (the city of Tokorozawa prints `04-2998-1111`). |
| `jp.address` | 335 | 2 | one of the 47 prefectures + a municipality designator (市 区 町 村 郡) + a house-number element (丁目/番地/番/号, kanji numerals, a bare number after 丁目, or hyphen-joined numbers); one or two blanks between components are allowed; a hyphen chain is a house number only if it starts at a digit boundary, does not start with 0 and has at most 8 digits (after `丁目` at most three elements of three digits); later elements follow with blanks only; a preceding `〒` postal code is included, and so is a building/room tail: a building name introduced by a building keyword (ビル, マンション, ハイツ, タワー …), or (041-JP-TRIGGER-16/-18, D1) a building name WITHOUT a keyword that directly follows the house number (at most two blanks) and is immediately followed by a designator (a number + 号室/号/階/F/f) that ends a word (not `3階建て`, `3号線`, `3号館`, `3号棟`, `3Fax`: a `階` followed by 建, a `号` followed by 線, 館 or 棟, an `F`/`f` followed by a letter or digit): one token of 2..25 characters (katakana, kanji, ASCII letters; digits after the first character), never a hiragana word and never one that starts with a field label (`氏名山田太郎`); `号室` is enough for any such token, while `階`/`号`/`F`/`f` also need a katakana letter in the name (`ハイム`, `グランド新宿`) or a name that ends with the building noun `館` (`安田生命館 12階`; 041-JP-TRIGGER-19, a closed list of one); when only the front part of a name is a building keyword (`パークハウス新宿 101号室`) the rest of the name that follows it directly, with its designator, is included too | Japan Post postal-code data lists the 47 prefectures; no postal-code authority snapshot is embedded. |
| `jp.name` | 355 | 2 (explicit boundary) / 1 (generic label, subject-particle form, bare blank) | label + an **explicit boundary** (`: = \| , 、`, a tab, a line break, or `「…」` / `(…)`) + Japanese-script value (up to three tokens separated by one blank). Specific labels: 氏名, お名前, フルネーム, 本名, 姓, 名, ふりがな …; generic: 名前, `Name:`. The form `氏名は田中一郎です` is read only as a question (Level 1) and only with a copula. Adjacent text is no boundary (`氏名を入力してください`, `氏名または名称`, `名前を付けて保存`, `名前解決` are never names). A name stops before the label of the next field on the line; a space-separated name followed by such a label (`氏名 山田太郎 生年月日 …`, `お名前 佐藤花子 電話 …`) is read as a labelled record (Level 2). A table header cell that is itself a field name (`電話番号`, `年齢`, `性別`, `生年月日`, `メールアドレス`, `部署`, `住所` …; a closed list, no suffix rule) is never a name. After a structured label with a specific label a name may begin with a function word (`等々力 太郎`, `からさわ たろう`); a bare function word is never a name. | Context only; no official name list exists. A closed list of interface words and function words is excluded (a heuristic, not a name authority). |

Level 3 values are protected at once, together with every other value the policy protects or asks about in the same copy, as Korean and U.S. Level 3 values are (041-JP-TRIGGER-23: the clipboard path's revision of "Level 3 always asks"; the user's decision prompt is only the fallback when that write failed and the copy is provably unchanged). A value the user switched off or trusted, and a low-confidence Level 1 match, are left alone. A value that must be protected or decided but cannot be named (no canonical value) ends the attempt before any write (error status, the original text may remain). Level 1 values on their own still ask; Level 2 values are protected without asking.

### Phone `060`

`060` + 1..9 is the 11-digit format the December 2024 numbering-plan change added for mobile carriers. On **2026-07-08** the carriers (NTT docomo, KDDI, Okinawa
Cellular, SoftBank, Rakuten Mobile) announced that the start of service is **postponed**, with no new date
([docomo notice](https://www.docomo.ne.jp/info/news_release/2026/07/08_00.html)). The detector therefore recognises the format as a **future-compatible** form kept from
WP01; it is not a claim that 060 numbers are in use, and the policy was not widened in WP01R.

### Japan Post Bank

Japan Post Bank's own account identifier is a **5-digit `記号` and a `番号`** of 8 digits (7 or fewer for some account kinds)
([official page](https://www.jp-bank.japanpost.jp/kojin/sokin/furikomi/kj_sk_fm_furikomi.html)); the page says these cannot be used for transfers from other banks, which use
`店名`, `預金種目` and a `口座番号` instead. The digit count of that inbound `口座番号` and the rule that derives it from `記号・番号` are given only in images on the official pages
and were **not verified** here. Consequences, stated exactly: `jp.bank_account` does not read `記号・番号` pairs at all; an 8-digit `番号` is not matched; a labelled `口座番号`
of exactly 7 digits is matched whichever bank it belongs to (the detector knows labels and shapes, not banks), which for a Japan Post Bank inbound `口座番号` of 7 digits would
protect it. An earlier version of this page claimed a Japan Post Bank number could never be confused with an ordinary account number; that was not established and is withdrawn.
A dedicated Japan Post Bank detector is **DEFERRED**.

## Deferred (DEFERRED — not implemented, on purpose)

| Item | Why |
|---|---|
| My Number **without** a label (bare 12 digits, or 4-4-4 groups), and My Numbers with a wrong check digit | The check digit passes for about 1 in 10 random numbers; a bare digit run is not evidence. Needs a Controller policy on false positives versus false negatives. |
| 住民票コード (11 digits), 基礎年金番号 (10 digits), health-insurance card symbol/number, 特別永住者証明書番号 | Named by the PPC list, but no verified format or checksum was found in a primary source. |
| Postal code alone | Identifies an area, not a dwelling; it is included only when it prefixes an address. |
| Municipality-only addresses (no prefecture, e.g. `西新宿2丁目8`), prefecture + municipality with no house number | Needs the full municipal list; an area is not a dwelling. A text whose address cannot be delimited is **not claimed at all**, so it is never half-protected. |
| A building name with no recognised building keyword and NO room designator after it; a kanji-only or ASCII-only name whose only designator is 階/号/F/f, unless it ends with 館 (`会議 3階`, `ABC 3F`; also `山田邸 3階`, `A棟 3階`, `独身寮 3階`: 邸, 棟 and 寮 have no evidence as building-name endings and are not building nouns here); a name of several blank-separated tokens, or the blank-separated rest of a keyword-prefixed name; a building name WITHOUT a building keyword that contains a hiragana letter (`さくらハイム 101号室`, `ハイムさくら 101号室`: the address ends at the house number; a name with a keyword, such as `ひまわり荘 101号室`, is covered by the keyword rule); a building or room on the next line | The address span ends at the house number (or at the keyword); the building name and the room stay outside it (a documented limit, not a claim of full coverage). Since 041-JP-TRIGGER-16/-18 (D1) a keywordless building name that is directly followed by a room designator (`…2-8-1 新宿ハイム 101号室`, `…第一生命館 501号室`, a katakana name + `3階`) IS part of the address, and so is the rest of a name that starts with a building keyword (`パークハウス新宿 101号室`). An address is still not extended across a line break, another field's label, a name or a sentence (WP01R2.1). Known over-claim (text that is not a building name can be replaced together with the address; nothing is revealed that was protected before): (a) an ordinary katakana word right after the house number followed by a floor or room mark (`…2-8-1 ミーティング 3階`); (b) any single non-hiragana word followed by `号室` (`…2-8-1 会議 101号室`), because a room mark is enough for any such word; (c) facility names, because a name that ends with 館 is a building noun here (`…2-8-1 映画館 3階`, `…2-8-1 図書館 2階`, `…2-8-1 別館 2階`). The Japan address rule does not claim to protect every Japanese address in full: the unsupported forms above stay in plain text. |
| Contiguous ten-digit fixed-line numbers inside a CSV cell (`普通,1234567,0312345678`) | A bare digit run; only the account is claimed (see the bank row). |
| Header-row tables (labels in one row, values in the next) and CSV with a header | Pairing columns needs table structure; pairing rows by position would risk joining different rows. |
| Honorific patterns (山田様, 田中さん) and names without a label | Too ambiguous without a name authority. |
| English-label passport and driver's licence | The same shapes exist in other countries' documents. |
| Hiragana-only names outside a structured field | Indistinguishable from prose. |
| Contiguous 10-digit fixed-line numbers | A bare digit run. |
| ゆうちょ銀行 記号・番号 detector | Different structure (see above). |
| Accounts of 6 or fewer digits | A wider shape than the Zengin format. |
| Re-checking text copied before Japan was turned on | No automatic re-evaluation of an earlier clipboard generation. |
| Detector readiness for Japan | The U.S. pack's tray line also reports whether its official-source data is usable; Japan needs no such data. The Japan tray line of the 0.4.1 candidate (menu text and tooltip) reports the saved enablement record and setting only; it does not show that detectors are running or that anything was protected. It has not been tested. |
| Corporate number (法人番号) | An organisation identifier, not personal information. |

## Not verified against a primary text (reported, not hidden)

- The passport number shape (2 letters + 7 digits), the driver's licence structure and the Zengin 7-digit account number were confirmed from secondary or bank-manual
  sources; the primary MOFA, NPA and Zengin documents were not opened. The detectors only fire with a label, so a wrong shape would cost recall, not precision.
- The 04 area code and the 060 postponement were checked against the primary pages cited above in WP01R.
- The My Number rule was read from the e-Gov text of the Sōmu-shō order (the formula image itself could not be extracted; the Qn definition and the remainder rule
  were), and the published worked example (123456789018) reproduces under it.

## Cross-pack findings

1. **070-XXXX-XXXX is both a Korean VoIP number and a Japanese mobile number.** With Japan on, `kr.phone` (rank 300) and `jp.phone` (rank 315) find the same span; the
   frozen resolver keeps the lower rank, so Korean behaviour is unchanged and the value is protected as a phone number either way. (`JpOwnerTests`)
2. **The shipped Korean detectors do not recognise the Japanese-labelled identifiers this pack targets** (the tests in `JpOwnerTests` cover the 090/080 numbers): with
   Japan off the Japan pack's detectors do not run, and a shape the Korean detectors also recognise is still found by them (finding 1, 070 numbers). This is why the
   pack exists; it is also why the opt-in matters.
3. **Ranks 35 and 36** (`jp.my_number`, `jp.driver_license`) sit just below `kr.bank_account` (40) so a labelled, valid My Number or licence number is not
   mislabelled as a generic Korean bank account when a Korean account keyword is nearby. No Korean or U.S. rank changed.
4. Both packs' **activation** records live in one authenticated file (`country-activation.bin`) and their **choice** records in another (`country-settings.bin`); each
   file is a list keyed by country id. If the activation file is damaged, **both** gates read *cannot be verified* and both packs stay off until re-enabled. Saving a
   setting while a file is missing, damaged, unauthenticated or older than one already seen replaces that file as a whole (`PrivonLocalStore.SaveChoice`), which
   discards the other country's entry in it: after an activation-file replacement the other pack reads *no activation record* (off); after a choice-file replacement the
   other pack's saved on/off choice is gone, and for an already-activated pack the default (on) rule applies. A single bad record inside an intact file does not
   discard the others. None of this is a Japan rule; it is the existing store semantics. There is no automatic repair or re-enablement, and no atomicity across the
   two files is claimed.
5. The shared resolver compares candidates pairwise, so a text with tens of thousands of candidates is slow in the resolver itself (equally for Korean candidates);
   the Japan detectors are linear and the resolver was not changed.

## Architecture changes (all append-only)

- `CountryPack.Japan = 1`; the country-ownership table lists the eight `jp.*` ids; the registry's closed id/rank table gains eight entries (the original 26 are
  unchanged); `PiiType` gains four members at ordinals 21..24 (`JpMyNumber`, `JpPassport`, `JpDriverLicense`, `JpResidenceCard`) with stable ids and alias stems.
  Tests that pinned the closed counts (21 types, 26 ids) were updated and now also pin the originals (`JapanPackAppendTests`, `BridgeSemanticTypeTests`).
- New assembly `Privon.JpProductIntegration` (detectors, gate, owner). It is layered over the U.S. owner: `UsOptInPipeline` gained an optional `additionalScopes`
  parameter so one pipeline can serve both packs.
- `Privon.App`: `CountryChoiceService` (Japan choice + activation), `SettingsViewState.JapanChoice`, `ISettingsSurface.JapanToggleRequested`, the Settings
  checkbox, and `PrivonAppComposition.CreateProduction` composes both owners over the one store. The 0.4.1 candidate adds `JapanReadiness` (a read-only projection of the
  saved state) and `IJapanReadinessSurface` (the tray menu line); neither touches detection.
