using System;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Entitas.SourceGenerator.Tests
{
    /// <summary>
    /// <c>PostConstructors = PostConstructorCalls.Direct</c>: the <c>Contexts</c> constructor calls
    /// every <c>[PostConstructor]</c> by name instead of finding them by reflection, so a trimmer
    /// cannot take entity indices away. Off by default, which must change nothing.
    /// </summary>
    public class DirectPostConstructorTests
    {
        const string Source = @"using Entitas.CodeGeneration.Attributes;
[assembly: ContextDefinition(""Game"")]
${Option}
[Game] public sealed class IdComponent : Entitas.IComponent { [PrimaryEntityIndex] public string value; }

public partial class Contexts {
    public static int helloCalls;
    public static int laterCalls;

    [PostConstructor] public void Hello() { helloCalls++; }
    [PostConstructor] public void Later() { laterCalls++; }
}
";

        const string Direct = "[assembly: EntitasGeneration(PostConstructors = PostConstructorCalls.Direct)]";

        [Fact]
        public void Default_generation_still_uses_reflection()
        {
            var contexts = GeneratedContexts(Source.Replace("${Option}", ""));

            contexts.Should().Contain("GetType().GetMethods()");
            contexts.Should().NotContain("        Hello();");
        }

        [Fact]
        public void Direct_generation_calls_each_post_constructor_by_name_in_order()
        {
            var contexts = GeneratedContexts(Source.Replace("${Option}", Direct));

            contexts.Should().NotContain("GetMethods");
            var hello = contexts.IndexOf("        Hello();", StringComparison.Ordinal);
            var indices = contexts.IndexOf("        InitializeEntityIndices();", StringComparison.Ordinal);
            var later = contexts.IndexOf("        Later();", StringComparison.Ordinal);
            hello.Should().BePositive();
            indices.Should().BeGreaterThan(hello);
            later.Should().BeGreaterThan(indices);
            contexts.Should().Contain("#if (!ENTITAS_DISABLE_VISUAL_DEBUGGING && UNITY_EDITOR)\n        InitializeContextObservers();\n#endif");
        }

        [Theory, MemberData(nameof(OutputModes.Both), MemberType = typeof(OutputModes))]
        public void Direct_contexts_have_their_indices_and_run_the_projects_post_constructors(Output output)
        {
            var assembly = OutputModes.Load(OutputModes.Build(
                nameof(Direct_contexts_have_their_indices_and_run_the_projects_post_constructors) + output, Source.Replace("${Option}", Direct), output));
            var contextsType = assembly.GetType("Contexts")!;

            dynamic contexts = Activator.CreateInstance(contextsType)!;
            dynamic entity = contexts.game.CreateEntity();
            entity.AddId("player");

            ((int)contextsType.GetField("helloCalls")!.GetValue(null)!).Should().Be(1);
            ((int)contextsType.GetField("laterCalls")!.GetValue(null)!).Should().Be(1);
            var indexName = (string)contextsType.GetField("Id")!.GetValue(null)!;
            dynamic index = contexts.game.GetEntityIndex(indexName);
            object found = index.GetEntity("player");
            found.Should().BeSameAs((object)entity);
        }

        static string GeneratedContexts(string source)
        {
            var compilation = OutputModes.Compile("DirectPostConstructors", ("Test.cs", source));

            return EntitasGenerators.Generate(compilation).Single(generated => generated.FileName == "Contexts.cs").Content;
        }
    }
}
