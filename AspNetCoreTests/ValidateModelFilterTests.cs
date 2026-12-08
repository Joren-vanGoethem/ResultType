using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace AspNetCoreTests;

public record CreateThing(string Name);

/// <summary>Records the token the filter hands to it.</summary>
internal sealed class TokenRecordingValidator : IValidator
{
    public CancellationToken? SeenToken { get; private set; }

    public Type ValidatedType => typeof(CreateThing);

    public ResultType ValidateObject(object instance) => Result.Ok();

    public Task<ResultType> ValidateObjectAsync(object instance, CancellationToken cancellationToken)
    {
        SeenToken = cancellationToken;
        return Task.FromResult<ResultType>(Result.Ok());
    }
}

/// <summary>A real validator whose async rule honours its token and passes otherwise.</summary>
internal sealed class CreateThingValidator : AbstractValidator<CreateThing>
{
    public int RuleRuns { get; private set; }

    public CreateThingValidator()
    {
        RuleFor(x => x.Name).MustAsync((_, cancellationToken) =>
        {
            RuleRuns++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(true);
        });
    }
}

public class ValidateModelFilterTests
{
    private static ActionExecutingContext Executing(CancellationToken requestAborted, object argument)
    {
        var httpContext = new DefaultHttpContext { RequestAborted = requestAborted };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(
            actionContext,
            new List<IFilterMetadata>(),
            new Dictionary<string, object?> { ["request"] = argument },
            controller: new object());
    }

    private static ActionExecutionDelegate Next(ActionContext context, Action onCalled) => () =>
    {
        onCalled();
        return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
    };

    [Fact]
    public async Task OnActionExecutionAsync_PassesRequestAbortedToTheValidator()
    {
        using var cts = new CancellationTokenSource();
        var validator = new TokenRecordingValidator();
        var filter = new ValidateModelFilter([validator]);
        var context = Executing(cts.Token, new CreateThing("x"));
        var nextCalled = false;

        await filter.OnActionExecutionAsync(context, Next(context, () => nextCalled = true));

        Assert.Equal(cts.Token, validator.SeenToken);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task OnActionExecutionAsync_AbortedRequest_StopsValidationAndSkipsTheAction()
    {
        var validator = new CreateThingValidator();
        var filter = new ValidateModelFilter([validator]);
        var context = Executing(new CancellationToken(canceled: true), new CreateThing("x"));
        var nextCalled = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => filter.OnActionExecutionAsync(context, Next(context, () => nextCalled = true)));

        Assert.Equal(0, validator.RuleRuns);
        Assert.False(nextCalled);
    }
}
