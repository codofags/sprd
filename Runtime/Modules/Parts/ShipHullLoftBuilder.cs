using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Purpose-built longitudinal hull profiles used by the structural architecture graph.</summary>
    public enum ShipHullLoftStyle
    {
        MainKeel = 0,
        Forebody = 1,
        AftEngineBlock = 2,
        SideNacelle = 3,
        DorsalCommandHull = 4,
        VentralKeel = 5,
        TailBoom = 6
    }

    public static class ShipHullLoftBuilder
    {
        private sealed class Station
        {
            public float Z;
            public float Width;
            public float Height;
            public float CenterY;
            public Station(float z, float width, float height, float centerY)
            { Z = z; Width = width; Height = height; CenterY = centerY; }
        }

        /// <summary>Builds the hull as authoritative polygon topology. No triangle mesh is created here.</summary>
        public static HalfEdgeMesh BuildTopology(string meshName, Vector3 dimensions, ShipHullLoftStyle style)
        {
            if (string.IsNullOrEmpty(meshName)) meshName = "ShipHullLoft";
            if (!IsFinite(dimensions.x) || !IsFinite(dimensions.y) || !IsFinite(dimensions.z) ||
                dimensions.x <= 0f || dimensions.y <= 0f || dimensions.z <= 0f)
                throw new ArgumentOutOfRangeException(nameof(dimensions), "Hull loft dimensions must be finite and positive.");

            float halfWidth = dimensions.x * .5f;
            float halfHeight = dimensions.y * .5f;
            float halfLength = dimensions.z * .5f;
            List<Station> stations = CreateStations(style);
            List<CadLoftSection> sections = new List<CadLoftSection>(stations.Count);
            for (int i = 0; i < stations.Count; i++)
            {
                Station station = stations[i];
                // This builder owns only the base architectural silhouette. The shared
                // ParametricPartModule.ApplyMorph pass applies per-node taper/bulge/curve once
                // after all CAD sub-meshes have been created, avoiding double deformation.
                float width = Mathf.Max(halfWidth * .055f, halfWidth * station.Width);
                float height = Mathf.Max(halfHeight * .055f, halfHeight * station.Height);
                float curveOffset = 0f;
                float centerY = station.CenterY * halfHeight;
                Profile2D profile = CreateSection(meshName + ".section-topology", width, height, centerY, curveOffset);
                sections.Add(new CadLoftSection(station.Z * halfLength * 2f, profile));
            }

            return CadLoft.BuildTopology(sections, new CadLoftOptions
            {
                closeEnds = true,
                closeStartCap = true,
                closeEndCap = true,
                subdivisionsPerSegment = 3,
                sectionEpsilon = MeshGeometryTolerance.Position,
                interpolation = CadLoftInterpolation.CatmullRom,
                splineTension = .28f,
                allowProfileResampling = false
            });
        }

        private static Profile2D CreateSection(string id, float halfWidth, float halfHeight,
            float centerY, float centerX)
        {
            // Eight-point bevelled section. Each contour vertex is a real corner (no collinear
            // samples on the deck flats), so cap triangulation preserves every loft boundary edge.
            // The same profile topology is used at every longitudinal station.
            List<Vector2> points = new List<Vector2>(8)
            {
                new Vector2(centerX - halfWidth * .62f, centerY - halfHeight),
                new Vector2(centerX + halfWidth * .62f, centerY - halfHeight),
                new Vector2(centerX + halfWidth, centerY - halfHeight * .42f),
                new Vector2(centerX + halfWidth, centerY + halfHeight * .42f),
                new Vector2(centerX + halfWidth * .62f, centerY + halfHeight),
                new Vector2(centerX - halfWidth * .62f, centerY + halfHeight),
                new Vector2(centerX - halfWidth, centerY + halfHeight * .42f),
                new Vector2(centerX - halfWidth, centerY - halfHeight * .42f)
            };
            return Profile2D.Create(id, ProfileKind.ChamferedTrapezoid, points);
        }

        private static List<Station> CreateStations(ShipHullLoftStyle style)
        {
            switch (style)
            {
                case ShipHullLoftStyle.Forebody:
                    return new List<Station>
                    {
                        new Station(-.50f,.72f,.62f,-.02f), new Station(-.34f,.96f,.82f,-.01f),
                        new Station(-.10f,1f,.88f,0f), new Station(.18f,.78f,.70f,.02f),
                        new Station(.40f,.42f,.38f,.02f), new Station(.50f,.10f,.12f,0f)
                    };
                case ShipHullLoftStyle.AftEngineBlock:
                    // Ship aft is -Z: keep the engine mounting face broad at the rear and
                    // taper the support hull toward +Z where it blends into the main keel.
                    return new List<Station>
                    {
                        new Station(-.50f,.64f,.66f,.04f), new Station(-.38f,.90f,.88f,.04f),
                        new Station(-.16f,1f,1f,.02f), new Station(.12f,.90f,.88f,0f),
                        new Station(.36f,.62f,.62f,-.01f), new Station(.50f,.28f,.30f,-.02f)
                    };
                case ShipHullLoftStyle.SideNacelle:
                    return new List<Station>
                    {
                        new Station(-.50f,.10f,.14f,0f), new Station(-.34f,.56f,.66f,.015f),
                        new Station(-.12f,.88f,.92f,.02f), new Station(.14f,1f,.88f,0f),
                        new Station(.38f,.72f,.62f,-.015f), new Station(.50f,.12f,.16f,0f)
                    };
                case ShipHullLoftStyle.DorsalCommandHull:
                    return new List<Station>
                    {
                        new Station(-.50f,.38f,.30f,-.04f), new Station(-.28f,.76f,.72f,-.01f),
                        new Station(0f,1f,1f,.02f), new Station(.28f,.82f,.78f,.02f),
                        new Station(.50f,.30f,.28f,0f)
                    };
                case ShipHullLoftStyle.VentralKeel:
                    return new List<Station>
                    {
                        new Station(-.50f,.36f,.16f,-.06f), new Station(-.30f,.78f,.42f,-.08f),
                        new Station(-.04f,1f,.58f,-.08f), new Station(.24f,.84f,.48f,-.06f),
                        new Station(.50f,.26f,.12f,-.02f)
                    };
                case ShipHullLoftStyle.TailBoom:
                    return new List<Station>
                    {
                        new Station(-.50f,.12f,.16f,0f), new Station(-.28f,.48f,.48f,0f),
                        new Station(0f,.70f,.62f,0f), new Station(.28f,.46f,.44f,0f),
                        new Station(.50f,.10f,.12f,0f)
                    };
                default:
                    return new List<Station>
                    {
                        new Station(-.50f,.46f,.42f,-.025f), new Station(-.38f,.72f,.68f,-.02f),
                        new Station(-.16f,.96f,.90f,-.005f), new Station(.10f,1f,.94f,.025f),
                        new Station(.32f,.84f,.80f,.04f), new Station(.46f,.58f,.58f,.025f),
                        new Station(.50f,.20f,.22f,0f)
                    };
            }
        }

        private static bool IsFinite(float value)
        { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
