using System;
using System.Linq;
using FluentAssertions;
using Xunit;

namespace Entitas.SourceGenerator.Tests
{
    /// <summary>
    /// <c>ContextDefinition("Game", ExcludeByDefault = "Disabled")</c>: every generated matcher leaves out
    /// entities with <c>Disabled</c> unless it names it or calls <c>IncludeExcluded()</c>; generated
    /// cleanup systems and entity indices still see them. Without the option nothing changes.
    /// </summary>
    public class ExcludeByDefaultTests
    {
        const string Source = @"using System.Collections.Generic;
using Entitas;
using Entitas.CodeGeneration.Attributes;
[assembly: ContextDefinition(""Game""${Option})]
[Game] public sealed class DisabledComponent : IComponent { }
[Game] public sealed class EnemyComponent : IComponent { }
[Game] public sealed class BossComponent : IComponent { }
[Game, Cleanup(CleanupMode.RemoveComponent)] public sealed class HitComponent : IComponent { }
[Game, Watched] public sealed class HealthComponent : IComponent { public int value; }
[Game] public sealed class IdComponent : IComponent { [PrimaryEntityIndex] public string value; }

public static class Probe {
    public static string Run() {
        var contexts = new Contexts();
        var game = contexts.game;
        var active = game.CreateEntity();
        active.isEnemy = true;
        var disabled = game.CreateEntity();
        disabled.isEnemy = true;
        disabled.isDisabled = true;
        disabled.AddId(""off"");

        var results = new List<string>();
        results.Add(""single "" + game.GetGroup(GameMatcher.Enemy).count);
        results.Add(""allOf "" + game.GetGroup(GameMatcher.AllOf(GameMatcher.Enemy)).count);
        results.Add(""anyOf "" + game.GetGroup(GameMatcher.AnyOf(GameMatcher.Enemy, GameMatcher.Boss)).count);
        results.Add(""noneOf "" + game.GetGroup(GameMatcher.AllOf(GameMatcher.Enemy).NoneOf(GameMatcher.Boss)).count);
        results.Add(""named "" + game.GetGroup(GameMatcher.AllOf(GameMatcher.Enemy, GameMatcher.Disabled)).count);
        results.Add(""included "" + game.GetGroup(GameMatcher.AllOf(GameMatcher.Enemy).IncludeExcluded()).count);
        results.Add(""includedSingle "" + game.GetGroup(GameMatcher.Enemy.IncludeExcluded()).count);
        results.Add(""sharedUntouched "" + game.GetGroup(GameMatcher.Enemy).count);

        var enemies = game.GetGroup(GameMatcher.AllOf(GameMatcher.Enemy));
        disabled.isDisabled = false;
        results.Add(""reenabled "" + enemies.count);
        disabled.isDisabled = true;
        results.Add(""disabledAgain "" + enemies.count);

        var collector = game.CreateCollector(GameMatcher.Health.Added());
        disabled.AddHealth(3);
        results.Add(""collected "" + collector.count);

        disabled.isHit = true;
        disabled.ReplaceHealth(4);
        var systems = new Feature(""cleanup"");
        systems.Add(new RemoveHitGameSystem(contexts));
        systems.Add(new RemoveHealthChangedGameSystem(contexts));
        systems.Cleanup();
        results.Add(""hitCleaned "" + disabled.isHit);
        results.Add(""changedCleaned "" + disabled.isHealthChanged);
        results.Add(""index "" + (game.GetEntityWithId(""off"") == disabled));
        return string.Join("","", results);
    }
}
";

        const string Option = @", ExcludeByDefault = ""Disabled""";

        [Theory, MemberData(nameof(OutputModes.Both), MemberType = typeof(OutputModes))]
        public void Groups_skip_excluded_entities_unless_the_matcher_opts_in(Output output)
        {
            var results = Run(nameof(Groups_skip_excluded_entities_unless_the_matcher_opts_in) + output, Source.Replace("${Option}", Option), output);

            results.Should().Equal(
                "single 1",
                "allOf 1",
                "anyOf 1",
                "noneOf 1",
                "named 1",
                "included 2",
                "includedSingle 2",
                "sharedUntouched 1",
                "reenabled 2",
                "disabledAgain 1",
                "collected 0",
                "hitCleaned False",
                "changedCleaned False",
                "index True");
        }

        [Fact]
        public void Without_the_option_groups_hold_every_entity()
        {
            var results = Run(nameof(Without_the_option_groups_hold_every_entity), Source.Replace("${Option}", ""), Output.SourceGenerator);

            results.Take(4).Should().Equal("single 2", "allOf 2", "anyOf 2", "noneOf 2");
        }

        [Fact]
        public void Without_the_option_the_generated_matchers_are_unchanged()
        {
            var compilation = OutputModes.Compile("NoExclusion", ("Test.cs", Source.Replace("${Option}", "")));

            var generated = EntitasGenerators.Generate(compilation);

            generated.Should().NotContain(file => file.Content.Contains("ExcludeByDefault") || file.Content.Contains("IncludeExcluded"));
        }

        static string[] Run(string name, string source, Output output)
        {
            var assembly = OutputModes.Load(OutputModes.Build(name, source, output));
            var result = (string)assembly.GetType("Probe")!.GetMethod("Run")!.Invoke(null, null)!;

            return result.Split(',');
        }
    }
}
