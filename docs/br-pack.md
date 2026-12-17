# Brazil country pack (PRIVON 0.4.3, work package BR-WP01)

This document records what the Brazil pack detects, on what official basis, what it deliberately does **not** detect, what could not be verified against a primary text, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing. The pack is **released in v0.4.3-beta** (a pre-release published 2026-12-16, tag on `main` `0feff91`; its handling of values that overlap an e-mail address changed in v0.4.4-beta, see below); [release-gate.md](release-gate.md) records what is and is not verified.

## Policy

- **Explicit opt-in, off by default.** Brazil detection does not run on a new installation, after an update, or because another country's setting is on. The user turns it on in Settings → Country Scope → *Brazil personal information detection*.
- **Not retroactive.** Turning it on does not re-check text copied earlier.
- **Independent of the United States, Japan and United Kingdom packs.** Separate stored choice and activation record (country id `Brazil`) in the same two authenticated store files; the store format version is unchanged. The Brazil owner is layered over the UK owner; before a Brazil activation it returns exactly what the UK owner returns.
- **Fail toward protection once on; fail closed before.** After an intact activation only an authenticated *Off* stops the pack. An activation record that cannot be verified keeps Brazil off and the screen says so. A damaged shared activation file takes every country's gate down until each is enabled again; Korean and Global detection are never affected.
- **No fixed digit-length detection.** A digit run is never treated as a Brazilian identifier because of its length (the same rule as the Japan and UK packs). Without a label only shapes that carry their own evidence are read: the punctuated CPF and CNPJ masks with valid check digits, phone numbers written with `+55`, `(DD)` or `DD NNNNN-NNNN`, a street address, and a Pix "copia e cola" payload.
- **A CPF written without a label and without separators is a question** (Controller, 2026-12-15): eleven digits that pass both check digits and stand alone are Level 1, so the user is asked. See *CPF without a label* below.
- **Check digits only where an official document states them.** CPF, CNPJ, CNS and PIS/PASEP are checked; CNH, RG, passport and account numbers are not.
- **Turning Brazil off does not promise that a Brazilian value stays unchanged.** Another detector that reads the same shape still protects it (for example the shipped e-mail detector for a Pix e-mail key).

## Official sources: what was read, what could not be

Read on 2026-12-15 by an automated reader. Bot challenges were not circumvented.

