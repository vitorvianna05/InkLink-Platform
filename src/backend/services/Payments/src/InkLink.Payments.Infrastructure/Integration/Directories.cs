using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkLink.Payments.Application;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Charges;

namespace InkLink.Payments.Infrastructure.Integration;

public sealed class IdentityDirectory(HttpClient http) : IIdentityDirectory
{
    public async Task<PaymentsAccount> ResolveAsync(string credential, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/profiles/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new PaymentsFailure(PaymentsError.Unauthenticated, "authentication.required");
            if (response.StatusCode == HttpStatusCode.Forbidden) throw new PaymentsFailure(PaymentsError.Forbidden, "authorization.denied");
            if (!response.IsSuccessStatusCode) throw PaymentsFailure.DependencyUnavailable();
            var profile = await response.Content.ReadFromJsonAsync<IdentityProfile>(cancellationToken);
            if (profile is null || profile.Id == Guid.Empty || profile.Roles is null || !profile.Roles.Contains("Client", StringComparer.Ordinal))
                throw PaymentsFailure.DependencyUnavailable();
            return new(profile.Id, profile.Roles.Contains("Artist", StringComparer.Ordinal));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw PaymentsFailure.DependencyUnavailable();
        }
    }

    private sealed record IdentityProfile(Guid Id, string DisplayName, string[] Roles);
}

public sealed record EngagementsCredentials(Uri TokenEndpoint, string ClientId, string ClientSecret);

public sealed class ServiceTokenClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

/// <summary>Reserva e libera a proposta em Engagements com o cliente técnico inklink-payments (contratos da P15).</summary>
public sealed class EngagementsDirectory(HttpClient http, ServiceTokenClient tokens, EngagementsCredentials credentials) : IEngagementsDirectory
{
    public async Task<PaymentHold> HoldAsync(Guid engagementId, Guid proposalId, Guid chargeId, Guid clientId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"api/v1/internal/engagements/{engagementId}/proposals/{proposalId}/payment-hold")
            {
                Content = JsonContent.Create(new { chargeId, clientId })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(cancellationToken));
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) throw PaymentsFailure.NotFound();
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                var problem = await response.Content.ReadFromJsonAsync<Problem>(cancellationToken);
                throw problem?.Code switch
                {
                    "engagements.proposal_not_payable" => PaymentsFailure.Conflict("payments.proposal_not_payable"),
                    "engagements.proposal_payment_in_progress" => PaymentsFailure.Conflict("payments.charge_in_progress"),
                    _ => PaymentsFailure.DependencyUnavailable()
                };
            }
            if (!response.IsSuccessStatusCode) throw PaymentsFailure.DependencyUnavailable();
            return await response.Content.ReadFromJsonAsync<PaymentHold>(cancellationToken) ?? throw PaymentsFailure.DependencyUnavailable();
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw PaymentsFailure.DependencyUnavailable();
        }
    }

    public async Task ReleaseAsync(Guid engagementId, Guid proposalId, Guid chargeId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/internal/engagements/{engagementId}/proposals/{proposalId}/payment-hold/{chargeId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(cancellationToken));
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound) throw PaymentsFailure.DependencyUnavailable();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw PaymentsFailure.DependencyUnavailable();
        }
    }

    private async Task<string> TokenAsync(CancellationToken cancellationToken)
    {
        using var response = await tokens.Http.PostAsync(credentials.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = credentials.ClientId,
            ["client_secret"] = credentials.ClientSecret,
            ["scope"] = "engagements.payment-hold.write"
        }), cancellationToken);
        if (!response.IsSuccessStatusCode) throw PaymentsFailure.DependencyUnavailable();
        var token = await response.Content.ReadFromJsonAsync<ServiceToken>(cancellationToken);
        return string.IsNullOrWhiteSpace(token?.AccessToken) ? throw PaymentsFailure.DependencyUnavailable() : token.AccessToken;
    }

    private sealed record ServiceToken([property: JsonPropertyName("access_token")] string AccessToken);
    private sealed record Problem(string? Code);
}
