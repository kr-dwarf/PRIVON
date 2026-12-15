# Brazil country pack (PRIVON 0.4.3, work package BR-WP01)

This document records what the Brazil pack detects, on what official basis, what it deliberately does **not** detect, what could not be verified against a primary text, and how it is wired into the product.
It is a scope statement, not a security guarantee: a detector finding a value is not the same as a paste or a send being blocked, and PRIVON still blocks nothing. The pack is **not released**; [release-gate.md](release-gate.md) records what is and is not verified.

## Policy

- **Explicit opt-in, off by default.** Brazil detection does not run on a new installation, after an update, or because another country's setting is on. The user turns it on in Settings → Country Scope → *Brazil personal information detection*.
- **Not retroactive.** Turning it on does not re-check text copied earlier.
- **Independent of the United States, Japan and United Kingdom packs.** Separate stored choice and activation record (country id `Brazil`) in the same two authenticated store files; the store format version is unchanged. The Brazil owner is layered over the UK owner; before a Brazil activation it returns exactly what the UK owner returns.
- **Fail toward protection once on; fail closed before.** After an intact activation only an authenticated *Off* stops the pack. An activation record that cannot be verified keeps Brazil off and the screen says so. A damaged shared activation file takes every country's gate down until each is enabled again; Korean and Global detection are never affected.
- **No fixed digit-length detection.** A bare run of digits is never treated as a Brazilian identifier (the same rule as the Japan and UK packs). Without a label only shapes distinctive on their own are read: the punctuated CPF and CNPJ masks with valid check digits, phone numbers written with `+55`, `(DD)` or `DD NNNNN-NNNN`, a street address, and a Pix "copia e cola" payload.
- **Check digits only where an official document states them.** CPF, CNPJ, CNS and PIS/PASEP are checked; CNH, RG, passport and account numbers are not.
- **Turning Brazil off does not promise that a Brazilian value stays unchanged.** Another detector that reads the same shape still protects it (for example the shipped e-mail detector for a Pix e-mail key).

## Official sources: what was read, what could not be

Read on 2026-12-15 by an automated reader. Bot challenges were not circumvented.

