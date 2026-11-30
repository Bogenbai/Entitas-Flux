using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Entitas.SourceGenerator.CodeGeneration;
using Microsoft.CodeAnalysis;

namespace Entitas.SourceGenerator
{
    /// <summary>
    /// <see cref="PostConstructorCalls.Direct"/>: replaces the reflection lookup in the
    /// generated <c>Contexts</c> constructor with a call per <c>[PostConstructor]</c> method,
    /// ordered by name. The methods come from two places: the generated sources themselves
    /// (entity indices, context observers — each keeping the <c>#if</c> it was generated
    /// under) and the project's own partial <c>Contexts</c> (<see cref="Declared"/>). With the
    /// option off nothing here runs, so the default output stays byte-identical.
    /// </summary>
    public static class DirectPostConstructors
    {
        const string ContextsFile = "Contexts.cs";
        const string ContextsType = "Contexts";
        const string Attribute = "[Entitas.CodeGeneration.Attributes.PostConstructor]";
        const string ReflectionStart = "        var postConstructors = System.Linq.Enumerable.Where(";
        const string ReflectionEnd = "postConstructor.Invoke(this, null);";

        static readonly Regex MethodLine = new Regex(@"^\s*public\s+(?:static\s+)?void\s+(\w+)\s*\(\s*\)", RegexOptions.Compiled);

        /// <summary>Public parameterless <c>[PostConstructor]</c> methods of <c>Contexts</c> in this compilation, sorted.</summary>
        public static string[] Declared(Compilation compilation)
        {
            if (compilation.GetTypeByMetadataName(ContextsType) is not { } contexts)
                return new string[0];

            return contexts.GetMembers()
                .OfType<IMethodSymbol>()
                .Where(method => method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 0)
                .Where(method => method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AttributeNames.PostConstructor))
                .Select(method => method.Name)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }

        public static List<GeneratedSource> Apply(List<GeneratedSource> sources, IReadOnlyList<string> declared)
        {
            var index = sources.FindIndex(source => source.FileName == ContextsFile);
            if (index < 0)
                return sources;

            var calls = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var source in sources)
                CollectGenerated(source.Content, calls);

            foreach (var name in declared)
            {
                if (!calls.ContainsKey(name))
                    calls.Add(name, null);
            }

            var contexts = sources[index];
            var replaced = Replace(contexts.Content, calls);
            if (replaced == null)
                return sources;

            var result = new List<GeneratedSource>(sources);
            result[index] = new GeneratedSource(contexts.FileName, replaced);
            return result;
        }

        static void CollectGenerated(string content, Dictionary<string, string?> calls)
        {
            var conditions = new Stack<string>();
            var lines = content.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith("#if", StringComparison.Ordinal))
                    conditions.Push(line);
                else if (line.StartsWith("#endif", StringComparison.Ordinal) && conditions.Count > 0)
                    conditions.Pop();
                else if (line == Attribute)
                {
                    for (var j = i + 1; j < lines.Length; j++)
                    {
                        if (lines[j].Trim().Length == 0)
                            continue;

                        var match = MethodLine.Match(lines[j]);
                        if (match.Success && !calls.ContainsKey(match.Groups[1].Value))
                            calls.Add(match.Groups[1].Value, conditions.Count > 0 ? conditions.Peek() : null);
                        break;
                    }
                }
            }
        }

        static string? Replace(string content, Dictionary<string, string?> calls)
        {
            var start = content.IndexOf(ReflectionStart, StringComparison.Ordinal);
            var endMarker = content.IndexOf(ReflectionEnd, start < 0 ? 0 : start, StringComparison.Ordinal);
            if (start < 0 || endMarker < 0)
                return null;

            var end = content.IndexOf('}', endMarker) + 1;
            var newline = content.Contains("\r\n") ? "\r\n" : "\n";
            var text = new StringBuilder();
            foreach (var call in calls.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (text.Length > 0)
                    text.Append(newline);

                if (call.Value != null)
                    text.Append(call.Value).Append(newline);

                text.Append("        ").Append(call.Key).Append("();");
                if (call.Value != null)
                    text.Append(newline).Append("#endif");
            }

            return content.Substring(0, start) + text + content.Substring(end);
        }
    }
}
