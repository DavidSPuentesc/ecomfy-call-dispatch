using Dispatch.Application;

namespace Dispatch.Api;

/// <summary>The one place where error codes become HTTP statuses (docs/02-contracts.md, Errores).</summary>
public static class ApiResults
{
    public static int StatusFor(string code) => code switch
    {
        ErrorCodes.ValidationError => StatusCodes.Status400BadRequest,
        ErrorCodes.NotFound => StatusCodes.Status404NotFound,
        ErrorCodes.AlreadyTaken or ErrorCodes.CallExpired or ErrorCodes.OfferNotPending
            or ErrorCodes.AgentNotAvailable or ErrorCodes.InvalidTransition => StatusCodes.Status409Conflict,
        ErrorCodes.RetryExhausted => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError, // an unmapped code is a bug, make it loud
    };

    public static IResult Error(DispatchError error) =>
        Results.Json(new { error = new { code = error.Code, message = error.Message } }, statusCode: StatusFor(error.Code));

    public static IResult Error(string code, string message) => Error(new DispatchError(code, message));

    public static IResult From<T>(Result<T> result, Func<T, IResult> onSuccess) =>
        result.IsSuccess ? onSuccess(result.Value!) : Error(result.Error!);
}
