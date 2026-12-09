using System.Threading.Tasks;

namespace JV.ResultUtilities.Extensions;

/// <summary>Creates a <see cref="ResultSource{TSource}"/> from either kind of receiver.</summary>
internal static class ResultSource
{
    public static ResultSource<TSource> Ready<TSource>(TSource result) where TSource : ResultType
        => new(result, null, isPending: false);

    public static ResultSource<TSource> Pending<TSource>(Task<TSource> resultTask) where TSource : ResultType
        => new(null!, resultTask, isPending: true);
}

/// <summary>
/// The receiver of an async combinator: a result that is already there, or a task that produces one. It lets
/// one implementation serve both receivers without wrapping a ready result in a task, so each call runs one
/// async method.
/// </summary>
/// <remarks>
/// The implementation reads it as <c>var result = source.IsPending ? await source.Pending : source.Ready;</c>,
/// so a null task faults the returned task with <see cref="System.NullReferenceException"/>, as awaiting that
/// task directly did. A method returning <see cref="ValueTask{TResult}"/> would put that line in one place, but
/// measured on a completed MapAsync → BindAsync → DoAsync chain it cost about 10% more time, and the same chain
/// with delegates that yield allocated 30–60 B more per call.
/// </remarks>
internal readonly struct ResultSource<TSource> where TSource : ResultType
{
    private readonly Task<TSource>? _pending;

    internal ResultSource(TSource ready, Task<TSource>? pending, bool isPending)
    {
        Ready = ready;
        _pending = pending;
        IsPending = isPending;
    }

    /// <summary>True when the receiver is a task; await <see cref="Pending"/> then, else read <see cref="Ready"/>.</summary>
    public bool IsPending { get; }

    public TSource Ready { get; }

    public Task<TSource> Pending => _pending!;
}
