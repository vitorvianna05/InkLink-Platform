using InkLink.Payments.Application.Providers;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Recipients;

public sealed record AddressInput(string? Street, string? Number, string? Complement, string? Neighborhood, string? City, string? State, string? ZipCode);
public sealed record PersonInput(string? Name, string? Document, string? Email, string? Phone, DateOnly? Birthdate, decimal? MonthlyIncome, string? Occupation);
public sealed record BankAccountInput(string? HolderName, string? Bank, string? Branch, string? BranchDigit, string? Account, string? AccountDigit, string? Type);
public sealed record RecipientInput(string? DocumentType, string? Document, string? Name, string? TradingName, string? Email, string? Phone, DateOnly? Birthdate,
    decimal? MonthlyIncome, decimal? AnnualRevenue, string? Occupation, AddressInput? Address, PersonInput? Representative, BankAccountInput? BankAccount);

public sealed record BankAccountView(string Bank, string LastFourDigits);
public sealed record RecipientView(string Status, bool CanReceive, string? DocumentType, BankAccountView? BankAccount, Uri? VerificationUrl,
    DateTimeOffset? VerificationExpiresAt, DateTimeOffset? UpdatedAt);
public sealed record VerificationLinkView(Uri VerificationUrl, DateTimeOffset ExpiresAt);
public sealed record RecipientStatusView(Guid ArtistAccountId, string Status, bool CanReceive);

public interface IRecipientStore
{
    Task<Recipient?> FindByArtistAsync(Guid artistAccountId, CancellationToken cancellationToken);
    Task<Recipient?> FindByExternalAsync(string provider, string externalId, CancellationToken cancellationToken);
    /// <summary>Grava o recebedor; com outro já gravado para o artista, devolve o existente com Created = false.</summary>
    Task<Creation<Recipient>> AddAsync(Recipient recipient, CancellationToken cancellationToken);
    Task<Recipient?> ObserveAsync(Guid recipientId, RecipientStatus status, DateTimeOffset now, CancellationToken cancellationToken);
    Task<IReadOnlyList<Recipient>> AwaitingVerificationAsync(DateTimeOffset checkedBefore, int limit, CancellationToken cancellationToken);
}

