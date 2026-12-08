using DemoApi.Controllers;
using DemoApi.Domain;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using Microsoft.AspNetCore.Http.HttpResults;

namespace DemoApi.Endpoints;

/// <summary>
/// The minimal API twin of <see cref="ResultsController"/>: the same validator, the same keys and the
/// same problem body, but no exception on either failure path.
/// </summary>
public static class MinimalUserEndpoints
{
    public static IEndpointRouteBuilder MapMinimalUserEndpoints(this IEndpointRouteBuilder app)
    {
        // CreateUserRequestValidator runs before every handler in the group; a failure answers 400 itself.
        var users = app.MapGroup("/minimal/users").WithResultValidation();

        users.MapPost("/", (CreateUserRequest request) => TypedResults.Ok(request.Name))
            .WithName("CreateUserMinimal");

        users.MapGet("/{id:guid}", GetUser)
            .WithName("GetUserMinimal");

        return app;
    }

    private static Results<Ok<string>, ResultProblemHttpResult> GetUser(Guid id)
    {
        // The demo has no store, so every lookup fails; the key's WithHttpStatus(404) sets the status.
        Result<string> result = Result.Error<string>(ValidationKeys.User.NotFound, id);

        return result.IsSuccessful ? TypedResults.Ok(result.Value) : result.ToProblemResult();
    }
}
