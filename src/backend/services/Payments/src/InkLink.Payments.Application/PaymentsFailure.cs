namespace InkLink.Payments.Application;

public enum PaymentsError { Invalid, Unauthenticated, Forbidden, NotFound, Conflict, Unavailable }

public sealed class PaymentsFailure(PaymentsError error, string code, Dictionary<string, string[]>? errors = null, Dictionary<string, object?>? extensions = null)
    : Exception(code)
{
    public PaymentsError Error { get; } = error;
    public string Code { get; } = code;
    public Dictionary<string, string[]> Errors { get; } = errors ?? [];
    public Dictionary<string, object?> Extensions { get; } = extensions ?? [];

    public static PaymentsFailure Invalid(string field, string message) => new(PaymentsError.Invalid, "payments.invalid", new() { [field] = [message] });
    public static PaymentsFailure Invalid(Dictionary<string, string[]> errors) => new(PaymentsError.Invalid, "payments.invalid", errors);
    public static PaymentsFailure NotFound() => new(PaymentsError.NotFound, "payments.not_found");
    public static PaymentsFailure Conflict(string code, Dictionary<string, object?>? extensions = null) => new(PaymentsError.Conflict, code, extensions: extensions);
    public static PaymentsFailure ProviderUnavailable() => new(PaymentsError.Unavailable, "payments.provider_unavailable");
    public static PaymentsFailure DependencyUnavailable() => new(PaymentsError.Unavailable, "payments.dependency_unavailable");
}

public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore, int Total);
public sealed record Creation<T>(T Value, bool Created);