| Source | Result | Used for |
|---|---|---|
| [Receita Federal, *CNPJ Alfanumérico – Perguntas e Respostas*](https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/perguntas-e-respostas/cnpj/cnpj-alfanumerico.pdf) | **Read** | CNPJ: 12 positions 0-9 / A-Z and two numeric check digits; mask `XX.XXX.XXX/XXXX-DV`; value = ASCII − 48; modulus 11; numeric and alphanumeric numbers are both valid; alphanumeric issuance from July 2026; worked example `12.ABC.345/01DE-35` |
| [ANS, *Algoritmos Aplicativo de carga SIB-XML*](https://www.gov.br/ans/pt-br/arquivos/assuntos/espaco-da-operadora-de-plano-de-saude/aplicativos-ans/sib/sibalgoritmosxml1002072026.pdf) | **Read** (a government validation routine; ANS is the health-plan regulator, not the issuer of these numbers) | CPF check digits and the repeated-digit refusal; CNS definitive and provisional rules; PIS/PASEP weights |
| [Banco Central, *Manual Operacional do DICT* v8.5](https://www.bcb.gov.br/content/estabilidadefinanceira/pix/Regulamento_Pix/versoes_futuras/X_ManualOperacionaldoDICT-versao8-5.pdf) and [API DICT](https://www.bcb.gov.br/content/estabilidadefinanceira/pix/API-DICT.html) | **Read** (the v8.5 text is in the *future versions* folder) | Pix key types; CPF and CNPJ keys without punctuation; phone keys in E.164; random key is an RFC 4122 UUID |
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
| `br.cpf` | 31 | 3 | valid check digits, and either the mask `NNN.NNN.NNN-NN` or a label (CPF, CPF/MF, CIN, Carteira de Identidade Nacional, Pix, …) before `NNNNNNNNNNN` or a separated form |
| `br.cnpj` | 32 | 2 | valid check digits (numeric or alphanumeric), and either the capital-letter mask `XX.XXX.XXX/XXXX-NN` or a label (CNPJ, Pix, …) |
| `br.cns` | 33 | 3 | label (CNS, Cartão SUS, Cartão Nacional de Saúde, SUS) + 15 digits passing the ANS rule |
| `br.pis` | 34 | 3 | label (PIS, PASEP, NIS, NIT) + 11 digits with a valid check digit |
| `br.cnh` | 167 | 3 | label (CNH, carteira de habilitação / motorista) + 11 digits |
| `br.rg` | 168 | 3 | label (RG, Registro Geral, identidade) + 5–11 digits, optional state prefix and final digit/X. With only a blank after `RG`, the number must be dotted, or `RG` in capitals before 7–10 digits |
| `br.passport` | 169 | 3 | label (passaporte / passport) + two letters and six digits |
| `br.pix` | 196 | 3 | a UUID next to a Pix / chave aleatória / EVP label; or a whole "copia e cola" payload on one line |
| `br.bank_account` | 197 | 3 / 2 | a labelled account (3) or agência (2); `Ag 1234 CC 12345-6` together |
| `br.phone` | 317 | 2 | `+55` / `0055`, `(DD)`, `DD NNNNN-NNNN` with its hyphen; behind a phone label also without area code or written together; `Pix` + area code + mobile. 0800/0300 not read |
| `br.address` | 337 | 2 / 1 | street type + capitalised name + number (or s/n), with complement; district, city and state only when the run ends in a state abbreviation or a CEP. A CEP alone next to "CEP" is Level 1 (the user is asked) |
| `br.name` | 357 | 2 / 1 | specific name labels (2), role words followed by two or more words (2), a bare "Nome" or an honorific (1) |

Level 3 values are protected at once with the other values of the same copy (the existing O-3 behaviour is unchanged); the decision prompt remains the fallback. CNPJ is Level 2 because it identifies a legal entity; it is read because a sole trader's (MEI) CNPJ is personal.

## Not detected, on purpose or as a known limit

| Item | Why |
|---|---|
| CPF, CNPJ or phone written as a bare digit run without a label | the no-fixed-length rule. **This is the largest recall limit of the pack for Brazil**, where CPF is often typed without punctuation |
| CPF/CNPJ with a wrong check digit | taken as not being that number |
| A second phone number without its area code after `/` | no label and no area code |
| Addresses in lower case, without a street type, or split over lines; district and city after the number when no state or CEP follows | cannot be told apart from ordinary text |
| Names without a label or an honorific | no name authority |
| A UUID without a Pix label; a CEP without the word "CEP" (outside an address) | too common in other data |
| Brazilian IBAN, título de eleitor, CTPS, SUS numbers without a label | not in this work package |
| A "Pix copia e cola" payload longer than 512 characters or broken over lines | bounded scan |
| Dates of birth and other special-category content | the product detects identifiers and contact data, not meaning |

Known false positives that are accepted: a number written like `45 6789-0123` is read as a phone number; `Cliente: Novo Cadastro` is read as a name; a CEP asks even when it is a company's.

## Cross-pack findings (observed by tests)

With all five scopes on, each Brazilian test value is covered exactly once with no digit left outside a placeholder, and text without Brazilian values yields identical candidates with the Brazil pack on and off, for every combination of the other packs. Where two packs read the same span the shared resolver keeps one candidate. No existing rank changed.

## Architecture changes (append-only)

- `CountryPack.Brazil = 3`; twelve `br.*` ids in the ownership and rank tables; `PiiType` ordinals 30–37 (`BrCpf`, `BrCnpj`, `BrHealthNumber`, `BrSocialNumber`, `BrDrivingLicence`, `BrIdentityCard`, `BrPassport`, `BrPixKey`) with ASCII stems `CPF`, `CNPJ`, `CNS`, `PIS`, `CNH`, `RG`, `BR-PASSPORT`, `PIX-KEY`. Phone, address, name and bank values reuse the existing types.
- New assembly `Privon.BrProductIntegration`. `Privon.App`: country choice, settings checkbox and note, tray line of the **saved** state, composition layering. No composer, send-guard, target authorization, platform support, network, logging or storage-format change.

## Third-party data

None is embedded: no CEP or address database, no area-code list, no bank code list.

## Verification status (2026-12-15)

- Development account, pure managed code only: Core 36, Detection 1,088, UsSsn 350, UsMbiSevis 242, UkProductIntegration 387, BrProductIntegration 247; 0 failures; the solution builds with 0 errors and no warning in a product project.
- **Not run:** the store- and DPAPI-backed tests (`Privon.App.Tests` including `BrShippedOptInTests`, `Privon.Storage.Tests`, the Japan and U.S. integration tests), the composition tests, GitHub CI and CodeQL, any real-machine check. No independent review yet.
