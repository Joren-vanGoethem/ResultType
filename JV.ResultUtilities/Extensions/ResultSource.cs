using System.Threading.Tasks;

namespace JV.ResultUtilities.Extensions;

/// <summary>
/// The receiver of an async combinator: a result that is already there, or a task that produces one. It lets
/// one implementation serve both receivers without wrapping a ready result in a task, so each call runs one
/// async method. The implementation reads it as
/// <c>var result = source.IsPending ? await source.Pending : source.Ready;</c>, so a null task faults the
/// returned task with <see cref="System.NullReferenceException"/>, as awaiting that task directly did.
/// </summary>
internal readonly struct ResultSource<TValue>
{
    private readonly Task<Result<TValue>>? _pending;

    private ResultSource(Result<TValue> ready, Task<Result<TValue>>? pending, bool isPending)
    {
        Ready = ready;
        _pending = pending;
        IsPending = isPending;
    }

    public static ResultSource<TValue> FromResult(Result<TValue> result) => new(result, null, isPending: false);

    public static ResultSource<TValue> FromTask(Task<Result<TValue>> resultTask) => new(null!, resultTask, isPending: true);

    /// <summary>True when the receiver is a task; await <see cref="Pending"/> then, else read <see cref="Ready"/>.</summary>
    public bool IsPending { get; }

    public Result<TValue> Ready { get; }

    public Task<Result<TValue>> Pending => _pending!;
}
