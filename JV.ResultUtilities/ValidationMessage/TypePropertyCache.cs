using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// Reflects over a parameter object's type once and keeps the result for as long as the type is alive,
    /// so creating a message from an anonymous object does not call <see cref="Type.GetProperties()"/>
    /// on every call. The filtering is the one the validation code has always used: every property
    /// <see cref="Type.GetProperties()"/> returns that can be read and is not an indexer.
    /// </summary>
    internal static class TypePropertyCache
    {
        // A weak table, so a cached type from a collectible AssemblyLoadContext does not keep that context
        // alive. Lazy makes the reflection run once per type even when threads race on the first lookup.
        private static readonly ConditionalWeakTable<Type, Lazy<TypeProperties>> Cache = new();

        private static int _reflectionCount;

        /// <summary>
        /// How many times the cache has reflected over a type, that is, how many lookups missed. Tests read it
        /// to prove that a second lookup for the same type is a hit.
        /// </summary>
        internal static int ReflectionCount => Volatile.Read(ref _reflectionCount);

        /// <summary>
        /// The readable, non-indexer properties of <paramref name="type"/>, in the order
        /// <see cref="Type.GetProperties()"/> returned them. Callers must not modify the array.
        /// </summary>
        internal static PropertyInfo[] GetReadableProperties([DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type type) => Get(type).Readable;

        /// <summary>
        /// The number of properties <see cref="Type.GetProperties()"/> returns for <paramref name="type"/>,
        /// unfiltered, indexers and write-only properties included.
        /// </summary>
        internal static int GetPublicPropertyCount([DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type type) => Get(type).PublicCount;

        private static TypeProperties Get([DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type type) =>
            Cache.TryGetValue(type, out var cached) ? cached.Value : Add(type);

        // Separate from Get so the hit path does not allocate the closure. The closure captures the annotated
        // parameter rather than reading the table's unannotated key, so the trimmer can see that the
        // properties Reflect asks for are kept.
        private static TypeProperties Add([DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type type) =>
            Cache.GetValue(type, _ => new Lazy<TypeProperties>(() => Reflect(type))).Value;

        private static TypeProperties Reflect([DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type type)
        {
            Interlocked.Increment(ref _reflectionCount);
            var properties = type.GetProperties();
            var readable = properties.Where(p => p.CanRead && p.GetIndexParameters().Length == 0).ToArray();
            return new TypeProperties(properties.Length, readable);
        }

        private sealed record TypeProperties(int PublicCount, PropertyInfo[] Readable);
    }
}
