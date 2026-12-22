using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace Entitas
{
    /// Use context.CreateEntity() to create a new entity and
    /// entity.Destroy() to destroy it.
    /// You can add, replace and remove IComponent to an entity.
    public class Entity : IEntity
    {
        /// Occurs when a component gets added.
        /// All event handlers will be removed when
        /// the entity gets destroyed by the context.
        public event EntityComponentChanged OnComponentAdded;

        /// Occurs when a component gets removed.
        /// All event handlers will be removed when
        /// the entity gets destroyed by the context.
        public event EntityComponentChanged OnComponentRemoved;

        /// Occurs when a component gets replaced.
        /// All event handlers will be removed when
        /// the entity gets destroyed by the context.
        public event EntityComponentReplaced OnComponentReplaced;

        /// Occurs when an entity gets released and is not retained anymore.
        /// All event handlers will be removed when
        /// the entity gets destroyed by the context.
        public event EntityEvent OnEntityReleased;

        /// Occurs when calling entity.Destroy().
        /// All event handlers will be removed when
        /// the entity gets destroyed by the context.
        public event EntityEvent OnDestroyEntity;

        /// The total amount of components an entity can possibly have.
        public int totalComponents => _totalComponents;

        /// Each entity has its own unique creationIndex which will be set by
        /// the context when you create the entity.
        public int creationIndex => _creationIndex;

        /// The context manages the state of an entity.
        /// Active entities are enabled, destroyed entities are not.
        public bool isEnabled => _isEnabled;

        /// componentPools is set by the context which created the entity and
        /// is used to reuse removed components.
        /// Removed components will be pushed to the componentPool.
        /// Use entity.CreateComponent(index, type) to get a new or
        /// reusable component from the componentPool.
        /// Use entity.GetComponentPool(index) to get a componentPool for
        /// a specific component index.
        public Stack<IComponent>[] componentPools => _componentPools;

        /// The contextInfo is set by the context which created the entity and
        /// contains information about the context.
        /// It's used to provide better error messages.
        public ContextInfo contextInfo => _contextInfo;

        /// Automatic Entity Reference Counting (AERC)
        /// is used internally to prevent pooling retained entities.
        /// If you use retain manually you also have to
        /// release it manually at some point.
        public IAERC aerc => _aerc;

        List<IComponent> _componentBuffer;
        List<int> _indexBuffer;

        int _creationIndex;
        bool _isEnabled;

        int _totalComponents;
        // Components live in a struct wrapper rather than an IComponent[] on purpose.
        // Arrays of a reference type are covariant, so every `array[i] = component` goes
        // through the JIT's StelemRef helper to type-check the store at runtime — which
        // the profiler showed eating a fifth of the time spent changing components.
        // Writing into a field of a struct element is a plain store with a write barrier
        // and no type check.
        //
        // A context with many component types (a big game has hundreds, most entities a
        // dozen) would give every entity a slot per type, kilobytes each. So past
        // DenseComponentLimit the slots come in _pages of PageSize, a page made when a
        // component of it is first added, and _components stays null; smaller contexts keep
        // the one dense array and never look at _pages. A destroyed entity gives its full
        // pages back to a pool its context's entities share (keyed by the context's component
        // pools), so reusing entities allocates no pages once the pool holds enough.
        ComponentSlot[] _components;
        ComponentSlot[][] _pages;
        Stack<ComponentSlot[]> _pagePool;

        static readonly ConditionalWeakTable<Stack<IComponent>[], Stack<ComponentSlot[]>> _pagePools =
            new ConditionalWeakTable<Stack<IComponent>[], Stack<ComponentSlot[]>>();

        const int DenseComponentLimit = 64;
        const int PageShift = 4;
        const int PageSize = 1 << PageShift;
        const int PageMask = PageSize - 1;

        // Dense, per-context index of this entity OBJECT — unlike creationIndex it is
        // assigned once and survives reuse, so it stays bounded by the peak number of
        // live entities. Groups use it to address a flat array instead of hashing.
        int _denseIndex = -1;

        // Entities created through a context get a dense per-context index; one created
        // directly (tests, tools) still needs an index that no other entity shares, so it
        // falls back to a global counter. A group only ever sees entities of one context,
        // so the two schemes never mix inside one group.
        static int _fallbackDenseIndexCounter;

        // Compact list of indices that currently hold a component. Lets
        // RemoveAllComponents / destroy run in O(component count) instead of
        // O(totalComponents), which matters a lot for contexts with many
        // component types and sparse, churn-heavy entities (e.g. collisions).
        int[] _activeComponentIndices;
        int _activeComponentCount;

        /// The number of components the entity has.
        internal int activeComponentCount => _activeComponentCount;

        /// The indices of the components the entity has, unordered; the first activeComponentCount entries.
        internal int[] activeComponentIndices => _activeComponentIndices;

        Stack<IComponent>[] _componentPools;
        ContextInfo _contextInfo;
        IAERC _aerc;

        IComponent[] _componentsCache;
        int[] _componentIndicesCache;
        string _toStringCache;
        StringBuilder _toStringBuilder;

        public void Initialize(int creationIndex, int totalComponents, Stack<IComponent>[] componentPools, ContextInfo contextInfo = null, IAERC aerc = null)
        {
            Reactivate(creationIndex);

            _totalComponents = totalComponents;
            if (totalComponents <= DenseComponentLimit)
            {
                _components = new ComponentSlot[totalComponents];
                _pages = null;
            }
            else
            {
                _components = null;
                _pages = new ComponentSlot[(totalComponents + PageMask) >> PageShift][];
                _pagePool = componentPools == null ? new Stack<ComponentSlot[]>() : _pagePools.GetValue(componentPools, _ => new Stack<ComponentSlot[]>());
            }
            _activeComponentIndices = new int[8];
            _activeComponentCount = 0;
            _componentPools = componentPools;

            _denseIndex = _fallbackDenseIndexCounter++;
            _contextInfo = contextInfo ?? createDefaultContextInfo();
            _aerc = aerc ?? new SafeAERC(this);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        IComponent componentAt(int index)
        {
            var components = _components;
            if (components != null)
                return components[index].Value;

            var page = _pages[index >> PageShift];
            if (page == null)
                return checkUnmadePage(index);

            return page[index & PageMask].Value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        IComponent checkUnmadePage(int index)
        {
            if ((uint)index >= (uint)_totalComponents)
                throw new IndexOutOfRangeException();

            return null;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        ref ComponentSlot slotAt(int index)
        {
            var components = _components;
            if (components != null)
                return ref components[index];

            return ref _pages[index >> PageShift][index & PageMask];
        }

        ref ComponentSlot slotForNewComponent(int index)
        {
            var components = _components;
            if (components != null)
                return ref components[index];

            var pageIndex = index >> PageShift;
            var page = _pages[pageIndex];
            if (page == null)
            {
                var length = Math.Min(PageSize, _totalComponents - (pageIndex << PageShift));
                page = length == PageSize && _pagePool.Count > 0 ? _pagePool.Pop() : new ComponentSlot[length];
                _pages[pageIndex] = page;
            }

            return ref page[index & PageMask];
        }

        ContextInfo createDefaultContextInfo()
        {
            var componentNames = new string[totalComponents];
            for (var i = 0; i < componentNames.Length; i++)
                componentNames[i] = i.ToString();

            return new ContextInfo("No Context", componentNames, null);
        }

        /// Dense per-context index of this entity object; see _denseIndex.
        public int denseIndex => _denseIndex;

        /// Assigned by the context when the entity object is first created.
        public void AssignDenseIndex(int denseIndex) => _denseIndex = denseIndex;

        public void Reactivate(int creationIndex)
        {
            _creationIndex = creationIndex;
            _isEnabled = true;
        }

        /// Adds a component at the specified index.
        /// You can only have one component at an index.
        /// Each component type must have its own constant index.
        /// The preferred way is to use the
        /// generated methods from the code generator.
        public void AddComponent(int index, IComponent component)
        {
            if (!_isEnabled)
                throw new EntityIsNotEnabledException($"Cannot add component '{_contextInfo.componentNames[index]}' to {this}!");

            if (HasComponent(index))
                throw new EntityAlreadyHasComponentException(index,
                    $"Cannot add component '{_contextInfo.componentNames[index]}' to {this}!",
                    "You should check if an entity already has the component before adding it or use entity.ReplaceComponent()."
                );

            slotForNewComponent(index).Value = component;
            if (_activeComponentCount == _activeComponentIndices.Length)
                Array.Resize(ref _activeComponentIndices, _activeComponentCount << 1);
            _activeComponentIndices[_activeComponentCount++] = index;
            _componentsCache = null;
            _componentIndicesCache = null;
            _toStringCache = null;
            OnComponentAdded?.Invoke(this, index, component);
        }

        /// Removes a component at the specified index.
        /// You can only remove a component at an index if it exists.
        /// The preferred way is to use the
        /// generated methods from the code generator.
        public void RemoveComponent(int index)
        {
            if (!_isEnabled)
                throw new EntityIsNotEnabledException($"Cannot remove component '{_contextInfo.componentNames[index]}' from {this}!");

            if (!HasComponent(index))
                throw new EntityDoesNotHaveComponentException(index,
                    $"Cannot remove component '{_contextInfo.componentNames[index]}' from {this}!",
                    "You should check if an entity has the component before removing it.");

            replaceComponent(index, null);
        }

        /// Replaces an existing component at the specified index
        /// or adds it if it doesn't exist yet.
        /// The preferred way is to use the
        /// generated methods from the code generator.
        public void ReplaceComponent(int index, IComponent component)
        {
            if (!_isEnabled)
                throw new EntityIsNotEnabledException($"Cannot replace component '{_contextInfo.componentNames[index]}' on {this}!");

            if (HasComponent(index))
                replaceComponent(index, component);
            else if (component != null)
                AddComponent(index, component);
        }

        void replaceComponent(int index, IComponent replacement)
        {
            // TODO VD PERFORMANCE
            // _toStringCache = null;

            ref var slot = ref slotAt(index);
            var previousComponent = slot.Value;
            if (replacement != previousComponent)
            {
                slot.Value = replacement;
                _componentsCache = null;
                if (replacement != null)
                {
                    OnComponentReplaced?.Invoke(this, index, previousComponent, replacement);
                }
                else
                {
                    // Swap-remove the index from the active list. Searching from
                    // the end makes RemoveAllComponents (which removes the last
                    // active index repeatedly) O(1) per removal.
                    for (var i = _activeComponentCount - 1; i >= 0; i--)
                    {
                        if (_activeComponentIndices[i] == index)
                        {
                            _activeComponentIndices[i] = _activeComponentIndices[--_activeComponentCount];
                            break;
                        }
                    }

                    _componentIndicesCache = null;
                    _toStringCache = null;

                    OnComponentRemoved?.Invoke(this, index, previousComponent);
                }

                GetComponentPool(index).Push(previousComponent);
            }
            else
            {
                OnComponentReplaced?.Invoke(this, index, previousComponent, replacement);
            }
        }

        /// Returns a component at the specified index.
        /// You can only get a component at an index if it exists.
        /// The preferred way is to use the
        /// generated methods from the code generator.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IComponent GetComponent(int index)
        {
            var component = componentAt(index);
            if (component == null)
                throw getDoesNotHaveComponentException(index);

            return component;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        EntityDoesNotHaveComponentException getDoesNotHaveComponentException(int index) =>
            new EntityDoesNotHaveComponentException(index,
                $"Cannot get component '{_contextInfo.componentNames[index]}' from {this}!",
                "You should check if an entity has the component before getting it.");

        /// Returns all added components.
        public IComponent[] GetComponents()
        {
            if (_componentsCache == null)
            {
                _componentBuffer ??= new List<IComponent>();
                for (var i = 0; i < _totalComponents; i++)
                {
                    var component = componentAt(i);
                    if (component != null)
                        _componentBuffer.Add(component);
                }

                _componentsCache = _componentBuffer.ToArray();
                _componentBuffer.Clear();
            }

            return _componentsCache;
        }

        /// Returns all indices of added components.
        public int[] GetComponentIndices()
        {
            if (_componentIndicesCache == null)
            {
                _indexBuffer ??= new List<int>();
                for (var i = 0; i < _totalComponents; i++)
                    if (componentAt(i) != null)
                        _indexBuffer.Add(i);

                _componentIndicesCache = _indexBuffer.ToArray();
                _indexBuffer.Clear();
            }

            return _componentIndicesCache;
        }

        /// Determines whether this entity has a component
        /// at the specified index.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasComponent(int index) => componentAt(index) != null;

        /// Determines whether this entity has components
        /// at all the specified indices.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasComponents(int[] indices)
        {
            for (var i = 0; i < indices.Length; i++)
                if (componentAt(indices[i]) == null)
                    return false;

            return true;
        }

        /// Determines whether this entity has a component
        /// at any of the specified indices.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasAnyComponent(int[] indices)
        {
            for (var i = 0; i < indices.Length; i++)
                if (componentAt(indices[i]) != null)
                    return true;

            return false;
        }

        /// Removes all components.
        public void RemoveAllComponents()
        {
            _toStringCache = null;
            while (_activeComponentCount > 0)
                replaceComponent(_activeComponentIndices[_activeComponentCount - 1], null);
        }

        /// Returns the componentPool for the specified component index.
        /// componentPools is set by the context which created the entity and
        /// is used to reuse removed components.
        /// Removed components will be pushed to the componentPool.
        /// Use entity.CreateComponent(index, type) to get a new or
        /// reusable component from the componentPool.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Stack<IComponent> GetComponentPool(int index)
        {
            var componentPool = _componentPools[index];
            if (componentPool == null)
            {
                componentPool = new Stack<IComponent>();
                _componentPools[index] = componentPool;
            }

            return componentPool;
        }

        /// Returns a new or reusable component from the componentPool
        /// for the specified component index.
        public IComponent CreateComponent(int index, Type type)
        {
            var componentPool = GetComponentPool(index);
            return componentPool.Count > 0
                ? componentPool.Pop()
                : (IComponent)Activator.CreateInstance(type);
        }

        /// Returns a new or reusable component from the componentPool
        /// for the specified component index.
        public T CreateComponent<T>(int index) where T : new()
        {
            var componentPool = GetComponentPool(index);
            return componentPool.Count > 0 ? (T)componentPool.Pop() : new T();
        }

        /// Returns the number of objects that retain this entity.
        public int retainCount => _aerc.retainCount;

        /// Retains the entity. An owner can only retain the same entity once.
        /// Retain/Release is part of AERC (Automatic Entity Reference Counting)
        /// and is used internally to prevent pooling retained entities.
        /// If you use retain manually you also have to
        /// release it manually at some point.
        public void Retain(object owner)
        {
            _aerc.Retain(owner);

            // TODO VD PERFORMANCE
            // _toStringCache = null;
        }

        /// Releases the entity. An owner can only release an entity
        /// if it retains it.
        /// Retain/Release is part of AERC (Automatic Entity Reference Counting)
        /// and is used internally to prevent pooling retained entities.
        /// If you use retain manually you also have to
        /// release it manually at some point.
        public void Release(object owner)
        {
            _aerc.Release(owner);

            // TODO VD PERFORMANCE
            // _toStringCache = null;

            if (_aerc.retainCount == 0)
                OnEntityReleased?.Invoke(this);
        }

        // Dispatches OnDestroyEntity which will start the destroy process.
        public void Destroy()
        {
            if (!_isEnabled)
                throw new EntityIsNotEnabledException($"Cannot destroy {this}!");

            OnDestroyEntity?.Invoke(this);
        }

        // This method is used internally. Don't call it yourself.
        // Use entity.Destroy();
        public void InternalDestroy()
        {
            _isEnabled = false;
            RemoveAllComponents();
            returnPages();
            OnComponentAdded = null;
            OnComponentReplaced = null;
            OnComponentRemoved = null;
            OnDestroyEntity = null;
        }

        void returnPages()
        {
            if (_pages == null)
                return;

            for (var i = 0; i < _pages.Length; i++)
            {
                var page = _pages[i];
                if (page == null || page.Length != PageSize)
                    continue;

                _pagePool.Push(page);
                _pages[i] = null;
            }
        }

        // Do not call this method manually. This method is called by the context.
        public void RemoveAllOnEntityReleasedHandlers() => OnEntityReleased = null;

        /// Returns a cached string to describe the entity
        /// with the following format:
        /// Entity_{creationIndex}(*{retainCount})({list of components})
        public override string ToString()
        {
            if (_toStringCache == null)
            {
                _toStringBuilder ??= new StringBuilder();
                _toStringBuilder.Length = 0;
                _toStringBuilder
                    .Append("Entity_")
                    .Append(_creationIndex)

                    // TODO VD PERFORMANCE
//                    .Append("(*")
//                    .Append(retainCount)
//                    .Append(")")
                    .Append("(");

                const string separator = ", ";
                var components = GetComponents();
                var lastSeparator = components.Length - 1;
                for (var i = 0; i < components.Length; i++)
                {
                    var component = components[i];
                    // var type = component.GetType();

//                    var implementsToString = type.GetMethod("ToString")
//                        .DeclaringType.ImplementsInterface<IComponent>();
//                    _toStringBuilder.Append(
//                        implementsToString
//                            ? component.ToString()
//                            : type.ToCompilableString().RemoveComponentSuffix()
//                    );

                    _toStringBuilder.Append(component.ToString());

                    if (i < lastSeparator) 
                        _toStringBuilder.Append(separator);
                }

                _toStringBuilder.Append(")");
                _toStringCache = _toStringBuilder.ToString();
            }

            return _toStringCache;
        }
    }
}
