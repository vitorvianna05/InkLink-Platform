using InkLink.Payments.Application.Charges;
using InkLink.Payments.Domain;
using InkLink.Payments.Infrastructure.Persistence;

namespace InkLink.Payments.ArchitectureTests;

public sealed class LayerTests
{
    [Fact]
    public void Domain_depends_only_on_base_libraries() => Assert.All(typeof(Charge).Assembly.GetReferencedAssemblies(), reference => Assert.StartsWith("System.", reference.Name!));

    [Fact]
    public void Application_depends_only_on_domain_and_base_libraries() => Assert.All(typeof(ManageCharges).Assembly.GetReferencedAssemblies(), reference =>
        Assert.True(reference.Name!.StartsWith("System.", StringComparison.Ordinal) || reference.Name == "InkLink.Payments.Domain", reference.Name));

    [Fact]
    public void Infrastructure_does_not_depend_on_host() => Assert.DoesNotContain(typeof(PaymentsDbContext).Assembly.GetReferencedAssemblies(), r => r.Name == "InkLink.Payments.Api");

    // Decisão 0022: nomes, estados e erros de provedor ficam só nos adaptadores, para a troca futura pelo Stripe.
    [Fact]
    public void Domain_and_application_do_not_know_any_payment_provider()
    {
        string[] providers = ["PagarMe", "Pagarme", "Stripe", "Simulated"];
        foreach (var type in typeof(Charge).Assembly.GetTypes().Concat(typeof(ManageCharges).Assembly.GetTypes()))
            Assert.DoesNotContain(providers, provider => type.FullName!.Contains(provider, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void No_product_layer_references_other_service_implementations()
    {
        foreach (var assembly in new[] { typeof(Charge).Assembly, typeof(ManageCharges).Assembly, typeof(PaymentsDbContext).Assembly, typeof(PaymentsProgram).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), r => new[] { "InkLink.Identity.", "InkLink.Catalog.", "InkLink.Engagements.", "InkLink.Messaging.",
                "InkLink.Scheduling.", "InkLink.Finance." }.Any(prefix => r.Name!.StartsWith(prefix, StringComparison.Ordinal)));
    }
}
