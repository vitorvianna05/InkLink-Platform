using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkLink.Engagements.Application;
using InkLink.Engagements.Application.Payments;

namespace InkLink.Engagements.Infrastructure.Integration;

public sealed record PaymentsCredentials(Uri TokenEndpoint, string ClientId, string ClientSecret);

/// <summary>Consulta técnica da situação do recebedor no Payments, com o cliente inklink-engagements (contratos da P15).</summary>
public sealed class PaymentsDirectory(HttpClient http, ServiceTokenClient tokenClient, PaymentsCredentials credentials) : IPaymentsDirectory
{
    public async Task<bool> CanReceiveAsync(Guid artistAccountId, CancellationToken cancellationToken)
    {
        try
        {
            using var tokenResponse = await tokenClient.Http.PostAsync(credentials.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = credentials.ClientId,
                ["client_secret"] = credentials.ClientSecret,
                ["scope"] = "payments.recipient-status.read"
            }), cancellationToken);
            if (!tokenResponse.IsSuccessStatusCode) throw Unavailable();
            var token = await tokenResponse.Content.ReadFromJsonAsync<ServiceToken>(cancellationToken);
            if (string.IsNullOrWhiteSpace(token?.AccessToken)) throw Unavailable();
            using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/internal/recipients/{artistAccountId}/status");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) throw Unavailable();
            var status = await response.Content.ReadFromJsonAsync<RecipientStatus>(cancellationToken);
            if (status is null || status.ArtistAccountId != artistAccountId) throw Unavailable();
            return status.CanReceive;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw Unavailable();
        }
    }

    private static EngagementsFailure Unavailable() => new(EngagementsError.Unavailable, "engagements.payments_unavailable");
    private sealed record ServiceToken([property: JsonPropertyName("access_token")] string AccessToken);
    private sealed record RecipientStatus(Guid ArtistAccountId, string Status, bool CanReceive);
}
