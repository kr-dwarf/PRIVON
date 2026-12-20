# Australia country pack (PRIVON 0.4.6, work package AU-WP01)

This document records what the Australia pack detects, on what official basis, what it deliberately does **not** detect, what could not be verified against a primary text, which results are expected, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing. The pack is **released in v0.4.6-beta** (a pre-release published 2026-12-20 KST, tag on `main` `b2cd580`); [release-gate.md](release-gate.md) records what is and is not verified.

The support contract and the expected results below were fixed **before** the implementation and the tests. The tests take their expected results from this document, not from the output of the code.

## Policy

- **Independent opt-in, off by default.** Australia has its own switch (Settings → Country Scope → *Australia personal information detection*), separate from the U.S., Japan, UK, Brazil, India and Canada switches. Not on a new installation, not after an update. The setting does not re-check text copied earlier.
- **Fail-closed activation, shared store.** The same two authenticated record files and the same rules as the other packs: an unreadable record turns **all** country packs off (Korean and Global detection stay on); turning one pack on again leaves the others off. Store country id `Australia`; existing records, country settings and type ids stay compatible (append-only).
- **Level policy unchanged.** Level 1 is a question (nothing in the copy is rewritten until the user decides, unless a Level 3 value is in the same copy, in which case O-3 auto-protection protects everything at once), Level 2 is protected, Level 3 is protected at once and also raises a decision. The resolver (Level → Evidence/Length → rank), the shared e-mail helper `GlobalEmailAddressSpans` and every other country pack are **not changed**.
- **Latin script, English labels, ASCII digits only.** Other scripts and other-script digits are left unchanged.
- **The text next to a value is never part of it** (the contract fixed for the UK pack and applied to Canada in 0.4.5): a date, a time, a count, an order number or a word of the sentence next to a value stays as written; an input that is ambiguous is protected, not cut. Closed word lists only, no data set except the short lists named below.

## Official sources: what was read, what could not be

