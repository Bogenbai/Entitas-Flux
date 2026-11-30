using System.IO;
using System.Linq;
using FluentAssertions;
using Xunit;

namespace Entitas.SourceGenerator.Cli.Tests
{
    /// <summary>
    /// Which way a csproj is read: Unity's listed files as they are, an SDK-style project
    /// without a listed Entitas.dll through MSBuild.
    /// </summary>
    public class ProjectLoaderTests
    {
        static readonly string EntitasDll = typeof(Entitas.IComponent).Assembly.Location;

        [Fact]
        public void A_unity_csproj_is_read_as_it_lists_its_files()
        {
            using var project = new UnityProjectFixture();
            project.Write("Assets/Code/Components.cs", "public class A { }");
            project.Write("Assembly-CSharp.csproj",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Project ToolsVersion=\"4.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n" +
                "<ItemGroup><Compile Include=\"Assets\\Code\\Components.cs\" /><Reference Include=\"Entitas\"><HintPath>" + EntitasDll + "</HintPath></Reference></ItemGroup>\n" +
                "<PropertyGroup><DefineConstants>UNITY_EDITOR;DEBUG</DefineConstants><LangVersion>9.0</LangVersion></PropertyGroup>\n</Project>\n");

            var info = ProjectLoader.ParseProject(project.PathOf("Assembly-CSharp.csproj"));

            ProjectLoader.IsSdkStyle(project.PathOf("Assembly-CSharp.csproj")).Should().BeFalse();
            info.SourceFiles.Should().ContainSingle().Which.Should().EndWith("Components.cs");
            info.References.Should().Equal(EntitasDll);
            info.Defines.Should().Equal("UNITY_EDITOR", "DEBUG");
            info.LanguageVersion.Should().Be("9.0");
        }

        [Fact]
        public void An_sdk_style_csproj_that_lists_entitas_is_still_read_as_listed()
        {
            using var project = new UnityProjectFixture();
            project.Write("Assets/Code/Components.cs", "public class A { }");
            project.Write("Assembly-CSharp.csproj",
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n" +
                "<PropertyGroup><EnableDefaultItems>false</EnableDefaultItems><DefineConstants>UNITY_2022</DefineConstants></PropertyGroup>\n" +
                "<ItemGroup><Compile Include=\"Assets/Code/Components.cs\" /><Reference Include=\"Entitas\"><HintPath>" + EntitasDll + "</HintPath></Reference></ItemGroup>\n" +
                "</Project>\n");

            var info = ProjectLoader.ParseProject(project.PathOf("Assembly-CSharp.csproj"));

            info.Should().BeEquivalentTo(ProjectLoader.ParseListedProject(project.PathOf("Assembly-CSharp.csproj")));
            info.Defines.Should().Equal("UNITY_2022");
        }

        [Fact]
        public void An_sdk_style_project_without_a_listed_entitas_is_evaluated_by_msbuild()
        {
            using var project = new UnityProjectFixture();
            project.Write("Game/Components.cs", "public class A { }");
            project.Write("Game/Linked/Shared.cs", "public class B { }");
            project.Write("Game/Game.csproj",
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n" +
                "<PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><ImplicitUsings>enable</ImplicitUsings><DefineConstants>$(DefineConstants);MY_GAME</DefineConstants></PropertyGroup>\n" +
                "</Project>\n");

            var info = ProjectLoader.ParseProject(project.PathOf("Game/Game.csproj"));

            ProjectLoader.IsSdkStyle(project.PathOf("Game/Game.csproj")).Should().BeTrue();
            info.SourceFiles.Select(Path.GetFileName).Should().Contain(new[] { "Components.cs", "Shared.cs", "Game.GlobalUsings.g.cs" });
            info.References.Should().Contain(path => Path.GetFileName(path) == "System.Runtime.dll");
            info.Defines.Should().Contain("MY_GAME");
        }
    }
}
