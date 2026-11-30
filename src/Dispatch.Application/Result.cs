namespace Dispatch.Application;

/// <summary>Error codes of docs/02-contracts.md. The API maps each one to its HTTP status.</summary>
public static class ErrorCodes
{
    public const string ValidationError = "VALIDATION_ERROR";        // 400
    public const string NotFound = "NOT_FOUND";                      // 404
    public const string AlreadyTaken = "ALREADY_TAKEN";              // 409
    public const string CallExpired = "CALL_EXPIRED";                // 409
    public const string OfferNotPending = "OFFER_NOT_PENDING";       // 409
    public const string AgentNotAvailable = "AGENT_NOT_AVAILABLE";   // 409
    public const string InvalidTransition = "INVALID_TRANSITION";    // 409
    public const string RetryExhausted = "RETRY_EXHAUSTED";          // 503, after 3 x 40P01/40001
}

public sealed record DispatchError(string Code, string Message);

/// <summary>Typed success or business error. Expected failures (409s) are values, never exceptions.</summary>
public sealed class Result<T>
{
    private Result(T? value, DispatchError? error) { Value = value; Error = error; }

    public T? Value { get; }
    public DispatchError? Error { get; }
    public bool IsSuccess => Error is null;

    public static Result<T> Ok(T value) => new(value, null);
    public static Result<T> Fail(string code, string message) => new(default, new DispatchError(code, message));
    public static Result<T> Fail(DispatchError error) => new(default, error);
}

/// <summary>Result payload for operations that return nothing.</summary>
public readonly record struct Unit;
