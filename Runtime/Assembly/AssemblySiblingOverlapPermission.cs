using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Explicit, pair-specific allowance for conservative AABB envelope overlap between two
    /// sibling modules. Bounds are expressed in the common parent's local coordinate space.
    /// This does not certify triangle-level mesh clearance.
    /// </summary>
    public sealed class AssemblySiblingOverlapPermission
    {
        public string ParentNodeId { get; private set; }
        public string FirstChildNodeId { get; private set; }
        public string SecondChildNodeId { get; private set; }
        public Bounds AllowedIntersectionBoundsInParent { get; private set; }

        internal AssemblySiblingOverlapPermission(string parentNodeId, string firstChildNodeId,
            string secondChildNodeId, Bounds allowedIntersectionBoundsInParent)
        {
            if (string.IsNullOrEmpty(parentNodeId))
                throw new ArgumentException("Sibling overlap permission requires a parent node ID.", nameof(parentNodeId));
            if (string.IsNullOrEmpty(firstChildNodeId) || string.IsNullOrEmpty(secondChildNodeId))
                throw new ArgumentException("Sibling overlap permission requires two child node IDs.");
            if (string.Equals(firstChildNodeId, secondChildNodeId, StringComparison.Ordinal))
                throw new ArgumentException("A node cannot overlap with itself.", nameof(secondChildNodeId));
            if (!AssemblyMath.IsValidBounds(allowedIntersectionBoundsInParent))
                throw new ArgumentException("Allowed sibling intersection bounds are invalid.", nameof(allowedIntersectionBoundsInParent));

            ParentNodeId = parentNodeId;
            FirstChildNodeId = firstChildNodeId;
            SecondChildNodeId = secondChildNodeId;
            AllowedIntersectionBoundsInParent = allowedIntersectionBoundsInParent;
        }

        public bool Matches(string parentNodeId, string childA, string childB)
        {
            if (!string.Equals(ParentNodeId, parentNodeId, StringComparison.Ordinal))
                return false;
            return
                (string.Equals(FirstChildNodeId, childA, StringComparison.Ordinal) &&
                 string.Equals(SecondChildNodeId, childB, StringComparison.Ordinal)) ||
                (string.Equals(FirstChildNodeId, childB, StringComparison.Ordinal) &&
                 string.Equals(SecondChildNodeId, childA, StringComparison.Ordinal));
        }
    }
}
