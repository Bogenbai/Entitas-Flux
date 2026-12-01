using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Entitas.SourceGenerator.CodeGeneration;
using Entitas.SourceGenerator.Discovery;
using Microsoft.CodeAnalysis;

namespace Entitas.SourceGenerator
{
    /// <summary>
    /// Everything generation depends on, extracted from a <see cref="Compilation"/> and
    /// compared BY VALUE.
    ///
    /// This is what makes the incremental generator incremental: Roslyn re-runs the
    /// extraction on every keystroke, but only re-runs generation when the extracted
    /// value differs. Editing a method body, a comment or an unrelated class produces an
    /// equal input, so the ~25 generators and every AddSource are skipped entirely.
    ///
    /// It must therefore hold no symbols, syntax nodes or anything else rooted in a
    /// compilation — only strings, bools and the plain data POCOs.
    /// </summary>
    public sealed class GenerationInput : IEquatable<GenerationInput>
    {
        public static readonly GenerationInput Disabled =
            new GenerationInput(false, new string[0], DefaultOptions(), new CodeGeneratorData[0], null);

        /// <summary>False when the assembly did not opt in (no Entitas reference, or no [ContextDefinition]).</summary>
        public bool Enabled { get; }

        public string[] ContextNames { get; }
        public EntitasGenerationOptions Options { get; }
        public CodeGeneratorData[] Data { get; }

        /// <summary>Set when discovery itself threw; reported as ENT0101 instead of crashing the compiler.</summary>
        public string? DiscoveryError { get; }

        /// <summary>
        /// The project's own <c>[PostConstructor]</c> methods of <c>Contexts</c>, read only when
        /// <see cref="PostConstructorCalls.Direct"/> is on (empty otherwise), sorted ordinally.
        /// </summary>
        public string[] PostConstructors { get; }

        public GenerationInput(
            bool enabled,
            string[] contextNames,
            EntitasGenerationOptions options,
            CodeGeneratorData[] data,
            string? discoveryError,
            string[]? postConstructors = null)
        {
            Enabled = enabled;
            ContextNames = contextNames;
            Options = options;
            Data = data;
            DiscoveryError = discoveryError;
            PostConstructors = postConstructors ?? new string[0];
        }

        static EntitasGenerationOptions DefaultOptions() =>
            new EntitasGenerationOptions(EntityApiStyle.Plain, false, false, VisualDebuggingStyle.EntityGameObjects, new string[0]);

        /// <summary>
        /// Walks the whole assembly: the incremental generator projects every compilation
        /// through this, and the CLIs start from it too. Only components and attributed
        /// types are snapshotted (see <see cref="EntitasDiscovery.GetRelevantTypes"/>), and
        /// files Entitas-Flux wrote itself are never read back.
        /// </summary>
        public static GenerationInput From(Compilation compilation) => From(compilation, parallel: false);

        /// <summary>
        /// <paramref name="parallel"/> snapshots types on every core. Snapshotting binds each
        /// relevant type's attributes and member types, which dominates a cold run on a fresh
        /// compilation — the CLIs, which always start cold, pass true. The source generator
        /// stays serial: inside an IDE it shares the machine with everything else, and its
        /// warm per-keystroke runs are cheap anyway.
        /// </summary>
        public static GenerationInput From(Compilation compilation, bool parallel)
        {
            var config = GenerationConfig.From(compilation);
            if (!config.Enabled)
                return Disabled;

            try
            {
                CodeGeneratorExtensions.ignoreNamespaces = config.Options.IgnoreNamespaces;
                var types = EntitasDiscovery.GetRelevantTypes(compilation, parallel);
                var snapshots = parallel
                    ? types.ToArray().AsParallel().Select(TypeSnapshot.From).ToArray()
                    : types.Select(TypeSnapshot.From).ToArray();

                return From(snapshots, config);
            }
            catch (Exception exception)
            {
                return new GenerationInput(
                    false, config.ContextNames, config.Options, new CodeGeneratorData[0], Describe(exception));
            }
        }

        public static GenerationInput From(IEnumerable<TypeSnapshot> snapshots, GenerationConfig config)
        {
            if (!config.Enabled)
                return Disabled;

            try
            {
                // Discovery reads this static (faithful to the legacy plugin).
                CodeGeneratorExtensions.ignoreNamespaces = config.Options.IgnoreNamespaces;

                // A partial type yields one snapshot per declaration, and the syntax
                // pipeline hands them over in tree order; dedupe and sort so the model is
                // the same regardless of how many parts a type has or which file changed.
                var types = snapshots
                    .GroupBy(snapshot => snapshot.FullName, StringComparer.Ordinal)
                    .Select(group => group.First())
                    .OrderBy(snapshot => snapshot.FullName, StringComparer.Ordinal)
                    .ToArray();

                var resolver = new ContextResolver(config.ContextNames, config.ExcludedByDefault);
                var result = EntitasDiscovery.Discover(types, resolver, config.Options.IgnoreNamespaces);

                var data = new List<CodeGeneratorData>();
                data.AddRange(result.Components);
                data.AddRange(result.Contexts);
                data.AddRange(result.EntityIndices);
                data.AddRange(result.Cleanups);
                data.AddRange(result.WatchedCleanups);

                return new GenerationInput(true, config.ContextNames, config.Options, data.ToArray(), null, config.PostConstructors);
            }
            catch (Exception exception)
            {
                return new GenerationInput(
                    false, config.ContextNames, config.Options, new CodeGeneratorData[0], Describe(exception));
            }
        }

