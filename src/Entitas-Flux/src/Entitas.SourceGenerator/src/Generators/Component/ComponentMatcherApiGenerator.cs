using System.IO;
using System.Linq;

namespace Entitas.SourceGenerator.CodeGeneration
{
    public class ComponentMatcherApiGenerator : AbstractGenerator
    {
        public override string Name => "Component (Matcher API)";

        const string TEMPLATE =
            @"public sealed partial class ${MatcherType} {

    static Entitas.IMatcher<${EntityType}> _matcher${ComponentName};

    public static Entitas.IMatcher<${EntityType}> ${ComponentName} {
        get {
            if (_matcher${ComponentName} == null) {
                var matcher = (Entitas.Matcher<${EntityType}>)Entitas.Matcher<${EntityType}>.AllOf(${Index});
                matcher.componentNames = ${componentNames};${excludeByDefault}
                _matcher${ComponentName} = matcher;
            }

            return _matcher${ComponentName};
        }
    }
}
";

        public override CodeGenFile[] Generate(CodeGeneratorData[] data)
        {
            var excludedByDefault = data.GetExcludedByDefault();
            return data
                .OfType<ComponentData>()
                .Where(d => d.ShouldGenerateIndex())
                .SelectMany(d => generate(d, excludedByDefault))
                .ToArray();
        }

        CodeGenFile[] generate(ComponentData data, System.Collections.Generic.Dictionary<string, string> excludedByDefault) => data
            .GetContextNames()
            .Select(context => generate(context, data, excludedByDefault))
            .ToArray();

        CodeGenFile generate(string contextName, ComponentData data, System.Collections.Generic.Dictionary<string, string> excludedByDefault)
        {
            var excludeByDefault = excludedByDefault.TryGetValue(contextName, out var excluded)
                ? $"\n                matcher.ExcludeByDefault({contextName}{CodeGeneratorExtensions.LOOKUP}.{excluded});"
                : "";

            var fileContent = TEMPLATE
                .Replace("${excludeByDefault}", excludeByDefault)
                .Replace("${componentNames}", $"{contextName}{CodeGeneratorExtensions.LOOKUP}.componentNames")
                .Replace(data, contextName);

            return new CodeGenFile(
                contextName + Path.DirectorySeparatorChar +
                "Components" + Path.DirectorySeparatorChar +
                data.ComponentNameWithContext(contextName).AddComponentSuffix() + ".cs",
                fileContent,
                GetType().FullName
            );
        }
    }
}
