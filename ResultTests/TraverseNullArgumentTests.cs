using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;

namespace ResultTests;

/// <summary>
/// Pins the null-argument behaviour the token-less traversals had before the token-aware overloads
/// existed, so delegating to those overloads changes none of it. The loops (sync and sequential) throw
/// <see cref="NullReferenceException"/> and never touch a null transform when there are no items; the
/// parallel variants throw <see cref="ArgumentNullException"/>. The async ones fault the returned task
/// rather than throwing from the call.
/// </summary>
public class TraverseNullArgumentTests
{
    private static readonly int[] NoItems = [];
    private static readonly int[] OneItem = [1];
    private static readonly IEnumerable<int> NullSource = null!;
    private static readonly Func<int, Result<int>> NullSync = null!;
    private static readonly Func<int, Task<Result<int>>> NullAsync = null!;
    private static readonly Func<int, Result<int>> Identity = Result.Ok;
    private static readonly Func<int, Task<Result<int>>> IdentityAsync = x => Task.FromResult(Result.Ok(x));

    #region Synchronous loops

    [Fact]
    public void TraverseAll_NullSource_ThrowsNullReference()
        => Assert.Throws<NullReferenceException>(() => NullSource.TraverseAll(Identity));

    [Fact]
    public void TraverseAll_NullTransformNoItems_Succeeds()
        => Assert.Empty(NoItems.TraverseAll(NullSync).Value);

    [Fact]
    public void TraverseAll_NullTransformWithItems_ThrowsNullReference()
        => Assert.Throws<NullReferenceException>(() => OneItem.TraverseAll(NullSync));

    [Fact]
    public void TraversePartialWithErrors_NullSource_ThrowsNullReference()
        => Assert.Throws<NullReferenceException>(() => NullSource.TraversePartialWithErrors(Identity));

    [Fact]
    public void TraversePartialWithErrors_NullTransformNoItems_Succeeds()
        => Assert.Empty(NoItems.TraversePartialWithErrors(NullSync).Results.Value);

    [Fact]
    public void TraversePartialWithErrors_NullTransformWithItems_ThrowsNullReference()
        => Assert.Throws<NullReferenceException>(() => OneItem.TraversePartialWithErrors(NullSync));

    #endregion

    #region Sequential async loops

    [Fact]
    public async Task TraverseAllAsync_NullSource_FaultsWithNullReference()
    {
        var task = NullSource.TraverseAllAsync(IdentityAsync);
        await Assert.ThrowsAsync<NullReferenceException>(() => task);
    }

    [Fact]
    public async Task TraverseAllAsync_NullTransformNoItems_Succeeds()
        => Assert.Empty((await NoItems.TraverseAllAsync(NullAsync)).Value);

    [Fact]
    public async Task TraverseAllAsync_NullTransformWithItems_FaultsWithNullReference()
    {
        var task = OneItem.TraverseAllAsync(NullAsync);
        await Assert.ThrowsAsync<NullReferenceException>(() => task);
    }

    [Fact]
    public async Task TraversePartialWithErrorsAsync_NullSource_FaultsWithNullReference()
    {
        var task = NullSource.TraversePartialWithErrorsAsync(IdentityAsync);
        await Assert.ThrowsAsync<NullReferenceException>(() => task);
    }

    [Fact]
    public async Task TraversePartialWithErrorsAsync_NullTransformNoItems_Succeeds()
        => Assert.Empty((await NoItems.TraversePartialWithErrorsAsync(NullAsync)).Results.Value);

    [Fact]
    public async Task TraversePartialWithErrorsAsync_NullTransformWithItems_FaultsWithNullReference()
    {
        var task = OneItem.TraversePartialWithErrorsAsync(NullAsync);
        await Assert.ThrowsAsync<NullReferenceException>(() => task);
    }

    #endregion

    #region Parallel

    [Fact]
    public async Task TraverseAllParallelAsync_NullSource_FaultsWithArgumentNull()
    {
        var task = NullSource.TraverseAllParallelAsync(IdentityAsync);
        await Assert.ThrowsAsync<ArgumentNullException>(() => task);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TraverseAllParallelAsync_NullTransform_FaultsWithArgumentNull(int count)
    {
        var task = Enumerable.Range(1, count).TraverseAllParallelAsync(NullAsync);
        await Assert.ThrowsAsync<ArgumentNullException>(() => task);
    }

    [Fact]
    public async Task TraversePartialWithErrorsParallelAsync_NullSource_FaultsWithArgumentNull()
    {
        var task = NullSource.TraversePartialWithErrorsParallelAsync(IdentityAsync);
        await Assert.ThrowsAsync<ArgumentNullException>(() => task);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TraversePartialWithErrorsParallelAsync_NullTransform_FaultsWithArgumentNull(int count)
    {
        var task = Enumerable.Range(1, count).TraversePartialWithErrorsParallelAsync(NullAsync);
        await Assert.ThrowsAsync<ArgumentNullException>(() => task);
    }

    #endregion
}
