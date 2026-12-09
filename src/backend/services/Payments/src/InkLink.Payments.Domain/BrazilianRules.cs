namespace InkLink.Payments.Domain;

/// <summary>Regras de formato de dados cadastrais brasileiros exigidos pelo provedor de pagamento.</summary>
public static class BrazilianRules
{
    private static readonly HashSet<string> States = new(StringComparer.Ordinal)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR",
        "SC", "SP", "SE", "TO"
    };

    public static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    public static bool IsCpf(string digits)
    {
        if (digits.Length != 11 || !digits.All(char.IsAsciiDigit) || digits.Distinct().Count() == 1) return false;
        return Check(digits, 9, 10) == digits[9] - '0' && Check(digits, 10, 11) == digits[10] - '0';
    }

    public static bool IsCnpj(string digits)
    {
        if (digits.Length != 14 || !digits.All(char.IsAsciiDigit) || digits.Distinct().Count() == 1) return false;
        int[] first = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
        int[] second = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
        return Weighted(digits, first) == digits[12] - '0' && Weighted(digits, second) == digits[13] - '0';
    }

    public static bool IsState(string? value) => value is not null && States.Contains(value);
    public static bool IsPhone(string digits) => digits.Length is 10 or 11 && digits[0] != '0' && digits[1] != '0';
    public static bool IsZipCode(string digits) => digits.Length == 8;

    private static int Check(string digits, int length, int weight)
    {
        var sum = 0;
        for (var i = 0; i < length; i++) sum += (digits[i] - '0') * (weight - i);
        var rest = sum * 10 % 11;
        return rest == 10 ? 0 : rest;
    }

    private static int Weighted(string digits, int[] weights)
    {
        var sum = 0;
        for (var i = 0; i < weights.Length; i++) sum += (digits[i] - '0') * weights[i];
        var rest = sum % 11;
        return rest < 2 ? 0 : 11 - rest;
    }
}