| Source | Result | Used for |
|---|---|---|
| [Receita Federal, *CNPJ Alfanumérico – Perguntas e Respostas*](https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/perguntas-e-respostas/cnpj/cnpj-alfanumerico.pdf) | **Read** | CNPJ: 12 positions 0-9 / A-Z and two numeric check digits; mask `XX.XXX.XXX/XXXX-DV`; value = ASCII − 48; modulus 11; numeric and alphanumeric numbers are both valid; alphanumeric issuance from July 2026; worked example `12.ABC.345/01DE-35` |
| [ANS, *Algoritmos Aplicativo de carga SIB-XML*](https://www.gov.br/ans/pt-br/arquivos/assuntos/espaco-da-operadora-de-plano-de-saude/aplicativos-ans/sib/sibalgoritmosxml1002072026.pdf) | **Read** (a government validation routine; ANS is the health-plan regulator, not the issuer of these numbers) | CPF check digits and the repeated-digit refusal; CNS definitive and provisional rules; PIS/PASEP weights |
| [Banco Central, *Manual Operacional do DICT* v8.5](https://www.bcb.gov.br/content/estabilidadefinanceira/pix/Regulamento_Pix/X_ManualOperacionaldoDICT.pdf) and [API DICT](https://www.bcb.gov.br/content/estabilidadefinanceira/pix/API-DICT.html) | **Read** (manual text version 8.5) | Pix key types; CPF and CNPJ keys without punctuation; phone keys in E.164; random key is an RFC 4122 UUID |
| [Banco Central, *Manual de Padrões para Iniciação do Pix*](https://www.bcb.gov.br/content/estabilidadefinanceira/pix/Regulamento_Pix/II_ManualdePadroesparaIniciacaodoPix.pdf) | **Read** | BR Code / "Pix Copia e Cola": starts `000201`, GUI `br.gov.bcb.pix`, ends with field `63` (CRC16) |
| [Polícia Federal, *Número do passaporte*](https://www.gov.br/pf/pt-br/assuntos/passaporte/ajuda/duvidas_/caderneta/caderneta-numero-onde-fica-e) | **Read** | passport: two letters (série) and six digits, e.g. `CS265436`; no check digit stated |
| [Governo Digital, *Carteira de Identidade Nacional*](https://www.gov.br/governodigital/pt-br/identidade/identificacao-do-cidadao-e-carteira-de-identidade-nacional) | **Read** | the CIN uses the CPF number. No national format or check rule for the old RG was found |
| [CONTRAN Resolução 886/2021](https://www.gov.br/transportes/pt-br/assuntos/transito/conteudo-contran/resolucoes/Resolucao88620212.pdf), art. 4 | **Read** (the 2021 text; later amendments to its annexes were not read) | CNH national registration number: 9 characters + 2 check digits; **the check-digit algorithm is not published there** |
| [Anatel Resolução 749/2022](https://informacoes.anatel.gov.br/legislacao/resolucoes/2022/1641-resolucao-749) | **Read** (partly revoked by later resolutions; the articles used show no revocation) | area code two digits without zero; fixed 8 digits starting 2-6; mobile 9 digits starting 7-9; `+55`; non-geographic 300/303/500/800/900 |
| Anatel numbering plan page on gov.br | **Not retrieved** (bot challenge) | replaced by the resolution above |
| [Correios, *Tudo sobre CEP*](https://www.correios.com.br/enviar/precisa-de-ajuda/tudo-sobre-cep) | **Read** | CEP: eight digits, written `NNNNN-NNN` |

Not established from a primary text, and therefore implemented as **label-required shapes** or structural rules: the CNH check digit, the RG formats (they differ by state), bank branch and account formats, the address layout and the name rules. The Brazilian IBAN is not implemented (no primary text was read).

## Detected (IMPLEMENTED)

| Detector id | Rank | Level | What it needs |
|---|---|---|---|
| `br.cpf` | 31 | 3 / 1 | valid check digits and not one repeated digit. Level 3: the mask `NNN.NNN.NNN-NN`, or a label (CPF, CPF/MF, CIN, Carteira de Identidade Nacional, Pix, …) before `NNNNNNNNNNN` or a separated form. Level 1: `NNNNNNNNNNN` standing alone, with no label |
| `br.cnpj` | 32 | 2 | valid check digits (numeric or alphanumeric), and either the capital-letter mask `XX.XXX.XXX/XXXX-NN` or a label (CNPJ, Pix, …) |
| `br.cns` | 33 | 3 | label (CNS, Cartão SUS, Cartão Nacional de Saúde, SUS) + 15 digits passing the ANS rule |
| `br.pis` | 34 | 3 | label (PIS, PASEP, NIS, NIT) + 11 digits with a valid check digit |
| `br.cnh` | 167 | 3 | label (CNH, carteira de habilitação / motorista) + 11 digits |
| `br.rg` | 168 | 3 | label (RG, Registro Geral, identidade) + 5–11 digits (eleven written together also covers a new card's CPF number written after "RG"), optional state prefix and final digit/X. With only a blank after `RG`, the number must be dotted, or `RG` in capitals before 7–11 digits |
| `br.passport` | 169 | 3 | label (passaporte / passport) + two letters and six digits |
| `br.pix` | 196 | 3 | a UUID next to a Pix / chave aleatória / EVP label; or a whole "copia e cola" payload on one line |
| `br.bank_account` | 197 | 3 / 2 | a labelled account (3) or agência (2); `Ag 1234 CC 12345-6` or `Agência 1234 Conta 12345-6` together |
| `br.phone` | 317 | 2 | `+55` / `0055`, `(DD)`, `DD NNNNN-NNNN` with its hyphen; behind a phone label also without area code or written together; `Pix` + area code + mobile. 0800/0300 not read |
| `br.address` | 337 | 2 / 1 | street type + capitalised name + number (or s/n), with complement; district, city and state only when the run ends in a state abbreviation or a CEP. A CEP alone next to "CEP" is Level 1 (the user is asked) |
| `br.name` | 357 | 2 / 1 | specific name labels (2), role words followed by two or more words (2), a bare "Nome" or an honorific (1) |

Level 3 values are protected at once with the other values of the same copy (the existing O-3 behaviour is unchanged); the decision prompt remains the fallback. CNPJ is Level 2 because it identifies a legal entity; it is read because a sole trader's (MEI) CNPJ is personal.

## CPF without a label

**What is read.** Eleven ASCII digits with valid check digits that stand alone. Commas, semicolons, blanks, tabs, pipes, quotes and line breaks separate list items.

**What is left alone** (structural boundaries, each tested): part of a longer token or digit run; joined by a dot, hyphen, slash, backslash or underscore (serials, dates, versions, file names, paths); a URL query value; an e-mail address; after `+`, `#` or `-`; after a currency sign; the integer part of an amount with one or two decimals; the fraction of a decimal number (`-23,11144477735` with nothing listed after it); before `%`; a bare slash-separated list.

**A value the text already identifies** (by a label or the mask) is protected wherever else its digits stand, those places included (a file name, a path, a reference), at the same level and with the same placeholder. The same holds for an eleven-digit PIS, CNH, RG, account or phone number that its own detector identified.

**What wins over the question.** Any candidate with more evidence for the same span: a phone shape (Korean, UK), a phone label, or a label of another identifier (PIS, CNH, account, RG). A value that also appears in the same text with a CPF label or the mask is that CPF and takes Level 3, so it is neither asked twice nor left in clear.

**With other values in the same copy** (existing policy, unchanged):
- If the copy holds any Level 3 value, everything that would be asked about is protected at once, the bare CPF included.
- If it holds **no** Level 3 value, the pending question means **nothing is rewritten until the user decides**, including a Level 2 value (for example a phone number) that would otherwise be protected at once. This is the existing Level 1 behaviour; a bare CPF makes it more frequent.

**How often it asks about something that is not a CPF** (2026-12-15, 1,000,000 synthetic numbers per family, measured with the product's own rule):

| Family | Read as a bare CPF |
|---|---|
| uniform eleven digits | 1.02 % |
| Brazilian mobile written together (DDD + 9 digits) | 1.00 % |
| valid PIS/NIS numbers beginning 1 or 2 | 0.69 % |
| sequential order numbers | 1.00 % |

The rate is per number: a copy holding many unrelated eleven-digit identifiers is likely to raise at least one question (about 10 % for ten of them, about 63 % for a hundred), and each such number is one item in the prompt. These are synthetic families, not a sample of real Brazilian text; the false-positive rate in actual use is not known. In contexts that the boundaries above cover (amounts, dates, URLs, file names, joined serials) the tests show no question.

**Labels** may say whose identifier it is when a separator follows (`CPF do cliente:`, `RG (titular):`); the bare word `conta` accepts only a holder (`Conta do titular:`), so that a bill (`Conta de luz: 1500`) is not an account. A Level 3 value (an identified CPF, also repeated inside an e-mail address, a labelled RG and so on) that overlaps an address the real Global e-mail detector reports keeps Level 3 and covers the whole address: the address is replaced with the Brazil placeholder of the value (`[CPF1]`), and the e-mail category, a trusted target or a user exception cannot leave the digits in clear. *(0.4.4 change, approved by the Controller together with the same rule for India; v0.4.3-beta replaced such an address whole as an e-mail, lowering the repeated CPF to Level 2 by a local 80-character look.)* Two date-adjacent cases: in `12/11 91234-5678` the `11` is the month, so only the subscriber number is replaced.

## Not detected, on purpose or as a known limit

| Item | Why |
|---|---|
| CNPJ or phone written as a bare digit run without a label | the no-fixed-length rule |
| Bare CPFs joined by `/` or `-` | they cannot be told from a path, a date or a serial |
| A label-required value (CNPJ, CNS, passport, …) repeated elsewhere without its label | only eleven-digit values are followed to their repeats |
| A qualifier with no separator after it (`celular do João 91234-5678`, `CNH (vence 2030) …`) | read as ordinary text; with `:`, `=` or `é` after the qualifier the label is read |
| CPF/CNPJ with a wrong check digit | taken as not being that number |
| A second phone number without its area code after `/` | no label and no area code |
| Addresses in lower case, without a street type, or split over lines; district and city after the number when no state or CEP follows | cannot be told apart from ordinary text |
| Names without a label or an honorific | no name authority |
| A UUID without a Pix label; a CEP without the word "CEP" (outside an address) | too common in other data |
| Brazilian IBAN, título de eleitor, CTPS, SUS numbers without a label | not in this work package |
| A "Pix copia e cola" payload longer than 512 characters or broken over lines | bounded scan |
| Dates of birth and other special-category content | the product detects identifiers and contact data, not meaning |

Known false positives that are accepted: a number written like `45 6789-0123` is read as a phone number, so a two-digit number before `NNNN-NNNN` is taken as its area code (`dia 15 2345-6789`); `Cliente: Novo Cadastro` is read as a name; a CEP asks even when it is a company's.

## Cross-pack findings (observed by tests)

With all five scopes on, each Brazilian test value is covered exactly once with no digit left outside a placeholder, and text without Brazilian values yields identical candidates with the Brazil pack on and off, for every combination of the other packs. Where two packs read the same span the shared resolver keeps one candidate. No existing rank changed.

## Architecture changes (append-only)

- `CountryPack.Brazil = 3`; twelve `br.*` ids in the ownership and rank tables; `PiiType` ordinals 30–37 (`BrCpf`, `BrCnpj`, `BrHealthNumber`, `BrSocialNumber`, `BrDrivingLicence`, `BrIdentityCard`, `BrPassport`, `BrPixKey`) with ASCII stems `CPF`, `CNPJ`, `CNS`, `PIS`, `CNH`, `RG`, `BR-PASSPORT`, `PIX-KEY`. Phone, address, name and bank values reuse the existing types.
- New assembly `Privon.BrProductIntegration`. `Privon.App`: country choice, settings checkbox and note, tray line of the **saved** state, composition layering. No composer, send-guard, target authorization, platform support, network, logging or storage-format change.

## Third-party data

None is embedded: no CEP or address database, no area-code list, no bank code list.

## Verification status (2026-12-15)

- **0.4.4 isolated QA (2026-12-17):** the Brazil values `CNPJ`, address line, name and phone that only partly overlap an address (`CNPJ: 11.222.333/0001-81@mail.test`, `Rua das Flores, 123@mail.test`, ...) were confirmed on a real machine with the e-mail category on and off (`in5`, 16/16 as expected; see in-pack.md and release-gate.md). The Brazil pack's behaviour for values that overlap an address differs from v0.4.3-beta as described below.
- **0.4.4 follow-up (2026-12-16, development tree, not part of v0.4.3-beta):** a narrow check found that a repeat of an identified CPF inside an address was lowered to Level 2 (so the e-mail category could decide the digits, and where the Global detector reports no address the digits were lowered for nothing) and that a labelled or punctuated CPF at the edge of an address left the rest of the address in clear. Fixed as above with the shared `GlobalEmailAddressSpans` helper; the Brazil tests fail without the fix. Level 2 and Level 1 Brazil values that only partly overlap an address (a CNPJ or address line directly followed by `@host`, a name, a phone) kept the part outside the address in clear (such as `@mail.test`); fixed afterwards in the development tree: such a value now keeps only the part outside the address and the address covers the rest. A Level 2 value that only PARTLY overlaps an address is protected whole whatever the E-mail setting is (the part of the address outside it is an e-mail value of its own; where the address is longer than the value the value is widened over it); see in-pack.md, *E-mail addresses* (0.4.4, QA finding G1-1, approved by the Controller 2026-12-17). A Level 2 or Level 1 value wholly inside an address is left to the address and so follows the E-mail category (accepted by the Controller on 2026-12-17, the same policy as India; Level 3 protection is never weakened). A labelled `NNNN NNNN` followed by a third group of four that together form a grouped Aadhaar shape (first digit 2-9, valid check digit) is no longer read as a phone (it is left to the India reading); a landline followed by a year is still a phone.

- **Final candidate `1375814` (2026-12-16): accepted by the Controller after isolated QA; merged and published as v0.4.3-beta (pre-release) on 2026-12-16.**
  - Policy confirmed by the Controller: a bare CPF stays Level 1; with a Level 3 value in the copy the existing automatic protection applies; CNPJ Level 2; a lone CEP Level 1.
  - Automated: 7,280 tests, 0 failures, in the isolated QA account (Br 369; App 3,025 including the composition and store-backed classes, `BrCompositionTests` 3/3 on its first run; Storage 141; US 1,145; JP 478; UK 387; Core 36; Detection 1,107; UsSsn 350; UsMbiSevis 242). GitHub CI, CodeQL and the managed suites pass (9/9).
  - Real machine (synthetic values, ChatGPT desktop path, diagnostics on): Brazil cases B1–B30 30/30 as expected, the decision prompt only where the contract says (a bare CPF, a lone CEP, a bare CPF beside a phone). Brazil off by default and after turning it off, four packs on together, restart and the tray line in three states, a damaged activation file, the store shared with the published v0.4.2-beta, and diagnostic logs with 0 raw values.
  - **Not verified:** a long paste on a real device (the ChatGPT box turns it into an attachment: blocked); the Chrome web path; non-packaged Claude Desktop; CPU and memory; the false-positive rate of the bare CPF in real use; the account being a dedicated test account was taken from the Controller's answer and screen, not proven. The first protection after changing a country setting or restarting took 0.47–1.27 s (G2 observation).
- Earlier, development account, pure managed code (before the e-mail fix): Core 36, Detection 1,088, UsSsn 350, UsMbiSevis 242, UkProductIntegration 387, BrProductIntegration 369.
- History: an independent review (Opus, 2026-12-15) of commit `957612a` found two ways a value stayed in clear (a repeat of an identified CPF; the account in `Agência 1234 Conta 12345-6`) and boundary defects. A second pass over the fixes (`8fc4750`) found that three of them had introduced new defects (an area code left in clear after a phone label; bills read as accounts; an e-mail address partly replaced); those were fixed afterwards. A third pass over `0ef5e01` judged the candidate acceptable, with the qualifier limit listed above.
