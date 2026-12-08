using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.Extensions.DependencyInjection;

// Each check prints the Parameters it got. The process exits 1 when any value differs from the expected one,
// which is what happens when trimming removes an anonymous object's properties.

var failures = 0;

var limit = ValidationKeyDefinition.Create("Smoke.Limit",
    new ValidationParameter("max", ParameterType.Integer),
    new ValidationParameter("field", ParameterType.String));
var count = ValidationKeyDefinition.Create("Smoke.Count",
    new ValidationParameter("n", ParameterType.Integer));
var notFound = ValidationKeyDefinition.Create("Smoke.NotFound",
    new ValidationParameter("id", ParameterType.Guid));
var defaulted = ValidationKeyDefinition.Create("Smoke.Defaulted",
    new ValidationParameter("retries", ParameterType.Integer, 3));
var id = Guid.Parse("3f2c0a1e-0000-4000-8000-000000000001");

Check("anonymous object", ValidationMessage.Create(limit, new { max = 5, field = "Name" }), "5", "Name");
Check("dictionary", ValidationMessage.Create(limit, new Dictionary<string, object> { ["max"] = 5, ["field"] = "Name" }), "5", "Name");
Check("object[]", ValidationMessage.Create(limit, new object[] { 5, "Name" }), "5", "Name");
Check("single value", ValidationMessage.Create(count, 42), "42");
Check("Result.Error anonymous", FirstMessage(Result.Error(limit, new { max = 7, field = "Email" })), "7", "Email");
Check("Result<T> from Result.Error", FirstMessage(TypedFailure(limit)), "8", "Age");
Check("Result<T>.Error single value", FirstMessage(Result<Signup>.Error(notFound, id)), id.ToString());
Check("Result<T>.Error anonymous", FirstMessage(Result<Signup>.Error(limit, new { max = 9, field = "Id" })), "9", "Id");
Check("subclass base(key, null)", new SmokeMessage(defaulted), "3");
CheckValidator("AbstractValidator rules", new SignupValidator(), [["Name", "3"], ["4", "Joren"]]);
CheckValidator("AddResultValidator<T>", ResolveRegisteredValidator(), [["Name", "3"], ["4", "Joren"]]);

Console.WriteLine(failures == 0 ? "OK: every check passed" : $"FAILED: {failures} check(s)");
return failures == 0 ? 0 : 1;

void Check(string label, ValidationMessage message, params string[] expected)
{
    var named = string.Join(", ", message.NamedParameters.Select(p => $"{p.Key}={p.Value}"));
    var passed = message.Parameters.SequenceEqual(expected);
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {label}: Parameters=[{string.Join(", ", message.Parameters)}] Named={{{named}}}");
    if (!passed)
    {
        Console.WriteLine($"     expected [{string.Join(", ", expected)}]");
        failures++;
    }
}

void CheckValidator(string label, IValidator validator, string[][] expected)
{
    var result = validator.ValidateObject(new Signup("Joren"));
    var messages = result.ValidationMessages.ToArray();
    if (messages.Length != expected.Length)
    {
        Console.WriteLine($"FAIL {label}: {messages.Length} messages, expected {expected.Length}");
        failures++;
        return;
    }

    for (var i = 0; i < messages.Length; i++)
        Check($"{label} #{i + 1} ({messages[i].TranslationKey}, field {messages[i].KeyDefinition.FieldName})", messages[i], expected[i]);
}

static ValidationMessage FirstMessage(ResultType result) => result.ValidationMessages.First();

static Result<int> TypedFailure(ValidationKeyDefinition key) => Result.Error(key, new { max = 8, field = "Age" });

static IValidator ResolveRegisteredValidator()
{
    var services = new ServiceCollection();
    services.AddResultValidator<SignupValidator>();
    using var provider = services.BuildServiceProvider();
    return provider.GetServices<IValidator>().Single();
}

internal sealed record Signup(string Name);

// base(key, null) binds the object?[] constructor; binding the object one would fail this build with IL2026.
internal sealed class SmokeMessage(ValidationKeyDefinition key) : ValidationMessage(key, null);

internal sealed class SignupValidator : AbstractValidator<Signup>
{
    private static readonly ValidationKeyDefinition TooLong = ValidationKeyDefinition.Create("Smoke.TooLong",
        new ValidationParameter("max", ParameterType.Integer),
        new ValidationParameter("value", ParameterType.String));

    public SignupValidator()
    {
        RuleFor(x => x.Name).MaxLength(3);
        RuleFor(x => x.Name).Must(name => name.Length <= 4).WithMessage(TooLong, x => new { max = 4, value = x.Name });
    }
}
