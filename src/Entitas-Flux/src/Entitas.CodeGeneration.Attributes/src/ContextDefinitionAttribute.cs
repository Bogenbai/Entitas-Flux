using System;

namespace Entitas.CodeGeneration.Attributes
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class ContextDefinitionAttribute : Attribute
    {
        public readonly string contextName;

        /// <summary>
        /// Name of a component of this context (a flag such as <c>"Disabled"</c>) that the generated
        /// matchers leave out by default: <c>GameMatcher.AllOf/AnyOf</c> and every component matcher
        /// get <c>NoneOf(that component)</c>, so groups skip such entities unless the matcher names
        /// the component itself or calls <c>IncludeExcluded()</c>. Empty: no default exclusion.
        /// </summary>
        public string ExcludeByDefault { get; set; } = "";

        public ContextDefinitionAttribute(string contextName)
        {
            this.contextName = contextName;
        }
    }
}
