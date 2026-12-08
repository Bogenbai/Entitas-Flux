using System;
using Entitas;
using FluentAssertions;
using Xunit;

// Contexts with more component types than Entity.DenseComponentLimit keep each entity's
// components in pages made on first use; these check that such an entity behaves exactly
// like one with a dense slot per type.
public class EntityPagedStorageTests
{
    const int ManyComponents = 300;

    readonly MyTestContext _context = new MyTestContext(ManyComponents, 0, null);

    [Fact]
    public void ComponentsInDifferentPagesAreAddedReadReplacedAndRemoved()
    {
        var entity = _context.CreateEntity();
        var first = new ComponentA();
        var far = new ComponentA();
        var last = new ComponentA();

        entity.AddComponent(3, first);
        entity.AddComponent(170, far);
        entity.AddComponent(ManyComponents - 1, last);
        entity.ReplaceComponent(170, new ComponentA());
        entity.RemoveComponent(3);

        entity.HasComponent(3).Should().BeFalse();
        entity.HasComponent(170).Should().BeTrue();
        entity.HasComponent(100).Should().BeFalse();
        entity.GetComponent(ManyComponents - 1).Should().BeSameAs(last);
        entity.HasComponents(new[] { 170, ManyComponents - 1 }).Should().BeTrue();
        entity.HasComponents(new[] { 170, 4 }).Should().BeFalse();
        entity.HasAnyComponent(new[] { 4, 5, 170 }).Should().BeTrue();
        entity.HasAnyComponent(new[] { 4, 200 }).Should().BeFalse();
    }

    [Fact]
    public void IndicesAndComponentsComeInIndexOrderWhateverTheOrderTheyWereAdded()
    {
        var entity = _context.CreateEntity();
        var components = new IComponent[] { new ComponentA(), new ComponentB(), new ComponentC() };

        entity.AddComponent(250, components[2]);
        entity.AddComponent(17, components[1]);
        entity.AddComponent(2, components[0]);

        entity.GetComponentIndices().Should().Equal(2, 17, 250);
        entity.GetComponents().Should().Equal(components);
    }

    [Fact]
    public void AnIndexPastTheLastComponentStillThrows()
    {
        var entity = _context.CreateEntity();

        entity.Invoking(e => e.HasComponent(ManyComponents)).Should().Throw<IndexOutOfRangeException>();
        entity.Invoking(e => e.HasComponent(-1)).Should().Throw<IndexOutOfRangeException>();
        entity.Invoking(e => e.AddComponent(ManyComponents + 3, new ComponentA())).Should().Throw<IndexOutOfRangeException>();
        entity.Invoking(e => e.GetComponent(ManyComponents)).Should().Throw<IndexOutOfRangeException>();
    }

    [Fact]
    public void GroupsAndAReusedEntitySeeTheSameComponents()
    {
        var group = _context.GetGroup(Matcher<TestEntity>.AllOf(5, 290).NoneOf(140));
        var entity = _context.CreateEntity();
        entity.AddComponent(5, new ComponentA());
        entity.AddComponent(290, new ComponentB());
        group.count.Should().Be(1);

        entity.AddComponent(140, new ComponentC());
        group.count.Should().Be(0);

        entity.Destroy();
        var reused = _context.CreateEntity();

        reused.Should().BeSameAs(entity);
        reused.GetComponentIndices().Should().BeEmpty();
        reused.HasComponent(140).Should().BeFalse();
    }

    [Fact]
    public void ReusingEntitiesAllocatesNoPagesOnceDestroyedOnesGaveThemBack()
    {
        long allocated = 0;

        for (var round = 0; round < 4; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var first = _context.CreateEntity();
            var second = _context.CreateEntity();
            first.AddComponent(round % 2 == 0 ? 20 : 180, ComponentHolder);
            second.AddComponent(round % 2 == 0 ? 100 : 260, ComponentHolder);
            first.Destroy();
            second.Destroy();
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        allocated.Should().Be(0);
    }

    static readonly IComponent ComponentHolder = new ComponentA();
}
