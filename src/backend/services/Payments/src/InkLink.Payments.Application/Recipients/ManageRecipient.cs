using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Recipients;

/// <summary>Conta de recebimento do artista (T15.02, RF26).</summary>
public sealed class ManageRecipient(ICurrentPaymentsAccount current, IRecipientStore store, IPaymentProviders providers, TimeProvider clock)
{
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);

    public async Task<RecipientView> ReadMineAsync(CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current, artist: true);
        var recipient = await store.FindByArtistAsync(account.Id, cancellationToken);
        if (recipient is null) return NotStarted;
        if (recipient.AwaitsVerification && recipient.CheckedAt + RefreshAfter < clock.GetUtcNow())
            recipient = await RefreshAsync(recipient, cancellationToken) ?? recipient;
        return View(recipient);
    }

    public async Task<Creation<RecipientView>> RegisterAsync(RecipientInput input, Guid key, CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current, artist: true);
        if (key == Guid.Empty) throw PaymentsFailure.Invalid("idempotencyKey", "Idempotency-Key must be a nonempty UUID.");
        var now = clock.GetUtcNow();
        var profile = RecipientRules.Normalize(input, DateOnly.FromDateTime(now.UtcDateTime));
        var fingerprint = Fingerprint(account.Id, profile);
        var existing = await store.FindByArtistAsync(account.Id, cancellationToken);
        if (existing is not null) return Repeat(existing, key, fingerprint);

        var provider = providers.Current;
        ProviderRecipient created;
        try
        {
            created = await provider.Recipients.CreateAsync(new RecipientRegistration(account.Id, "inklink_artist_" + account.Id.ToString("N"), profile), cancellationToken);
        }
        catch (ProviderRejectedException) { throw PaymentsFailure.Invalid("provider", "The payment provider rejected the registration data."); }
        catch (Exception exception) when (exception is ProviderUnavailableException or ProviderOutcomeUnknownException) { throw PaymentsFailure.ProviderUnavailable(); }

        var recipient = Recipient.Create(account.Id, provider.Name, created.ExternalId, created.Status, profile.DocumentType, profile.BankAccount.Bank,
            profile.BankAccount.Account, key, fingerprint, now);
        var added = await store.AddAsync(recipient, cancellationToken);
        if (!added.Created) return Repeat(added.Value, key, fingerprint);
        return new(View(added.Value) with { VerificationUrl = created.VerificationUrl, VerificationExpiresAt = created.VerificationExpiresAt }, true);
    }

    public async Task<VerificationLinkView> CreateVerificationLinkAsync(CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current, artist: true);
        var recipient = await store.FindByArtistAsync(account.Id, cancellationToken);
        if (recipient is null || !recipient.AwaitsVerification) throw PaymentsFailure.Conflict("payments.recipient_verification_unavailable");
        try
        {
            var link = await providers.Get(recipient.Provider).Recipients.CreateVerificationLinkAsync(recipient.ExternalId, cancellationToken);
            return new(link.Url, link.ExpiresAt);
        }
        catch (ProviderRejectedException) { throw PaymentsFailure.Conflict("payments.recipient_verification_unavailable"); }
        catch (Exception exception) when (exception is ProviderUnavailableException or ProviderOutcomeUnknownException) { throw PaymentsFailure.ProviderUnavailable(); }
    }

    /// <summary>Contrato técnico consumido por Engagements ao apresentar proposta.</summary>
    public async Task<RecipientStatusView> ReadStatusAsync(Guid artistAccountId, CancellationToken cancellationToken)
    {
        if (artistAccountId == Guid.Empty) throw PaymentsFailure.Invalid("artistAccountId", "A nonempty UUID is required.");
        var recipient = await store.FindByArtistAsync(artistAccountId, cancellationToken);
        var canReceive = recipient is not null && recipient.CanReceive && recipient.Provider == providers.Current.Name;
        return new(artistAccountId, recipient is null ? "notStarted" : RecipientRules.Status(recipient.Status), canReceive);
    }

    /// <summary>Reconsulta a situação no provedor de origem. Falhas mantêm a situação gravada.</summary>
    public async Task<Recipient?> RefreshAsync(Recipient recipient, CancellationToken cancellationToken)
    {
        try
        {
            var observed = await providers.Get(recipient.Provider).Recipients.GetAsync(recipient.ExternalId, cancellationToken);
            return await store.ObserveAsync(recipient.Id, observed.Status, clock.GetUtcNow(), cancellationToken);
        }
        catch (Exception exception) when (exception is ProviderUnavailableException or ProviderOutcomeUnknownException or ProviderRejectedException) { return null; }
    }

    private Creation<RecipientView> Repeat(Recipient existing, Guid key, string fingerprint)
    {
        if (existing.RequestKey != key) throw PaymentsFailure.Conflict("payments.recipient_already_exists");
        if (existing.RequestFingerprint != fingerprint) throw PaymentsFailure.Conflict("payments.idempotency_conflict");
        return new(View(existing), false);
    }

    private static readonly RecipientView NotStarted = new("notStarted", false, null, null, null, null, null);

    private RecipientView View(Recipient recipient) => new(RecipientRules.Status(recipient.Status), recipient.CanReceive && recipient.Provider == providers.Current.Name,
        recipient.DocumentType == DocumentType.Cpf ? "cpf" : "cnpj", new BankAccountView(recipient.BankCode, recipient.BankAccountLastFour), null, null, recipient.UpdatedAt);

    // O hash inclui conta e chave do artista: compara repetições sem guardar os dados cadastrais.
    private static string Fingerprint(Guid account, RecipientProfile profile) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.ToString("N") + "|" + JsonSerializer.Serialize(profile))));
}
