using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

namespace SporeShipCreator
{
    /// <summary>Rendering adapter. Authoring n-gons remain in the kernel; this class creates split render corners and triangles.</summary>
    public static class HalfEdgeMeshBaker
    {
        /// <summary>Canonical M2 API: builds immutable RenderMeshData from polygon topology.</summary>
        public static bool TryBuildRenderData(HalfEdgeMesh mesh, out RenderMeshData renderData, out string error,
            Color32? defaultColor = null, float planarityTolerance = 0f,
            float smoothAngleDegrees = 35f, float hardCreaseWeightThreshold = 0.5f,
            IReadOnlyList<float2[]> parametricFaceCornerUv0 = null)
        {
            renderData = null;
            PackedGeometrySnapshot packed;
            if (!TryPack(mesh, out packed, out error, defaultColor, planarityTolerance, smoothAngleDegrees, hardCreaseWeightThreshold, parametricFaceCornerUv0))
                return false;
            renderData = new RenderMeshData(packed);
            return true;
        }

        public static bool TryPack(HalfEdgeMesh mesh, out PackedGeometrySnapshot snapshot, out string error,
            Color32? defaultColor = null, float planarityTolerance = 0f,
            float smoothAngleDegrees = 35f, float hardCreaseWeightThreshold = 0.5f,
            IReadOnlyList<float2[]> parametricFaceCornerUv0 = null)
        {
            snapshot = null; error = string.Empty;
            if (mesh == null) { error = "Half-edge mesh is null."; return false; }
            if (!IsFinite(planarityTolerance) || planarityTolerance < 0f) { error = "Planarity tolerance must be finite and non-negative."; return false; }
            if (!IsFinite(smoothAngleDegrees) || smoothAngleDegrees < 0f || smoothAngleDegrees > 180f) { error = "Smooth angle must be finite and in [0,180] degrees."; return false; }
            if (!IsFinite(hardCreaseWeightThreshold) || hardCreaseWeightThreshold < 0f || hardCreaseWeightThreshold > 1f) { error = "Hard crease threshold must be in [0,1]."; return false; }

            if (parametricFaceCornerUv0 != null && parametricFaceCornerUv0.Count != mesh.FaceCount)
            { error = "Parametric face-corner UV array count must match topology face count."; return false; }
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(mesh);
            if (!validation.IsValid) { error = validation.ToSummary(); return false; }
            TopologyTolerancePolicy tolerance = TopologyTolerancePolicy.FromMesh(mesh);

            int[] cornerStart = new int[mesh.FaceCount];
            int totalCorners = 0;
            int[][] loops = new int[mesh.FaceCount][];
            KernelVector3[] faceNormals = new KernelVector3[mesh.FaceCount];
            float[] faceAreas = new float[mesh.FaceCount];
            Dictionary<long, int> cornerByFaceVertex = new Dictionary<long, int>();
            for (int f = 0; f < mesh.FaceCount; f++)
            {
                cornerStart[f] = totalCorners;
                HalfEdgeFaceData face = mesh.GetFace(f);
                totalCorners = checked(totalCorners + face.Degree);
                loops[f] = mesh.GetFaceVertexIndices(f);
                faceNormals[f] = mesh.GetFaceNormal(f);
                faceAreas[f] = mesh.GetFaceArea(f);
                for (int c = 0; c < loops[f].Length; c++) cornerByFaceVertex.Add(MakeCornerKey(f, loops[f][c]), cornerStart[f] + c);
            }
            if (totalCorners == 0) { error = "Half-edge mesh contains no polygon corners."; return false; }

            int[] parent = new int[totalCorners]; byte[] rank = new byte[totalCorners];
            for (int i = 0; i < totalCorners; i++) parent[i] = i;
            float cosineThreshold = Mathf.Cos(smoothAngleDegrees * Mathf.Deg2Rad);
            for (int e = 0; e < mesh.EdgeCount; e++)
            {
                HalfEdgeEdgeData edge = mesh.GetEdge(e);
                if (edge.IsBoundary || edge.IsSharp || edge.IsSeam || edge.CreaseWeight >= hardCreaseWeightThreshold) continue;
                HalfEdgeData a = mesh.GetHalfEdge(edge.HalfEdgeA), b = mesh.GetHalfEdge(edge.HalfEdgeB);
                if (a.Face < 0 || a.Face >= mesh.FaceCount || b.Face < 0 || b.Face >= mesh.FaceCount) continue;
                HalfEdgeFaceData faceA = mesh.GetFace(a.Face), faceB = mesh.GetFace(b.Face);
                if (faceA.MaterialSlot != faceB.MaterialSlot || faceA.SmoothingGroup != faceB.SmoothingGroup) continue;
                if (KernelVector3.Dot(faceNormals[a.Face], faceNormals[b.Face]) < cosineThreshold) continue;
                int endpointA = a.OriginVertex, endpointB = mesh.GetHalfEdge(a.Next).OriginVertex;
                int a0, b0, a1, b1;
                if (cornerByFaceVertex.TryGetValue(MakeCornerKey(a.Face, endpointA), out a0) && cornerByFaceVertex.TryGetValue(MakeCornerKey(b.Face, endpointA), out b0)) Union(parent, rank, a0, b0);
                if (cornerByFaceVertex.TryGetValue(MakeCornerKey(a.Face, endpointB), out a1) && cornerByFaceVertex.TryGetValue(MakeCornerKey(b.Face, endpointB), out b1)) Union(parent, rank, a1, b1);
            }

            // Specification contract: area-weighted face normal multiplied by the local interior corner angle.
            KernelVector3[] accumulatedNormals = new KernelVector3[totalCorners];
            for (int f = 0; f < mesh.FaceCount; f++)
            {
                if (!IsFinite(faceAreas[f]) || faceAreas[f] <= tolerance.MinimumFaceArea || !faceNormals[f].IsFinite || faceNormals[f].SqrMagnitude < 0.99f)
                { error = "Face " + mesh.GetFace(f).Id + " has invalid area or normal."; return false; }
                for (int c = 0; c < loops[f].Length; c++)
                {
                    float angle = GetCornerAngle(mesh, loops[f], c, faceNormals[f], tolerance.MinimumEdgeLength);
                    if (!IsFinite(angle) || angle <= 0f) { error = "Could not compute an interior angle for face " + mesh.GetFace(f).Id + " corner " + c + "."; return false; }
                    int root = Find(parent, cornerStart[f] + c);
                    accumulatedNormals[root] += faceNormals[f] * (faceAreas[f] * angle);
                }
            }

            KernelVector3[] cornerNormals = new KernelVector3[totalCorners];
            for (int f = 0; f < mesh.FaceCount; f++) for (int c = 0; c < loops[f].Length; c++)
            {
                int corner = cornerStart[f] + c, root = Find(parent, corner);
                KernelVector3 normal;
                if (!TryNormalize(accumulatedNormals[root], out normal)) normal = faceNormals[f];
                if (!normal.IsFinite || normal.SqrMagnitude < 0.99f) { error = "Normal generation failed for face " + mesh.GetFace(f).Id + " corner " + c + "."; return false; }
                cornerNormals[corner] = normal;
            }

            Color32 color = defaultColor.HasValue ? defaultColor.Value : ShipVertexChannels.Neutral; color.a = 255;
            List<PackedGeometryVertex> vertices = new List<PackedGeometryVertex>(totalCorners);
            SortedDictionary<int, List<int>> indicesByMaterial = new SortedDictionary<int, List<int>>();
            Dictionary<RenderVertexKey, int> renderVertexByKey = new Dictionary<RenderVertexKey, int>(totalCorners);
            KernelBounds3 bounds = default(KernelBounds3);

            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                HalfEdgeFaceData face = mesh.GetFace(faceIndex); int[] loop = loops[faceIndex];
                KernelVector3 normal = faceNormals[faceIndex];
                float maxDeviation; List<KernelVector2> projected = ProjectFace(mesh, loop, normal, out maxDeviation);
                float faceScale = GetFaceScale(mesh, loop);
                float allowedPlanarity = Math.Max(planarityTolerance, Math.Max(tolerance.Planarity, faceScale * 1e-5f));
                if (maxDeviation > allowedPlanarity) { error = "Face " + face.Id + " is non-planar beyond the scale-aware bake tolerance."; return false; }
                double signedArea = SignedArea(projected);
                float areaEpsilon = Math.Max(faceScale * faceScale * 1e-10f, tolerance.MinimumFaceArea);
                if (Math.Abs(signedArea) <= areaEpsilon) { error = "Face " + face.Id + " projects to a degenerate polygon."; return false; }
                List<int> triangles; string triangulationError;
                if (!SimplePolygonTriangulator.TryTriangulate(projected, signedArea > 0.0, out triangles, out triangulationError, areaEpsilon))
                { error = "Face " + face.Id + " triangulation failed: " + triangulationError; return false; }

                int[] cornerRenderIndices = new int[loop.Length];
                float2[] customFaceUv = parametricFaceCornerUv0 == null ? null : parametricFaceCornerUv0[faceIndex];
                if (customFaceUv != null && customFaceUv.Length != loop.Length)
                { error = "Parametric face-corner UV count does not match face degree for face " + face.Id + "."; return false; }
                if (parametricFaceCornerUv0 != null && customFaceUv == null)
                { error = "Parametric face-corner UV entry is null for face " + face.Id + "."; return false; }
                for (int c = 0; c < loop.Length; c++)
                {
                    HalfEdgeVertexData sourceVertex = mesh.GetVertex(loop[c]);
                    KernelVector3 p = sourceVertex.Position;
                    KernelVector2 uv = customFaceUv == null ? projected[c] : new KernelVector2(customFaceUv[c].x, customFaceUv[c].y);
                    if (!uv.IsFinite) { error = "Parametric UV contains a non-finite value for face " + face.Id + "."; return false; }
                    int smoothIsland = Find(parent, cornerStart[faceIndex] + c);
                    RenderVertexKey key = new RenderVertexKey(sourceVertex.Id.Value, smoothIsland, face.MaterialSlot,
                        face.ZoneId, face.PartRoleId, FloatBits(uv.X), FloatBits(uv.Y));
                    int renderIndex;
                    if (!renderVertexByKey.TryGetValue(key, out renderIndex))
                    {
                        renderIndex = vertices.Count; renderVertexByKey.Add(key, renderIndex);
                        vertices.Add(new PackedGeometryVertex(new Vector3(p.X,p.Y,p.Z),
                            new Vector3(cornerNormals[cornerStart[faceIndex]+c].X,cornerNormals[cornerStart[faceIndex]+c].Y,cornerNormals[cornerStart[faceIndex]+c].Z),
                            new Vector4(1f,0f,0f,1f), new Vector2(uv.X,uv.Y),
                            new Vector2(face.ZoneId, face.PartRoleId), new Vector2(p.X, p.Z), color));
                        bounds = bounds.IsValid ? bounds.Encapsulate(p) : new KernelBounds3(p,p);
                    }
                    cornerRenderIndices[c] = renderIndex;
                }
                List<int> materialIndices;
                if (!indicesByMaterial.TryGetValue(face.MaterialSlot, out materialIndices)) { materialIndices = new List<int>(); indicesByMaterial.Add(face.MaterialSlot, materialIndices); }
                for (int t = 0; t < triangles.Count; t++) materialIndices.Add(cornerRenderIndices[triangles[t]]);
            }

