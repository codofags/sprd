using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Transactional replacement of one feature's authoring topology. The mesh is archived, not a Unity Mesh.</summary>
    public sealed class SetShipFeatureTopologyCommand : IShipEditCommand
    {
        private readonly string featureId;
        private readonly string partId;
        private readonly string name;
        private readonly HalfEdgeMeshArchive after;
        private HalfEdgeMeshArchive before;
        private ShipDesignGeometryRecord beforeRecord;
        private bool capturedBefore;
        private bool beforeExisted;
        private readonly long expectedBeforeTopologyRevision;

        public string Name => name;
        public TopologyIdRemap IdRemap { get; }

        public SetShipFeatureTopologyCommand(string featureId, HalfEdgeMesh replacement, string commandName = "Edit feature topology", TopologyIdRemap idRemap = null)
            : this(featureId, "main", replacement, commandName, idRemap, -1L) { }

        public SetShipFeatureTopologyCommand(string featureId, string partId, HalfEdgeMesh replacement, string commandName = "Edit feature geometry part", TopologyIdRemap idRemap = null)
            : this(featureId, partId, replacement, commandName, idRemap, -1L) { }

        internal SetShipFeatureTopologyCommand(string featureId, HalfEdgeMesh replacement, string commandName,
            TopologyIdRemap idRemap, long expectedTopologyRevision)
            : this(featureId, "main", replacement, commandName, idRemap, expectedTopologyRevision) { }

        internal SetShipFeatureTopologyCommand(string featureId, string partId, HalfEdgeMesh replacement, string commandName,
            TopologyIdRemap idRemap, long expectedTopologyRevision)
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            featureId = featureId.Trim();
            this.featureId = featureId;
            if (string.IsNullOrWhiteSpace(partId)) throw new ArgumentException("Geometry part ID cannot be empty.", nameof(partId));
            this.partId = partId.Trim();
            name = string.IsNullOrWhiteSpace(commandName) ? "Edit feature topology" : commandName;
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(replacement);
            if (!validation.IsValid) throw new ArgumentException("Replacement topology is invalid: " + validation.ToSummary(), nameof(replacement));
            after = HalfEdgeMeshPersistence.Capture(replacement);
            IdRemap = idRemap;
            expectedBeforeTopologyRevision = expectedTopologyRevision;
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            EnsureFeature(document);
            return new EditImpact(name,
                ShipDirtyKind.Authoring | ShipDirtyKind.ShellGeometry | ShipDirtyKind.PreviewMeshes |
                ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export,
                new[] { ShipDependencyGraph.TopologyEntityId(featureId) });
        }

        public void Apply(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore)
            {
                before = document.CopyFeatureTopologyArchive(featureId, partId);
                beforeRecord = document.CopyFeatureGeometryRecord(featureId, partId);
                if (expectedBeforeTopologyRevision >= 0L)
                {
                    long actualRevision = before == null ? 0L : before.revision;
                    if (actualRevision != expectedBeforeTopologyRevision)
                        throw new InvalidOperationException("Topology edit was computed from a stale feature revision. Expected " + expectedBeforeTopologyRevision + ", current is " + actualRevision + ".");
                }
                beforeExisted = before != null;
                capturedBefore = true;
            }
            document.ReplaceFeatureTopologyPart(featureId, partId, after, IdRemap);
        }

        public void Revert(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore) throw new InvalidOperationException("Topology command has not been applied yet.");
            if (beforeRecord != null)
                document.ReplaceFeatureGeometryRecord(featureId, partId, beforeRecord);
            else
                document.ReplaceFeatureTopologyPart(featureId, partId, beforeExisted ? before : null);
        }

        private void EnsureFeature(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            bool found = false;
            for (int i = 0; i < document.Features.Count; i++) if (document.Features[i].FeatureId == featureId) { found = true; break; }
            if (!found) throw new KeyNotFoundException("Unknown feature '" + featureId + "'.");
        }
    }

    /// <summary>Convenience facade: computes edits with the immutable GK0 operations and wraps them as document commands.</summary>
    public static class ShipTopologyCommandFactory
    {
        public static SetShipFeatureTopologyCommand MoveVertex(ShipDesignDocument document, string featureId, TopologyId vertexId, KernelVector3 position)
        { return Create(document, featureId, "Move vertex", source => HalfEdgeMeshOperations.MoveVertex(source, vertexId, position)); }
        public static SetShipFeatureTopologyCommand MoveVertex(ShipDesignDocument document, string featureId, string partId,
            TopologyId vertexId, KernelVector3 position)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            HalfEdgeMesh source;
            if (!document.TryGetFeatureTopology(featureId, partId, out source))
                throw new KeyNotFoundException("Feature '" + featureId + "' has no geometry part '" + partId + "'.");
            TopologyEditResult result = HalfEdgeMeshOperations.MoveVertex(source, vertexId, position);
            return new SetShipFeatureTopologyCommand(featureId, partId, result.Mesh,
                "Move vertex", result.IdRemap, source.Revision);
        }
        public static SetShipFeatureTopologyCommand SplitEdge(ShipDesignDocument document, string featureId, TopologyId edgeId)
        { return Create(document, featureId, "Split edge", source => HalfEdgeMeshOperations.SplitEdge(source, edgeId)); }
        public static SetShipFeatureTopologyCommand ExtrudeFace(ShipDesignDocument document, string featureId, TopologyId faceId, float distance)
        { return Create(document, featureId, "Extrude face", source => HalfEdgeMeshOperations.ExtrudeFace(source, faceId, distance)); }
        public static SetShipFeatureTopologyCommand InsetFace(ShipDesignDocument document, string featureId, TopologyId faceId, float fraction)
        { return Create(document, featureId, "Inset face", source => HalfEdgeMeshOperations.InsetFaceTowardsCentroid(source, faceId, fraction)); }
        public static SetShipFeatureTopologyCommand MirrorAndWeld(ShipDesignDocument document, string featureId, KernelVector3 planePoint, KernelVector3 planeNormal, float weldTolerance)
        { return Create(document, featureId, "Mirror and weld", source => HalfEdgeMeshOperations.MirrorAndWeld(source, planePoint, planeNormal, weldTolerance)); }
        public static SetShipFeatureTopologyCommand SetEdgeCrease(ShipDesignDocument document, string featureId, TopologyId edgeId, float weight, bool sharp)
        { return Create(document, featureId, "Set edge crease", source => HalfEdgeMeshOperations.SetEdgeCrease(source, edgeId, weight, sharp)); }

        private static SetShipFeatureTopologyCommand Create(ShipDesignDocument document, string featureId,
            string name, Func<HalfEdgeMesh, TopologyEditResult> operation)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (operation == null) throw new ArgumentNullException(nameof(operation));
            HalfEdgeMesh source = document.GetFeatureTopology(featureId);
            long sourceRevision = source.Revision;
            TopologyEditResult result = operation(source);
            return new SetShipFeatureTopologyCommand(featureId, result.Mesh, name, result.IdRemap, sourceRevision);
        }
    }
}
