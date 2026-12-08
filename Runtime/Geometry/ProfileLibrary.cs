using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Parametric engineering profiles used by CAD hulls, wings, intakes and pods.</summary>
    public static class ProfileLibrary
    {
        public static Profile2D ChamferedTrapezoid(float bottomHalfWidth, float topHalfWidth,
            float halfHeight, float chamfer)
        {
            bottomHalfWidth = Mathf.Max(0.001f, bottomHalfWidth);
            topHalfWidth = Mathf.Clamp(topHalfWidth, 0.001f, bottomHalfWidth * 2f);
            halfHeight = Mathf.Max(0.001f, halfHeight);
            float c = Mathf.Clamp(chamfer, 0.0001f, Mathf.Min(bottomHalfWidth, topHalfWidth, halfHeight) * 0.95f);
            float sideX = Mathf.Min(bottomHalfWidth, topHalfWidth);
            List<Vector2> p = new List<Vector2>
            {
                new Vector2(-bottomHalfWidth + c, -halfHeight),
                new Vector2(bottomHalfWidth - c, -halfHeight),
                new Vector2(bottomHalfWidth, -halfHeight + c),
                new Vector2(sideX, halfHeight - c),
                new Vector2(Mathf.Max(0.001f, topHalfWidth - c), halfHeight),
                new Vector2(-Mathf.Max(0.001f, topHalfWidth - c), halfHeight),
                new Vector2(-sideX, halfHeight - c),
                new Vector2(-bottomHalfWidth, -halfHeight + c)
            };
            return Profile2D.Create("profile.chamfered-trapezoid", ProfileKind.ChamferedTrapezoid, p);
        }

        public static Profile2D StealthHex(float halfWidth, float halfHeight, float shoulderRatio = 0.58f)
        {
            halfWidth = Mathf.Max(0.001f, halfWidth);
            halfHeight = Mathf.Max(0.001f, halfHeight);
            float shoulder = halfWidth * Mathf.Clamp(shoulderRatio, 0.1f, 0.9f);
            List<Vector2> p = new List<Vector2>
            {
                new Vector2(-shoulder, -halfHeight), new Vector2(shoulder, -halfHeight),
                new Vector2(halfWidth, 0f), new Vector2(shoulder, halfHeight),
                new Vector2(-shoulder, halfHeight), new Vector2(-halfWidth, 0f)
            };
            return Profile2D.Create("profile.stealth-hex", ProfileKind.StealthHex, p);
        }

        public static Profile2D BeveledOctagon(float halfWidth, float halfHeight, float bevel)
        {
            halfWidth = Mathf.Max(0.001f, halfWidth);
            halfHeight = Mathf.Max(0.001f, halfHeight);
            float b = Mathf.Clamp(bevel, 0.0001f, Mathf.Min(halfWidth, halfHeight) * 0.95f);
            List<Vector2> p = new List<Vector2>
            {
                new Vector2(-halfWidth + b, -halfHeight), new Vector2(halfWidth - b, -halfHeight),
                new Vector2(halfWidth, -halfHeight + b), new Vector2(halfWidth, halfHeight - b),
                new Vector2(halfWidth - b, halfHeight), new Vector2(-halfWidth + b, halfHeight),
                new Vector2(-halfWidth, halfHeight - b), new Vector2(-halfWidth, -halfHeight + b)
            };
            return Profile2D.Create("profile.beveled-octagon", ProfileKind.BeveledOctagon, p);
        }

        public static Profile2D DShape(float halfWidth, float halfHeight, int arcSegments = 5)
        {
            halfWidth = Mathf.Max(0.001f, halfWidth);
            halfHeight = Mathf.Max(0.001f, halfHeight);
            arcSegments = Mathf.Clamp(arcSegments, 3, 16);
            List<Vector2> p = new List<Vector2> { new Vector2(-halfWidth, -halfHeight), new Vector2(halfWidth, -halfHeight), new Vector2(halfWidth, 0f) };
            for (int i = 1; i < arcSegments; i++)
            {
                float angle = Mathf.Lerp(0f, Mathf.PI, i / (float)arcSegments);
                p.Add(new Vector2(Mathf.Cos(angle) * halfWidth, Mathf.Sin(angle) * halfHeight));
            }
            p.Add(new Vector2(-halfWidth, 0f));
            return Profile2D.Create("profile.d-shape", ProfileKind.DShape, p);
        }

        public static Profile2D Wedge(float length, float halfHeight, float rearHalfHeight)
        {
            length = Mathf.Max(0.002f, length);
            halfHeight = Mathf.Max(0.001f, halfHeight);
            rearHalfHeight = Mathf.Clamp(rearHalfHeight, 0.001f, halfHeight * 2f);
            List<Vector2> p = new List<Vector2>
            {
                new Vector2(-length * 0.5f, -rearHalfHeight),
                new Vector2(length * 0.5f, -halfHeight * 0.45f),
                new Vector2(length * 0.5f, halfHeight * 0.45f),
                new Vector2(-length * 0.5f, rearHalfHeight)
            };
            return Profile2D.Create("profile.wedge", ProfileKind.Wedge, p);
        }

        /// <summary>Closed, finite-thickness airfoil-like section with a pointed trailing edge.</summary>
        public static Profile2D AirfoilSection(float chord, float halfThickness, float leadingRadius = 0.18f)
        {
            chord = Mathf.Max(0.002f, chord);
            halfThickness = Mathf.Max(0.0005f, halfThickness);
            float lead = Mathf.Clamp(leadingRadius, 0.05f, 0.4f);
            List<Vector2> p = new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(chord * lead, halfThickness * 0.78f),
                new Vector2(chord * 0.58f, halfThickness),
                new Vector2(chord, 0f),
                new Vector2(chord * 0.58f, -halfThickness * 0.72f),
                new Vector2(chord * lead, -halfThickness * 0.62f)
            };
            return Profile2D.Create("profile.airfoil-section", ProfileKind.AirfoilSection, p);
        }
    }
}
