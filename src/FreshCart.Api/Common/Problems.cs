using Microsoft.AspNetCore.Mvc;

namespace FreshCart.Api.Common;

/// <summary>Builds the problem-details responses the contract documents, with a stable code.</summary>
public static class Problems
{
    public static IResult Create(HttpContext http, int status, string code, string detail)
    {
        http.Items[ProblemCodes.ItemKey] = code;

        return Results.Problem(
            statusCode: status,
            title: TitleFor(code),
            detail: detail,
            type: ProblemCodes.Type(code));
    }

    public static ProblemDetails Details(int status, string code, string detail) => new()
    {
        Status = status,
        Title = TitleFor(code),
        Detail = detail,
        Type = ProblemCodes.Type(code),
    };

    private static string TitleFor(string code) => code switch
    {
        ProblemCodes.DuplicateEmail => "Email already registered",
        ProblemCodes.InvalidCredentials => "Invalid credentials",
        ProblemCodes.InvalidToken => "Invalid or expired token",
        ProblemCodes.TokenExpired => "Access token expired",
        ProblemCodes.Unauthorized => "Authentication required",
        ProblemCodes.ValidationFailed => "One or more validation errors occurred.",
        ProblemCodes.NotFound => "Resource not found",
        ProblemCodes.Forbidden => "Not allowed",
        _ => "Request could not be completed",
    };
}
