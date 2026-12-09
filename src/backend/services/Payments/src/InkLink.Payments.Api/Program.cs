using InkLink.Observability;
using InkLink.Payments.Api.Extensions;
using InkLink.Payments.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddPaymentsLogging();
builder.Services.AddPaymentsInfrastructure(builder.Configuration);
builder.Services.AddPaymentProviders(builder.Configuration, builder.Environment);
builder.Services.AddPaymentsUseCases(builder.Configuration);
builder.Services.AddPaymentsAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddPaymentsInternalPolicies();
builder.Services.AddPaymentsIntegrations(builder.Configuration, builder.Environment);
builder.Services.AddPaymentsHttpContracts();
builder.Services.AddPaymentsDocumentation();
builder.Services.AddPaymentsWorkers(builder.Configuration, builder.Environment);

var app = builder.Build();
app.UseCorrelatedRequestLogging();
app.UsePaymentsHttpErrors();
app.UsePaymentsAuthentication();
app.MapPaymentsHealth();
app.MapPaymentsDocumentation();
app.MapPayments();
app.Run();

public partial class PaymentsProgram;
