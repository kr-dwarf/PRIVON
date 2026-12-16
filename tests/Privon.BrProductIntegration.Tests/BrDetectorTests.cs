using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.BrProductIntegration;

namespace Privon.BrProductIntegration.Tests;

// PRIVON 0.4.3 (BR-WP01): the Brazil cores. SYNTHETIC values only; the alphanumeric CNPJ 12.ABC.345/01DE-35 is the worked example the Receita Federal publishes.
// The failure families found during the UK work are tested from the start: numbers mixed with dates, times and counts; neighbours that must survive untouched; a number
// replaced only in part; labels and separators; conflicts between detectors; long hostile input.
public sealed class BrDetectorTests
{
    private const string Cpf = "111.444.777-35";
    private const string CpfDigits = "11144477735";
    private const string Cnpj = "12.ABC.345/01DE-35";
    private const string NumericCnpj = "11.222.333/0001-81";

    private static List<DetectionCandidate> Run(string text) =>
        BrIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(Context(text))).ToList();

    private static DetectionContext Context(string text) => new(NormalizedView.Build(text));

    private static List<string> Found(string text, string detectorId) =>
        Run(text).Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start)
            .Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    private static void One(string text, string detectorId, string value)
    {
        Assert.Equal([value], Found(text, detectorId));
    }

    private static void None(string text, string detectorId) => Assert.Empty(Found(text, detectorId));

    // ------------------------------------------------------------------------------------------------------------------ check digits

    [Theory]
    [InlineData(CpfDigits, true)]
    [InlineData("52998224725", true)]
    [InlineData("11144477734", false)]
    [InlineData("11111111111", false)]
    [InlineData("00000000000", false)]
    [InlineData("1114447773", false)]
    [InlineData(null, false)]
    public void Cpf_check_digits(string? value, bool valid) => Assert.Equal(valid, BrCpf.IsValid(value));

    [Theory]
    [InlineData("12ABC34501DE35", true)]       // Receita Federal's published example
    [InlineData("11222333000181", true)]
    [InlineData("12ABC34501DE34", false)]
    [InlineData("12abc34501de35", false)]      // the canonical form is upper case
    [InlineData("12ABC34501DE3A", false)]      // check digits are numeric
    [InlineData("00000000000000", false)]
    public void Cnpj_check_digits_numeric_and_alphanumeric(string value, bool valid) => Assert.Equal(valid, BrCnpj.IsValid(value));

    [Fact]
    public void The_receita_federal_worked_example_gives_digits_35()
    {
        var valid = Enumerable.Range(0, 100).Select(n => "12ABC34501DE" + n.ToString("00")).Where(BrCnpj.IsValid).ToList();
        Assert.Equal(["12ABC34501DE35"], valid);
    }

    // An independent restatement of the CPF rule: the check digit is (10 * sum) mod 11, with 10 read as 0.
    [Fact]
    public void Cpf_rule_agrees_with_an_independent_restatement()
    {
        var random = new Random(20261215);
        for (int n = 0; n < 1000; n++)
        {
            var d = Enumerable.Range(0, 9).Select(_ => random.Next(10)).ToList();
            for (int k = 0; k < 2; k++)
            {
                int sum = 0;
                for (int i = 0; i < d.Count; i++) sum += d[i] * (d.Count + 1 - i);
                d.Add(sum * 10 % 11 % 10);
            }

            string cpf = string.Concat(d);
            Assert.Equal(cpf.Distinct().Count() > 1, BrCpf.IsValid(cpf));
        }
    }

    internal static string Cns(string first11)
    {
        for (int suffix = 0; suffix < 10000; suffix++)
        {
            string candidate = first11 + suffix.ToString("0000");
            if (BrCns.IsValid(candidate)) return candidate;
        }

        throw new InvalidOperationException("no CNS for this base");
    }

    [Fact]
    public void Cns_definitive_and_provisional_rules()
    {
        // Definitive: base of 11 digits, then "000" and the digit. Provisional: weighted sum (15..1) divisible by 11.
        string definitive = Cns("10000000001");
        Assert.True(BrCns.IsValid(definitive));
        int sum = 0;
        for (int i = 0; i < 15; i++) sum += (definitive[i] - '0') * (15 - i);
        Assert.Equal(0, sum % 11);

        Assert.False(BrCns.IsValid("000000000000000"));
        Assert.False(BrCns.IsValid(definitive[..14] + ((definitive[14] - '0' + 1) % 10)));
        Assert.False(BrCns.IsValid(definitive[..14]));
    }

    [Theory]
    [InlineData("12056412545", true)]
    [InlineData("12056412543", false)]
    [InlineData("11111111111", false)]
    public void Pis_check_digit(string value, bool valid) => Assert.Equal(valid, BrPis.IsValid(value));

    // ------------------------------------------------------------------------------------------------------------------ CPF

    [Theory]
    [InlineData("CPF: 111.444.777-35", Cpf)]
    [InlineData("CPF 11144477735", CpfDigits)]
    [InlineData("cpf=111 444 777 35", "111 444 777 35")]
    [InlineData("CPF nº 111.444.777-35.", Cpf)]
    [InlineData("CPF/MF: 111444777-35", "111444777-35")]
    [InlineData("C.P.F. - 111.444.777-35", Cpf)]
    [InlineData("meu CPF é 11144477735, ok?", CpfDigits)]
    [InlineData("CPF:\n11144477735", CpfDigits)]
    [InlineData("CIN: 111.444.777-35", Cpf)]
    [InlineData("Carteira de Identidade Nacional 11144477735", CpfDigits)]
    [InlineData("Chave Pix: 11144477735", CpfDigits)]
    [InlineData("CPF/CNPJ: 11144477735", CpfDigits)]
    [InlineData("o documento 111.444.777-35 foi enviado", Cpf)]
    [InlineData("CPF 111.444.777\u201335", "111.444.777\u201335")]
    public void Cpf_is_read_with_its_separators_and_labels(string text, string value) => One(text, "br.cpf", value);

    [Theory]
    [InlineData("pedido 11144477734")]                  // eleven digits with a wrong check digit
    [InlineData("pedido 11111111111")]
    [InlineData("pedido 111444777350")]                 // the length alone is never evidence
    [InlineData("111 444 777 35")]                      // blank-separated groups need a label
    [InlineData("CPF: 111.444.777-34")]                 // wrong check digit
    [InlineData("111.111.111-11")]
    [InlineData("CPF 111444777350")]                    // twelve digits are not a CPF with a tail
    [InlineData("versão 1.111.444.777-35")]             // the tail of a longer punctuated number
    [InlineData("ref 111.444.777-35.2")]
    [InlineData("ABC111.444.777-35")]
    public void Cpf_is_not_read_from_other_shapes(string text) => None(text, "br.cpf");

    [Theory]
    [InlineData("CPF 111.444.777-35 12/03/1990", Cpf)]
    [InlineData("CPF 11144477735 2 vias", CpfDigits)]
    [InlineData("CPF 111.444.777-35, 3 parcelas de R$ 1.200,50", Cpf)]
    [InlineData("12/03/2026 14:30 CPF 11144477735 14h30", CpfDigits)]
    [InlineData("CPF: 111.444.777-35 - 2026", Cpf)]
    public void Cpf_keeps_its_exact_span_next_to_dates_times_and_counts(string text, string value)
    {
        One(text, "br.cpf", value);
        var all = Run(text);
        Assert.Single(all);                              // nothing else on the line is taken: no date, time or amount
    }

    // ------------------------------------------------------------------------------------------------------------------ a CPF with no label and no separator (a question)

    [Theory]
    [InlineData("11144477735")]
    [InlineData("pedido 11144477735")]
    [InlineData("segue: 11144477735.")]
    [InlineData("João,11144477735,SP")]
    [InlineData("1,11144477735,João")]                 // an id column before the number
    [InlineData("11144477735,42,SP")]                   // a short number column after it
    [InlineData("1,11144477735")]                       // a two-column CSV row
    [InlineData("id,cpf\n2,11144477735")]
    [InlineData("11144477735; obrigado")]
    [InlineData("| 11144477735 |")]
    [InlineData("nome\t11144477735\tSP")]
    [InlineData("\"cpf_num\": \"11144477735\"")]
    [InlineData("😀11144477735😀")]
    public void Eleven_valid_digits_alone_are_asked_about(string text)
    {
        var one = Assert.Single(Run(text), c => c.DetectorId!.Value == "br.cpf");
        Assert.Equal(CpfDigits, text.Substring(one.Span.Start, one.Span.Length));
        Assert.Equal(RiskLevel.Level1, one.RiskLevel);
        Assert.Equal(DetectionConfidence.Medium, one.Confidence);
    }

    [Theory]
    [InlineData("SN11144477735")]                       // part of a longer token
    [InlineData("AB-11144477735")]
    [InlineData("11144477735-1")]
    [InlineData("id_11144477735")]
    [InlineData("11144477735_v2")]
    [InlineData("1.11144477735")]
    [InlineData("11144477735.5")]
    [InlineData("11144477735/2026")]
    [InlineData("123/11144477735")]
    [InlineData("https://exemplo.com.br/pedido/11144477735")]
    [InlineData("https://exemplo.com.br/x?id=11144477735")]
    [InlineData("exemplo.com.br/x?a=1&ref=11144477735")]
    [InlineData("C:\\dados\\11144477735")]
    [InlineData("11144477735.pdf")]
    [InlineData("11144477735@exemplo.com")]
    [InlineData("+11144477735")]
    [InlineData("#11144477735")]
    [InlineData("R$ 11144477735")]
    [InlineData("$11144477735")]
    [InlineData("11144477735,00")]
    [InlineData("total 1,11144477735")]                 // a decimal number inside a line: nothing is listed after it
    [InlineData("-23,11144477735")]
    [InlineData("-11144477735")]
    [InlineData("₩11144477735")]
    [InlineData("₩ 11144477735")]
    [InlineData("11144477735,5 kg")]
    [InlineData("11144477735%")]
    [InlineData("4111111144477735")]
    [InlineData("202612151114447773500")]
    public void Eleven_digits_that_belong_to_something_else_are_left_alone(string text) => None(text, "br.cpf");

    [Fact]
    public void Two_bare_cpfs_in_a_list_are_two_questions_and_dates_and_amounts_stay_out()
    {
        const string text = "11144477735 52998224725\n15/12/2026 14:30 R$ 1.234,56 11144477735";
        Assert.Equal([CpfDigits, "52998224725", CpfDigits], Found(text, "br.cpf"));
        Assert.Equal(3, Run(text).Count);
    }

    [Theory]
    [InlineData("CPF: 111.444.777-35 e depois 11144477735")]
    [InlineData("11144477735 ... CPF 11144477735")]
    [InlineData("111.444.777-35 / obs 11144477735")]
    [InlineData("Chave Pix: 11144477735 (11144477735)")]
    public void A_value_already_identified_in_the_text_is_not_asked_about_again(string text)
    {
        var all = Run(text).Where(c => c.DetectorId!.Value == "br.cpf").ToList();
        Assert.Equal(2, all.Count);
        Assert.All(all, c => Assert.Equal(RiskLevel.Level3, c.RiskLevel));
    }

    [Fact]
    public void Another_cpf_next_to_a_labelled_one_is_still_only_a_question()
    {
        var all = Run("CPF: 111.444.777-35 ref 52998224725").OrderBy(c => c.Span.Start).ToList();
        Assert.Equal([RiskLevel.Level3, RiskLevel.Level1], all.Select(c => c.RiskLevel).ToList());
    }

    // A label that says what the number is wins over the bare reading (the resolver is exercised in BrOwnerTests).
    [Theory]
    [InlineData("PIS: 12056412545", "br.pis")]
    [InlineData("CNH 12345678909", "br.cnh")]
    [InlineData("Conta: 11144477735", "br.bank_account")]
    [InlineData("RG: 11144477735", "br.rg")]
    [InlineData("Tel: 11987654321", "br.phone")]
    public void A_labelled_number_of_another_kind_is_read_by_its_own_detector(string text, string detectorId) =>
        Assert.Single(Found(text, detectorId));

    // A value the text identifies is that value wherever else it stands -- also inside a file name, a path or a reference, where an unknown number would be left alone.
    [Theory]
    [InlineData("CPF: 529.982.247-25 arquivo 52998224725.pdf")]
    [InlineData("CPF 529.982.247-25/52998224725")]
    [InlineData("CPF 529.982.247-25 ref #52998224725")]
    [InlineData("CPF 529.982.247-25 ref 52998224725-01")]
    [InlineData("CPF 529.982.247-25 ref 52998224725_v2")]
    [InlineData("CPF 529.982.247-25 C:\\clientes\\52998224725\\doc.pdf")]
    [InlineData("CPF: 52998224725\n/clientes/52998224725")]
    [InlineData("CPF 529.982.247-25 R$ 52998224725")]
    [InlineData("CPF 529.982.247-25 +52998224725")]
    [InlineData("CPF 529.982.247-25 x52998224725")]
    [InlineData("CPF 52998224725, anexo 529982247-25.pdf")]
    public void An_identified_value_is_not_left_in_clear_anywhere_in_the_text(string text)
    {
        var covered = new char[text.Length];
        Array.Fill(covered, ' ');
        foreach (var c in Run(text).Where(c => c.DetectorId!.Value == "br.cpf"))
        {
            Assert.Equal(RiskLevel.Level3, c.RiskLevel);
            for (int i = c.Span.Start; i < c.Span.End; i++) covered[i] = text[i];
        }

        string left = new(text.Select((ch, i) => covered[i] == ch ? '*' : ch).ToArray());
        Assert.DoesNotContain("2998224725", left.Replace(".", "").Replace("-", ""), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PIS 96703219990 e depois 96703219990", "br.pis")]
    [InlineData("CNH: 52998224725 e 52998224725", "br.cnh")]
    [InlineData("Conta: 11144477735 (11144477735)", "br.bank_account")]
    [InlineData("RG: 11144477735 cópia 11144477735", "br.rg")]
    [InlineData("Tel: 11987600010 e 11987600010", "br.phone")]
    public void A_repeated_identifier_of_another_kind_is_covered_by_its_own_detector(string text, string detectorId) =>
        Assert.Equal(2, Found(text, detectorId).Count);

    [Theory]
    [InlineData("CPF do cliente: 52998224725")]
    [InlineData("CPF (titular): 52998224725")]
    [InlineData("o CPF do paciente é 52998224725")]
    public void A_label_that_says_whose_cpf_it_is_is_still_a_label(string text) =>
        Assert.Equal(RiskLevel.Level3, Assert.Single(Run(text), c => c.DetectorId!.Value == "br.cpf").RiskLevel);

    [Theory]
    [InlineData("RG 52998224725", "br.rg", "52998224725")]
    [InlineData("PIS do funcionário: 12056412545", "br.pis", "12056412545")]
    [InlineData("CNPJ da empresa: 11222333000181", "br.cnpj", "11222333000181")]
    [InlineData("Telefone do cliente: 11912345678", "br.phone", "11912345678")]
    [InlineData("Rua Treze de Maio, 1.234", "br.address", "Rua Treze de Maio, 1.234")]
    [InlineData("12/11 91234-5678", "br.phone", "91234-5678")]                // the date keeps its month; the number is protected
    [InlineData("em 12/11 3456-7890", "br.phone", "3456-7890")]
    [InlineData("11 91234-5678/11 91234-5679", "br.phone", "11 91234-5678|11 91234-5679")]
    public void Forms_found_by_the_independent_review(string text, string detectorId, string values) =>
        Assert.Equal(values.Split('|'), Found(text, detectorId));

    [Theory]
    [InlineData("Agência 1234 Conta 12345-6")]
    [InlineData("agência 1234, conta 12345-6")]
    [InlineData("Banco 001 Agência 1234-5 Conta 12345-6")]
    public void A_branch_followed_by_a_bare_conta_still_protects_the_account(string text)
    {
        var accounts = Run(text).Where(c => c.DetectorId!.Value == "br.bank_account" && c.RiskLevel == RiskLevel.Level3).ToList();
        Assert.Equal("12345-6", text.Substring(Assert.Single(accounts).Span.Start, accounts[0].Span.Length));
    }

    // Regressions found by the second independent review.
    [Theory]
    [InlineData("Celular (11) 91234-5678", "(11) 91234-5678")]
    [InlineData("Telefone (19) 3456-7890", "(19) 3456-7890")]
    [InlineData("WhatsApp (11) 9 1234-5678", "(11) 9 1234-5678")]
    [InlineData("Tel. (11) 91234-5678", "(11) 91234-5678")]
    [InlineData("fone (011) 3456-7890", "(011) 3456-7890")]
    [InlineData("Contato (21) 3456-7890", "(21) 3456-7890")]
    [InlineData("chave pix (11) 91234-5678", "(11) 91234-5678")]
    [InlineData("Tel 2026/11 91234-5678", "91234-5678")]
    public void The_area_code_stays_with_its_number_and_a_date_does_not_become_one(string text, string value)
    {
        Assert.Equal([value], Found(text, "br.phone"));
    }

    [Theory]
    [InlineData("Conta de luz: 1500")]
    [InlineData("conta do mês: 2026")]
    [InlineData("conta de água: 12345")]
    [InlineData("Conta do restaurante = 3200")]
    public void A_bill_is_not_a_bank_account(string text) => None(text, "br.bank_account");

    [Theory]
    [InlineData("Conta do titular: 12345-6")]
    [InlineData("conta (cliente): 12345-6")]
    [InlineData("conta do favorecido: 12345-6")]
    public void The_holder_of_an_account_may_be_named_after_conta(string text) => One(text, "br.bank_account", "12345-6");

    // A repeat of an identified CPF keeps its level (Level 3) also inside an e-mail address; the candidate then covers the whole address (see BrOwnerTests).
    [Theory]
    [InlineData("CPF 529.982.247-25 email joao.52998224725@mail.test", "joao.52998224725@mail.test")]
    [InlineData("CPF 529.982.247-25 email 52998224725@mail.test", "52998224725@mail.test")]
    public void A_repeat_inside_an_email_address_keeps_level_3_and_covers_the_whole_address(string text, string address)
    {
        var inside = Run(text).Where(c => c.DetectorId!.Value == "br.cpf" && c.Span.Start > 18).ToList();
        var one = Assert.Single(inside);
        Assert.Equal(RiskLevel.Level3, one.RiskLevel);
        Assert.Equal(address, text.Substring(one.Span.Start, one.Span.Length));
    }

    // 0.4.4 (found with Brazil and India both on): "NNNN NNNN" after a phone label and with a third group of four digits is the start of a twelve-digit number written in groups of
    // four that the India reading itself reads (the first digit 2-9, a valid Verhoeff check digit): not a Brazilian phone, and left to that reading. Every other number -- with an
    // area code, a hyphen, a different continuation, or twelve digits the India reading would not read (a landline followed by a year) -- is still a phone, also with India off.
    [Theory]
    [InlineData("Mobile: 2341 2341 2346")]
    [InlineData("Celular: 2341 2341 2346 ok")]
    public void Eight_digits_that_start_a_grouped_aadhaar_shaped_run_are_not_a_phone(string text) => None(text, "br.phone");

    [Theory]
    [InlineData("Tel: 3456 7890", "3456 7890")]
    [InlineData("Tel: 3456 7890 ramal 12", "3456 7890")]
    [InlineData("Tel: 3456 7890 12345", "3456 7890")]                  // a fifth digit: not a group of four
    [InlineData("Tel: 3456 7890 1234 5678", "3456 7890")]              // a longer run than twelve digits is left as it was read
    [InlineData("Telefone: 3456 7890 1234", "3456 7890")]              // twelve digits the India reading would not read (the check digit is wrong)
    [InlineData("Telefone: 3456 7890 2024 atualizado", "3456 7890")]   // a landline followed by a year
    [InlineData("Celular: 11 91234-5678 2024", "11 91234-5678")]
    [InlineData("Tel: (11) 3456 7890 2024", "(11) 3456 7890")]
    public void A_phone_that_is_not_the_start_of_a_grouped_aadhaar_shaped_run_is_still_a_phone(string text, string value) => One(text, "br.phone", value);

    // How often the bare reading fires on numbers that are not CPFs. Uniform eleven-digit numbers pass the two check digits about one time in a hundred; the same holds
    // for any other eleven-digit family (mobile numbers written together, order numbers) that does not follow the CPF rule.
    [Theory]
    [InlineData("")]
    [InlineData("119")]
    public void Random_eleven_digit_numbers_are_asked_about_at_about_one_in_a_hundred(string prefix)
    {
        var random = new Random(20261215);
        const int count = 100_000;
        int read = 0;
        for (int i = 0; i < count; i++)
        {
            string digits = prefix + string.Concat(Enumerable.Range(0, 11 - prefix.Length).Select(_ => (char)('0' + random.Next(10))));
            if (BrCpf.IsValid(digits)) read++;
        }

        Assert.InRange(read, count * 8 / 1000, count * 12 / 1000);
    }

    // ------------------------------------------------------------------------------------------------------------------ CNPJ

    [Theory]
    [InlineData("CNPJ: 12.ABC.345/01DE-35", Cnpj)]
    [InlineData("CNPJ 12ABC34501DE35", "12ABC34501DE35")]
    [InlineData("cnpj: 12.abc.345/01de-35", "12.abc.345/01de-35")]
    [InlineData("Empresa 11.222.333/0001-81 ativa", NumericCnpj)]
    [InlineData("CNPJ/MF nº 11222333000181", "11222333000181")]
    [InlineData("chave pix 11222333000181", "11222333000181")]
    public void Cnpj_numeric_and_alphanumeric(string text, string value) => One(text, "br.cnpj", value);

    [Fact]
    public void Old_and_new_cnpj_on_one_line_are_two_candidates()
    {
        const string text = "De 11.222.333/0001-81 para 12.ABC.345/01DE-35 em 01/07/2026";
        Assert.Equal([NumericCnpj, Cnpj], Found(text, "br.cnpj"));
        Assert.Equal(2, Run(text).Count);
    }

    [Theory]
    [InlineData("lote 11222333000181")]
    [InlineData("12ABC34501DE35")]
    [InlineData("CNPJ 11.222.333/0001-80")]
    [InlineData("12.abc.345/01de-35")]                  // without a label the mask needs capital letters
    public void Cnpj_is_not_read_without_a_label_or_with_wrong_digits(string text) => None(text, "br.cnpj");

    [Fact]
    public void A_cpf_or_cnpj_label_lets_the_check_digits_choose()
    {
        Assert.Single(Run("CPF/CNPJ: 11222333000181"), c => c.DetectorId!.Value == "br.cnpj");
        Assert.Single(Run("CNPJ/CPF: 11144477735"), c => c.DetectorId!.Value == "br.cpf");
    }

    // ------------------------------------------------------------------------------------------------------------------ CNS, PIS, CNH, RG, passport

    [Fact]
    public void Cns_needs_a_label_and_covers_the_whole_number()
    {
        string cns = Cns("70000000000");
        string grouped = $"{cns[..3]} {cns[3..7]} {cns[7..11]} {cns[11..]}";
        One("Cartão SUS: " + cns, "br.cns", cns);
        One("CNS " + grouped + " 12/2026", "br.cns", grouped);
        One("Cartão Nacional de Saúde nº " + cns, "br.cns", cns);
        None("protocolo " + cns, "br.cns");
    }

    [Theory]
    [InlineData("PIS: 120.56412.54-5", "120.56412.54-5")]
    [InlineData("PIS/PASEP 12056412545", "12056412545")]
    [InlineData("NIS nº 12056412545", "12056412545")]
    [InlineData("NIT=12056412545 2026", "12056412545")]
    public void Pis_nis_nit(string text, string value) => One(text, "br.pis", value);

    [Theory]
    [InlineData("12056412545")]
    [InlineData("PIS/COFINS: 1.234,56")]
    [InlineData("PIS 12056412543")]
    public void Pis_needs_a_label_and_its_check_digit(string text) => None(text, "br.pis");

    [Theory]
    [InlineData("CNH: 12345678900", "12345678900")]
    [InlineData("CNH registro nº 12345678900 val. 2030", "12345678900")]
    [InlineData("Carteira Nacional de Habilitação 12345678900", "12345678900")]
    [InlineData("carteira de motorista 12345678900", "12345678900")]
    public void Cnh_needs_a_label(string text, string value) => One(text, "br.cnh", value);

    [Theory]
    [InlineData("12345678900")]
    [InlineData("CNH 123456789")]
    [InlineData("CNH 11111111111")]
    [InlineData("CNH categoria B 2030")]
    public void Cnh_is_not_read_otherwise(string text) => None(text, "br.cnh");

    [Theory]
    [InlineData("RG: 12.345.678-9", "12.345.678-9")]
    [InlineData("RG 12.345.678-9 SSP/SP", "12.345.678-9")]
    [InlineData("RG nº 123456789", "123456789")]
    [InlineData("R.G.: MG-12.345.678", "MG-12.345.678")]
    [InlineData("Registro Geral 12.345.678-X", "12.345.678-X")]
    [InlineData("Identidade: 1234567", "1234567")]
    public void Rg_is_read_only_next_to_a_label(string text, string value) => One(text, "br.rg", value);

    [Theory]
    [InlineData("12.345.678-9")]
    [InlineData("RG 2026")]
    [InlineData("RG: 1234")]
    [InlineData("rg 123456789")]                        // with a blank alone the short label must be in capitals
    [InlineData("RG 123456")]                           // and the number long enough
    [InlineData("ORG: 123456789")]
    public void Rg_is_not_read_otherwise(string text) => None(text, "br.rg");

    [Theory]
    [InlineData("Passaporte CS265436", "CS265436")]
    [InlineData("passaporte nº: FZ 123456, emitido 2024", "FZ 123456")]
    [InlineData("Brazilian passport number CS265436", null)]
    [InlineData("Passport number: CS265436", "CS265436")]
    public void Passport_is_two_letters_and_six_digits_next_to_a_label(string text, string? value)
    {
        if (value is null) { One(text, "br.passport", "CS265436"); return; }
        One(text, "br.passport", value);
    }

    [Theory]
    [InlineData("CS265436")]
    [InlineData("passaporte 123456789")]
    [InlineData("passaporte CSA265436")]
    public void Passport_is_not_read_otherwise(string text) => None(text, "br.passport");

    // ------------------------------------------------------------------------------------------------------------------ Pix

    private const string Evp = "123e4567-e89b-12d3-a456-426655440000";

    private const string Payload = "00020126580014br.gov.bcb.pix0136123e4567-e12b-12d1-a456-4266554400005204000053039865802BR5913Fulano de Tal6008BRASILIA62070503***63041D3D";

    [Theory]
    [InlineData("Chave Pix: " + Evp, Evp)]
    [InlineData("chave aleatória " + Evp, Evp)]
    [InlineData("Pix aleatório: " + Evp, Evp)]
    [InlineData("EVP=" + Evp + " obrigado", Evp)]
    public void A_random_pix_key_needs_a_pix_label(string text, string value) => One(text, "br.pix", value);

    [Theory]
    [InlineData("id " + Evp)]
    [InlineData("chave pix " + Evp + "-ff")]
    public void A_uuid_without_a_pix_label_is_left_alone(string text) => None(text, "br.pix");

    [Fact]
    public void A_pix_copy_and_paste_payload_is_one_value_from_its_first_digit_to_its_crc()
    {
        One("Pague: " + Payload + " até 14:30", "br.pix", Payload);
        One(Payload, "br.pix", Payload);
        Assert.Equal(2, Found(Payload + "\n" + Payload, "br.pix").Count);
        None("000201 sem gui 6304ABCD", "br.pix");
        None("000201br.gov.bcb.pix sem crc", "br.pix");
    }

    // ------------------------------------------------------------------------------------------------------------------ bank

    [Theory]
    [InlineData("Conta corrente: 12345-6", "12345-6", RiskLevel.Level3)]
    [InlineData("conta poupança 0007654321", "0007654321", RiskLevel.Level3)]
    [InlineData("C/C 12345-X", "12345-X", RiskLevel.Level3)]
    [InlineData("Conta: 7486271", "7486271", RiskLevel.Level3)]
    [InlineData("Agência 0001", "0001", RiskLevel.Level2)]
    [InlineData("Ag. 7263-4", "7263-4", RiskLevel.Level2)]
    public void Account_and_branch_next_to_a_label(string text, string value, RiskLevel level)
    {
        One(text, "br.bank_account", value);
        Assert.Equal(level, Run(text).Single(c => c.DetectorId!.Value == "br.bank_account").RiskLevel);
    }

    [Theory]
    [InlineData("conta 2 pessoas")]
    [InlineData("conta: 1500,00")]
    [InlineData("conta: 1.500")]
    [InlineData("a conta 12345 fechou")]                // the bare word "conta" needs a separator
    [InlineData("12345-6")]
    public void An_amount_or_a_bare_number_is_not_an_account(string text) => None(text, "br.bank_account");

    // ------------------------------------------------------------------------------------------------------------------ phone

    [Theory]
    [InlineData("+55 11 91234-5678", "+55 11 91234-5678")]
    [InlineData("+55 (11) 91234-5678", "+55 (11) 91234-5678")]
    [InlineData("+5511912345678", "+5511912345678")]
    [InlineData("0055 21 3456 7890", "0055 21 3456 7890")]
    [InlineData("(11) 91234-5678", "(11) 91234-5678")]
    [InlineData("(011) 3456-7890", "(011) 3456-7890")]
    [InlineData("(85) 9 8765 4321", "(85) 9 8765 4321")]
    [InlineData("11 91234-5678", "11 91234-5678")]
    [InlineData("11-91234-5678", "11-91234-5678")]
    [InlineData("21 3456-7890", "21 3456-7890")]
    [InlineData("Tel: 11912345678", "11912345678")]
    [InlineData("Celular 91234-5678", "91234-5678")]
    [InlineData("WhatsApp: 11 912345678", "11 912345678")]
    [InlineData("Telefone fixo 34567890", "34567890")]
    [InlineData("Chave Pix: +5511912345678", "+5511912345678")]
    [InlineData("pix 11912345678", "11912345678")]
    public void Phone_shapes(string text, string value) => One(text, "br.phone", value);

    [Theory]
    [InlineData("11912345678")]
    [InlineData("91234-5678")]
    [InlineData("0800 123 4567")]                       // non-geographic: an organisation
    [InlineData("(10) 91234-5678")]                     // no area code has a zero
    [InlineData("(11) 1234-5678")]                      // no subscriber number starts with 1
    [InlineData("12-10-2026")]
    [InlineData("10/12/2026 14:30")]
    [InlineData("21 2024-2025")]
    [InlineData("11 91234 5678")]                       // without brackets or a label the hyphen is required
    [InlineData("1.11 91234-5678")]
    [InlineData("192.168.10.11 9123-4567")]
    public void Phone_is_not_read_from_other_shapes(string text) => None(text, "br.phone");

    // The number's first digit fixes its length, so whatever follows never changes where it ends and what follows is never taken.
    [Theory]
    [InlineData("Tel: (11) 91234-5678 14:30", "(11) 91234-5678")]
    [InlineData("Tel: (11) 3456-7890 1 pessoa", "(11) 3456-7890")]
    [InlineData("Ligue 11 91234-5678 2 vezes", "11 91234-5678")]
    [InlineData("12/03/2026 (11) 91234-5678 12/03/2026", "(11) 91234-5678")]
    [InlineData("14h30 +55 11 91234-5678 às 15h", "+55 11 91234-5678")]
    [InlineData("Fone 34567890 9 andar", "34567890")]
    [InlineData("Cel: 11912345678 10-12-2026", "11912345678")]
    public void Phone_keeps_its_neighbours(string text, string value) => One(text, "br.phone", value);

    [Fact]
    public void A_phone_number_is_never_cut_out_of_a_longer_digit_run()
    {
        foreach (var text in new[] { "Tel: 119123456789", "(11) 91234-56789", "+55 11 91234-5678-9", "Tel: (11) 91234-5678.9" })
        {
            None(text, "br.phone");
        }
    }

    [Fact]
    public void Eleven_digits_after_pix_are_a_cpf_when_the_check_digits_say_so_and_a_phone_otherwise()
    {
        var cpf = Run("Pix: 11144477735");
        Assert.Equal(RiskLevel.Level3, Assert.Single(cpf).RiskLevel);
        Assert.Equal("br.cpf", Assert.Single(cpf).DetectorId!.Value);
        var phone = Run("Pix: 11912345678");
        Assert.Equal("br.phone", Assert.Single(phone).DetectorId!.Value);
    }

    // ------------------------------------------------------------------------------------------------------------------ address

    [Theory]
    [InlineData("Rua das Flores, 123", "Rua das Flores, 123")]
    [InlineData("Avenida Paulista, 1000, apto 12, Bela Vista, São Paulo - SP, CEP 01310-100",
        "Avenida Paulista, 1000, apto 12, Bela Vista, São Paulo - SP, CEP 01310-100")]
    [InlineData("Av. Brasil nº 500 - Centro, Rio de Janeiro/RJ 20040-002", "Av. Brasil nº 500 - Centro, Rio de Janeiro/RJ 20040-002")]
    [InlineData("Endereço: Travessa do Sol, s/n", "Travessa do Sol, s/n")]
    [InlineData("Rua 25 de Março, 100.", "Rua 25 de Março, 100")]
    [InlineData("Rua das Flores, 123, Telefone: (11) 91234-5678", "Rua das Flores, 123")]
    [InlineData("Rua das Flores, 123 CPF 111.444.777-35", "Rua das Flores, 123")]
    public void Address_on_one_line(string text, string value) => One(text, "br.address", value);

    [Theory]
    [InlineData("a rua estava cheia")]
    [InlineData("Rua das Flores")]
    [InlineData("Rua das Flores, 12/03/2026")]
    [InlineData("Rodovia 14:30")]
    public void Address_needs_a_street_type_a_name_and_a_number(string text) => None(text, "br.address");

    [Fact]
    public void A_cep_alone_is_only_a_question_and_only_next_to_the_word_cep()
    {
        var one = Assert.Single(Run("CEP: 01310-100"));
        Assert.Equal("br.address", one.DetectorId!.Value);
        Assert.Equal(RiskLevel.Level1, one.RiskLevel);
        Assert.Equal(DetectionConfidence.Medium, one.Confidence);
        None("01310-100", "br.address");
        None("CEP: 00000-000", "br.address");
    }

    // ------------------------------------------------------------------------------------------------------------------ name

    [Theory]
    [InlineData("Nome completo: Maria da Silva Santos", "Maria da Silva Santos", RiskLevel.Level2)]
    [InlineData("Nome do titular: JOÃO PEREIRA CPF: 111.444.777-35", "JOÃO PEREIRA", RiskLevel.Level2)]
    [InlineData("Sobrenome: Oliveira", "Oliveira", RiskLevel.Level2)]
    [InlineData("Cliente: Ana Souza", "Ana Souza", RiskLevel.Level2)]
    [InlineData("Nome: Carlos Lima", "Carlos Lima", RiskLevel.Level1)]
    [InlineData("Sra. Beatriz dos Anjos chegou", "Beatriz dos Anjos", RiskLevel.Level1)]
    public void Names_next_to_a_label_or_honorific(string text, string value, RiskLevel level)
    {
        One(text, "br.name", value);
        Assert.Equal(level, Run(text).Single(c => c.DetectorId!.Value == "br.name").RiskLevel);
    }

    [Theory]
    [InlineData("Cliente: Ativo")]                      // a role word needs two words
    [InlineData("o nome completo")]
    [InlineData("Nome: CPF")]
    [InlineData("Maria da Silva")]
    public void Names_are_not_read_otherwise(string text) => None(text, "br.name");

    // ------------------------------------------------------------------------------------------------------------------ boundaries (the UK failure families)

    [Fact]
    public void Values_written_with_a_slash_or_a_comma_between_them_are_each_read()
    {
        Assert.Equal([Cpf, "529.982.247-25"], Found("CPF 111.444.777-35/529.982.247-25", "br.cpf"));
        Assert.Equal([Cpf, "529.982.247-25"], Found("111.444.777-35,529.982.247-25", "br.cpf"));
        Assert.Equal(["(11) 91234-5678", "(11) 91234-5679"], Found("(11) 91234-5678/(11) 91234-5679", "br.phone"));
        One("Tel: (11) 3456-7890/3456-7891", "br.phone", "(11) 3456-7890");     // the second, without its area code, is a documented limit
    }

    [Theory]
    [InlineData("Rua das Flores, 100 - Entrega Segunda", "Rua das Flores, 100")]
    [InlineData("Rua das Flores, 100, Maria Souza confirmou", "Rua das Flores, 100")]
    [InlineData("Rua das Flores, 100, Bela Vista", "Rua das Flores, 100")]                 // no state or CEP: the district is not told apart from other text
    [InlineData("Rua das Flores, 100, Bela Vista, São Paulo - SP amanhã", "Rua das Flores, 100, Bela Vista, São Paulo - SP")]
    [InlineData("Rua das Flores, 100 - CEP 01.310-100", "Rua das Flores, 100 - CEP 01.310-100")]
    [InlineData("Praça da Sé 100", "Praça da Sé 100")]
    public void Address_takes_the_district_and_city_only_up_to_a_state_or_a_cep(string text, string value) => One(text, "br.address", value);

    [Theory]
    [InlineData("Na Rua Principal 2 carros pararam")]
    [InlineData("Avenida Central 3 pessoas")]
    [InlineData("Rua Augusta 14h30")]
    [InlineData("Rua Augusta 12/03")]
    public void A_count_or_a_time_after_a_street_name_is_not_a_house_number(string text) => None(text, "br.address");

    [Theory]
    [InlineData("Nome completo: João Silva Profissão: Médico", "João Silva")]
    [InlineData("Nome: Ana Souza Nacionalidade=Brasileira", "Ana Souza")]
    public void A_name_stops_before_the_next_fields_label(string text, string value) => One(text, "br.name", value);

    [Theory]
    [InlineData("Contato 2024-2025")]
    [InlineData("Tel 1999 2025")]
    public void A_range_of_years_after_a_phone_label_is_not_a_number(string text) => None(text, "br.phone");

    [Fact]
    public void A_dotted_cep_next_to_its_label() => One("CEP: 01.310-100", "br.address", "01.310-100");

    // Forms found by feeding ordinary Portuguese sentences through the whole pipeline.
    [Theory]
    [InlineData("Telefones: 91234-5678", "br.phone", "91234-5678")]
    [InlineData("Contatos 34567890", "br.phone", "34567890")]
    [InlineData("RG 123456789 emitido pela SSP", "br.rg", "123456789")]
    [InlineData("Av. Paulista, 1578 - 2º andar, Bela Vista, São Paulo - SP, CEP: 01310-200", "br.address",
        "Av. Paulista, 1578 - 2º andar, Bela Vista, São Paulo - SP, CEP: 01310-200")]
    public void Ordinary_written_forms(string text, string detectorId, string value) => One(text, detectorId, value);

    [Theory]
    [InlineData("Ag 1234 CC 12345-6")]
    [InlineData("Ag. 1234 / C/C: 12345-6")]
    [InlineData("AG 1234, conta 12345-6")]
    public void A_branch_and_account_written_short_are_both_read(string text) => Assert.Equal(["1234", "12345-6"], Found(text, "br.bank_account"));

    // ------------------------------------------------------------------------------------------------------------------ mixed records, encodings, hostile input

    [Fact]
    public void A_record_with_every_type_yields_non_overlapping_exact_values()
    {
        string cns = Cns("80000000000");
        string text =
            "Nome completo: Maria da Silva\nCPF: 111.444.777-35\nRG: 12.345.678-9\nCNH: 12345678900\nPIS: 120.56412.54-5\nCartão SUS: " + cns +
            "\nPassaporte CS265436\nCNPJ: 12.ABC.345/01DE-35\nCelular: (11) 91234-5678\nRua das Flores, 123, CEP 01310-100\nAgência 0001\nConta corrente: 12345-6\nChave Pix: " + Evp;

        var all = Run(text).OrderBy(c => c.Span.Start).ToList();
        Assert.Equal(
            ["br.name", "br.cpf", "br.rg", "br.cnh", "br.pis", "br.cns", "br.passport", "br.cnpj", "br.phone", "br.address", "br.bank_account", "br.bank_account", "br.pix"],
            all.Select(c => c.DetectorId!.Value).ToList());
        for (int i = 1; i < all.Count; i++) Assert.True(all[i - 1].Span.End <= all[i].Span.Start);
    }

    [Fact]
    public void Decomposed_accents_no_break_spaces_and_surrogates()
    {
        One("Carta\u0303o SUS: " + Cns("10000000001"), "br.cns", Cns("10000000001"));
        One("CPF\u00A0111\u00A0444\u00A0777\u00A035", "br.cpf", "111\u00A0444\u00A0777\u00A035");
        One("😀CPF: 111.444.777-35😀", "br.cpf", Cpf);
        var hits = Run("Nome: Ana\uD800 CPF: 111.444.777-35");
        Assert.Contains(hits, c => c.DetectorId!.Value == "br.cpf");
    }

    public static TheoryData<string> Hostile() =>
    [
        string.Concat(Enumerable.Repeat("000201", 30_000)),
        string.Concat(Enumerable.Repeat("000201br.gov.bcb.pix ", 8_000)),
        "CPF" + new string(' ', 120_000) + "1",
        new string('1', 150_000),
        string.Concat(Enumerable.Repeat("11 91234-567 ", 10_000)),
        string.Concat(Enumerable.Repeat("Rua A a A ", 12_000)),
        "Rua " + string.Concat(Enumerable.Repeat("Aa ", 40_000)),
        string.Concat(Enumerable.Repeat("Nome: A da ", 10_000)),
        string.Concat(Enumerable.Repeat("CPF: 111.444.777-35 ", 6_000)),
        string.Concat(Enumerable.Repeat("12.345.678/", 12_000)),
        string.Concat(Enumerable.Repeat("conta conta: ", 10_000)),
        string.Concat(Enumerable.Repeat("11144477735 ", 10_000)),
        string.Concat(Enumerable.Repeat("?a=11144477735", 8_000)),
        string.Concat(Enumerable.Repeat("Sr. ", 80_000)),
        string.Concat(Enumerable.Repeat("11144477735 ", 40_000)),
        "CPF 11144477735 " + string.Concat(Enumerable.Repeat("1 ", 100_000)),
        string.Concat(Enumerable.Repeat("ag 123 ", 20_000)),
        string.Concat(Enumerable.Repeat("Rua A, 1 - 2 andar, ", 5_000)),
    ];

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Long_hostile_input_is_scanned_in_bounded_time(string text)
    {
        var watch = Stopwatch.StartNew();
        Run(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }
}
