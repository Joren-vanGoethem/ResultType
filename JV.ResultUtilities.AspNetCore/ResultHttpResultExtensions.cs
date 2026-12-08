using Microsoft.AspNetCore.Http;

namespace JV.ResultUtilities.AspNetCore;

public static class ResultHttpResultExtensions
{
    /// <summary>
    /// Turns a failed result into an <see cref="IResult"/> that writes the problem body
    /// <see cref="ResultExceptionHandler"/> would write for it, without throwing:
    /// <c>return result.IsSuccessful ? Results.Ok(result.Value) : result.ToProblemResult();</c>
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="result"/> is successful; there is no problem to answer.</exception>
    public static ResultProblemHttpResult ToProblemResult(this ResultType result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsSuccessful)
            throw new InvalidOperationException("ToProblemResult needs a failed result; this result is successful.");

        return new ResultProblemHttpResult(result);
    }
}
