using System.Collections;

namespace RoguelikeToolkit.Entities.Components
{
    /// <summary>
    /// Tags of one spawned entity, copy-on-write over the template's tags: entities share the template's set until
    /// one of them changes its tags, and only that entity then pays for a set of its own.
    /// </summary>
    internal sealed class TagSet : ISet<string>
    {
        private HashSet<string> _tags;
        private bool _isOwned;

        /// <summary>
        /// Initializes a new instance of the <see cref="TagSet"/> class.
        /// </summary>
        /// <param name="shared">set to share; must not change afterwards</param>
        public TagSet(HashSet<string> shared) => _tags = shared;

        /// <inheritdoc />
        public int Count => _tags.Count;

        /// <inheritdoc />
        public bool IsReadOnly => false;

        /// <inheritdoc />
        public bool Contains(string item) => _tags.Contains(item);

        /// <inheritdoc />
        public void CopyTo(string[] array, int arrayIndex) => _tags.CopyTo(array, arrayIndex);

        /// <inheritdoc />
        public bool IsProperSubsetOf(IEnumerable<string> other) => _tags.IsProperSubsetOf(other);

        /// <inheritdoc />
        public bool IsProperSupersetOf(IEnumerable<string> other) => _tags.IsProperSupersetOf(other);

        /// <inheritdoc />
        public bool IsSubsetOf(IEnumerable<string> other) => _tags.IsSubsetOf(other);

        /// <inheritdoc />
        public bool IsSupersetOf(IEnumerable<string> other) => _tags.IsSupersetOf(other);

        /// <inheritdoc />
        public bool Overlaps(IEnumerable<string> other) => _tags.Overlaps(other);

        /// <inheritdoc />
        public bool SetEquals(IEnumerable<string> other) => _tags.SetEquals(other);

        /// <inheritdoc />
        public IEnumerator<string> GetEnumerator() => _tags.GetEnumerator();

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <inheritdoc />
        public bool Add(string item) => Own().Add(item);

        /// <inheritdoc />
        void ICollection<string>.Add(string item) => Own().Add(item);

        /// <inheritdoc />
        public bool Remove(string item) => Own().Remove(item);

        /// <inheritdoc />
        public void Clear() => Own().Clear();

        /// <inheritdoc />
        public void ExceptWith(IEnumerable<string> other) => Own().ExceptWith(other);

        /// <inheritdoc />
        public void IntersectWith(IEnumerable<string> other) => Own().IntersectWith(other);

        /// <inheritdoc />
        public void SymmetricExceptWith(IEnumerable<string> other) => Own().SymmetricExceptWith(other);

        /// <inheritdoc />
        public void UnionWith(IEnumerable<string> other) => Own().UnionWith(other);

        private HashSet<string> Own()
        {
            if (!_isOwned)
            {
                _tags = new HashSet<string>(_tags, _tags.Comparer);
                _isOwned = true;
            }

            return _tags;
        }
    }
}
