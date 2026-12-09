namespace InkLink.Payments.Domain;

public sealed class InvalidPaymentData(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

/// <summary>Valores em centavos inteiros; a API expõe reais com duas casas (decisão 0022).</summary>
public static class Money
{
    public const long MaximumCents = 999_999_999;

    public static long ToCents(decimal amount, string field)
    {
        if (amount <= 0 || amount > MaximumCents / 100m || decimal.Round(amount, 2) != amount)
            throw new InvalidPaymentData(field, "Must be positive, at most 9999999.99, with up to two decimal places.");
        return (long)(amount * 100m);
    }

    public static decimal FromCents(long cents) => cents / 100m;

    // PostgreSQL guarda microssegundos; respostas repetidas devolvem o mesmo instante gravado.
    public static DateTimeOffset Instant(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
    }
}

/// <summary>
/// Divisão de uma cobrança: taxa = total × pontos-base, arredondada ao centavo (metade para cima);
/// parte do artista = total − taxa, para que a soma feche sempre com o total.
/// </summary>
public sealed record Split(long TotalCents, long PlatformFeeCents, long ArtistShareCents, int FeeBasisPoints)
{
    public const int FullBasisPoints = 10_000;

    public static Split Calculate(long totalCents, int feeBasisPoints)
    {
        if (totalCents <= 0 || totalCents > Money.MaximumCents) throw new InvalidPaymentData("amount", "Total must be positive and within the proposal limit.");
        if (feeBasisPoints is < 0 or > FullBasisPoints) throw new InvalidPaymentData("feeBasisPoints", "Fee must be between 0 and 10000 basis points.");
        var fee = (totalCents * feeBasisPoints + FullBasisPoints / 2) / FullBasisPoints;
        return new(totalCents, fee, totalCents - fee, feeBasisPoints);
    }
}
