namespace Entitas
{
    /// <summary>
    /// Exclude-by-default: a context option (<c>ContextDefinition("Game", ExcludeByDefault = "Disabled")</c>)
    /// makes the generated <c>GameMatcher.AllOf/AnyOf</c> and component matchers add
    /// <c>NoneOf(Disabled)</c> to every matcher. A matcher that names the component in its
    /// AllOf or AnyOf keeps it; <see cref="MatcherExclusion.IncludeExcluded{TEntity}(IAllOfMatcher{TEntity})"/>
    /// drops the exclusion on a copy.
    /// </summary>
    public partial class Matcher<TEntity>
    {
        /// <summary>The component index this matcher leaves out by default, or -1.</summary>
        public int excludedByDefaultIndex => _excludedByDefaultIndex;

        /// <summary>True while the default exclusion is part of <see cref="noneOfIndices"/>.</summary>
        public bool excludesByDefault => _excludesByDefault;

        int _excludedByDefaultIndex = -1;
        bool _excludesByDefault;
        int[] _explicitNoneOfIndices;

        /// <summary>Called by generated matchers: leave out entities with this component unless the
        /// matcher names it itself. Returns this matcher.</summary>
        public Matcher<TEntity> ExcludeByDefault(int index)
        {
            _excludedByDefaultIndex = index;
            applyDefaultExclusion();
            return this;
        }

        internal Matcher<TEntity> CopyWithoutDefaultExclusion()
        {
            if (_excludedByDefaultIndex < 0)
                return this;

            var copy = new Matcher<TEntity>
            {
                _allOfIndices = _allOfIndices,
                _anyOfIndices = _anyOfIndices,
                _explicitNoneOfIndices = _explicitNoneOfIndices,
                _noneOfIndices = _explicitNoneOfIndices,
                componentNames = componentNames
            };
            return copy;
        }

        /// <summary>The indices this matcher was built from, without the default exclusion.</summary>
        internal int[] ownIndices => _excludedByDefaultIndex < 0
            ? indices
            : mergeIndices(_allOfIndices, _anyOfIndices, _explicitNoneOfIndices);

        void applyDefaultExclusion()
        {
            _excludesByDefault = isDefaultExclusionNeeded();
            _noneOfIndices = _excludesByDefault
                ? mergeIndices(_explicitNoneOfIndices, new[] { _excludedByDefaultIndex }, null)
                : _explicitNoneOfIndices;

            _indices = null;
            _isHashCached = false;
            _toStringCache = null;
        }

        bool isDefaultExclusionNeeded()
        {
            if (_excludedByDefaultIndex < 0)
                return false;

            return !contains(_allOfIndices, _excludedByDefaultIndex)
                   && !contains(_anyOfIndices, _excludedByDefaultIndex)
                   && !contains(_explicitNoneOfIndices, _excludedByDefaultIndex);
        }

        static bool contains(int[] indices, int index)
        {
            if (indices == null)
                return false;

            for (var i = 0; i < indices.Length; i++)
                if (indices[i] == index)
                    return true;

            return false;
        }
    }

    public static class MatcherExclusion
    {
        /// <summary>A copy of the matcher without its context's default exclusion: its group also holds
        /// entities that have the excluded component. Matchers of contexts without one come back as they are.</summary>
        public static IAllOfMatcher<TEntity> IncludeExcluded<TEntity>(this IAllOfMatcher<TEntity> matcher)
            where TEntity : class, IEntity => matcher is Matcher<TEntity> m ? m.CopyWithoutDefaultExclusion() : matcher;

        public static IAnyOfMatcher<TEntity> IncludeExcluded<TEntity>(this IAnyOfMatcher<TEntity> matcher)
            where TEntity : class, IEntity => matcher is Matcher<TEntity> m ? m.CopyWithoutDefaultExclusion() : matcher;

        public static INoneOfMatcher<TEntity> IncludeExcluded<TEntity>(this INoneOfMatcher<TEntity> matcher)
            where TEntity : class, IEntity => matcher is Matcher<TEntity> m ? m.CopyWithoutDefaultExclusion() : matcher;

        public static IMatcher<TEntity> IncludeExcluded<TEntity>(this IMatcher<TEntity> matcher)
            where TEntity : class, IEntity => matcher is Matcher<TEntity> m ? m.CopyWithoutDefaultExclusion() : matcher;
    }
}
