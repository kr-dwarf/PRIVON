# Canada country pack (PRIVON 0.4.5, work package CA-WP01)

This document records what the Canada pack detects, on what official basis, what it deliberately does **not** detect, what could not be verified against a primary text, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing. The pack is **a candidate of 0.4.5 and is not released**; [release-gate.md](release-gate.md) records what is and is not verified.

The support contract below was fixed **before** the implementation and the tests. The tests take their expected results from this contract, not from the output of the code.

## Policy

- **Explicit opt-in, off by default.** Canada detection does not run on a new installation, after an update, or because another country's setting is on. The user turns it on in Settings → Country Scope → *Canada personal information detection*.
- **Not retroactive.** Turning it on does not re-check text copied earlier.
- **Independent of the United States, Japan, United Kingdom, Brazil and India packs.** Separate stored choice and activation record (country id `Canada`) in the same two authenticated store files; the store format version is unchanged and the records of the other five packs are not touched. The Canada owner is layered over the India owner; before a Canada activation it returns exactly what the India owner returns.
- **Fail toward protection once on; fail closed before.** After an intact activation only an authenticated *Off* stops the pack. An activation record that cannot be verified keeps Canada off and the screen says so. A damaged shared activation file takes every country's gate down until each is enabled again; Korean and Global detection are never affected.
- **No fixed digit-length detection.** A digit run is never a Canadian identifier because of its length. Without a label only shapes that carry their own evidence are read (listed below).
- **A format or a check rule that no official text could be read for is never invented.** Where it could not be read, the contract says so, the value is read **only behind a label**, and the reading is deliberately wide (it states a length and a character class, not a provincial format). A rule that rests on a source that is not official is never a gate that hides a value: it may only add a *question* (Level 1) or narrow a rule that already needs a label.
- **Latin script (English and French, with accents) and ASCII digits only** (see *Languages*).
- **Turning Canada off does not promise that a Canadian value stays unchanged.** Another detector that reads the same shape still protects it (for example a card number, or the shipped e-mail detector).
- **The U.S. and the Canadian telephone readings never overlap by construction** (see *Phone*): a number whose area code is assigned to Canada is read only by this pack; a U.S. area code is read only by the U.S. pack.

## Official sources: what was read, what could not be

Read on 2026-12-18. Official sites that returned an error, a bot challenge or unreadable text were not circumvented. "Search summary" means the fact was visible in a summary returned by a search engine while the page itself could not be read. Nothing was taken from a third-party site.

