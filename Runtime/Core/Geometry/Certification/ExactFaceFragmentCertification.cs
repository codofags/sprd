using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactFaceFragmentCertificationStatus
    {
        Certified = 0,
        InvalidInput = 1,
        InvalidOrientation = 2,
        InvalidBoundaryLoops = 3,
        InvalidArea = 4,
        InvalidEdgeCoverage = 5
    }

    public sealed class ExactFaceFragmentCertificate
    {
        public ExactFaceFragmentCertificationStatus Status { get; private set; }
        public bool IsValid { get { return Status == ExactFaceFragmentCertificationStatus.Certified; } }
        public string Diagnostic { get; private set; }
        public int SourceFaceId { get; private set; }
        public int FragmentId { get; private set; }
        public int BoundaryLoopCount { get; private set; }
        public int BoundaryEdgeCount { get; private set; }
        public ExactRational SignedArea2 { get; private set; }

        internal ExactFaceFragmentCertificate(ExactFaceFragmentCertificationStatus status, string diagnostic,
            ExactFaceFragment fragment, ExactRational signedArea2)
        {
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
            SourceFaceId = fragment == null ? -1 : fragment.SourceFaceId;
            FragmentId = fragment == null ? -1 : fragment.FragmentId;
            BoundaryLoopCount = fragment == null ? 0 : fragment.BoundaryLoopCount;
            BoundaryEdgeCount = fragment == null ? 0 : fragment.ArrangementEdgeIndices.Count;
            SignedArea2 = signedArea2;
        }
    }

    /// <summary>Exact structural certificate for a fragment represented by one outer loop and zero or more holes.</summary>
    public static class ExactFaceFragmentCertifier
    {
        public static ExactFaceFragmentCertificate Certify(ExactFaceFragment fragment, ExactPlanarArrangement arrangement)
        {
            if (fragment == null || arrangement == null)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidInput, "Fragment and arrangement are required.", fragment, ExactRational.Zero);
            if (fragment.OrientationSign != 1 && fragment.OrientationSign != -1)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidOrientation, "Fragment orientation must be +1 or -1.", fragment, ExactRational.Zero);
            if (fragment.OuterBoundary == null || fragment.OuterBoundary.Count < 3)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidBoundaryLoops, "Outer boundary must contain at least three vertices.", fragment, ExactRational.Zero);

            int vertexCount = fragment.OuterBoundary.Count;
            var outer = new List<ExactVector2>(fragment.OuterBoundary);
            var holes = new List<IList<ExactVector2>>();
            ExactRational area = ExactPlanarRegionBuilder.SignedArea2(fragment.OuterBoundary);
            if (area.Sign != fragment.OrientationSign)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidOrientation, "Outer loop orientation does not match the source face orientation.", fragment, area);

            for (int i = 0; i < fragment.HoleCount; i++)
            {
                IReadOnlyList<ExactVector2> loop = fragment.GetHole(i);
                if (loop == null || loop.Count < 3)
                    return Fail(ExactFaceFragmentCertificationStatus.InvalidBoundaryLoops, "Hole loop " + i + " must contain at least three vertices.", fragment, area);
                ExactRational holeArea = ExactPlanarRegionBuilder.SignedArea2(loop);
                if (holeArea.Sign != -fragment.OrientationSign)
                    return Fail(ExactFaceFragmentCertificationStatus.InvalidOrientation, "Hole loop " + i + " must have orientation opposite to the outer boundary.", fragment, area);
                area += holeArea;
                vertexCount += loop.Count;
                holes.Add(new List<ExactVector2>(loop));
            }

            if (area.Sign != fragment.OrientationSign)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidArea, "Net signed area must retain the source face orientation.", fragment, area);
            if (fragment.ArrangementEdgeIndices.Count != vertexCount)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidEdgeCoverage,
                    "Boundary edge count differs from the number of arrangement-edge references.", fragment, area);
            if (!MatchesArrangementEdges(fragment, arrangement))
                return Fail(ExactFaceFragmentCertificationStatus.InvalidEdgeCoverage,
                    "Boundary segments do not map one-to-one to the referenced arrangement edges.", fragment, area);

            ExactPlanarRegionBuildResult region = ExactPlanarRegionBuilder.Build(outer, holes);
            if (region.Status != ExactRegionBuildStatus.Success)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidBoundaryLoops,
                    "Boundary loop validation failed: " + region.Diagnostic, fragment, area);
            if (fragment.SignedArea2 != area)
                return Fail(ExactFaceFragmentCertificationStatus.InvalidArea, "Stored fragment area differs from the exact boundary-loop sum.", fragment, area);

            return new ExactFaceFragmentCertificate(ExactFaceFragmentCertificationStatus.Certified,
                string.Empty, fragment, area);
        }

        private static bool MatchesArrangementEdges(ExactFaceFragment fragment, ExactPlanarArrangement arrangement)
        {
            int[] referenced = new int[fragment.ArrangementEdgeIndices.Count];
            bool[] referenceExists = new bool[arrangement.Edges.Count];
            for (int i = 0; i < fragment.ArrangementEdgeIndices.Count; i++)
            {
                int index = fragment.ArrangementEdgeIndices[i];
                if (index < 0 || index >= arrangement.Edges.Count || referenceExists[index]) return false;
                referenceExists[index] = true;
                referenced[i] = index;
            }

            var expected = new List<ExactSegment2>();
            AddExpectedSegments(fragment.OuterBoundary, expected);
            for (int h = 0; h < fragment.HoleCount; h++) AddExpectedSegments(fragment.GetHole(h), expected);
            if (expected.Count != referenced.Length) return false;

            bool[] matched = new bool[referenced.Length];
            for (int i = 0; i < expected.Count; i++)
            {
                bool found = false;
                for (int j = 0; j < referenced.Length; j++)
                {
                    if (matched[j] || !arrangement.Edges[referenced[j]].Segment.Equals(expected[i])) continue;
                    matched[j] = true;
                    found = true;
                    break;
                }
                if (!found) return false;
            }
            for (int i = 0; i < matched.Length; i++) if (!matched[i]) return false;
            return true;
        }

        private static void AddExpectedSegments(IReadOnlyList<ExactVector2> loop, List<ExactSegment2> result)
        {
            for (int i = 0; i < loop.Count; i++)
                result.Add(new ExactSegment2(loop[i], loop[(i + 1) % loop.Count]));
        }

        private static ExactFaceFragmentCertificate Fail(ExactFaceFragmentCertificationStatus status,
            string diagnostic, ExactFaceFragment fragment, ExactRational area)
        {
            return new ExactFaceFragmentCertificate(status, diagnostic, fragment, area);
        }
    }
}