/// <summary>Valida e normaliza o cadastro do recebedor (contratos da P15). Pontuação em documento, telefone e CEP é removida.</summary>
public static class RecipientRules
{
    public static RecipientProfile Normalize(RecipientInput input, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();
        void Fail(string field, string message) => errors[field] = [message];
        string? Text(string? value, string field, int maximum, bool required = true)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text)) { if (required) Fail(field, "Required."); return null; }
            if (text.Length > maximum) { Fail(field, $"Maximum {maximum} characters."); return null; }
            return text;
        }
        string? Email(string? value, string field)
        {
            var text = Text(value, field, 254);
            if (text is null) return null;
            var at = text.IndexOf('@');
            if (at <= 0 || at != text.LastIndexOf('@') || text.Any(char.IsWhiteSpace) || !text[(at + 1)..].Contains('.') || text.EndsWith('.'))
            { Fail(field, "Invalid e-mail."); return null; }
            return text;
        }
        string? Phone(string? value, string field)
        {
            var digits = BrazilianRules.Digits(value);
            if (!BrazilianRules.IsPhone(digits)) { Fail(field, "Use DDD and number, 10 or 11 digits."); return null; }
            return digits;
        }
        DateOnly? Adult(DateOnly? value, string field)
        {
            if (value is null) { Fail(field, "Required."); return null; }
            if (value.Value > today.AddYears(-18) || value.Value < today.AddYears(-120)) { Fail(field, "Must be of legal age."); return null; }
            return value;
        }
        long? Cents(decimal? value, string field)
        {
            if (value is null) { Fail(field, "Required."); return null; }
            try { return Money.ToCents(value.Value, field); }
            catch (InvalidPaymentData exception) { Fail(field, exception.Message); return null; }
        }
        string? Numeric(string? value, string field, int minimum, int maximum, bool required = true)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text)) { if (required) Fail(field, "Required."); return null; }
            if (text.Length < minimum || text.Length > maximum || !text.All(char.IsAsciiDigit)) { Fail(field, $"Use {minimum} to {maximum} digits."); return null; }
            return text;
        }
        string? CheckDigit(string? value, string field, bool required)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text)) { if (required) Fail(field, "Required."); return null; }
            if (text.Length > 2 || !text.All(c => char.IsAsciiDigit(c) || c is 'x' or 'X')) { Fail(field, "Use up to 2 characters."); return null; }
            return text.ToUpperInvariant();
        }
        Person? PersonData(PersonInput? person, string prefix, string? sharedEmail = null)
        {
            if (person is null) { Fail(prefix, "Required."); return null; }
            var name = Text(person.Name, prefix + ".name", 120);
            var document = BrazilianRules.Digits(person.Document);
            if (!BrazilianRules.IsCpf(document)) Fail(prefix + ".document", "Invalid CPF.");
            var email = Email(person.Email ?? sharedEmail, prefix + ".email");
            var phone = Phone(person.Phone, prefix + ".phone");
            var birthdate = Adult(person.Birthdate, prefix + ".birthdate");
            var income = Cents(person.MonthlyIncome, prefix + ".monthlyIncome");
            var occupation = Text(person.Occupation, prefix + ".occupation", 60);
            return name is null || email is null || phone is null || birthdate is null || income is null || occupation is null || !BrazilianRules.IsCpf(document)
                ? null : new Person(name, document, email, phone, birthdate.Value, income.Value, occupation);
        }

        var type = input.DocumentType switch { "cpf" => DocumentType.Cpf, "cnpj" => DocumentType.Cnpj, _ => (DocumentType?)null };
        if (type is null) Fail("documentType", "Use cpf or cnpj.");
        var documentDigits = BrazilianRules.Digits(input.Document);
        if (type == DocumentType.Cpf && !BrazilianRules.IsCpf(documentDigits)) Fail("document", "Invalid CPF.");
        if (type == DocumentType.Cnpj && !BrazilianRules.IsCnpj(documentDigits)) Fail("document", "Invalid CNPJ.");
        var name = Text(input.Name, "name", 120);
        var email = Email(input.Email, "email");
        var phone = Phone(input.Phone, "phone");
        DateOnly? birthdate = null; long? income = null; long? revenue = null; string? occupation = null; Person? representative = null; string? trading = null;
        if (type == DocumentType.Cpf)
        {
            birthdate = Adult(input.Birthdate, "birthdate");
            income = Cents(input.MonthlyIncome, "monthlyIncome");
            occupation = Text(input.Occupation, "occupation", 60);
            if (input.Representative is not null) Fail("representative", "Only for cnpj.");
            if (input.AnnualRevenue is not null) Fail("annualRevenue", "Only for cnpj.");
            if (input.TradingName is not null) Fail("tradingName", "Only for cnpj.");
        }
        else if (type == DocumentType.Cnpj)
        {
            revenue = Cents(input.AnnualRevenue, "annualRevenue");
            trading = Text(input.TradingName, "tradingName", 120, required: false);
            representative = PersonData(input.Representative, "representative");
            if (input.Birthdate is not null) Fail("birthdate", "Only for cpf; use representative.birthdate.");
            if (input.MonthlyIncome is not null) Fail("monthlyIncome", "Only for cpf; use representative.monthlyIncome.");
            if (input.Occupation is not null) Fail("occupation", "Only for cpf; use representative.occupation.");
        }

        Address? address = null;
        if (input.Address is null) Fail("address", "Required.");
        else
        {
            var a = input.Address;
            var street = Text(a.Street, "address.street", 120);
            var number = Text(a.Number, "address.number", 10);
            var complement = Text(a.Complement, "address.complement", 60, required: false);
            var neighborhood = Text(a.Neighborhood, "address.neighborhood", 60);
            var city = Text(a.City, "address.city", 60);
            var state = a.State?.Trim().ToUpperInvariant();
            if (!BrazilianRules.IsState(state)) Fail("address.state", "Use a valid UF.");
            var zip = BrazilianRules.Digits(a.ZipCode);
            if (!BrazilianRules.IsZipCode(zip)) Fail("address.zipCode", "Use 8 digits.");
            if (street is not null && number is not null && neighborhood is not null && city is not null && BrazilianRules.IsState(state) && BrazilianRules.IsZipCode(zip))
                address = new Address(street, number, complement, neighborhood, city, state!, zip);
        }

        BankAccount? bank = null;
        if (input.BankAccount is null) Fail("bankAccount", "Required.");
        else
        {
            var b = input.BankAccount;
            var holder = Text(b.HolderName, "bankAccount.holderName", 30);
            var code = Numeric(b.Bank, "bankAccount.bank", 3, 3);
            var branch = Numeric(b.Branch, "bankAccount.branch", 1, 4);
            var branchDigit = CheckDigit(b.BranchDigit, "bankAccount.branchDigit", required: false);
            var account = Numeric(b.Account, "bankAccount.account", 1, 13);
            var accountDigit = CheckDigit(b.AccountDigit, "bankAccount.accountDigit", required: true);
            var savings = b.Type switch { "checking" => false, "savings" => true, _ => (bool?)null };
            if (savings is null) Fail("bankAccount.type", "Use checking or savings.");
            if (holder is not null && code is not null && branch is not null && account is not null && accountDigit is not null && savings is not null)
                bank = new BankAccount(holder, code, branch, branchDigit, account, accountDigit, savings.Value);
        }

        if (errors.Count > 0) throw PaymentsFailure.Invalid(errors);
        return new RecipientProfile(type!.Value, documentDigits, name!, trading, email!, phone!, birthdate, income, revenue, occupation, address!, representative, bank!);
    }

    public static string Status(RecipientStatus status) => status switch
    {
        RecipientStatus.Pending => "pending",
        RecipientStatus.InReview => "inReview",
        RecipientStatus.Active => "active",
        RecipientStatus.Refused => "refused",
        _ => "suspended"
    };
}
