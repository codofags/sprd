using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM2ExactPointProvenanceTests
    {
        private static ExactVector3 V(long x, long y, long z)
        { return new ExactVector3(new ExactRational(x), new ExactRational(y), new ExactRational(z)); }

        [Test] public void PointIdentity_UsesOnlyExactPosition()
        {
            Assert.AreEqual(new ExactPointIdentity(V(1,2,3)), new ExactPointIdentity(V(1,2,3)));
            Assert.AreNotEqual(new ExactPointIdentity(V(1,2,3)), new ExactPointIdentity(V(1,2,4)));
        }

        [Test] public void VertexProvenance_RequiresExactCoordinateMatch()
        {
            ExactPointProvenance p;
            Assert.IsTrue(ExactPointProvenance.TryCreateVertex(V(1,2,3), V(1,2,3), 7, 11, out p));
            Assert.AreEqual(ExactPointProvenanceKind.Vertex, p.Kind);
            Assert.IsFalse(ExactPointProvenance.TryCreateVertex(V(1,2,4), V(1,2,3), 7, 11, out p));
        }

        [Test] public void VertexProvenance_RejectsNegativeStableIds()
        {
            ExactPointProvenance p;
            Assert.IsFalse(ExactPointProvenance.TryCreateVertex(V(0,0,0), V(0,0,0), -1, 0, out p));
            Assert.IsFalse(ExactPointProvenance.TryCreateVertex(V(0,0,0), V(0,0,0), 0, -1, out p));
        }

        [Test] public void EdgeProvenance_StoresExactParameter()
        {
            ExactPointProvenance p;
            Assert.IsTrue(ExactPointProvenance.TryCreateEdge(V(2,0,0), V(0,0,0), V(4,0,0), 1, 9, out p));
            Assert.AreEqual(ExactPointProvenanceKind.Edge, p.Kind);
            Assert.AreEqual(new ExactRational(1,2), p.Parameter);
        }

        [Test] public void EdgeProvenance_RejectsOffLineAndOutsideSegment()
        {
            ExactPointProvenance p;
            Assert.IsFalse(ExactPointProvenance.TryCreateEdge(V(2,1,0), V(0,0,0), V(4,0,0), 1, 9, out p));
            Assert.IsFalse(ExactPointProvenance.TryCreateEdge(V(5,0,0), V(0,0,0), V(4,0,0), 1, 9, out p));
        }

        [Test] public void EdgeProvenance_RejectsDegenerateEdge()
        {
            ExactPointProvenance p;
            Assert.IsFalse(ExactPointProvenance.TryCreateEdge(V(1,0,0), V(1,0,0), V(1,0,0), 1, 9, out p));
        }

        [Test] public void TriangleProvenance_StoresExactBarycentrics()
        {
            ExactPointProvenance p;
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 2, 3, out p));
            Assert.AreEqual(ExactPointProvenanceKind.Triangle, p.Kind);
            Assert.AreEqual(new ExactRational(1,2), p.Barycentric.A);
            Assert.AreEqual(new ExactRational(1,4), p.Barycentric.B);
            Assert.AreEqual(new ExactRational(1,4), p.Barycentric.C);
        }

        [Test] public void TriangleProvenance_RejectsOutsidePoint()
        {
            ExactPointProvenance p;
            Assert.IsFalse(ExactPointProvenance.TryCreateTriangle(V(5,0,0), V(0,0,0), V(4,0,0), V(0,4,0), 2, 3, out p));
        }

        [Test] public void TriangleProvenance_RejectsOffPlanePoint()
        {
            ExactPointProvenance p;
            Assert.IsFalse(ExactPointProvenance.TryCreateTriangle(V(1,1,1), V(0,0,0), V(4,0,0), V(0,4,0), 2, 3, out p));
        }

        [Test] public void TriangleProvenance_RejectsDegenerateTriangle()
        {
            ExactPointProvenance p;
            Assert.IsFalse(ExactPointProvenance.TryCreateTriangle(V(1,0,0), V(0,0,0), V(2,0,0), V(4,0,0), 2, 3, out p));
        }

        [Test] public void IntersectionProvenance_RetainsBothTriangleWitnesses()
        {
            ExactPointProvenance a, b;
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 1, 10, out a));
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,-2), V(4,0,2), V(0,4,2), 2, 20, out b));
            ExactIntersectionProvenance intersection;
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(V(1,1,0), a, b, out intersection));
            Assert.AreEqual(a, intersection.First);
            Assert.AreEqual(b, intersection.Second);
        }

        [Test] public void IntersectionProvenance_IsOrderIndependentForEquality()
        {
            ExactPointProvenance a, b;
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 1, 10, out a);
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,-2), V(4,0,2), V(0,4,2), 2, 20, out b);
            ExactIntersectionProvenance ab, ba;
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(V(1,1,0), a, b, out ab));
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(V(1,1,0), b, a, out ba));
            Assert.AreEqual(ab, ba);
            Assert.AreEqual(ab.GetHashCode(), ba.GetHashCode());
        }

        [Test] public void IntersectionProvenance_RejectsNonTriangleWitnesses()
        {
            ExactPointProvenance vertex, triangle;
            ExactPointProvenance.TryCreateVertex(V(1,1,0), V(1,1,0), 1, 1, out vertex);
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 2, 20, out triangle);
            ExactIntersectionProvenance result;
            Assert.IsFalse(ExactIntersectionProvenance.TryCreate(V(1,1,0), vertex, triangle, out result));
        }

        [Test] public void IntersectionProvenance_RejectsWitnessesBoundToAnotherPoint()
        {
            ExactPointProvenance a, b;
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 1, 10, out a);
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,-2), V(4,0,2), V(0,4,2), 2, 20, out b);
            ExactIntersectionProvenance result;
            Assert.IsFalse(ExactIntersectionProvenance.TryCreate(V(2,1,0), a, b, out result));
        }

        [Test] public void IntersectionProvenance_RejectsSameSourceTriangle()
        {
            ExactPointProvenance a;
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 1, 10, out a);
            ExactIntersectionProvenance result;
            Assert.IsFalse(ExactIntersectionProvenance.TryCreate(V(1,1,0), a, a, out result));
        }

        [Test] public void IntersectionProvenance_GeometricIdentityIgnoresDifferentWitnesses()
        {
            ExactPointProvenance a1, b1, a2, b2;
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 1, 10, out a1);
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,-2), V(4,0,2), V(0,4,2), 2, 20, out b1);
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,0), V(4,0,0), V(0,4,0), 3, 30, out a2);
            ExactPointProvenance.TryCreateTriangle(V(1,1,0), V(0,0,-2), V(4,0,2), V(0,4,2), 4, 40, out b2);
            ExactIntersectionProvenance x, y;
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(V(1,1,0), a1, b1, out x));
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(V(1,1,0), a2, b2, out y));
            Assert.IsTrue(x.HasSameGeometricPoint(y));
            Assert.AreNotEqual(x, y);
        }
    }
}
