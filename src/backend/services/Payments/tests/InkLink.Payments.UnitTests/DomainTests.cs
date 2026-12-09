using InkLink.Payments.Application;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;

namespace InkLink.Payments.UnitTests;

public sealed class SplitTests
{
    [Theory]
    [InlineData(80000, 1000, 8000, 72000)]
    [InlineData(123455, 1000, 12346, 111109)]
    [InlineData(10000, 1000, 1000, 9000)]
    [InlineData(5, 1000, 1, 4)]
    [InlineData(4, 1000, 0, 4)]
    [InlineData(999999999, 1000, 100000000, 899999999)]
    [InlineData(80000, 0, 0, 80000)]
    [InlineData(80000, 10000, 80000, 0)]
    public void Fee_rounds_half_up_and_artist_share_closes_the_total(long total, int basisPoints, long fee, long share)
    {
        var split = Split.Calculate(total, basisPoints);
        Assert.Equal(new Split(total, fee, share, basisPoints), split);
        Assert.Equal(total, split.PlatformFeeCents + split.ArtistShareCents);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(-1, 1000)]
    [InlineData(1_000_000_000, 1000)]
    [InlineData(100, -1)]
    [InlineData(100, 10001)]
    public void Invalid_split_inputs_are_rejected(long total, int basisPoints) =>
        Assert.Throws<InvalidPaymentData>(() => Split.Calculate(total, basisPoints));

    [Theory]
    [InlineData("800", 80000)]
    [InlineData("1234.55", 123455)]
    [InlineData("9999999.99", 999999999)]
    [InlineData("0.01", 1)]
    public void Reais_convert_to_integer_cents(string amount, long cents) => Assert.Equal(cents, Money.ToCents(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), "amount"));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10000000")]
    [InlineData("1.001")]
    public void Invalid_amounts_are_rejected(string amount) =>
        Assert.Throws<InvalidPaymentData>(() => Money.ToCents(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), "amount"));
}

public sealed class ChargeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    private static Charge Open(PaymentMethod method = PaymentMethod.Pix) => Charge.Open(Guid.CreateVersion7(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), method, Split.Calculate(80000, 1000), "Simulated", Guid.NewGuid(), "fingerprint", Now);

    [Fact]
    public void Charge_starts_processing_with_own_code_and_validity()
    {
        var pix = Open();
        Assert.Equal(ChargeStatus.Processing, pix.Status);
        Assert.Equal("inklink_" + pix.Id.ToString("N"), pix.Code);
        Assert.Equal(Now.AddMinutes(30), pix.ExpiresAt);
        Assert.Equal(Now.AddMinutes(15), Open(PaymentMethod.Card).ExpiresAt);
        Assert.True(pix.IsActive);
    }

    [Fact]
    public void Same_participant_cannot_pay_own_proposal()
    {
        var account = Guid.NewGuid();
        Assert.Throws<InvalidPaymentData>(() => Charge.Open(Guid.CreateVersion7(), Guid.NewGuid(), Guid.NewGuid(), account, account, Guid.NewGuid(), PaymentMethod.Pix,
            Split.Calculate(80000, 1000), "Simulated", Guid.NewGuid(), "fingerprint", Now));
    }

    [Fact]
    public void Pix_moves_forward_records_details_once_and_never_goes_back()
    {
        var charge = Open();
        Assert.Equal(ChargeChange.Updated, charge.Observe(new ChargeObservation(ChargeStatus.Pending, ExternalId: "ch_1", PixCopyPaste: "000201", PixExpiresAt: Now.AddMinutes(30)), Now));
        Assert.Equal(ChargeChange.None, charge.Observe(new ChargeObservation(ChargeStatus.Pending, ExternalId: "ch_2", PixCopyPaste: "outro"), Now));
        Assert.Equal("ch_1", charge.ExternalId); Assert.Equal("000201", charge.PixCopyPaste);
        Assert.Equal(ChargeChange.Paid, charge.Observe(new ChargeObservation(ChargeStatus.Paid, PaidAt: Now.AddMinutes(3)), Now.AddMinutes(4)));
        Assert.Equal(Now.AddMinutes(3), charge.PaidAt);
        Assert.Equal(ChargeChange.Ignored, charge.Observe(new ChargeObservation(ChargeStatus.Pending), Now.AddMinutes(5)));
        Assert.Equal(ChargeChange.Ignored, charge.Observe(new ChargeObservation(ChargeStatus.Expired), Now.AddMinutes(40)));
        Assert.Equal(ChargeStatus.Paid, charge.Status);
        Assert.Equal("ignored_expired_after_paid", charge.Diagnostic);
        Assert.Equal(ChargeChange.None, charge.Observe(new ChargeObservation(ChargeStatus.Paid), Now.AddMinutes(6)));
    }

    [Theory]
    [InlineData(ChargeStatus.Refused, null, FailureReason.CardDeclined)]
    [InlineData(ChargeStatus.Refused, FailureReason.InsufficientFunds, FailureReason.InsufficientFunds)]
    [InlineData(ChargeStatus.Failed, null, FailureReason.ProviderError)]
    public void Failures_from_processing_are_terminal_with_neutral_reason(ChargeStatus status, FailureReason? reason, FailureReason expected)
    {
        var charge = Open(PaymentMethod.Card);
        Assert.Equal(ChargeChange.Failed, charge.Observe(new ChargeObservation(status, reason), Now));
        Assert.Equal(expected, charge.FailureReason);
        Assert.True(charge.IsFailure); Assert.False(charge.IsActive); Assert.NotNull(charge.FinishedAt);
        Assert.Equal(ChargeChange.Ignored, charge.Observe(new ChargeObservation(ChargeStatus.Pending), Now));
    }

    [Fact]
    public void Payment_after_failure_keeps_state_and_requires_one_refund()
    {
        var charge = Open();
        charge.Observe(new ChargeObservation(ChargeStatus.Pending, ExternalId: "ch_late"), Now);
        charge.Observe(new ChargeObservation(ChargeStatus.Expired), Now.AddMinutes(33));
        Assert.Equal(ChargeChange.LatePayment, charge.Observe(new ChargeObservation(ChargeStatus.Paid, PaidAt: Now.AddMinutes(34)), Now.AddMinutes(35)));
        Assert.Equal(ChargeStatus.Expired, charge.Status);
        Assert.Equal(LateRefund.Required, charge.LateRefund);
        Assert.Null(charge.PaidAt);
        Assert.Equal(ChargeChange.None, charge.Observe(new ChargeObservation(ChargeStatus.Paid), Now.AddMinutes(36)));
        charge.RefundCompleted(Now.AddMinutes(40));
        Assert.Equal(LateRefund.Completed, charge.LateRefund);
    }

    [Fact]
    public void Pending_charge_expires_only_after_validity_and_grace()
    {
        var charge = Open();
        charge.Observe(new ChargeObservation(ChargeStatus.Pending), Now);
        Assert.False(charge.ExpiredAt(Now.AddMinutes(31), TimeSpan.FromMinutes(2)));
        Assert.True(charge.ExpiredAt(Now.AddMinutes(33), TimeSpan.FromMinutes(2)));
    }
}