| Source | Result | Used for |
|---|---|---|
| Service Canada / ESDC, [Social Insurance Number](https://www.canada.ca/en/employment-social-development/services/sin.html) | **Read** | a SIN is a **9-digit** identifier; a SIN that **starts with "9"** is a temporary resident's and expires with the immigration documents; citizens' and permanent residents' SINs do not expire |
| ESDC, [The Social Insurance Number (SIN) Code of Practice](https://www.canada.ca/content/dam/esdc-edsc/documents/services/sin/reports/code-of-practice/sin-cop-en.pdf) (17 March 2026) | **Read** (text extracted) | "the SIN is a unique 9-digit number"; an employee SIN that begins with "9" needs a valid work permit. **No printed format, no check-digit rule, no first-digit rule other than "9", and no list of invalid values is stated** |
| CRA, T4 pages | **Search summary only** | the only accepted value for a missing SIN is all zeroes (a placeholder, not a person's number) |
| SIN check digit (the Luhn algorithm) and the meaning of the other first digits | **Not found** in any official text that could be read | **no official basis**. The Luhn check is taken from general knowledge and used **only** for the unlabelled, grouped reading and **only as a question** (see *SIN*) |
| Statistics Canada, [Postal Code Conversion File (PCCF), Reference Guide](https://www.canadapost-postescanada.ca/cpc/doc/en/marketing/postal-code-conversion-file-reference-guide.pdf) (release of 15 December 2020, built on Canada Post data and hosted by Canada Post; the PDF text was read) | **Read** | postal codes do **not** contain the letters D, F, I, O, Q or U, and the first position does not use W or Z |
| Canada Post, [Addressing guidelines - Postal codes](https://www.canadapost-postescanada.ca/cpc/en/support/articles/addressing-guidelines/postal-codes.page) and [Canadian addresses](https://www.canadapost-postescanada.ca/cpc/en/support/articles/addressing-guidelines/canadian-addresses.page) | **Read** | the form `ANA NAN` (six characters, one space between the two halves of the printed form; upper case printed); the first letter names one of 18 areas (A, B, C, E, G, H, J, K, L, M, N, P, R, S, T, V, X, Y); a second character 1-9 is urban, 0 rural; the order of the lines of a civic address, a postal-box address, a rural-route address and a general-delivery address; the English province abbreviations (AB BC MB NB NL NT NS NU ON PE QC SK YT); unit designators APT, SUITE, UNIT |
| Canada Post, French province abbreviations and street types in French | **Not found** (the pages read are English) | French words are read as ordinary words of an address; no French list is embedded |
| Payments Canada, [Standard 006 (MICR)](https://www.payments.ca/sites/default/files/standard006eng.pdf) and [CACPA code STP formatting best practices](https://www.payments.ca/sites/default/files/CACPA%20code%20straight-through%20processing%20(STP)%20formatting_0.pdf) (March 2026) | **Read** (text extracted) | the transit number has two groups of digits, the institution number (three digits) and the branch number (five digits); the CACPA routing code is nine digits: a leading zero, the three-digit institution number and the five-digit branch number. **No account-number length, no check digit and no account-number structure is stated** ("individual members will specify") |
| IRCC, Canadian passport pages and the passport application form | **Read** (page, form text) | the application asks for the "Canadian passport number". **No passport-number format is stated** in any text that could be read |
| Provincial health insurance number formats (Ontario, Quebec, British Columbia, Alberta, Saskatchewan, Manitoba, Nova Scotia, New Brunswick, Prince Edward Island, Newfoundland and Labrador, the territories) | **Not found.** The Ontario and RAMQ pages returned 403, and the British Columbia, Alberta, Manitoba and Nova Scotia pages that could be read state no format. BC's page names the "Personal Health Number (PHN)" and Alberta's the "Alberta Health Care Insurance Plan (AHCIP)" | the **names** of the programmes are used as labels; **no number format and no check digit is applied** |
| Provincial driver's licence number formats (Ontario, Quebec, British Columbia, Alberta, the others) | **Not found** (403, 404 or no format on the pages read) | label only; no provincial format is applied |
| CNAC (Canadian Numbering Administrator), [CO code description](https://www.cnac.ca/co_codes/co_codes.htm) and [CO code status](https://www.cnac.ca/co_codes/co_code_status.htm) | **Read** | the NANP shape `NXX NXX XXXX` with N = 2 to 9; the list of 58 Canadian geographic area codes listed on the status page (below) |
| CRTC and NANPA pages (N11 and 555 reservations, the complete list of non-geographic codes such as 600 and 622, "+1") | **Not read** (403, DNS failure) | not applied. The CNAC homepage states that NPA 633 was assigned to Canada for non-geographic (6YY) use; non-geographic codes are **not** read as Canadian numbers |

Not established from a primary text, and therefore implemented as **label-required shapes**: passport, provincial health number, driver's licence number, bank account. The Luhn check and the "first digit" meaning for the SIN are second-hand. No check-digit algorithm is applied to any identifier other than the question described under *SIN*.

The 58 Canadian geographic area codes read (embedded as data; the list is not guaranteed complete and a code assigned later is not read until the list is updated): 204 226 236 249 250 257 263 273 289 306 343 354 365 367 368 382 403 416 418 428 431 437 438 450 468 474 506 514 519 548 568 579 581 584 587 604 613 639 647 672 683 705 709 742 753 778 780 782 807 819 825 851 867 873 879 902 905 942.

## Detected (IMPLEMENTED)

| Detector id | Rank | Level | What it needs |
|---|---|---|---|
| `ca.sin` | 46 | 3 / 1 | **Level 3:** a label (SIN, S.I.N., Social Insurance Number, NAS, numéro d'assurance sociale, no d'assurance sociale) before nine digits, written together or in groups of three separated by a space or a hyphen (digits that run on after the nine, such as a tenth digit, are not a SIN). The short labels SIN and NAS need a real separator (`SIN: …`, `NAS = …`) **or, in upper case, a blank alone** (`SIN 123 456 782`); the lower-case word "sin" never labels a number. **Level 1 (a question):** nine digits in groups of three (`NNN NNN NNN` or `NNN-NNN-NNN`, one separator style) with a valid Luhn check digit, not all zeros, and no label |
| `ca.passport` | 172 | 3 | a label (passport, passport no/number, passeport, numéro de passeport) + a token of 7 to 10 letters and digits made of up to three letters, five to nine digits and up to three letters. **Shape not confirmed by an official text** |
| `ca.health_card` | 153 | 3 | a label (health card, health card number, health number, health insurance number/card, medicare card/number, OHIP, PHN, personal health number, RAMQ, MSP, AHCIP, carte d'assurance maladie, numéro d'assurance maladie, assurance maladie, NAM) + up to four letters, 8 to 12 digits (together, or in groups of three or four) and an optional version code of one or two capital letters. **Shape not confirmed by an official text; no provincial format is claimed** |
| `ca.driver_licence` | 173 | 3 | a label (driver's / driver / driving licence or license, licence/license number, DL, permis de conduire, numéro de permis) + up to five letters (attached or after a hyphen) and 5 to 15 digits, **either written together** (`A12345678901234`, `1234567890`) **or** in groups of two to nine separated by a space or a hyphen (`A1234-56789-01234`). A group that starts a date or time (`2026/05/30`, `2026-05-30`, `10:30`) is not part of the value. **Shape not confirmed by an official text; no provincial format is claimed** |
| `ca.bank_account` | 191 | 3 | a label (account number/no, acct, a/c, chequing / checking / savings / bank account, numéro de compte, no de compte, compte chèques, compte d'épargne) + 5 to 20 digits, together or in up to four groups of 2 to 12 digits separated by a space or a hyphen. **No official length is stated.** The transit number (five digits), the institution number (three digits) and the nine-digit CACPA routing code are public branch identifiers and are **not** replaced |
| `ca.phone` | 319 | 2 | a number whose area code is one of the 58 Canadian geographic area codes above, the area code and the exchange code starting with 2-9 (CNAC: `NXX NXX XXXX`): `+1` or `1` + the number in the usual groupings (`+1 416 555 0199`, `+1-416-555-0199`, `1 (416) 555-0199`, `+14165550199`); `(416) 555-0199`, `416-555-0199`, `416.555.0199`, `416 555 0199` and the common Canadian `416 555-0199` (blank, then hyphen) without the country code; ten compact digits (`4165550199`, also with a leading `1` or `+1`: `14165550199`) only behind a phone label (tel, phone, cell, mobile, téléphone, tél., cellulaire, fax, télécopieur, contact, whatsapp, call). A number that follows another country code (`+44 416 555 0199`) is not read. An extension (`ext. 12`, `x12`, `poste 12`) is part of the value |
| `ca.address` | 339 | 2 / 1 | **Level 2:** a start (a civic number with an optional suffix letter or unit prefix such as `5-123`, `Apt 5 - 123` or `#5 - 123`; `PO Box`, `P.O. Box`, `C.P.` + a number; `RR` + a number; `General Delivery`) followed by up to ten words or comma-, hyphen- or line-separated parts and a **valid postal code** (`ANA NAN` with the letter rules above; the space optional; upper or lower case). The span runs from the start to the end of the postal code. **Level 1 (a question):** a postal code alone, behind a postal-code label (postal code, code postal, postcode) in any case, or in upper case with its space (`M5V 2T6`) with no label |
| `ca.name` | 359 | 2 / 1 | specific English and French labels (full name, first / last / middle / given / family name, surname, maiden name, legal name, nom complet, nom de famille, prénom, nom et prénom, nom de jeune fille, name of applicant / customer / account holder …, nom du client / du titulaire …) → Level 2; a bare "Name" / "Nom" label or an honorific (Mr, Mrs, Ms, Miss, Mx, Dr, Prof, Mme, Mlle, M.) → Level 1. The name may carry accents, hyphens, apostrophes and the lower-case particles de, du, des, de la, la, le, van, von, di, da between capitalised words |

Level 3 values are protected at once with the other values of the same copy (the existing O-3 behaviour is unchanged); the decision prompt remains the fallback. Level 1 values are asked about; Level 1 with no Level 3 value in the copy means nothing in that copy is rewritten until the user decides (the existing behaviour).

### SIN

- **Temporary SINs** (first digit 9, official) are read exactly like any other SIN: behind a label at Level 3, and, in the grouped unlabelled reading, with the check digit.
- **The unlabelled grouped reading** is a question because the check rule is second-hand and about **one in ten** random nine-digit numbers passes the Luhn check. Nine digits **written together** with no label are not read at all. A value a label has identified is protected wherever else its digits stand again (grouped or together), at the same level, so it is neither asked twice nor left in clear. The placeholder of nine zeros passes the Luhn check but is not a person's SIN: it is **never** asked about; behind a label it is protected as any other labelled value.
- A nine-digit group read by the U.S. pack (an SSN is `NNN-NN-NNNN`, an ITIN `9NN-NN-NNNN`) has another grouping and is not read as a SIN; a nine-digit passport number behind the word passport is read by both packs and covered once by the shared resolver.

### Phone (U.S. and Canada)

Canada and the United States share one numbering plan, so the two packs separate by the area-code assignment: the U.S. pack reads a number only when its area code is in its U.S. snapshot (which lists no Canadian code), and this pack reads a number only when its area code is one of the 58 above. A test proves the two sets are disjoint. A number in any other area code (a toll-free `800`, a Caribbean code, a code assigned after the list was read) is read by neither pack unless another detector reads it. A bare run of ten digits with no label is **not** a phone number.

### Postal codes and addresses

- The postal-code pattern is the one Canada Post and Statistics Canada state: letters A, B, C, E, G, H, J, K, L, M, N, P, R, S, T, V, W, X, Y, Z (not D, F, I, O, Q, U), never W or Z first. A string that fits `ANA NAN` with a forbidden letter is **not** a postal code (`D1A 1A1`, `W1A 1A1`).
- An address has to **end** in a valid postal code: a civic number followed by words is not an address by itself. The province is not required and is not checked against a list.
- Dates, times, amounts, quantities, order numbers and years are not an address start unless a postal code follows within the bounds above; a number that is the tail of a longer number is not a start.

### E-mail addresses

The question is asked of the **real Global e-mail detector** through the shared helper `GlobalEmailAddressSpans` (the same helper and the same rules as the India and Brazil packs; see [in-pack.md](in-pack.md), *E-mail addresses*): a **Level 3** value (SIN, passport, health number, driver's licence number, bank account) that overlaps a reported address keeps Level 3 and covers the whole address; a value **below Level 3** wholly inside an address follows the E-mail category setting; a value below Level 3 that only partly overlaps an address stays whole and the part of the address outside it becomes an e-mail value of its own. No new policy is introduced here.

### Languages

English and French (Latin script, with accents) labels and ASCII digits only. Labels and names written in other scripts (Chinese, Punjabi, Arabic and others used in Canada), full-width or other-script digits are **not supported**: such text is left unchanged and does not raise an error.

## Not detected, on purpose or as a known limit

| Item | Why |
|---|---|
| Nine digits written together without a label | about 10 % of random nine-digit numbers pass the Luhn check; no fixed-length detection |
| Unlabelled passport, health number, driver's licence number, bank account | no shape of their own that an official text confirms; a label is required |
| Provincial health-number and driver's-licence formats, check digits (Ontario, RAMQ, BC and others) | no official text could be read |
| Transit, institution and CACPA routing numbers | public branch identifiers (a transit number alone does not identify an account) |
| Toll-free and non-geographic numbers, Caribbean numbers, area codes not in the list | not assigned to Canada in the list that was read; a compact run of ten digits with no label |
| A postal code written with a forbidden letter, or compact without a label | not a valid postal code, or too common as a six-character token |
| Names without a label or an honorific; names in other scripts | no name authority |
| Dates of birth, ethnicity, religion, health and other special-category content | the product detects identifiers and contact data, not meaning |
| A label-required value repeated elsewhere without its label | only a labelled SIN is followed to its repeats |
| Two or more blank lines, or a different word, between a label and its value | one line break at most |
| Lower-case names (`full name: marie tremblay`) | a name token starts with a capital letter |

Known accepted false positives (the replaced span is exactly the labelled value or the address shape, and nothing next to it is touched): a labelled but unrelated digit run (`Licence number: 2024123100`); an address-like sentence that starts with a civic-number-like token the rules below do not recognise and ends in a valid postal code; a grouped `NNN NNN NNN` that is not a SIN passes the Luhn check about once in ten (a question, never a rewrite alone); `NAS 192 168 001` (nine digits right after the upper-case word) is read as a SIN. **Known limits:** a last group of one digit (`Account no: 1234-5678-9`, `DL: 12-34-56-7`) is not read (groups have two digits at least); after a blank, a group that looks like a year followed by a date separator is not part of the value (`… 2026/05/30`), after a hyphen it is (`1234-2012-34`).

### Boundary rules: the text next to a value is never part of it (0.4.5 fix, 2026-12-18)

The contract fixed for the UK pack applies: a replaced span is the value and nothing else, because the product cannot restore what it replaces. A date, a time, a count, an order number or a word of the sentence next to a value is information of its own. A span that fits the documented shape of the value is not cut when the input is ambiguous. Closed word lists, no data set: the months written out in English and French, the common count and unit words (items, people, pages, hours, personnes, jours …) and a.m. / p.m.

| Where | Rule | Example |
|---|---|---|
| Address start | A number followed by a month name (day 1 to 31), by a count or unit word, or by a.m. / p.m., is a date, a count or a time and never starts an address. A number written after *order, invoice, ref, reference, ticket, qty, quantity, page* (and the French *commande, facture, billet, référence, quantité*) is not a civic number. A capital word after the month or count word, or a street-type word from a closed list (street, st, avenue, road, rd, boulevard, drive, lane, court, crescent, way, place, rue, chemin, route, rang …), keeps the address reading (`12 March Road`, `5 Items Lane`, `5 may street, toronto on m5v 2t6`, `30 avril street`), and so does a day number above 31 and a capital street word after an order word (`Order 12 Main St`). **When the word that makes the month or count a street does not close the street phrase (no comma, semicolon or line break after it) and another civic number of its own (not a unit, apartment, suite or box number) starts an address before the same postal code, the first number is the date or count**: `On 12 March street fair at 123 Main St, Toronto ON M5V 2T6` → the address is `123 Main St, Toronto ON M5V 2T6`; `5 may street, 15 Rue Principale, Montréal QC H3B 1A1` stays whole (a closed street phrase is ambiguous and protected), and so does `12 may st, unit 5, Toronto ON M5V 2T6` | `On 12 March, 123 Main St, Toronto ON M5V 2T6` → the address is `123 Main St, Toronto ON M5V 2T6`; `On 12 March we shipped to Toronto ON M5V 2T6` has no civic number, so only the postal code is a question |
| Digit groups of a licence, a health number or a bank account | After a blank, a group of one or two digits followed by a **month name or a.m. / p.m.** is a day or an hour, never part of the value (`… 890 12 March` → `1234 567 890`). A group of one or two digits followed by a **count or unit word** (`12 people`, `12 days`) is ambiguous: it may be the last group of the value. It stays in the value (protected, not cut, as for the UK pack) when the groups before it are written with blanks only; it is the next information when a hyphen group stands before it (`A1234-56789-01234 12 people` → `A1234-56789-01234`) or when the value cannot hold it (a licence of more than 15 digits). When cutting a day or an hour would leave too few digits for the value, the whole value is protected | `Health card: 1234 567 890 12 March` → `1234 567 890`; `DL: 12 345 67 days` → `12 345 67`; `Health card: 1234 567 890 12 people` → `1234 567 890 12` |
| Health-number version code | A one- or two-capital-letter code after the digits is part of the value when the number ends there (end of text, a line break, a punctuation mark) **and** when text follows it, unless the letters are an ordinary English or French word (a, i, on, in, at, of, to, is, as, by, or, if, no, so, an, do, go, up, us, we, be, my, me, he, it, am, de, du, le, la, en, et, ou, au, un) that goes on with text: then they are the next word. A closed list | `OHIP: 1234 567 890 AB is on file` → `1234 567 890 AB`; `Health card number 1234567890 ON file` → `1234567890`; `1234567890 ON` (end of text) → whole |
| Name | A full stop belongs to a token inside it (`J.R.`), after an abbreviation of one or two letters with combining marks counted with their letter (`J.`, `Jr.`, `Dr.`, `St.`), or after a name abbreviation from a closed list (Mohd, Moh, Smt, Geo, Chas, Thos, Jas, Robt, Benj, Jno, Ste, Mme, Mlle, Mrs, Prof). After a longer word it ends the sentence. The same rule is applied to the India name reading, which had the same defect since v0.4.4-beta | `Full name: Marie Tremblay. Thanks` → `Marie Tremblay` |

**Costs, disclosed (they remain after the 2026-12-19 follow-up, see release-gate.md):** a two-digit group before a count word that follows a blank-only number stays in the value, so `12 people` after a health number loses its `12` (the ambiguous input is protected, not cut); a version code that is an ordinary word and goes on with text stays in the clear (`ON file`'s `ON` is the next word, the number itself is replaced); a count or unit word that is not in the closed list, a street-type word that is not in the closed list, and an order number written without one of the words above (such as `66 shipped`) can still be taken for a civic number or leave a street unread when a postal code follows. a name abbreviation that is not in the closed list ends the name at its full stop, and when the last word of a name is a list word (`Rahul Geo. Thanks`, `Anna Jas. Then`) the next capitalised word is taken into the name (one word more is replaced; `Jas` stays in the list because `Jas. Singh` is a real name).

## Cross-pack handling (planned tests)

- With every pack on, each Canadian test value is covered by exactly one candidate and no digit of it is left outside a placeholder; text without Canadian values yields identical candidates with Canada on and off, for every combination of the other five packs.
- A number two families read gets one candidate: a Korean mobile number stays `kr.phone`, an American number stays `us.phone`, a card number stays `global.card`, an e-mail address stays `global.email`.
- Differential against the Global detector on random token soup (fixed seeds): with Canada on, every position of every address the Global detector reports is still inside a candidate.
- The 50k / 100k / 400k candidate-dense inputs through the real coordinator keep the near-linear time, the stale-write guard and the exit contract of 0.4.4.

## Architecture changes (append-only)

- `CountryPack.Canada = 5`; eight `ca.*` ids in the ownership and rank tables; `PiiType` ordinals 47-50 (`CaSocialInsurance`, `CaPassport`, `CaHealthCard`, `CaDrivingLicence`) with ASCII stems `SIN`, `CA-PASSPORT`, `CA-HEALTH`, `CA-LICENCE`. Phone, address, name and bank values reuse the existing types.
- New assembly `Privon.CaProductIntegration`. `Privon.App`: country choice, settings checkbox and note, tray line of the **saved** state, composition layering. No composer, send-guard, target authorization, platform support, network, logging or storage-format change; no shared-resolver change.

## Changes after the independent review (2026-12-18)

The first independent review (Opus, on `b348722`) found three protection defects that the first tests had not covered; each was reproduced by a failing test first and fixed without any change outside this pack: a compact licence number of more than nine digits was never read; a labelled value followed by a blank and a slash date was dropped whole; a labelled SIN with a blank but no colon was not read. A second review found that the first date guard also cut hyphen groups that look like a year (`Health card: 1234-2012-34` was dropped whole); that regression was reproduced and fixed too (the guard now applies after a blank only). It also found a coverage gap (`416 555-0199`, decision 6 above) and a unit prefix `#5 - ` left in clear. The *Detected* table and the accepted false positives above already describe the corrected behaviour.

## Third-party data

Only the list of 58 Canadian geographic area codes read from CNAC (official) is embedded. No postal, address, bank, institution, province or street-type database is embedded.

## Decisions submitted to the Controller

**Status (2026-12-18):** the Controller accepted the six decisions below (before the isolated QA) and the isolated QA result for candidate `ca1` (see *0.4.5* in [release-gate.md](release-gate.md)).

These follow the pattern the Controller approved for the earlier packs; they are listed so that none is taken silently.

1. **Unlabelled grouped SIN as a question (Level 1)** with the second-hand Luhn check, as for the Aadhaar number in 0.4.4.
2. **Wide label-required readings** for the passport, the provincial health number and the driver's licence number, because no official format could be read. The alternative is to leave these three unsupported in 0.4.5.
3. **Bank account:** label + 5 to 20 digits (no official length). The alternative is a narrower, second-hand range.
4. **Canadian area-code list** (58 codes from the CNAC status page) as the only embedded data; non-geographic codes are not read.
5. **A postal code alone as a question (Level 1)**, behind a label or in upper case with its space.
6. **Telephone grouping `NNN NNN-NNNN`** (blank, then hyphen: the usual Canadian and Québec writing) is read by this pack for Canadian area codes. The same grouping with a U.S. area code is still not read by the U.S. pack (unchanged; a separate decision if wanted). `416 - 555 - 0199` and `416-555 0199` are not read.
