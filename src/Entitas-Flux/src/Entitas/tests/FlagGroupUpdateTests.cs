using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Entitas.Tests
{
    /// A context with enough groups for a flag's changes to visit only the entity's own groups (ExcludingGroups): the
    /// groups must hold what their matchers say, and raise their events, as when every group is visited.
    public class FlagGroupUpdateTests
    {
        const int ComponentCount = 12;
        const int Flag = 0;
        const int GroupCount = 90;

        sealed class Part : IComponent { }

        readonly Context<Entity> _context = new Context<Entity>(ComponentCount, () => new Entity());
        readonly List<IGroup<Entity>> _groups = new List<IGroup<Entity>>();
        readonly Random _random = new Random(7);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void GroupsHoldWhatTheirMatchersSay(bool groupsFirst)
        {
            if (groupsFirst)
                CreateGroups();

            var entities = new List<Entity>();
            for (var step = 0; step < 4000; step++)
            {
                if (!groupsFirst && step == 500)
                    CreateGroups();

                ChangeSomething(entities);
                if (step % 20 == 0)
                    AssertGroupsMatch();
            }

            AssertGroupsMatch();
        }

        [Fact]
        public void EventsAreRaisedOnceInGroupOrderWithEveryGroupUpToDate()
        {
            CreateGroups();
            var entity = _context.CreateEntity();
            for (var index = 1; index < ComponentCount; index += 2)
                entity.AddComponent(index, new Part());

            var raised = new List<int>();
            for (var i = 0; i < _groups.Count; i++)
            {
                var position = i;
                _groups[i].OnEntityRemoved += (_, changed, index, _) => Record(position, changed, index);
                _groups[i].OnEntityAdded += (_, changed, index, _) => Record(position, changed, index);
            }

            var before = Holding(entity);
            entity.AddComponent(Flag, new Part());
            var after = Holding(entity);
            Assert.Equal(Changed(before, after), raised);
            Assert.NotEmpty(raised);

            raised.Clear();
            entity.RemoveComponent(Flag);
            Assert.Equal(Changed(before, after), raised);
            Assert.Equal(before, Holding(entity));

            void Record(int position, Entity changed, int index)
            {
                Assert.Same(entity, changed);
                Assert.Equal(Flag, index);
                AssertGroupsMatch();
                raised.Add(position);
            }
        }

        [Fact]
        public void DestroyedFlaggedEntityLeavesEveryGroup()
        {
            CreateGroups();
            var entity = _context.CreateEntity();
            for (var index = 0; index < ComponentCount; index++)
                entity.AddComponent(index, new Part());

            entity.Destroy();

            Assert.All(_groups, group => Assert.Equal(0, group.count));
            Assert.Equal(0, _context.retainedEntitiesCount);
        }

        void ChangeSomething(List<Entity> entities)
        {
            if (entities.Count < 8 || _random.Next(20) == 0)
            {
                entities.Add(_context.CreateEntity());
                return;
            }

            var entity = entities[_random.Next(entities.Count)];
            if (_random.Next(60) == 0)
            {
                entity.Destroy();
                entities.Remove(entity);
                return;
            }

            var index = _random.Next(3) == 0 ? Flag : _random.Next(ComponentCount);
            if (!entity.HasComponent(index))
                entity.AddComponent(index, new Part());
            else if (_random.Next(4) == 0)
                entity.ReplaceComponent(index, new Part());
            else
                entity.RemoveComponent(index);
        }

        // Mostly groups that exclude the flag, by AllOf, AnyOf or both, and some that ask for it.
        void CreateGroups()
        {
            var random = new Random(3);
            while (_groups.Count < GroupCount)
            {
                var all = Pick(random, random.Next(0, 4));
                var any = Pick(random, random.Next(0, 3));
                IMatcher<Entity> matcher;
                if (_groups.Count % 9 == 0)
                    matcher = Matcher<Entity>.AllOf(all.Append(Flag).ToArray());
                else if (all.Length > 0 && any.Length > 0)
                    matcher = Matcher<Entity>.AllOf(all).AnyOf(any).NoneOf(Flag);
                else if (all.Length > 0)
                    matcher = Matcher<Entity>.AllOf(all).NoneOf(Flag);
                else if (any.Length > 0)
                    matcher = Matcher<Entity>.AnyOf(any).NoneOf(Flag);
                else
                    continue;

                var group = _context.GetGroup(matcher);
                if (!_groups.Contains(group))
                    _groups.Add(group);
            }
        }

        static int[] Pick(Random random, int count) =>
            Enumerable.Range(1, ComponentCount - 1).OrderBy(_ => random.Next()).Take(count).ToArray();

        List<int> Holding(Entity entity) =>
            Enumerable.Range(0, _groups.Count).Where(i => _groups[i].ContainsEntity(entity)).ToList();

        static List<int> Changed(List<int> before, List<int> after) =>
            before.Except(after).Concat(after.Except(before)).OrderBy(i => i).ToList();

        void AssertGroupsMatch()
        {
            var entities = _context.GetEntities();
            foreach (var group in _groups)
            {
                var expected = entities.Where(entity => group.matcher.Matches(entity)).OrderBy(entity => entity.creationIndex);
                Assert.Equal(expected, group.GetEntities().OrderBy(entity => entity.creationIndex));
            }
        }
    }
}