            List<int> indices = new List<int>(); List<PackedSubmeshRange> submeshes = new List<PackedSubmeshRange>();
            foreach (KeyValuePair<int,List<int>> pair in indicesByMaterial)
            { int start=indices.Count; indices.AddRange(pair.Value); if (pair.Value.Count>0) submeshes.Add(new PackedSubmeshRange(pair.Key,start,pair.Value.Count)); }
            if (vertices.Count == 0 || indices.Count == 0 || submeshes.Count == 0) { error = "Half-edge mesh produced no renderable triangles."; return false; }
            CalculateTangents(vertices, indices);
            snapshot = new PackedGeometrySnapshot(vertices.ToArray(), indices.ToArray(), submeshes.ToArray(), bounds, mesh.Revision);
            return true;
        }

        private static void CalculateTangents(List<PackedGeometryVertex> vertices, List<int> indices)
        {
            Vector3[] tan1 = new Vector3[vertices.Count], tan2 = new Vector3[vertices.Count];
            for (int i=0; i+2<indices.Count; i+=3)
            {
                int i1=indices[i], i2=indices[i+1], i3=indices[i+2];
                PackedGeometryVertex v1=vertices[i1], v2=vertices[i2], v3=vertices[i3];
                Vector3 e1=v2.Position-v1.Position, e2=v3.Position-v1.Position;
                Vector2 d1=v2.UV0-v1.UV0, d2=v3.UV0-v1.UV0;
                float determinant=d1.x*d2.y-d1.y*d2.x;
                if (Mathf.Abs(determinant)<=1e-12f) continue;
                float r=1f/determinant;
                Vector3 s=(e1*d2.y-e2*d1.y)*r, t=(e2*d1.x-e1*d2.x)*r;
                tan1[i1]+=s; tan1[i2]+=s; tan1[i3]+=s;
                tan2[i1]+=t; tan2[i2]+=t; tan2[i3]+=t;
            }
            for (int i=0;i<vertices.Count;i++)
            {
                PackedGeometryVertex v=vertices[i]; Vector3 n=v.Normal.normalized;
                Vector3 tangent=tan1[i]-n*Vector3.Dot(n,tan1[i]);
                if (tangent.sqrMagnitude<=1e-16f)
                {
                    Vector3 axis=Mathf.Abs(n.y)<0.9f?Vector3.up:Vector3.right;
                    tangent=Vector3.Cross(axis,n);
                }
                tangent.Normalize(); float handedness=Vector3.Dot(Vector3.Cross(n,tangent),tan2[i])<0f?-1f:1f;
                v.Tangent=new Vector4(tangent.x,tangent.y,tangent.z,handedness); vertices[i]=v;
            }
        }

