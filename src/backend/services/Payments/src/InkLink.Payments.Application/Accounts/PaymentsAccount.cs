namespace InkLink.Payments.Application.Accounts;

/// <summary>Usuário interno resolvido por chamada delegada a Identity; funções nunca vêm do corpo da requisição.</summary>
public sealed record PaymentsAccount(Guid Id, bool IsArtist);

/// <summary>Nome e e-mail do pagador, lidos do access token e repassados ao provedor sem persistência.</summary>
public sealed record Payer(string Name, string? Email);

public interface ICurrentPaymentsAccount
{
    PaymentsAccount? Account { get; }
    Payer? Payer { get; }
}

public interface IIdentityDirectory { Task<PaymentsAccount> ResolveAsync(string credential, CancellationToken cancellationToken); }

public sealed class ResolvePaymentsAccount(IIdentityDirectory directory)
{
    public Task<PaymentsAccount> ExecuteAsync(string credential, CancellationToken cancellationToken) => directory.ResolveAsync(credential, cancellationToken);
}

internal static class AccountAccess
{
    public static PaymentsAccount Require(ICurrentPaymentsAccount current, bool artist = false)
    {
        var account = current.Account ?? throw new PaymentsFailure(PaymentsError.Unauthenticated, "authentication.required");
        if (artist && !account.IsArtist) throw new PaymentsFailure(PaymentsError.Forbidden, "payments.artist_required");
        return account;
    }
}
