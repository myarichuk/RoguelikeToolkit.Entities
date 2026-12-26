namespace RoguelikeToolkit.Entities.Factory
{
    /// <summary>
    /// A component with its template values already matched to members and converted. Creating an instance only writes them.
    /// </summary>
    internal sealed class ComponentBlueprint
    {
        private readonly Type _type;
        private readonly MemberValue[] _values;

        /// <summary>
        /// Initializes a new instance of the <see cref="ComponentBlueprint"/> class.
        /// </summary>
        /// <param name="type">type to create</param>
        /// <param name="values">values to write into each instance</param>
        public ComponentBlueprint(Type type, MemberValue[] values)
        {
            _type = type;
            _values = values;
        }

        /// <summary>
        /// Gets a value indicating whether every value is the same for each instance.
        /// </summary>
        public bool HasOnlyConstants => Array.TrueForAll(_values, value => value.Create == null);

        /// <summary>
        /// Creates a populated instance (boxed for value types).
        /// </summary>
        /// <returns>new instance that shares no mutable state with the template or other instances</returns>
        public object Create()
        {
            var instance = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(_type);
            foreach (var value in _values)
            {
                value.Member.SetValue(instance, value.Create == null ? value.Constant : value.Create());
            }

            return instance;
        }

        /// <summary>
        /// The value of one member: a constant, or a callback when each instance needs its own.
        /// </summary>
        internal readonly struct MemberValue
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="MemberValue"/> struct holding a constant.
            /// </summary>
            /// <param name="member">member to write</param>
            /// <param name="constant">immutable value</param>
            public MemberValue(ComponentMembers.Member member, object constant)
            {
                Member = member;
                Constant = constant;
                Create = null;
            }

            /// <summary>
            /// Initializes a new instance of the <see cref="MemberValue"/> struct that is created per instance.
            /// </summary>
            /// <param name="member">member to write</param>
            /// <param name="create">creates the value</param>
            public MemberValue(ComponentMembers.Member member, Func<object> create)
            {
                Member = member;
                Constant = null;
                Create = create;
            }

            /// <summary>
            /// Gets the member to write.
            /// </summary>
            public ComponentMembers.Member Member { get; }

            /// <summary>
            /// Gets the value when it is the same for every instance.
            /// </summary>
            public object? Constant { get; }

            /// <summary>
            /// Gets the callback that makes a value for one instance, or null for constants.
            /// </summary>
            public Func<object>? Create { get; }
        }
    }
}
