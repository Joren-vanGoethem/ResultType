namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The <c>[RequiresUnreferencedCode]</c> messages of the object-typed parameter entry points, kept in one
    /// place so every entry point names the same trim-safe alternatives.
    /// </summary>
    internal static class TrimMessages
    {
        /// <summary>For the entry points whose parameters argument is typed <see cref="object"/>.</summary>
        internal const string ObjectParameters =
            "Reads the public properties of the parameters object's runtime type with reflection, and trimming can remove them. " +
            "In a trimmed or Native AOT app, pass the anonymous object where its static type is known so the generic overload " +
            "binds and keeps its properties, or pass an object?[] or a Dictionary<string, object>.";

        /// <summary>For <c>Result.Error&lt;T&gt;(key, object?)</c>, which C# cannot route to a generic overload.</summary>
        internal const string TypedResultObjectParameter =
            "Reads the public properties of the parameter's runtime type with reflection, and trimming can remove them. " +
            "In a trimmed or Native AOT app, use Result.Error(key, new { ... }), which converts implicitly to Result<T>, " +
            "or Result.Error<T>(key, object?[]).";
    }
}
