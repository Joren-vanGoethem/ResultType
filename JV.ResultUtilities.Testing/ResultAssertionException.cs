namespace JV.ResultUtilities.Testing;

/// <summary>
/// Thrown by every assertion in this package: <see cref="ResultAssert"/> and
/// <see cref="TranslationCoverageReport.ThrowIfIncomplete"/>. It derives from <see cref="Exception"/> only,
/// so xUnit, NUnit and MSTest all report it as a failed test with its message, and the package needs none
/// of them.
/// </summary>
public sealed class ResultAssertionException : Exception
{
    /// <summary>Creates the exception with the failure description a test runner shows.</summary>
    public ResultAssertionException(string message)
        : base(message)
    {
    }
}
