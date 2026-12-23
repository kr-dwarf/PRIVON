# Country packs — closing summary of the seven planned packs

The seven planned country packs are all present. This page is an index: the support contract of each pack (what it
reads, what it does not, and on what source) is in its own document, and that document decides.

| Country | Since | Contract | Replacement labels of its own identifiers |
|---|---|---|---|
| United States | v0.4.0-beta | README, "U.S. personal information detection" | SSN, ITIN, ATIN, MBI, SEVIS, A-NUMBER, I-94, passport, driver's licence / state ID, bank account |
| Japan | v0.4.1-beta | [japan-pack.md](japan-pack.md) | MY-NUMBER, JP-PASSPORT, JP-LICENSE, RESIDENCE-CARD |
| United Kingdom | v0.4.2-beta | [uk-pack.md](uk-pack.md) | NI-NUMBER, HEALTH-NUMBER, UTR, UK-PASSPORT, UK-LICENCE |
| Brazil | v0.4.3-beta | [br-pack.md](br-pack.md) | CPF, CNPJ, CNS, PIS, CNH, RG, BR-PASSPORT, PIX-KEY |
| India | v0.4.4-beta | [in-pack.md](in-pack.md) | AADHAAR, VID, PAN, TAN, GSTIN, EPIC, IN-PASSPORT, IN-DL, UPI-ID |
| Canada | v0.4.5-beta | [ca-pack.md](ca-pack.md) | SIN, CA-PASSPORT, CA-HEALTH, CA-LICENCE |
| Australia | v0.4.6-beta | [au-pack.md](au-pack.md) | TFN, AU-MEDICARE, AU-PASSPORT, AU-LICENCE |

## Common rules

- Every pack is **off** until the user turns it on in Settings, and turning one off never affects the others or the
  Korean and global detection.
- What is detected (the country switch) and how a protected value is written (the replacement language, v0.4.9) are
  independent settings. The identifier labels above are the same in every replacement language; general labels
  (name, address, phone, e-mail, passport and licence words, bank account) follow the chosen language.
- A no-break space (U+00A0, U+2007, U+202F) is read as a blank by every pack (v0.4.9).

## Limits that apply across packs (not closed by the completion of the seven packs)

- Zero-width characters (U+200B, U+200C, U+200D, U+FEFF) inside a value are read through by every pack (v0.4.9). Other
  invisible characters, such as a soft hyphen or a word joiner, are not removed by any detector.
- If the shared country-settings store is damaged, every country pack turns off; each switch has to be checked and
  turned on again.
- Real-device verification differs per pack and per target application; see [release-gate.md](release-gate.md). A
  pack's presence here is not a statement that every one of its forms was observed on a real machine.
- Checksum and format rules taken from secondary sources are marked as such in the pack's own document.
