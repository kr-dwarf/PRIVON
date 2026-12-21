# India country pack (PRIVON 0.4.4, work package IN-WP01)

This document records what the India pack detects, on what official basis, what it deliberately does **not** detect, what could not be verified against a primary text, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing. The pack is **released in v0.4.4-beta** (a pre-release published 2026-12-17, tag on `main` `56218b6`); [release-gate.md](release-gate.md) records what is and is not verified.

The support contract below was fixed **before** the implementation and the tests. The tests take their expected results from this contract, not from the output of the code.

## Policy

- **Explicit opt-in, off by default.** India detection does not run on a new installation, after an update, or because another country's setting is on. The user turns it on in Settings → Country Scope → *India personal information detection*.
- **Not retroactive.** Turning it on does not re-check text copied earlier.
- **Independent of the United States, Japan, United Kingdom and Brazil packs.** Separate stored choice and activation record (country id `India`) in the same two authenticated store files; the store format version is unchanged. The India owner is layered over the Brazil owner; before an India activation it returns exactly what the Brazil owner returns.
- **Fail toward protection once on; fail closed before.** After an intact activation only an authenticated *Off* stops the pack. An activation record that cannot be verified keeps India off and the screen says so. A damaged shared activation file takes every country's gate down until each is enabled again; Korean and Global detection are never affected.
- **No fixed digit-length detection.** A digit run is never an Indian identifier because of its length. Without a label only shapes that carry their own evidence are read (listed below). Where a value has no such shape, it needs a label.
- **A rule that rests on a source that is not official is never a gate that hides a value.** It may only add a *question* (Level 1) or narrow a rule that already needs a label. Where an official text could not be read, the contract says so and the shape is label-required.
- **Check digits only where a readable source states the algorithm.** None of the Indian identifiers has an *official* check-digit algorithm that could be read for this work (see the sources). The Aadhaar Verhoeff check is therefore used only for the unlabelled, grouped reading, and only as a question.
- **Latin script and ASCII digits only** (see *Languages*).
- **Turning India off does not promise that an Indian value stays unchanged.** Another detector that reads the same shape still protects it (for example a card number, or the shipped e-mail detector).

## Official sources: what was read, what could not be

Read on 2026-12-16. Official sites that returned an error, a bot challenge or unreadable PDF text were not circumvented. "Search summary" means the fact was visible in a summary of an official page returned by a search engine while the page itself could not be fetched.

