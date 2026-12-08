using System.Diagnostics.CodeAnalysis;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The trim annotations of the parameter entry points, kept in one place so every generic overload keeps the
    /// same members and every object-typed overload names the same trim-safe alternatives.
    /// </summary>
    internal static class TrimAnnotations
    {
        /// <summary>
        /// What the generic overloads ask the trimmer to keep on <c>TArgs</c>: the public properties that name
        /// the values of an anonymous object.
        /// </summary>
        internal const DynamicallyAccessedMemberTypes ParameterProperties = DynamicallyAccessedMemberTypes.PublicProperties;

        /// <summary>For the entry points whose parameters argument is typed <see cref="object"/>.</summary>
        internal const string ObjectParameters =
            "Reads the public properties of the parameters object's runtime type with reflection, and trimming can remove them. " +
            "In a trimmed or Native AOT app, pass the anonymous object where its static type is known so the generic overload " +
            "binds and keeps its properties, or pass an object?[] or a Dictionary<string, object>.";

        /// <summary>For <c>Result.Error&lt;T&gt;(key, object?)</c>, which C# cannot route to a generic overload.</summary>
        internal const string TypedResultObjectParameter =
            "Reads the public properties of the parameter's runtime type with reflection, and trimming can remove them. " +
            "In a trimmed or Native AOT app, use Result<T>.Error(key, value), whose generic overload keeps the properties, " +
            "or Result.Error<T>(key, object?[]).";

        /// <summary>For <c>RuleBuilder.WithMessage(key, Func&lt;T, object&gt;)</c>.</summary>
        internal const string ObjectParametersFactory =
            "Reads the public properties of the factory result's runtime type with reflection, and trimming can remove them. " +
            "In a trimmed or Native AOT app, return the anonymous object from the lambda without casting it to object, " +
            "so WithMessage<TArgs> binds and keeps its properties, or return an object?[].";
    }
}
