using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Charges;

/// <summary>Aceite com pagamento (T15.03, RF25): reserva a proposta, calcula a divisão e cria a cobrança no provedor.</summary>
public sealed class ManageCharges(ICurrentPaymentsAccount current, IChargeStore charges, IRecipientStore recipients, IEngagementsDirectory engagements,
    IPaymentProviders providers, ObserveCharge observe, PaymentsSettings settings, TimeProvider clock)
{
    public async Task<Creation<ChargeView>> CreateAsync(ChargeInput input, Guid key, CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current);
        var method = Validate(input, key);
        var fingerprint = Fingerprint(input, method);
        var previous = await charges.FindByRequestAsync(account.Id, key, cancellationToken);
        if (previous is not null) return Repeat(previous, fingerprint);
        await EnsureNoActiveChargeAsync(input.ProposalId, account.Id, cancellationToken);

        var chargeId = Guid.CreateVersion7();
        var hold = await HoldAsync(input, chargeId, account.Id, cancellationToken);
        Charge charge;
        Recipient recipient;
        try
        {
            if (hold.ClientId != account.Id || hold.EngagementId != input.EngagementId || hold.ProposalId != input.ProposalId || hold.Currency != "BRL"
                || hold.ArtistAccountId == Guid.Empty || hold.ArtistAccountId == account.Id)
                throw PaymentsFailure.DependencyUnavailable();
            long total;
            try { total = Money.ToCents(hold.Amount, "amount"); }
            catch (InvalidPaymentData) { throw PaymentsFailure.DependencyUnavailable(); }
            if (total < settings.MinimumCents || total > settings.MaximumCents) throw PaymentsFailure.Conflict("payments.amount_out_of_range");
            recipient = await recipients.FindByArtistAsync(hold.ArtistAccountId, cancellationToken) ?? throw PaymentsFailure.Conflict("payments.recipient_inactive");
            if (!recipient.CanReceive || recipient.Provider != providers.Current.Name) throw PaymentsFailure.Conflict("payments.recipient_inactive");
            charge = Charge.Open(chargeId, hold.EngagementId, hold.ProposalId, account.Id, hold.ArtistAccountId, recipient.Id, method,
                Split.Calculate(total, settings.FeeBasisPoints), providers.Current.Name, key, fingerprint, clock.GetUtcNow());
            var added = await charges.AddAsync(charge, cancellationToken);
            if (!added.Created)
            {
                await ReleaseQuietlyAsync(input.EngagementId, input.ProposalId, chargeId);
                return Repeat(added.Value, fingerprint);
            }
        }
        catch
        {
            await ReleaseQuietlyAsync(input.EngagementId, input.ProposalId, chargeId);
            throw;
        }

        var provider = providers.Current;
        ChargeObservation observation;
        try
        {
            observation = await provider.Charges.CreateAsync(new ChargeRequest(charge.Code, method, charge.Split, input.CardToken, recipient.ExternalId, account.Id,
                current.Payer ?? new Payer("Cliente InkLink", null), charge.ExpiresAt, "InkLink - atendimento " + charge.EngagementId.ToString("N")[..8]), cancellationToken);
        }
        catch (ProviderUnavailableException)
        {
            await FailAsync(charge, FailureReason.ProviderError, cancellationToken);
            throw PaymentsFailure.ProviderUnavailable();
        }
        catch (ProviderRejectedException rejected)
        {
            return new(await FailAsync(charge, rejected.Reason, cancellationToken), true);
        }
        catch (ProviderOutcomeUnknownException)
        {
            // A cobrança fica em processing e a proposta continua reservada; a reconciliação consulta o código próprio.
            return new(ChargeText.View(charge, asClient: true), true);
        }
        var outcome = await observe.ApplyAsync(charge.Id, observation, CancellationToken.None);
        if (outcome.Charge.IsFailure) await ReleaseQuietlyAsync(charge.EngagementId, charge.ProposalId, charge.Id);
        return new(ChargeText.View(outcome.Charge, asClient: true), true);
    }

    public async Task<ChargeView> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current);
        var charge = await charges.FindAsync(id, cancellationToken);
        if (charge is null || (charge.ClientId != account.Id && charge.ArtistAccountId != account.Id)) throw PaymentsFailure.NotFound();
        return ChargeText.View(charge, charge.ClientId == account.Id);
    }

    public async Task<Page<ChargeView>> ListAsync(Guid engagementId, int limit, string? cursor, CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current);
        if (engagementId == Guid.Empty) throw PaymentsFailure.Invalid("engagementId", "A nonempty UUID is required.");
        if (limit is < 1 or > 100) throw PaymentsFailure.Invalid("limit", "Use 1 to 100.");
        var prefix = $"v1|charges|{account.Id}|{engagementId}|";
        Guid? before = null;
        if (cursor is not null)
        {
            try
            {
                if (cursor.Length > 500) throw new FormatException();
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
                if (!decoded.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParse(decoded[prefix.Length..], out var position) || position == Guid.Empty)
                    throw new FormatException();
                before = position;
            }
            catch (FormatException) { throw PaymentsFailure.Invalid("cursor", "Cursor does not match this query."); }
        }
        var page = await charges.ListAsync(engagementId, account.Id, limit, before, cancellationToken);
        return new(page.Items.Select(charge => ChargeText.View(charge, charge.ClientId == account.Id)).ToArray(),
            page.HasMore ? Convert.ToBase64String(Encoding.UTF8.GetBytes(prefix + page.Items[^1].Id)) : null, page.HasMore, page.Total);
    }

    /// <summary>O cliente cancela uma cobrança pendente para trocar o meio de pagamento.</summary>
    public async Task<ChargeView> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = AccountAccess.Require(current);
        var charge = await charges.FindAsync(id, cancellationToken);
        if (charge is null || charge.ClientId != account.Id) throw PaymentsFailure.NotFound();
        if (charge.Status != ChargeStatus.Pending || charge.ExternalId is null) throw PaymentsFailure.Conflict("payments.charge_not_cancelable");
        ChargeObservation observation;
        try { observation = await providers.Get(charge.Provider).Charges.CancelAsync(charge.ExternalId, cancellationToken); }
        catch (ProviderRejectedException) { throw PaymentsFailure.Conflict("payments.charge_not_cancelable"); }
        catch (Exception exception) when (exception is ProviderUnavailableException or ProviderOutcomeUnknownException) { throw PaymentsFailure.ProviderUnavailable(); }
        var outcome = await observe.ApplyAsync(charge.Id, observation, CancellationToken.None);
        if (outcome.Charge.IsFailure) await ReleaseQuietlyAsync(charge.EngagementId, charge.ProposalId, charge.Id);
        if (outcome.Charge.Status != ChargeStatus.Canceled) throw PaymentsFailure.Conflict("payments.charge_not_cancelable");
        return ChargeText.View(outcome.Charge, asClient: true);
    }

    public PaymentsConfigurationView Configuration()
    {
        AccountAccess.Require(current);
        var tokenization = providers.Current.Tokenization;
        return new(Money.FromCents(settings.MinimumCents), Money.FromCents(settings.MaximumCents), "BRL", settings.FeeBasisPoints,
            new CardTokenizationView(tokenization.Kind, tokenization.PublicKey));
    }

    private async Task<ChargeView> FailAsync(Charge charge, FailureReason reason, CancellationToken cancellationToken)
    {
        var outcome = await observe.ApplyAsync(charge.Id, new ChargeObservation(ChargeStatus.Failed, reason), CancellationToken.None);
        await ReleaseQuietlyAsync(charge.EngagementId, charge.ProposalId, charge.Id);
        return ChargeText.View(outcome.Charge, asClient: true);
    }

    private async Task<PaymentHold> HoldAsync(ChargeInput input, Guid chargeId, Guid clientId, CancellationToken cancellationToken)
    {
        try { return await engagements.HoldAsync(input.EngagementId, input.ProposalId, chargeId, clientId, cancellationToken); }
        catch (PaymentsFailure failure) when (failure.Code == "payments.charge_in_progress")
        {
            // Outra cobrança reservou a proposta: informa a ativa, quando ela já está gravada.
            await EnsureNoActiveChargeAsync(input.ProposalId, clientId, cancellationToken);
            throw;
        }
    }

    private async Task EnsureNoActiveChargeAsync(Guid proposalId, Guid clientId, CancellationToken cancellationToken)
    {
        var active = await charges.FindActiveForProposalAsync(proposalId, cancellationToken);
        if (active is null) return;
        if (active.ClientId != clientId) throw PaymentsFailure.NotFound();
        throw PaymentsFailure.Conflict("payments.charge_in_progress", new() { ["activeChargeId"] = active.Id });
    }

    // A liberação síncrona é uma otimização: payments.charge-failed.v1 garante a liberação se esta chamada falhar.
    private async Task ReleaseQuietlyAsync(Guid engagementId, Guid proposalId, Guid chargeId)
    {
        try { await engagements.ReleaseAsync(engagementId, proposalId, chargeId, CancellationToken.None); }
        catch (Exception) { /* Best effort: o evento de falha conclui a liberação. */ }
    }

    private static Creation<ChargeView> Repeat(Charge previous, string fingerprint)
    {
        if (previous.RequestFingerprint != fingerprint) throw PaymentsFailure.Conflict("payments.idempotency_conflict");
        return new(ChargeText.View(previous, asClient: true), false);
    }

    private static PaymentMethod Validate(ChargeInput input, Guid key)
    {
        var errors = new Dictionary<string, string[]>();
        if (key == Guid.Empty) errors["idempotencyKey"] = ["Idempotency-Key must be a nonempty UUID."];
        if (input.EngagementId == Guid.Empty) errors["engagementId"] = ["A nonempty UUID is required."];
        if (input.ProposalId == Guid.Empty) errors["proposalId"] = ["A nonempty UUID is required."];
        var method = input.Method switch { "pix" => PaymentMethod.Pix, "card" => PaymentMethod.Card, _ => (PaymentMethod?)null };
        if (method is null) errors["method"] = ["Use pix or card."];
        if (method == PaymentMethod.Card && (string.IsNullOrEmpty(input.CardToken) || input.CardToken.Length > 200
            || !input.CardToken.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
            errors["cardToken"] = ["A card token from the provider component is required for card payments."];
        if (method == PaymentMethod.Pix && input.CardToken is not null) errors["cardToken"] = ["Must be null for pix."];
        if (errors.Count > 0) throw PaymentsFailure.Invalid(errors);
        return method!.Value;
    }

    // O token de cartão é de uso único: a repetição com a mesma chave e o mesmo token devolve a cobrança original.
    private static string Fingerprint(ChargeInput input, PaymentMethod method) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { input.EngagementId, input.ProposalId, Method = method.ToString(), input.CardToken }))));
}