| Source | Result | Used for |
|---|---|---|
| UIDAI, [The Aadhaar Act, 2016 (as amended)](https://uidai.gov.in/images/Aadhaar_Act_2016_as_amended.pdf) | **Read** (text extracted) | the Aadhaar number is a twelve-digit number, random, with no relation to the holder; the Act includes an "alternative virtual identity" |
| UIDAI, [Office Memorandum of 11.08.2022 on the Virtual ID](https://uidai.gov.in/images/UIDAI_OM_dated_11_08_2022VId.pdf) | **Read** | the VID is an interchangeable **16-digit random number** mapped to an Aadhaar number and usable in lieu of it for online authentication or e-KYC |
| UIDAI, "What is Masked Aadhaar?" (FAQ) | **Search summary only** (the page returned 404) | in a Masked Aadhaar the first 8 digits are masked and only the last 4 are visible |
| UIDAI, any statement on a check digit or on the first digit of an Aadhaar number | **Not found** in any page that could be read | **no official basis** for the Verhoeff check or the "first digit 2-9" rule. They are taken from the python-stdnum Aadhaar module documentation (second-hand) and used only as described in *Aadhaar* |
| Government of India, CGST Rules 2017, rule 10(1) ([CBIC](https://cbic-gst.gov.in/pdf/CGST-Rules-updated-13092018.pdf)) | **Read** | GSTIN = two characters for the State code + ten characters for the PAN (or TAN) + two characters for the entity code + one checksum character |
| GST: official state-code list; the meaning of the 13th/14th character; the check-character algorithm | **Not found** | the state code is not validated against a list; the entity code is any two letters or digits; no checksum is applied |
| Income Tax Department, PAN and TAN pages | **Search summary only** (pages returned 403) | PAN: ten characters, three letters (series), a fourth letter that gives the holder type (P individual, C company, H HUF, A AOP, B BOI, G government, J artificial juridical person, L local authority, F firm/LLP, T trust), a fifth letter (name initial), four digits, one letter (check letter, algorithm not published). TAN: four letters, five digits, one letter |
| Election Commission of India, EPIC format | **Search summary only** (ECI pages are not fetchable text) | three letters followed by seven digits (the last of them a checksum whose algorithm is not stated) |
| Passport Seva, passport number format | **Not found** (the application instruction booklet was read: it gives no format) | the passport number is read only behind a label, in the widely seen shape one letter + seven digits, which is **not confirmed by an official text** |
| Driving licence number format (Sarathi / MoRTH) | **Not found** (the sites returned no text) | read only behind a label, in the widely seen shape `SS RR YYYY NNNNNNN`; **not confirmed by an official text** |
| TRAI, [Recommendations on revision of the National Numbering Plan (06.02.2025)](https://www.trai.gov.in/sites/default/files/2025-02/Recommendation_06022025.pdf) | **Read** (text extracted) | mobile numbers are in a 10-digit numbering series and the plan moves fixed lines to a 10-digit closed scheme. It does not state which first digits are mobile |
| DoT National Numbering Plan 2003, first-digit allocation of mobile numbers, country code `+91` | **Not read** (dot.gov.in returned 403) | the `+91` prefix and the first digit 6-9 of a mobile number are used as common knowledge only to narrow unlabelled readings (see *Phone*) |
| RBI, [NEFT FAQ](https://www.rbi.org.in/Scripts/FAQDisplay.aspx?Id=60) | **Read** | IFSC: 11 characters, the first four letters the bank, the fifth character `0`, the last six the branch. No bank account number length or format is stated |
| India Post, PIN structure | **Not found** (pages gave no PIN rules) | the PIN is six digits and does not start with 0 (common knowledge, unverified here) |
| NPCI, UPI address format and handle list | **Not found** (pages return no text) | a UPI ID is `name@handle`; read only behind a label; no handle list is embedded |

Not established from a primary text, and therefore implemented as **label-required shapes**: passport, driving licence, UPI ID, bank account, TAN, EPIC, VID, address (house token), PIN. The Verhoeff and first-digit rules for Aadhaar are second-hand. No check-digit algorithm is applied to PAN, GSTIN, EPIC, passport or any other identifier.

## Detected (IMPLEMENTED)

| Detector id | Rank | Level | What it needs |
|---|---|---|---|
| `in.aadhaar` | 41 | 3 / 1 | **Level 3:** a label (Aadhaar, Aadhar, UID, UIDAI, "Aadhaar number/card/no") before twelve digits, written together or in groups of three-by-four separated by a space or a hyphen (digits that run on after the twelve, such as a 13th digit, are not an Aadhaar number; a further group of four after a label is not examined). **Level 1 (a question):** twelve digits written in groups of four (`NNNN NNNN NNNN` or `NNNN-NNNN-NNNN`), first digit 2-9, with a valid Verhoeff check digit, and no label |
| `in.vid` | 42 | 3 | a label (VID, Virtual ID, Virtual Identity/Identifier) before sixteen digits, together or in groups of four |
| `in.pan` | 43 | 3 / 2 | ten characters `AAAHA9999A`, the fourth letter one of `ABCFGHJLPT`, upper case. **Level 3** when the fourth letter is `P` (an individual), **Level 2** for the other holder types. A label (PAN, Permanent Account Number) allows lower case and raises the confidence |
| `in.tan` | 44 | 2 | a label (TAN, Tax Deduction Account Number) + `AAAA99999A` |
| `in.gstin` | 45 | 2 / 3 | fifteen characters: two digits (not `00`), a PAN-shaped or TAN-shaped ten-character core, two letters or digits, one letter or digit; upper case. **Level 3** when the core is a PAN whose fourth letter is `P` (the number then contains an individual's PAN). The whole fifteen characters are one value. No checksum is applied |
| `in.epic` | 152 | 3 | a label (EPIC, Voter ID, Elector Photo Identity Card, Voter card) + three letters and seven digits |
| `in.passport` | 170 | 3 | a label (passport, "passport no/number") + one letter and seven digits. Shape not confirmed by an official text |
| `in.dl` | 171 | 3 | a label (driving licence / license, "DL" with a separator) + two letters, two digits, a year 19xx/20xx and seven digits, optionally separated by a space or a hyphen. Shape not confirmed by an official text |
| `in.upi` | 198 | 3 | a label (UPI, UPI ID, VPA, Virtual Payment Address) + `name@handle`, the handle letters and digits **without a dot** (an address with a dotted domain is an e-mail address and is left to the e-mail detector) |
| `in.bank_account` | 199 | 3 | a label (account number, A/c, savings/current/bank account) + 9 to 18 digits, written together or in groups of four (12 or 16 digits). The IFSC (a public branch code) is **not** replaced |
| `in.phone` | 318 | 2 | `+91` or `0091` + ten digits (any usual grouping, a landline with its STD code included, also written with its trunk `0`: `+91 (020) 2345 6789`); ten **mobile-shaped** digits (together or `NNNNN NNNNN`, first digit 6-9) behind a phone label (mobile, phone, tel, contact, WhatsApp …), with an optional `0` or `91` before them; and ten digits written `NNNNN NNNNN` or `NNNNN-NNNNN` with a first digit 6-9 and no label |
| `in.address` | 338 | 2 / 1 | **Level 2:** a house token (Flat, House, Plot, Door, Shop, Room, Unit, "H.No." + number) followed by up to seven comma- or hyphen-separated parts (also on following lines; a full stop is allowed inside a part) and a six-digit PIN. After a part without a comma the PIN needs the part to end in a capitalised word; a PIN straight after the house token needs its own PIN label (first digit 1-9, written `NNNNNN` or `NNN NNN`, optionally behind "PIN", "Pincode"). The span runs from the house token to the end of the PIN. **Level 1 (a question):** a PIN alone behind the words PIN, Pincode, PIN code, Postal code |
| `in.name` | 358 | 2 / 1 | specific labels (full name, father's/mother's/spouse name, name of applicant/customer/account holder, S/o, D/o, W/o, C/o …) → Level 2; a bare "Name" label or an honorific (Shri, Smt, Mr, Mrs, Ms, Dr …) → Level 1 |

Level 3 values are protected at once with the other values of the same copy (the existing O-3 behaviour is unchanged); the decision prompt remains the fallback. Level 1 values are asked about; Level 1 with no Level 3 value in the copy means nothing in that copy is rewritten until the user decides (the existing behaviour).

### Aadhaar

- **Masked Aadhaar** (`XXXX XXXX 1234`, `**** **** 1234`, `xxxx-xxxx-1234`): the form UIDAI itself provides for sharing; it is **left as written** and never read as an Aadhaar number. Only the last four digits are visible in it.
- **The unlabelled grouped reading** is a question because the check rule is second-hand and about **one in ten** random twelve-digit numbers passes it (measured on 200,000 synthetic numbers: 9.99 % with a first digit 2-9). Twelve digits **written together** with no label are not read at all: that rate is too high for a bare run. Measured with the product's own rule on 200,000 uniform random numbers of each shape: written `NNNN NNNN NNNN` 8.09 % are asked about, written `NNNN-NNNN-NNNN` 7.92 %, written together 0 % (not read). A copy with several unrelated grouped numbers therefore asks often; real-use rates are not known (the numbers are synthetic). A card number written in groups of four (16 digits) is never read as an Aadhaar number (the group boundary rule).
- A value that a label has identified is protected wherever else its digits stand again (grouped or together), at the same level, so it is neither asked twice nor left in clear.
- **VID:** only behind a label; sixteen digits are also a card-number length, so an unlabelled run is never a VID. A VID that also passes the card check is covered by both detectors; the shared resolver keeps one.

### PAN, GSTIN and TAN (nesting)

A PAN inside a GSTIN is not read separately: the PAN pattern needs a non-alphanumeric neighbour on both sides, and a GSTIN has two digits before and three characters after its PAN core. The GSTIN is **one** span, replaced whole, so no part of the embedded PAN stays in the text. Level 3 for a GSTIN with an individual's PAN, Level 2 otherwise.

### Public codes

The IFSC (`HDFC0001234`) identifies a bank branch and is public; it is **not** replaced, also next to an account number. The number of an account is replaced; the IFSC beside it stays. A GSTIN is printed on invoices and is a legal-entity identifier: Level 2.

### Phone, bank accounts and ordinary numbers

- A bare ten-digit run with no label and no `+91` is **not** a phone number. `NNNNN NNNNN` with a first digit 6-9 is read because that grouping is how Indian mobile numbers are written.
- **A landline written with an STD code and no `+91` is not read**, also behind a label: an Indian `020 2345 6789` and a UK `020 7946 0123` are the same shape, and this pack must not change how another country's number behind the same label is read. The same holds for 4-6, 4-3-3 and 3-3-4 groupings behind a label. A labelled number is read only as ten mobile digits, together or `NNNNN NNNNN`.
- Dates, times, amounts, quantities, order and invoice numbers, years, OTPs and a PIN written without the words above are left alone: every value above needs a label or a shape of its own, with alphanumeric boundaries on both sides (**an underscore is not a boundary**, so an identifier inside a file name such as `ABCPD1234E_scan.pdf` is read), and a number that is the tail of a longer number joined by a hyphen or a dot is not read.
- The digits of a phone number are not read as an account number or the reverse: each detector needs its own label.

### E-mail addresses

The question is asked of the **real Global e-mail detector**, not of a second grammar kept in this pack: the detector runs once per scan (only when an India value exists) and the pack uses the spans it reports, in every spelling it accepts (`user@host.tld`, `user (at) host.tld`, `user@host(dot)tld`, no length limit) and with its own boundary rules. The shared resolver never lets two candidates overlap and prefers a higher level, then more evidence, over a longer span, so an India value overlapping an address would otherwise cost either the rest of the address or characters of the value itself. Therefore:

- a **Level 3** value (Aadhaar, VID, PAN, TAN, GSTIN, voter ID, passport, driving licence, UPI address) that overlaps a reported address keeps Level 3 and **covers the whole address**: the value together with every address that overlaps it, whether the value is inside the address (`ravi.ABCPD1234E@gmail.com`), at its edge, or the address starts inside it (`Aadhaar: 2341 2341 2346@gmail.com`; the label stays). The address is replaced by the India placeholder of the value (`[PAN1]`), and the value is never weaker than Level 3: the E-mail category setting, a trusted target and a user exception cannot leave it in clear, and the copy still counts as holding a Level 3 value, so a Level 1 value beside it (`Pincode: 560001`) is protected at once (O-3). *(Policy approved by the Controller after in2; before, such a value was left to the address, a Level 2 candidate.)*
- a value **below Level 3** that lies wholly inside a reported address is left to it: the address covers it, as with India off. **Policy (Controller, 2026-12-17; the same for the Brazil pack):** such a value therefore follows the E-mail category: with the category off, the address (and a Level 2 or Level 1 value wholly inside it) is not replaced. Level 3 protection is never weakened by this;
- a **Level 2** value that only **partly overlaps** an address (the address starts or ends inside it) is protected **whole**, whatever the E-mail setting is (the QA of in4 found `CNPJ: 11.222.333/0001-81@mail.test` leaving `0001-81` in clear with E-mail off): the part of the address outside the value becomes an e-mail value of its own, so with E-mail off only that part stays (`CNPJ: [CNPJ1]@mail.test`) and with E-mail on both are replaced (`CNPJ: [CNPJ1][이메일1]`). Where the address is longer than the value (the shared resolver keeps the longer span at the same level), the value is widened over the address and both are replaced as the value. An address that overlaps more than one value of one detector (a glued run such as `...123@a.in.Rua das ...`) keeps the previous handling (each value keeps its part outside the address). Values wholly inside an address keep the approved policy above;
- a value below Level 3 that **contains** a whole address (an address line holding an e-mail) stays whole and covers it;
- a value below Level 3 that only **overlaps** an address (the Global detector reports only the tail of `+91 98765 43210@x.in`, `Name: Rahul Sharma.rs@gmail.com`) keeps the part **outside** the address (without the blank beside it), so the address and the front of the value are both covered;
- where the Global detector reports **no** address (`ABCPD1234E@gmail.com-`, `ABCPD1234E@gmail`, a dangling dot before it), nothing covers the value, so it **keeps its span and level**: a Level 3 value there protects the whole copy at once as usual.

A UPI address (`name@handle`, no dotted domain) is not reported by the Global detector, so it is returned whole; a UPI-shaped value followed by `(dot)` or by a dot or hyphen that runs on into more text is an address (or part of one) and, being Level 3, covers that whole address (`UPI: john@okaxis--pay.com`). A remainder of fewer than three letters or digits (a country code `+91`, a single initial) that an address leaves of a value below Level 3 is not a candidate of its own: the address beside it covers the identifying part.

The address spans come from one shared helper (`GlobalEmailAddressSpans` in `Privon.Detection`: the real e-mail detector runs once per scan and a lookup is a binary search over the sorted spans, never a rescan per candidate); the Brazil pack uses the same helper for its Level 3 values.

### Languages

English (Latin script) labels and ASCII digits only. Hindi and other Indian-language labels (आधार, पैन, मोबाइल …), Devanagari and other Indic digits (०१२३…) and names written in Indic scripts are **not supported**. Text in those scripts is left unchanged and does not raise an error. A Latin-script, ASCII-digit Aadhaar written in groups of four is still read by the unlabelled rule even when its Hindi label is not.

## Not detected, on purpose or as a known limit

| Item | Why |
|---|---|
| Twelve digits written together without a label | about 8-10 % of random twelve-digit numbers pass the Aadhaar check; no fixed-length detection |
| Unlabelled VID, EPIC, passport, driving licence, UPI ID, bank account, TAN | no shape of their own that an official text confirms; a label is required |
| Any Indic-script label, digit or name | not supported |
| Old and state-specific EPIC formats, passport file numbers, learner's licences, old driving licence numbers | no official format read |
| UPI IDs without a label (even with a familiar handle such as `@ybl`) | no handle list is embedded and `name@word` occurs elsewhere |
| A PIN without one of the words above and without a house token | six digits are also an OTP, a date or a quantity |
| Security PINs and OTPs | the word PIN is ambiguous: `PIN: 123456` is asked about as a postal code (Level 1); it is not recognised as a security PIN |
| Landline numbers (STD code) without `+91`, with or without a label | indistinguishable from other countries' numbers; a labelled number is read only as ten mobile digits |
| Names without a label or an honorific, or in an Indic script | no name authority |
| Dates of birth, caste, religion, health, and other special-category content | the product detects identifiers and contact data, not meaning |
| Masked Aadhaar | left as the holder masked it |
| A label-required value (account, EPIC, passport, driving licence, UPI ID, TAN) repeated elsewhere without its label | only Aadhaar, VID and PAN values are followed to their repeats |
| Two or more blank lines, or a different word, between a label and its value; `Passport: J 1234567`, `Phone: 0 98765 43210` (a space inside the value) | one line break at most; the value is written without inner spaces |
| Lower-case names (`Full Name: rahul sharma`) | a name token starts with a capital letter |

Known accepted false positives: a house token followed by a place-like capitalised word and six digits (`Shop 4 - Total 125000` is not read, `Room 101, Rate 150000` is); a name after `Dr`, `Prof`, `Mr` … that is an abbreviation in an address; a labelled `Name: Novo` style field is read as a name; `PIN: <six digits>` meaning a security PIN is asked about as a postal code; a grouped `NNNN NNNN NNNN` that is not an Aadhaar number passes the second-hand check about once in ten.

## Cross-pack findings (observed by tests)

- With every pack on, each Indian test value is covered by exactly one candidate and no digit of it is left outside a placeholder; text without Indian values yields identical candidates with India on and off, for every combination of the other four packs (16 combinations).
- A number two families read gets one candidate: a Korean mobile number stays `kr.phone`, a UK mobile behind `Tel:` stays `uk.phone`, a card number stays `global.card`, a GSTIN is one `in.gstin` and no `in.pan`, an e-mail address stays `global.email`, a Brazilian CPF mask stays `br.cpf`. A labelled VID that also passes the card check is covered once.
- Differential against the Global detector on random token soup (fixed seeds, 4,000 in the suite, 50,000 more in two one-off runs): with India on, every position of every address the Global detector reports is still inside a candidate, and no India value outranks an address it lies in.
- `Full Name: <name>` is read by the UK pack too; with both on, the shared resolver keeps one candidate (the UK one, the lower rank). The India name rules that no other pack reads are the relation words (S/o, D/o, W/o, C/o) and the India-only labels.
- A phone number behind a phone label is read only as ten mobile digits so that another country's number behind the same label is not read twice (see *Phone*).

## Architecture changes (append-only)

- `CountryPack.India = 4`; thirteen `in.*` ids in the ownership and rank tables; `PiiType` ordinals 38-46 (`InAadhaar`, `InVirtualId`, `InPan`, `InTan`, `InGstin`, `InVoterId`, `InPassport`, `InDrivingLicence`, `InUpiId`) with ASCII stems `AADHAAR`, `VID`, `PAN`, `TAN`, `GSTIN`, `EPIC`, `IN-PASSPORT`, `IN-DL`, `UPI-ID`. Phone, address, name and bank values reuse the existing types.
- New assembly `Privon.InProductIntegration`. `Privon.App`: country choice, settings checkbox and note, tray line of the **saved** state, composition layering. No composer, send-guard, target authorization, platform support, network, logging or storage-format change.

## Third-party data

None is embedded: no PIN or address database, no STD-code list, no bank, IFSC or UPI-handle list, no state-code list.

## Verification status (2026-12-16)

- Support contract fixed before the tests and the code (this file); tests take their expected values from it.
- Development account, pure managed code only (T0): Core 36, Detection 1,154, UsSsn 350, UsMbiSevis 242, UkProductIntegration 387, BrProductIntegration 408, InProductIntegration 426 (3,003); 0 failures; the solution builds with 0 errors.
- GitHub (commit `a6d351d`, product tree of `in5`): the pull-request checks pass (build, safe tests with the test-tier check, extension tests, CodeQL, **Windows managed tests (T1)**: Storage 143, Jp 478, US 1,145, App 2,594).
- Independent review (Opus): two full rounds (one G1, two HIGH, five MEDIUM, ten LOW; all fixed with tests that fail without the fix), narrow passes over the e-mail overlap, the Level 3 policy and the shared-code change (see below), the last one ACCEPT. Differential against the Global detector on random token soup: 4,000 cases in the suite and about 250,000 more in one-off runs, no failure.
- **Candidate-dense input (G1-4, shared code, fixed in 0.4.4):** `OverlapResolver`, `AliasReplacer.Apply` and the opt-in family resolver (`CandidateResolver` R1, R2, R5) grew faster than linearly with the NUMBER of candidates (the change to the frozen `CandidateResolver` and `OverlapComponentBuilder` was approved by the Controller on 2026-12-17 for this G1-4 performance fix only; the D3B0-A contract and the results are unchanged); 400,000 characters of `a@b.in ` (about 57,000 addresses) took 17 s (34 s with every pack on) through the real coordinator and exit failed on the 5-second worker stop timeout. Now 0.9 s (2.0 s with every pack on); 50,000 and 100,000 characters protect a later copy promptly, refuse the older result, show `Verified` only for the newer copy and exit in time. Results are identical to the previous implementations: the old `OverlapResolver` and the old reverse-StringBuilder replacement are kept in the tests as oracles (3,000 random rounds each, plus large sets), the old `CandidateResolver`'s digests on 4,600 random inputs (996 refusals included) are reproduced, and an independent differential (the old `Privon.Detection` compiled separately, about 940,000 output lines over 80,000 rounds) found no difference. A candidate-level and final-replacement comparison of the previous commit and this one over 12,018 texts (default and every-pack pipelines, 50k/100k/400k dense inputs) differs only in the three protection fixes below.
- Protection fixes found by review (reproduction tests first): `Mobile: 2341 2341 2346` is one India candidate (the Brazil phone reading no longer takes its first eight digits when the twelve digits are what the India reading itself reads; a landline followed by a year is still a phone); `Name: Rahul ABCPD1234E` keeps `Rahul` and the PAN whole (a name token does not end inside an identifier that goes on with letters and a digit); Brazil values below Level 3 that overlap a Global address keep the part outside it, like India.
- **Known limits (recorded, not changed):** `Name: Rahul Sharma2` (a name glued to a digit) reads only `Rahul` with the India pack alone (the UK pack still covers it); `Telefone: 2341 2341 2346 98765 43210` and `VID: 3456 7890  2341 2341 2346` leave the last group of a grouped Aadhaar next to other numbers; inside one overlap group the family resolver's survivor check is still quadratic (no product detector emits such a group). A Brazil Level 2 or Level 1 value wholly inside an address is left to the address and so follows the E-mail category (accepted by the Controller on 2026-12-17, the same policy as India).
- **G1-1 follow-up (QA of in4, approved by the Controller 2026-12-17):** partly overlapping Level 2 values are protected whole (see *E-mail addresses*): reproduction tests first (6 failing before), a shared planner (`GlobalEmailAddressSpans.PlanBelowLevel3`) used by India and Brazil, an own-candidate tie guard, and a cover-span index. A review found that keeping values whole chains glued runs into one overlap group, where the shared resolver was quadratic (21 s at 400,000 characters; 13 s for alternating India and Brazil addresses): fixed by making `CandidateResolver` R3 and R4 near-linear inside a large group (results identical: the golden digests, 4,600 inputs, are reproduced, and Opus compared the old and new resolver on 15,000 more inputs of 16-400 members including every refusal message). Every dense or chained shape tried now takes 1.3-3.3 s at 400,000 characters through the full pipeline. Narrow Opus reviews: ACCEPT.
- **Known limits (recorded):** two different packs' address values glued to one e-mail-like token leave a host fragment such as `@a.in.` in clear with E-mail on (a detector cannot see another pack's values); the earlier limits (a name glued to a digit, a grouped Aadhaar next to other numbers, a 2-digit area code dropped next to a widened value); US and UK Level 3 values that partly overlap an address leave the rest of the address (the US and UK packs do not use the shared helper; a decision for the Controller).
- **Isolated QA (real machine, ChatGPT Desktop, synthetic data):** `in4` (accepted 2026-12-17) and the change-impact QA `in5` (accepted 2026-12-17, 7,865 automatic tests, Q1-Q8 with the e-mail category on and off 16/16 as expected, no decision window, diagnostics without raw values). Q1 with e-mail on was first read too early by the QA side (its 2.5-second wait was shorter than PRIVON's 2.565 seconds) and re-measured once with the Controller's permission (`CNPJ: [CNPJ1][이메일1]`); both lines are kept. A 400,000-character chained input was replaced in 1,554 ms and the next copy protected in 22 ms; the 227 ms exit was measured about 1.5 minutes after the processing finished and is **not** a check of exit during processing (that is covered by the automatic coordinator tests only). The first protection after switching a country on took 2,565 ms (G2, under investigation; the cause is not confirmed).
- **Checked before the final Gate judgment:** the blanks between placeholders in a chained output are blanks of the input (text outside the candidate spans is identical, character for character); US/UK Level 3 values that overlap an address behave as in the published packs and are outside the supported corpus; the host fragment left when the address values of two packs are glued to one token is a new limit of this work package compared with `in4` and is recorded (see `docs/release-gate.md`).
- **Not yet run:** CPU and memory, the real-use rate of the grouped Aadhaar question, exit during processing on a real machine.
- **Decided (Controller, after in2):** a Level 3 value that overlaps an address keeps Level 3 and covers the whole address (see *E-mail addresses*).

## 0.4.7 changes (COMMON-WP01, development tree; not part of v0.4.6-beta)

- **Names with particles:** the lower-case particle list is shared by the U.K., India, Canada and Australia packs (`GlobalNameParticles`: `van der`, `van den`, `van de`, `von der`, `von dem`, `der`, `den`, `de la`, `de`, `du`, `des`, `la`, `le`, `van`, `von`, `di`, `da`), so `Full name: Jane van der Berg` is one name in every pack; a particle that ends a name cut before the next field's label is dropped from it. The India pack's other name rules are unchanged. See [uk-pack.md](uk-pack.md), *0.4.7 changes*.
- **E-mail overlap:** the rule of *E-mail addresses* above now also holds across packs and for the U.S. and U.K. packs through one step after the shared resolver (`CountryPackEmailCompletion`); this pack's own result is unchanged where it already covered the address. See [uk-pack.md](uk-pack.md).
- **First protection:** the pack's expressions are not compiled to IL at first use any more (`docs/release-gate.md`, 0.4.7).
