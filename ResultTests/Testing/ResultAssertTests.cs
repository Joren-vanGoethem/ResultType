using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Testing;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests.Testing;

/// <summary>
/// Pins <see cref="ResultAssert"/> (issue #48): each assertion passes on the right result, and a failed one names
/// the keys and parameters the result actually carried, instead of "expected true".
/// </summary>
public class ResultAssertTests
{
    private static readonly ValidationKeyDefinition NameTooLong = ValidationKeyDefinition
        .Create("User.NameTooLong").WithStringParameter("Name").WithIntParameter("MaxLength");

    private static readonly ValidationKeyDefinition EmailInvalid = ValidationKeyDefinition
        .Create("User.EmailInvalid").WithStringParameter("Email");

    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition
        .Create("User.NotFound", "Errors.UserNotFound");

    private static Result NameTooLongResult() => Result.Error(NameTooLong, ["a-very-long-name", 10]);

    [Fact]
    public void Succeeded_PassesOnSuccess_AndReturnsTheValue()
    {
        ResultAssert.Succeeded(Result.Ok());

        Assert.Equal(42, ResultAssert.Succeeded(Result.Ok(42)));
    }

    [Fact]
    public void Succeeded_OnFailure_ListsEveryKeyWithItsNamedParameters()
    {
        var result = Result.Error([
            ValidationMessage.Create(NameTooLong, "a-very-long-name", 10),
            ValidationMessage.Create(EmailInvalid, "not-an-email"),
        ]);

        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(result));