        internal static string Describe(Exception exception) =>
            $"{exception.GetType().Name}: {exception.Message}";

        // -- value equality ---------------------------------------------------

        public bool Equals(GenerationInput? other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return Enabled == other.Enabled &&
                   string.Equals(DiscoveryError, other.DiscoveryError, StringComparison.Ordinal) &&
                   ContextNames.SequenceEqual(other.ContextNames, StringComparer.Ordinal) &&
                   Options.Equals(other.Options) &&
                   PostConstructors.SequenceEqual(other.PostConstructors, StringComparer.Ordinal) &&
                   DataEquals(Data, other.Data);
        }

        public override bool Equals(object? obj) => Equals(obj as GenerationInput);

        public override int GetHashCode()
        {
            var hash = Enabled ? 17 : 23;
            hash = Combine(hash, Options.GetHashCode());
            foreach (var name in ContextNames)
                hash = Combine(hash, StringComparer.Ordinal.GetHashCode(name));

            // The data array is large; its length plus each entry's key count is a cheap
            // and stable discriminator — Equals does the exact comparison.
            hash = Combine(hash, Data.Length);
            foreach (var data in Data)
                hash = Combine(hash, data.Count);

            return hash;
        }

        static int Combine(int hash, int value) => unchecked(hash * 31 + value);

        static bool DataEquals(CodeGeneratorData[] left, CodeGeneratorData[] right)
        {
            if (left.Length != right.Length)
                return false;

            for (var i = 0; i < left.Length; i++)
            {
                if (!DataEquals(left[i], right[i]))
                    return false;
            }

            return true;
        }

        static bool DataEquals(CodeGeneratorData left, CodeGeneratorData right)
        {
            if (left.GetType() != right.GetType() || left.Count != right.Count)
                return false;

            foreach (var entry in left)
            {
                if (!right.TryGetValue(entry.Key, out var other) || !ValueEquals(entry.Value, other))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Data values are strings, bools, enums and arrays of the plain POCOs, so a
        /// recursive elementwise comparison covers every case the providers produce.
        /// </summary>
        static bool ValueEquals(object? left, object? right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left is null || right is null)
                return false;

            if (left is string leftString && right is string rightString)
                return string.Equals(leftString, rightString, StringComparison.Ordinal);

            if (left is Array leftArray && right is Array rightArray)
            {
                if (leftArray.Length != rightArray.Length)
                    return false;

                var leftItems = (IList)leftArray;
                var rightItems = (IList)rightArray;
                for (var i = 0; i < leftItems.Count; i++)
                {
                    if (!ValueEquals(leftItems[i], rightItems[i]))
                        return false;
                }

                return true;
            }

            if (left is CodeGeneratorData leftData && right is CodeGeneratorData rightData)
                return DataEquals(leftData, rightData);

            return left.Equals(right);
        }
    }

    /// <summary>
    /// The assembly-level half of the input: whether this assembly opted in, its
    /// contexts and its generation options. Cheap to recompute and compared by value, so
    /// it does not by itself invalidate anything downstream.
    /// </summary>
    public sealed class GenerationConfig : IEquatable<GenerationConfig>
    {
        public static readonly GenerationConfig Disabled = new GenerationConfig(
            false, new string[0], new EntitasGenerationOptions(EntityApiStyle.Plain, false, false, VisualDebuggingStyle.EntityGameObjects, new string[0]));

        public bool Enabled { get; }
        public string[] ContextNames { get; }
        public EntitasGenerationOptions Options { get; }

        /// <summary>See <see cref="GenerationInput.PostConstructors"/>.</summary>
        public string[] PostConstructors { get; }

        /// <summary>See <see cref="ContextResolver.ExcludedByDefault"/>.</summary>
        public string[] ExcludedByDefault { get; }

        public GenerationConfig(
            bool enabled,
            string[] contextNames,
            EntitasGenerationOptions options,
            string[]? postConstructors = null,
            string[]? excludedByDefault = null)
        {
            Enabled = enabled;
            ContextNames = contextNames;
            Options = options;
            PostConstructors = postConstructors ?? new string[0];
            ExcludedByDefault = excludedByDefault ?? contextNames.Select(_ => string.Empty).ToArray();
        }

