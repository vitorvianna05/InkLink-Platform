using System.Security.Claims;
using InkLink.Payments.Application;
using InkLink.Payments.Application.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace InkLink.Payments.Api;

internal sealed class PaymentsCaller : ICurrentPaymentsAccount
{
    public PaymentsAccount? Account { get; private set; }
    public Payer? Payer { get; private set; }
    public void Set(PaymentsAccount account, Payer payer) => (Account, Payer) = (account, payer);
}

internal sealed class PaymentsAccountEndpoint;

/// <summary>Resolve o usuário interno por Identity; nome e e-mail do pagador vêm do access token e não são gravados.</summary>
internal sealed class PaymentsCallerMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, PaymentsCaller caller, ResolvePaymentsAccount resolve)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<PaymentsAccountEndpoint>() is not null && context.User.Identity?.IsAuthenticated == true)
        {
            context.Response.Headers.CacheControl = "no-store";
            var token = await context.GetTokenAsync("access_token");
            var account = await resolve.ExecuteAsync(token ?? string.Empty, context.RequestAborted);
            var name = context.User.FindFirstValue("name") ?? context.User.FindFirstValue("preferred_username") ?? "Cliente InkLink";
            var email = context.User.FindFirstValue("email_verified") == "true" ? context.User.FindFirstValue("email") : null;
            caller.Set(account, new Payer(name.Length <= 64 ? name : name[..64], email));
        }
        await next(context);
    }
}

internal sealed class PaymentsExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var status = exception switch
        {
            InkLink.Payments.Domain.InvalidPaymentData => 400,
            BadHttpRequestException bad => bad.StatusCode,
            PaymentsFailure failure => failure.Error switch
            {
                PaymentsError.Invalid => 400, PaymentsError.Unauthenticated => 401, PaymentsError.Forbidden => 403, PaymentsError.NotFound => 404,
                PaymentsError.Conflict => 409, PaymentsError.Unavailable => 503, _ => 500
            },
            _ => 500
        };
        var errors = exception switch
        {
            InkLink.Payments.Domain.InvalidPaymentData invalid => new Dictionary<string, string[]> { [invalid.Field] = [invalid.Message] },
            PaymentsFailure failure when failure.Errors.Count > 0 => failure.Errors,
            BadHttpRequestException => new() { ["request"] = ["Request contains unknown fields or invalid values."] },
            _ => null
        };
        ProblemDetails problem = errors is not null ? new HttpValidationProblemDetails(errors) : new ProblemDetails();
        problem.Status = status;
        problem.Title = status < 500 ? "Unable to complete this request." : "Service unavailable or unexpected error.";
        problem.Extensions["code"] = exception is PaymentsFailure known ? known.Code : status < 500 ? "payments.invalid" : "internal_error";
        if (exception is PaymentsFailure { Extensions.Count: > 0 } extended)
            foreach (var (key, value) in extended.Extensions) problem.Extensions[key] = value;
        if (status == 401) context.Response.Headers.WWWAuthenticate = "Bearer";
        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
    }
}
