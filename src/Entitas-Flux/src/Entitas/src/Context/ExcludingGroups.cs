using System;
using System.Collections.Generic;

namespace Entitas
{
    /// <summary>
    /// The groups a component index matters to, found by the components an entity has: a group that only excludes the
    /// index (NoneOf) can hold an entity only when the entity has one of the components it asks for, so a change of an
    /// exclude-by-default flag, which sits in every group's NoneOf, visits the entity's own groups instead of all.
    /// Groups are named by their position in the index's group list.
    /// </summary>
    sealed class ExcludingGroups
    {
        /// Below this many groups walking them all is as cheap.
        public const int MinimumGroups = 32;

        readonly List<int>[] _byComponent;

        public ExcludingGroups(int totalComponents)
        {
            _byComponent = new List<int>[totalComponents];
        }

        /// Groups to visit whatever the entity has: they include the index, or ask for no component.
        public List<int> Always { get; } = new List<int>();

        /// Groups an entity can be in only with component <paramref name="component"/>; null when there are none.
        public List<int> WithComponent(int component) => _byComponent[component];

        public void Add(int position, int[] allOf, int[] anyOf, bool excludedOnly)
        {
            if (excludedOnly && allOf != null && allOf.Length > 0)
            {
                // One of them is enough to find it; the one naming the fewest groups keeps the lists short.
                var rarest = allOf[0];
                for (var i = 1; i < allOf.Length; i++)
                    if (CountOf(allOf[i]) < CountOf(rarest))
                        rarest = allOf[i];

                AddTo(rarest, position);
            }
            else if (excludedOnly && anyOf != null && anyOf.Length > 0)
            {
                for (var i = 0; i < anyOf.Length; i++)
                    AddTo(anyOf[i], position);
            }
            else
            {
                Always.Add(position);
            }
        }

        int CountOf(int component) => _byComponent[component]?.Count ?? 0;

        void AddTo(int component, int position)
        {
            if (_byComponent[component] == null)
                _byComponent[component] = new List<int>();

            _byComponent[component].Add(position);
        }
    }

    /// <summary>An event to raise for the group at <see cref="Position"/> once every group is up to date.</summary>
    readonly struct PendingGroupEvent<TEntity> where TEntity : class, IEntity
    {
        public readonly int Position;
        public readonly GroupChanged<TEntity> Changed;

        public PendingGroupEvent(int position, GroupChanged<TEntity> changed)
        {
            Position = position;
            Changed = changed;
        }
    }

    sealed class PendingGroupEventOrder<TEntity> : IComparer<PendingGroupEvent<TEntity>> where TEntity : class, IEntity
    {
        public static readonly PendingGroupEventOrder<TEntity> Instance = new PendingGroupEventOrder<TEntity>();

        public int Compare(PendingGroupEvent<TEntity> x, PendingGroupEvent<TEntity> y) => x.Position.CompareTo(y.Position);
    }
}