        private struct RenderVertexKey : IEquatable<RenderVertexKey>
        {
            private readonly ulong vertexId; private readonly int smoothingIsland, materialSlot, zoneId, partRoleId, uvX, uvY;
            public RenderVertexKey(ulong v,int s,int m,int z,int r,int x,int y) { vertexId=v; smoothingIsland=s; materialSlot=m; zoneId=z; partRoleId=r; uvX=x; uvY=y; }
            public bool Equals(RenderVertexKey o) { return vertexId==o.vertexId && smoothingIsland==o.smoothingIsland && materialSlot==o.materialSlot && zoneId==o.zoneId && partRoleId==o.partRoleId && uvX==o.uvX && uvY==o.uvY; }
            public override bool Equals(object obj) { return obj is RenderVertexKey && Equals((RenderVertexKey)obj); }
            public override int GetHashCode() { unchecked { int h=vertexId.GetHashCode(); h=h*397^smoothingIsland; h=h*397^materialSlot; h=h*397^zoneId; h=h*397^partRoleId; h=h*397^uvX; return h*397^uvY; } }
        }

        private static int FloatBits(float value) { return BitConverter.ToInt32(BitConverter.GetBytes(value),0); }
        private static float GetCornerAngle(HalfEdgeMesh mesh, int[] loop, int corner, KernelVector3 faceNormal, float epsilon)
        {
            KernelVector3 current=mesh.GetVertex(loop[corner]).Position;
            KernelVector3 previous=mesh.GetVertex(loop[(corner-1+loop.Length)%loop.Length]).Position;
            KernelVector3 next=mesh.GetVertex(loop[(corner+1)%loop.Length]).Position;
            KernelVector3 a=previous-current,b=next-current; float la=a.Magnitude,lb=b.Magnitude;
            if (la<=epsilon || lb<=epsilon) return 0f;
            float cosine=Mathf.Clamp(KernelVector3.Dot(a/la,b/lb),-1f,1f); float angle=Mathf.Acos(cosine);
            float turn=KernelVector3.Dot(KernelVector3.Cross(a,b),faceNormal); if (turn>0f) angle=Mathf.PI*2f-angle;
            return angle;
        }
        private static long MakeCornerKey(int faceIndex,int vertexIndex) { return ((long)faceIndex<<32)|(uint)vertexIndex; }
        private static int Find(int[] parent,int value) { int root=value; while(parent[root]!=root) root=parent[root]; while(parent[value]!=value){int n=parent[value];parent[value]=root;value=n;} return root; }
        private static void Union(int[] parent,byte[] rank,int a,int b) { int ra=Find(parent,a),rb=Find(parent,b); if(ra==rb)return; if(rank[ra]<rank[rb])parent[ra]=rb; else if(rank[ra]>rank[rb])parent[rb]=ra; else {parent[rb]=ra;rank[ra]++;} }
        private static bool TryNormalize(KernelVector3 value,out KernelVector3 normal) { float m=value.Magnitude; if(!IsFinite(m)||m<=1e-20f){normal=KernelVector3.Zero;return false;} normal=value/m; return normal.IsFinite; }
        private static List<KernelVector2> ProjectFace(HalfEdgeMesh mesh,int[] loop,KernelVector3 normal,out float maxDeviation)
        {
            List<KernelVector2> result=new List<KernelVector2>(loop.Length); KernelVector3 origin=mesh.GetVertex(loop[0]).Position;
            KernelVector3 absolute=KernelVector3.Abs(normal); int drop=absolute.X>=absolute.Y&&absolute.X>=absolute.Z?0:(absolute.Y>=absolute.Z?1:2); maxDeviation=0f;
            for(int i=0;i<loop.Length;i++){KernelVector3 p=mesh.GetVertex(loop[i]).Position; maxDeviation=Math.Max(maxDeviation,Math.Abs(KernelVector3.Dot(p-origin,normal))); if(drop==0)result.Add(new KernelVector2(p.Y,p.Z)); else if(drop==1)result.Add(new KernelVector2(p.Z,p.X)); else result.Add(new KernelVector2(p.X,p.Y));}
            return result;
        }
        private static float GetFaceScale(HalfEdgeMesh mesh,int[] loop) { float max=0f; for(int i=0;i<loop.Length;i++){float d=(mesh.GetVertex(loop[(i+1)%loop.Length]).Position-mesh.GetVertex(loop[i]).Position).Magnitude;max=Math.Max(max,d);} return max; }
        private static double SignedArea(IReadOnlyList<KernelVector2> p) { double a=0; for(int i=0;i<p.Count;i++){KernelVector2 x=p[i],y=p[(i+1)%p.Count];a+=(double)x.X*y.Y-(double)x.Y*y.X;} return a*0.5; }
        private static bool IsFinite(float v) { return !float.IsNaN(v)&&!float.IsInfinity(v); }
    }
}
