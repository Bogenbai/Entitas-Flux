using FluentAssertions;
using Xunit;

namespace Entitas.Tests
{
    public class MatcherExclusionTests
    {
        [Fact]
        public void ExcludeByDefaultAddsTheComponentToNoneOf()
        {
            var matcher = ((Matcher<TestEntity>)Matcher<TestEntity>.AllOf(CID.ComponentA)).ExcludeByDefault(CID.ComponentC);

            matcher.noneOfIndices.Should().Equal(CID.ComponentC);
            matcher.indices.Should().Equal(CID.ComponentA, CID.ComponentC);
            matcher.excludesByDefault.Should().BeTrue();
        }

        [Fact]
        public void ExplicitNoneOfKeepsTheDefaultExclusion()
        {
            var matcher = ((Matcher<TestEntity>)Matcher<TestEntity>.AllOf(CID.ComponentA)).ExcludeByDefault(CID.ComponentC);

            matcher.NoneOf(CID.ComponentB);

            matcher.noneOfIndices.Should().Equal(CID.ComponentB, CID.ComponentC);
        }

        [Fact]
        public void NamingTheExcludedComponentIncludesIt()
        {
            var matcher = ((Matcher<TestEntity>)Matcher<TestEntity>.AllOf(CID.ComponentA, CID.ComponentC)).ExcludeByDefault(CID.ComponentC);

            matcher.noneOfIndices.Should().BeNull();
            matcher.excludesByDefault.Should().BeFalse();
        }

        [Fact]
        public void IncludeExcludedReturnsACopyWithoutTheExclusion()
        {
            var matcher = ((Matcher<TestEntity>)Matcher<TestEntity>.AllOf(CID.ComponentA)).ExcludeByDefault(CID.ComponentC);

            var included = (Matcher<TestEntity>)((IAllOfMatcher<TestEntity>)matcher).IncludeExcluded();

            included.noneOfIndices.Should().BeNull();
            matcher.noneOfIndices.Should().Equal(CID.ComponentC);
            included.Should().NotBe(matcher);
        }

        [Fact]
        public void AnExcludingSingleComponentMatcherMergesAsOneIndex()
        {
            var single = ((Matcher<TestEntity>)Matcher<TestEntity>.AllOf(CID.ComponentA)).ExcludeByDefault(CID.ComponentC);

            var merged = Matcher<TestEntity>.AllOf(single, Matcher<TestEntity>.AllOf(CID.ComponentB));

            merged.allOfIndices.Should().Equal(CID.ComponentA, CID.ComponentB);
        }
    }
}