public sealed class RecipientRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    public static RecipientInput Person(string document = "529.982.247-25", string account = "123456") => new("cpf", document, "Bob Artista", null, "bob@example.com",
        "(11) 98765-4321", new DateOnly(1990, 5, 10), 5000m, null, "Tatuador",
        new AddressInput("Rua A", "100", null, "Centro", "São Paulo", "sp", "01001-000"), null,
        new BankAccountInput("Bob Artista", "341", "1234", null, account, "7", "checking"));

    [Fact]
    public void Valid_individual_is_normalized_without_punctuation()
    {
        var profile = RecipientRules.Normalize(Person(), Today);
        Assert.Equal("52998224725", profile.Document);
        Assert.Equal("11987654321", profile.Phone);
        Assert.Equal("01001000", profile.Address.ZipCode);
        Assert.Equal("SP", profile.Address.State);
        Assert.Equal(500000, profile.MonthlyIncomeCents);
        Assert.False(profile.BankAccount.Savings);
    }

    [Fact]
    public void Company_requires_revenue_and_legal_representative()
    {
        var company = Person() with { DocumentType = "cnpj", Document = "11.222.333/0001-81", Birthdate = null, MonthlyIncome = null, Occupation = null, AnnualRevenue = 120000m };
        var missing = Assert.Throws<PaymentsFailure>(() => RecipientRules.Normalize(company, Today));
        Assert.Contains("representative", missing.Errors.Keys);
        var valid = company with { Representative = new PersonInput("Rep Legal", "52998224725", "rep@example.com", "11987654321", new DateOnly(1985, 1, 1), 8000m, "Sócio") };
        var profile = RecipientRules.Normalize(valid, Today);
        Assert.Equal("11222333000181", profile.Document);
        Assert.Equal(12000000, profile.AnnualRevenueCents);
        Assert.Equal("52998224725", profile.Representative!.Document);
    }

    [Fact]
    public void Invalid_fields_are_reported_together()
    {
        var input = Person("123.456.789-00") with
        {
            Phone = "123",
            Birthdate = Today.AddYears(-17),
            Address = new AddressInput("Rua A", "100", null, "Centro", "São Paulo", "XX", "0100"),
            BankAccount = new BankAccountInput("Bob", "34", "12345", "123", "12345678901234", null, "poupança")
        };
        var failure = Assert.Throws<PaymentsFailure>(() => RecipientRules.Normalize(input, Today));
        Assert.Equal(PaymentsError.Invalid, failure.Error);
        foreach (var field in new[] { "document", "phone", "birthdate", "address.state", "address.zipCode", "bankAccount.bank", "bankAccount.branch", "bankAccount.branchDigit",
            "bankAccount.account", "bankAccount.accountDigit", "bankAccount.type" })
            Assert.Contains(field, failure.Errors.Keys);
    }

    [Theory]
    [InlineData("52998224725", true)]
    [InlineData("11111111111", false)]
    [InlineData("52998224724", false)]
    public void Cpf_check_digits(string cpf, bool valid) => Assert.Equal(valid, BrazilianRules.IsCpf(cpf));

    [Theory]
    [InlineData("11222333000181", true)]
    [InlineData("11222333000182", false)]
    [InlineData("00000000000000", false)]
    public void Cnpj_check_digits(string cnpj, bool valid) => Assert.Equal(valid, BrazilianRules.IsCnpj(cnpj));
}
