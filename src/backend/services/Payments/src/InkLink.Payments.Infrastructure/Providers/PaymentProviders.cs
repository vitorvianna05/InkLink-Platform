using InkLink.Payments.Application.Providers;

namespace InkLink.Payments.Infrastructure.Providers;

/// <summary>
/// Adaptadores registrados. Novas cobranças e recebedores usam o provedor de Payments:Provider; registros anteriores continuam
/// atendidos pelo adaptador de origem, para que dois provedores coexistam durante uma migração (decisão 0022).
/// </summary>
public sealed class PaymentProviders : IPaymentProviders
{
    private readonly Dictionary<string, IPaymentProvider> byName;

    public PaymentProviders(IEnumerable<IPaymentProvider> providers, string current)
    {
        byName = providers.ToDictionary(provider => provider.Name, StringComparer.Ordinal);
        Current = byName.TryGetValue(current, out var selected) ? selected
            : throw new InvalidOperationException($"Payments:Provider '{current}' is not configured.");
    }

    public IPaymentProvider Current { get; }

    public IPaymentProvider Get(string name) => byName.TryGetValue(name, out var provider) ? provider
        : throw new InvalidOperationException($"Payment provider '{name}' is not configured; keep its adapter while it has charges or recipients.");

    public IPaymentProvider? FindByRoute(string routeName) =>
        byName.Values.SingleOrDefault(provider => string.Equals(provider.RouteName, routeName, StringComparison.Ordinal));
}