        public static GenerationConfig From(Compilation compilation)
        {
            // Opt-in guard: must reference Entitas AND declare at least one context.
            if (compilation.GetTypeByMetadataName(WellKnownTypes.ComponentInterface) is null)
                return Disabled;

            var resolver = ContextResolver.FromCompilation(compilation);
            var contextNames = resolver.ContextNames;
            if (contextNames.Length == 0)
                return Disabled;

            var options = EntitasGenerators.ReadOptions(compilation);
            var postConstructors = options.PostConstructors == PostConstructorCalls.Direct
                ? DirectPostConstructors.Declared(compilation)
                : new string[0];

            return new GenerationConfig(true, contextNames, options, postConstructors, resolver.ExcludedByDefault);
        }

        public bool Equals(GenerationConfig? other) =>
            other != null &&
            Enabled == other.Enabled &&
            ContextNames.SequenceEqual(other.ContextNames, StringComparer.Ordinal) &&
            Options.Equals(other.Options) &&
            PostConstructors.SequenceEqual(other.PostConstructors, StringComparer.Ordinal) &&
            ExcludedByDefault.SequenceEqual(other.ExcludedByDefault, StringComparer.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as GenerationConfig);

        public override int GetHashCode()
        {
            var hash = Enabled ? 17 : 23;
            hash = unchecked(hash * 31 + Options.GetHashCode());
            foreach (var name in ContextNames)
                hash = unchecked(hash * 31 + StringComparer.Ordinal.GetHashCode(name));

            return hash;
        }
    }

    /// <summary>Generated sources plus anything the run wants to tell the user about.</summary>
    public sealed class GenerationResult
    {
        public static readonly GenerationResult Empty =
            new GenerationResult(new GeneratedSource[0], new Diagnostic[0]);

        public IReadOnlyList<GeneratedSource> Sources { get; }
        public IReadOnlyList<Diagnostic> Diagnostics { get; }

        public GenerationResult(IReadOnlyList<GeneratedSource> sources, IReadOnlyList<Diagnostic> diagnostics)
        {
            Sources = sources;
            Diagnostics = diagnostics;
        }
    }

    /// <summary>
    /// Diagnostics the generation pipeline reports. Generation used to swallow every
    /// exception, which surfaced as hundreds of unexplained CS1061s in user code — a
    /// failure now says which generator failed and why.
    /// </summary>
    public static class EntitasDiagnostics
    {
        public const string GeneratorFailedId = "ENT0100";
        public const string DiscoveryFailedId = "ENT0101";
        public const string StaleGeneratedFilesId = "ENT0004";
        public const string LeftoverGeneratedFilesId = "ENT0005";

        static readonly DiagnosticDescriptor GeneratorFailedRule = new DiagnosticDescriptor(
            GeneratorFailedId,
            "Entitas generator failed",
            "The Entitas generator '{0}' failed and produced no code: {1}. The API it generates will be missing.",
            "Entitas",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        static readonly DiagnosticDescriptor DiscoveryFailedRule = new DiagnosticDescriptor(
            DiscoveryFailedId,
            "Entitas discovery failed",
            "Entitas could not build its data model from this assembly: {0}. No code was generated.",
            "Entitas",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        static readonly DiagnosticDescriptor StaleGeneratedFilesRule = new DiagnosticDescriptor(
            StaleGeneratedFilesId,
            "Entitas generated files are out of date",
            "Entitas generated files are out of date: {0}. Regenerate them with Tools > Entitas > Generate in Unity, or run entitas-gen.",
            "Entitas",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        static readonly DiagnosticDescriptor LeftoverGeneratedFilesRule = new DiagnosticDescriptor(
            LeftoverGeneratedFilesId,
            "Entitas generated files left over",
            "{0} files written by Entitas-Flux are still in this assembly ({1}), but it generates with the source generator. " +
            "It stands down until they are gone, or every type would be defined twice — delete them (Tools > Entitas > Generate does), " +
            "or set [assembly: EntitasGeneration(Output = GenerationOutput.Files)] to keep using them.",
            "Entitas",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static Diagnostic StaleGeneratedFiles(string description) =>
            Diagnostic.Create(StaleGeneratedFilesRule, Location.None, description);

        public static Diagnostic LeftoverGeneratedFiles(int count, string directory) =>
            Diagnostic.Create(LeftoverGeneratedFilesRule, Location.None, count, directory);

        public static Diagnostic GeneratorFailed(string generatorName, string reason) =>
            Diagnostic.Create(GeneratorFailedRule, Location.None, generatorName, reason);

        public static Diagnostic DiscoveryFailed(string reason) =>
            Diagnostic.Create(DiscoveryFailedRule, Location.None, reason);
    }
}