        Assert.Equal(
            "Expected a successful result, but it failed with 2 messages:" + Environment.NewLine +
            "  - User.NameTooLong (Name: \"a-very-long-name\", MaxLength: 10)" + Environment.NewLine +
            "  - User.EmailInvalid (Email: \"not-an-email\")",
            e.Message);
    }

    [Fact]
    public void Succeeded_OnFailedTypedResult_Throws()
    {
        Result<int> result = NameTooLongResult();

        Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(result));
    }

    [Fact]
    public void HasError_ReturnsTheMatchingMessage()
    {
        var message = ResultAssert.HasError(NameTooLongResult(), NameTooLong);

        Assert.Equal(10, message.NamedParameters["MaxLength"]);
    }

    [Fact]
    public void HasError_MatchesOnKeyString_LikeResultHasError()
    {
        var sameKeyAgain = ValidationKeyDefinition.Create("User.NameTooLong").WithStringParameter("Name").WithIntParameter("MaxLength");

        ResultAssert.HasError(NameTooLongResult(), sameKeyAgain);
    }

    [Fact]
    public void HasError_WhenTheKeyIsAbsent_NamesTheKeysTheResultCarried()
    {
        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.HasError(NameTooLongResult(), EmailInvalid));

        Assert.Equal(
            "Expected a failed result with key 'User.EmailInvalid', but it failed with 1 message:" + Environment.NewLine +
            "  - User.NameTooLong (Name: \"a-very-long-name\", MaxLength: 10)",
            e.Message);
    }

    [Fact]
    public void HasError_OnSuccess_SaysTheResultSucceeded()
    {
        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.HasError(Result.Ok(), EmailInvalid));

        Assert.Equal("Expected a failed result with key 'User.EmailInvalid', but it succeeded.", e.Message);
    }

    [Fact]
    public void FailureMessage_ShowsTheTranslationKeyWhenItDiffersFromTheKey()
    {
        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(Result.Error(NotFound)));

        Assert.Contains("  - User.NotFound [translation key Errors.UserNotFound]", e.Message);
    }

    [Fact]
    public void FailureMessage_ShowsLenientParametersByPosition()
    {
        var result = Result.Error(ValidationMessage.CreateLenient(EmailInvalid, "x", null));

        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(result));

        Assert.Contains("  - User.EmailInvalid (Email: \"x\", 1: null)", e.Message);
    }

    [Fact]
    public void FailureMessage_RedactsSensitiveParameters()
    {
        var rejected = ValidationKeyDefinition.Create("Payment.Rejected")
            .WithStringParameter("card").WithIntParameter("attempt").WithSensitiveParameter("card");
        var result = Result.Error(rejected, ["4111 1111 1111 1111", 3]);

        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(result));

        Assert.Contains("  - Payment.Rejected (card: \"***\", attempt: 3)", e.Message);
        Assert.DoesNotContain("4111", e.Message);
    }

    [Fact]
    public void FailureMessage_ShowsTheField_RedactedWhenItIsASensitiveParameter()
    {
        var atField = Result.Error(EmailInvalid, ["x"]).AtField("contact.email");
        var secretField = ValidationKeyDefinition.Create("Secret.Invalid")
            .WithStringParameter("path").WithFieldParameter("path").WithSensitiveParameter("path");

        var shown = Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(atField));
        var hidden = Assert.Throws<ResultAssertionException>(() => ResultAssert.Succeeded(Result.Error(secretField, ["vault/key"])));

        Assert.Contains("  - User.EmailInvalid [field contact.email] (Email: \"x\")", shown.Message);
        Assert.Contains("  - Secret.Invalid [field ***] (path: \"***\")", hidden.Message);
        Assert.DoesNotContain("vault", hidden.Message);
    }

    [Fact]
    public void FailedWithExactly_PassesInAnyOrder()
    {
        var result = Result.Error([
            ValidationMessage.Create(NameTooLong, "a-very-long-name", 10),
            ValidationMessage.Create(EmailInvalid, "not-an-email"),
        ]);

        ResultAssert.FailedWithExactly(result, EmailInvalid, NameTooLong);
    }

    [Fact]
    public void FailedWithExactly_NamesMissingAndUnexpectedKeys()
    {
        var e = Assert.Throws<ResultAssertionException>(() =>
            ResultAssert.FailedWithExactly(NameTooLongResult(), EmailInvalid));

        Assert.Equal(
            "Expected a failed result with exactly [User.EmailInvalid]; missing: [User.EmailInvalid]; unexpected: [User.NameTooLong], " +
            "but it failed with 1 message:" + Environment.NewLine +
            "  - User.NameTooLong (Name: \"a-very-long-name\", MaxLength: 10)",
            e.Message);
    }

    [Fact]
    public void FailedWithExactly_CountsRepeatedKeys()
    {
        var twice = Result.Error([
            ValidationMessage.Create(EmailInvalid, "a"),
            ValidationMessage.Create(EmailInvalid, "b"),
        ]);

        ResultAssert.FailedWithExactly(twice, EmailInvalid, EmailInvalid);
        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.FailedWithExactly(twice, EmailInvalid));
        Assert.Contains("unexpected: [User.EmailInvalid]", e.Message);
    }

    [Fact]
    public void FailedWithExactly_OnSuccess_ListsEveryKeyAsMissing()
    {
        var e = Assert.Throws<ResultAssertionException>(() => ResultAssert.FailedWithExactly(Result.Ok(), EmailInvalid));

        Assert.Equal("Expected a failed result with exactly [User.EmailInvalid]; missing: [User.EmailInvalid], but it succeeded.", e.Message);
    }

    [Fact]
    public void FailedWithExactly_WithoutKeys_IsAnArgumentError()
    {
        Assert.Throws<ArgumentException>(() => ResultAssert.FailedWithExactly(NameTooLongResult()));
    }

    [Fact]
    public void AssertionException_DependsOnNoTestFramework()
    {
        Assert.Equal(typeof(Exception), typeof(ResultAssertionException).BaseType);
        Assert.DoesNotContain(typeof(ResultAssert).Assembly.GetReferencedAssemblies(),
            a => a.Name!.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) ||
                 a.Name.StartsWith("nunit", StringComparison.OrdinalIgnoreCase) ||
                 a.Name.Contains("VisualStudio.TestPlatform", StringComparison.OrdinalIgnoreCase));
    }
}