| Source | Result | Used for |
|---|---|---|
| ATO, "How to obtain the tax file number algorithm" (software developers page; found by search, the page itself returned HTTP 403 to the fetch tool) | **Search summary only** | the ATO makes the TFN algorithm available **on request** to registered software developers: it is **not published openly**. No check rule is taken from an official text |
| ATO, TFN pages (what is a TFN, TFN declaration specification v2.3.0) | **Not read** (HTTP 403) | nothing. "A TFN is a unique nine-digit number" and the older eight-digit form are **not confirmed by a text that could be read** |
| Digital Health / METeOR, Medicare card number identifier (search result summaries; the pages returned HTTP 403) | **Search summary only** | a Medicare number is 10 digits (8 card digits, the 9th a check digit, the 10th the issue number) with an optional 11th digit, the individual reference number (IRN, one digit). The check-digit algorithm lives in an appendix of the Healthcare Identifiers conformance profile that **could not be read** |
| Home Affairs, passport details help (search summary) | **Search summary only** | the passport number can contain letters as well as digits (example `M0993353`: a letter then seven digits); in the machine-readable zone it is the first nine characters of the second line. **No Australian passport number rule** could be read |
| Driver licence numbers: Service NSW, Queensland, WA, SA pages (read); VicRoads, NT, ACT, TAS (HTTP 403) | **No format stated** | nothing: the pages read state no licence number format |
| AusPayNet, HVCS Procedures E046 (24 November 2025; PDF text extracted) | **Read** | a BSB Number is "a six-digit number that identifies banks and branches across Australia". The account number length rule could **not** be read (search summary: up to 28 alphanumeric characters; an older ASIC/APCA document: up to nine digits) |
| ACMA, Telecommunications Numbering Plan 2025 (Federal Register of Legislation F2025L00409, full instrument HTML) | **Read** (Schedule 4 truncated) | a geographic number is a **10-digit** number: a 2-digit area code (**02, 03, 07, 08**, Schedule 1) followed by an 8-digit local number; freephone `1800` (10 digits) and local-rate `13 0` numbers exist. **Mobile 04/05 prefixes, premium 190x and the +61 form are not stated in the text that could be read** (ACMA's "Choose your phone number" page returned HTTP 403; a search summary says mobile numbers have 10 digits and start with 04) |
| Australia Post, Address Presentation Standards (1999; PDF text extracted) | **Read** | the approved state/territory abbreviations (ACT, NSW, NT, QLD, SA, TAS, VIC, WA), the postcode on the last line one or two spaces after the state with no punctuation, a flat/unit number separated from the street number by a forward slash (`2/17 Jones St`), levels and floors, thoroughfare-type abbreviations (ST, RD, AVE, BVD, CL, CT, CRES, DR, ESP, GR, HWY, LANE, PDE, PL, SQ, TCE …), postal delivery types (PO BOX, GPO BOX, LOCKED BAG, PRIVATE BAG, CMB, CMA, CPA, RMB, RMS, RSD, MS, CARE PO) |
| Australia Post, "Postcodes turn 50!" (collectables article, 1 July 2017, "will not be updated") | **Read** (dated) | the postcode ranges per state and territory (below). Used as the only source for the state/postcode pairing; **not a current official list** |
| ABN, ACN, ARBN, TFN checksum weights, Medicare checksum weights | **Not read from an official text** | see *Second-hand rules* |

**Second-hand rules** (taken from general knowledge, **not** from an official text, used only where stated): the TFN check (weights 1, 4, 3, 7, 5, 8, 6, 9, 10 over the nine digits, sum divisible by 11) and the Medicare check (weights 1, 3, 7, 9, 1, 3, 7, 9 over the first eight digits, the sum modulo 10 equals the ninth digit; first digit 2 to 6). They are used **only** for the unlabelled grouped readings below, and **only as a question** (Level 1). About one in eleven random nine-digit numbers passes the TFN check and about one in ten random Medicare-shaped numbers passes the Medicare check. No identifier is ever replaced on this evidence alone.

Postcode ranges (Australia Post 2017): NSW 1000–2599, 2620–2899, 2921–2999; VIC 3000–3999, 8000–8999; QLD 4000–4999, 9000–9999; SA 5000–5999; WA 6000–6999; TAS 7000–7999; ACT 0200–0299, 2600–2619, 2900–2920; NT 0800–0999. Postcodes keep their leading zero (`0800`).

## Detected (IMPLEMENTED when the contract below is met)

| Detector id | Rank | Level | What it needs |
|---|---|---|---|
| `au.tfn` | 47 | 3 labelled / 1 unlabelled | a label (TFN, tax file number, tax file no) + 8 or 9 digits (together, or in groups of three; a hyphen or a blank) → Level 3 with no check. **Nine digits in groups of three (`NNN NNN NNN` or `NNN-NNN-NNN`, one separator style, not all zeros) with no label, passing the TFN check → Level 1 question.** Nine digits written together with no label are **not read**. A label-less grouped number right after ABN, ACN, ARBN or BSB is not read |
| `au.medicare` | 154 | 3 labelled / 1 unlabelled | a label (Medicare, Medicare card, Medicare number / no) + 10 digits written together or as `NNNN NNNNN N`, optionally followed by a one-digit IRN (blank or slash) → Level 3, no check. **Unlabelled `NNNN NNNNN N` (4-5-1) with a first digit 2 to 6, passing the Medicare check → Level 1 question** |
| `au.passport` | 174 | 3 | a label (passport, passport no / number, Australian passport) + one or two capital letters followed by six to eight digits, nine characters at most. **Shape not confirmed by an official text** (one Home Affairs example: letter + seven digits) |
| `au.driver_licence` | 175 | 3 | a label (driver licence / license, driver's licence, licence / license number, DL) + six to ten characters: up to two letters and five to ten digits, together or in groups of two to five digits. **No state format is claimed; no official text states one** |
| `au.bank_account` | 192 | 3 | a label (account number / no, acct, a/c, savings / cheque / bank account) + 5 to 20 digits (together, or in up to four groups of two to twelve). **No official length is stated in a text that could be read.** The BSB (six digits, `NNN-NNN`) is a public branch identifier and is **not** replaced |
| `au.phone` | 321 | 2 | `+61` or `0` and the number in the usual groupings: mobile `04NN NNN NNN`, `04NNNNNNNN` behind a phone label, `+61 4NN NNN NNN`; geographic `(02) NNNN NNNN`, `02 NNNN NNNN`, `+61 2 NNNN NNNN` for the area codes 02, 03, 07, 08. Ten compact digits only with `+61` or behind a phone label. Freephone `1800`, `13`/`1300`, premium `190`, an eight-digit local number alone are **not read**. Without a label a geographic number is read only with blanks between its groups (`02 9876 5432`): `03-1234-5678` is also how a Tokyo number is written, so a hyphenated geographic number is read only behind a phone label |
| `au.address` | 341 | 2 / 1 | an address that **ends in a valid state abbreviation and a four-digit postcode of that state** (`… Sydney NSW 2000`): a street number (also `2/17`, `Unit 2, 17`, `Level 7 17`, `Shop 4,`), up to ten words, then the state, one or two blanks and the postcode; or a postal delivery type (PO Box, GPO Box, Locked Bag, Private Bag …) and its number, the locality, state and postcode → Level 2. **A postcode alone behind the word postcode/post code and a state + postcode written in capitals (`NSW 2000`) are Level 1 questions** |
| `au.name` | 361 | 2 / 1 | specific English labels (full name, first / last / middle / given / family name, surname, maiden / legal name, applicant / customer / patient / employee / holder name, name of …) → Level 2; a bare "name" label and an honorific (Mr, Mrs, Ms, Miss, Mx, Dr, Prof) → Level 1. A name starts with a capital letter and may carry accents, hyphens, apostrophes and the particles de, van, von, di, da, le, la |

Placeholder stems: `TFN`, `AU-MEDICARE`, `AU-PASSPORT`, `AU-LICENCE` (new, ASCII); bank account, phone, address and name reuse the existing types (`[계좌1]`, `[전화번호1]`, `[주소1]`, `[이름1]`). New type ids `AuTaxFileNumber`, `AuMedicare`, `AuPassport`, `AuDrivingLicence` (ordinals 51 to 54, append-only).

## Not detected, on purpose or as a known limit

| Item | Why |
|---|---|
| ABN (11 digits), ACN (9 digits), ARBN, BSB (six digits) | **Decision submitted to the Controller (below).** Public business and branch identifiers; a BSB alone does not identify an account. Not read, and an ACN written `NNN NNN NNN` right after the word ACN is not read as a TFN |
| Nine or ten digits written together with no label (TFN, Medicare) | about one in ten random digit runs passes the check; no fixed-length detection |
| Unlabelled passport, driver licence number, bank account | no shape of their own that an official text confirms; a label is required |
| State driver licence formats, check digits | no official text could be read |
| Freephone, `13`/`1300`, premium numbers, eight-digit local numbers, numbers with no `0` or `+61` | not personal mobile or landline numbers, or too common as a digit run |
| Written-out state names (`New South Wales`), a state/postcode pair that does not match (`NSW 3000`), a postcode outside the ranges | Australia Post states the abbreviated form; an invalid pair is not an address |
| Names without a label or an honorific; names in other scripts | no name authority |
| Dates of birth, health, ethnicity, religion | the product detects identifiers and contact data, not meaning |
| Written in a language other than English, other-script digits | not supported: left unchanged, no error |

Known accepted false positives: a labelled but unrelated digit run (`Licence number: 2024123100`); an unlabelled `NNN NNN NNN` that is not a TFN passes the check about one in eleven times (a question, never a rewrite alone), also an ACN written without the word ACN; two capitalised words with no separator after a name label are read as one name (`Full name: Rafi Thanks`: the same as the India, UK and Canada readings). **Known limits:** a last group of one digit is not read; closed word lists can miss a word.

## Expected results (fixed before the implementation)

These are the results the product must give; every row is a test. **Notation:** `→` is the replaced text with the stem placeholders; "question" means a Level 1 decision, nothing in the copy rewritten before the answer unless a Level 3 value stands in the same copy; "unchanged" means no Australia candidate.

### Normal (values that must be protected)

| Input | Expected |
|---|---|
| `TFN: 123 456 782` | `TFN: [TFN1]` (Level 3, no check) |
| `Tax file number 123456782`, `TFN 12345678` | `[TFN1]` (eight digits accepted behind a label) |
| `ref 123 456 782` | question (passes the check) |
| `Medicare: 2123 45670 1` | `Medicare: [AU-MEDICARE1]` |
| `Medicare card number 2123456701 / 2` | `[AU-MEDICARE1]` (with the IRN) |
| `Passport: N1234567`, `Australian passport PA1234567` | `[AU-PASSPORT1]` |
| `Driver licence: 12345678`, `DL: AB123456` | `[AU-LICENCE1]` |
| `Account number: 12345678`, `a/c 123 456 789` | `[계좌1]`; `BSB 062-001` is **not** replaced |
| `Mobile: 0412 345 678`, `+61 412 345 678`, `Tel: (02) 9876 5432`, `Phone 02 9876 5432`, `+61 2 9876 5432` | `[전화번호1]` |
| `45 George St, Sydney NSW 2000`, `Unit 2, 17 Jones St, Hobart TAS 7000`, `2/17 Jones St, Perth WA 6000` | `[주소1]` |
| `PO Box 87, Darwin NT 0800` | `[주소1]` |
| `Full name: Jane Citizen` | `Full name: [이름1]` |
| `Dr Jane Citizen`, `Postcode: 2000`, `NSW 2000` alone | question |

### Missed on purpose (unchanged)

`TFN` shape `123456782` with no label; `Medicare` shape `2123456701` with no label; `Passport` shapes with no label; `1800 123 456`, `13 12 34`, `1300 123 456`; `9876 5432`; `NSW 3000` (pair not valid); `Sydney 2000`; `ABN 51 824 753 556`; `BSB 062-001`; `ACN 004 085 616` (the label stops the TFN reading); text in other scripts.

### Over-protection and adjacent information (the UK/Canada contract)

| Input | Expected |
|---|---|
| `On 12 March, 45 George St, Sydney NSW 2000 Thanks!` | `On 12 March, [주소1] Thanks!` (the date stays) |
| `Qty 5 items, 45 George St, Sydney NSW 2000` | `Qty 5 items, [주소1]` |
| `Order 66 shipped 45 George St, Sydney NSW 2000` | `Order 66 shipped [주소1]` |
| `On 12 March we shipped to Sydney NSW 2000` | question about `NSW 2000` only; nothing before it is replaced |
| `On 12 March street fair at 45 George St, Sydney NSW 2000` | `On 12 March street fair at [주소1]` |
| `5 may street, sydney nsw 2000` and `12 March Road, Hobart TAS 7000` | one address each (a street named like a month) |
| `TFN: 123 456 782 12 March`, `Medicare: 2123 45670 1 12 March` | the value only; `12 March` stays |
| `Account number: 1234 5678 12 hours` | `1234 5678 12` is the value (ambiguous: the group is kept) |
| `Full name: Jane Citizen. Thanks` | `Full name: [이름1]. Thanks` |
| `Full name: Mohd. Rafi. Thanks`, `Nom : …` | the sentence after a full stop stays; a name abbreviation from the closed list keeps its full stop |
| `Passport: N1234567 expires 2030` | `[AU-PASSPORT1] expires 2030` |
| `Hello team, Licence number: 2024123100 Thanks!` | the labelled run is the value; `Hello team,` and `Thanks!` stay |

### Cross-pack conflicts (Australia alone, and every pack on)

| Input | Australia alone | Every pack on |
|---|---|---|
| `123 456 782` (passes both the Canada SIN check and the TFN check) | question (`au.tfn`) | **one** question; the shared resolver keeps the lower rank (`ca.sin` 46 before `au.tfn` 47); text unchanged until the answer |
| `TFN: 123 456 782` | `[TFN1]` | `[TFN1]` (Canada needs its SIN label) |
| `SIN: 123 456 782` | one Level 1 question (`au.tfn`: the unlabelled grouped TFN reading; the word SIN is not a label that stops it, and a question is the safe side) | `SIN: [SIN1]` |
| `Tel: 0412 345 678` | `[전화번호1]` | `[전화번호1]` (UK, India, Brazil, Canada, U.S. do not read it) |
| `Tel: 020 7946 0123` (UK London) | unchanged | `[전화번호1]` by the UK pack only |
| `Tel: (416) 555-0199` (Canada) | unchanged | `[전화번호1]` by the Canada pack only |
| `Account number: 12345678` | `[계좌1]` | `[계좌1]` (Canada also reads it; same type, one placeholder) |
| `Passport: N1234567` | `[AU-PASSPORT1]` | the passport stem of the pack that reads the same shape first (`in.passport`, rank 170, wins; the Brazil stem is also possible); the original is covered either way |
| `Full name: Jane Citizen. Thanks!` | `Full name: [이름1]. Thanks!` | **same** (the India name token must not take `. Thanks`) |
| `45 George St, Sydney NSW 2000` | `[주소1]` | `[주소1]` (no other pack reads a state + four-digit postcode as an address) |
| `Full name: Marie Tremblay. Thanks!`, `On 12 March, 123 Main St, Toronto ON M5V 2T6` with Australia on | as with Canada alone | unchanged (the 0.4.5 Canada boundary results must not change when Australia is on) |

### Amendments after the independent review (Opus, 2026-12-20)

First findings kept in the record (reproduced as failing tests before the fix):
- **French months and count words.** The Australian month and count lists were English only, so with every pack on the longer Australian candidate beat Canada's correctly cut one (`Account no: 12345-678 12 pièces`, `... 12 mars`, `Driver licence: 12-345-678 12 mars`). The Australian lists now contain the same English and French words as Canada; the 0.4.5 Canada results are unchanged with Australia on.
- **Medicare IRN.** The blank-separated individual reference number no longer takes a digit that is followed by a month word or a.m./p.m. (`Medicare: 2123456701 5 p.m.` → `2123456701`). The slash form and a digit before a count word are kept (two-digit-count rule: ambiguous means protect).
- **Three shapes recorded as limits, judged against G1-1 before QA (Controller order) and changed.** Each is a value behind its own label that stayed in clear, so each is a protection omission, not a limit: (1) `Full name: Jane van der Berg` replaced only `Jane`; the closed particle list now also has `van der`, `van den`, `van de`, `von der`, `von dem`, `der`, `den` (a particle is taken only when a capitalised word follows it). (2) `Driver licence: AB 12 345` (a blank after the letters) was not read; up to two **capital** letters and a blank are now part of the value (never a lowercase word: `Driver licence: is 12345678` and `... 12345678 and more` keep the words outside). (3) `TFN: 12 345 678` (groups of two, three, three) was not read; behind a label it is now read like `NNN NNN NN(N)`. The unlabelled TFN reading is unchanged (nine digits in groups of three only). First failures: 11 reproduction cases failed before the fix (kept in the record).
- **Known limit recorded, not changed:** `Driver licence: is 12345678` (a filler word between the label and the number) is not read.


## E-mail addresses

Same helper, same rules as the India, Brazil and Canada packs (`GlobalEmailAddressSpans`): a **Level 3** value that overlaps a reported address keeps Level 3 and covers the whole address; a value **below Level 3** wholly inside an address follows the E-mail category setting; a value below Level 3 that partly overlaps one stays whole and the part of the address outside it becomes an e-mail value of its own. No new policy is introduced.

## Architecture changes (append-only)

- New assembly `Privon.AuProductIntegration` (detectors, cores, gate/owner `AuGatedOptInOwner`, layered over the Canada owner), App wiring (settings, tray, readiness, composition) mirroring the Canada pack, `CountryPack.Australia = 6`, eight `au.*` ids, `PiiType` ordinals 51 to 54, alias stems. **No change** to the shared resolver, `GlobalEmailAddressSpans`, `CandidateResolver` or the other packs.
- The India name token fix of 0.4.5 and the Canada boundary rules are not touched; the Australia name reading uses the same token rule (a full stop belongs to a token inside it, after a one- or two-letter abbreviation, or after a closed list of name abbreviations).

## Third-party data

None. The state abbreviations, the postcode ranges (Australia Post, 2017), the area codes 02/03/07/08 and the closed word lists (months, count words, street types, abbreviations) are written in the code and in this document.

## Decisions submitted to the Controller

1. **Unlabelled grouped TFN as a question (Level 1)** with the second-hand check, as for the Canada SIN and the India Aadhaar number. The ATO does not publish the algorithm; the alternative is to read a TFN only behind a label.
2. **Unlabelled grouped Medicare number (4-5-1, first digit 2–6, second-hand check) as a question.**
3. **Passport:** label required, one or two capitals + six to eight digits (one Home Affairs example, no Australian rule read). **Driver licence:** label required, wide shape, no state format claimed.
4. **Bank account:** label + 5 to 20 digits (no official length read). **BSB is not replaced.**
5. **ABN, ACN, ARBN and BSB are not protected in 0.4.6** (public identifiers; an ABN of a sole trader is public on the ABN Lookup). The alternative is to protect an ABN behind its label.
6. **Phone:** only `02`, `03`, `07`, `08` and `04` with `0` or `+61`; `+61` is not stated in the numbering-plan text that could be read (international form taken from the country calling code, second-hand); freephone, `13`/`1300`, premium and eight-digit local numbers are not read.
7. **Address validity from a state/postcode pair** using the 2017 Australia Post ranges (not a current official list); a pair that does not match is not an address. A postcode alone and `NSW 2000` alone are questions.
8. **Cross-pack:** a grouped number that passes both the Canada SIN check and the TFN check is **one** question; Canada's placeholder wins by rank when both packs are on.

## 0.4.7 changes (COMMON-WP01, development tree; not part of v0.4.6-beta)

- **Names with particles:** the lower-case particle list is shared by the U.K., India, Canada and Australia packs (`GlobalNameParticles`: `van der`, `van den`, `van de`, `von der`, `von dem`, `der`, `den`, `de la`, `de`, `du`, `des`, `la`, `le`, `van`, `von`, `di`, `da`), so `Full name: Jane van der Berg` is one name in every pack; a particle that ends a name cut before the next field's label is dropped from it. The Australia pack's other name rules are unchanged. See [uk-pack.md](uk-pack.md), *0.4.7 changes*.
- **E-mail overlap:** the rule of *E-mail addresses* above now also holds across packs and for the U.S. and U.K. packs through one step after the shared resolver (`CountryPackEmailCompletion`); this pack's own result is unchanged where it already covered the address. See [uk-pack.md](uk-pack.md).
- **First protection:** the pack's expressions are not compiled to IL at first use any more (`docs/release-gate.md`, 0.4.7).
