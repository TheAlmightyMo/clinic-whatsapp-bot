using Microsoft.AspNetCore.Mvc;

namespace ClinicBot.Api.Dashboard;

/// <summary>application/problem+json responses with a stable <c>code</c> (API_CONTRACT.md section 2).</summary>
public static class ApiErrors
{
    public static ObjectResult Problem(int status, string code, string title, string? detail = null)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Type = $"https://httpstatuses.io/{status}",
        };
        problem.Extensions["code"] = code;
        return new ObjectResult(problem)
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" },
        };
    }

    public static ObjectResult Unauthorized() => Problem(401, "unauthorized", "Unauthorized");

    public static ObjectResult Validation(string detail) => Problem(400, "validation_failed", "Validation failed", detail);

    public static ObjectResult NotFound() => Problem(404, "not_found", "Not found");

    public static ObjectResult InvalidState(string detail) => Problem(422, "invalid_state", "Invalid state", detail);
}
