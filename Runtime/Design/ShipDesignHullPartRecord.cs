using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

namespace SporeShipCreator
{
    [Serializable]
    public sealed class HullProfileCornerRecord
    {
        public Vector2 position;
        public float bevel;
        public bool hard = true;
        public int zoneId;
        public HullProfileCornerRecord Clone() => new HullProfileCornerRecord { position = position, bevel = bevel, hard = hard, zoneId = zoneId };
    }

    [Serializable]
    public sealed class HullProfileKeyRecord
    {
        public float t;
        public List<HullProfileCornerRecord> corners = new List<HullProfileCornerRecord>();
        public HullProfileKeyRecord Clone()
        {
            HullProfileKeyRecord c = new HullProfileKeyRecord { t = t };
            if (corners != null) for (int i = 0; i < corners.Count; i++) c.corners.Add(corners[i].Clone());
            return c;
        }
    }

    [Serializable]
    public sealed class HullFloat2CurveKeyRecord { public float t; public Vector2 value = Vector2.one; }
    [Serializable]
    public sealed class HullScalarCurveKeyRecord { public float t; public float value; }

    /// <summary>Unity-serializable parameter archive stored inside ShipDesignDocument; never stores generated vertices.</summary>
    [Serializable]
    public sealed class ShipDesignHullPartRecord
    {
        public string id;
        public List<Vector3> spineControlPoints = new List<Vector3>();
        public Vector3 initialUp = Vector3.up;
        public List<HullProfileKeyRecord> profileKeys = new List<HullProfileKeyRecord>();
        public List<HullFloat2CurveKeyRecord> scaleKeys = new List<HullFloat2CurveKeyRecord>();
        public List<HullScalarCurveKeyRecord> twistKeys = new List<HullScalarCurveKeyRecord>();
        public HullCapMode startCap = HullCapMode.Flat;
        public HullCapMode endCap = HullCapMode.Flat;
        public float startInset = 0.15f;
        public float endInset = 0.15f;
        public float startCapDepth = 0.1f;
        public float endCapDepth = 0.1f;
        public int previewRings = 24;
        public int finalRings = 64;
        public float maxSegmentLength = 0.5f;
        public float chordError = 0.01f;
        public int materialSlot;

        public ShipDesignHullPartRecord Clone()
        {
            ShipDesignHullPartRecord c = new ShipDesignHullPartRecord { id = id, initialUp = initialUp, startCap = startCap, endCap = endCap,
                startInset = startInset, endInset = endInset, startCapDepth = startCapDepth, endCapDepth = endCapDepth,
                previewRings = previewRings, finalRings = finalRings,
                maxSegmentLength = maxSegmentLength, chordError = chordError, materialSlot = materialSlot };
            if (spineControlPoints != null) c.spineControlPoints.AddRange(spineControlPoints);
            if (profileKeys != null) for (int i = 0; i < profileKeys.Count; i++) c.profileKeys.Add(profileKeys[i] == null ? null : profileKeys[i].Clone());
            if (scaleKeys != null) for (int i = 0; i < scaleKeys.Count; i++) c.scaleKeys.Add(new HullFloat2CurveKeyRecord { t = scaleKeys[i].t, value = scaleKeys[i].value });
            if (twistKeys != null) for (int i = 0; i < twistKeys.Count; i++) c.twistKeys.Add(new HullScalarCurveKeyRecord { t = twistKeys[i].t, value = twistKeys[i].value });
            return c;
        }

        public HullPartDocument ToDocument()
        {
            if (spineControlPoints == null || profileKeys == null || scaleKeys == null || twistKeys == null)
                throw new InvalidOperationException("Hull part archive contains a null parameter collection.");
            List<float3> spine = new List<float3>(spineControlPoints.Count);
            for (int i = 0; i < spineControlPoints.Count; i++) spine.Add(new float3(spineControlPoints[i].x, spineControlPoints[i].y, spineControlPoints[i].z));
            List<SectionProfileKey> profiles = new List<SectionProfileKey>(profileKeys.Count);
            for (int k = 0; k < profileKeys.Count; k++)
            {
                if (profileKeys[k] == null || profileKeys[k].corners == null) throw new InvalidOperationException("Hull profile key " + k + " is null or has no corner collection.");
                List<ProfileCorner> corners = new List<ProfileCorner>(profileKeys[k].corners.Count);
                for (int i = 0; i < profileKeys[k].corners.Count; i++)
                {
                    HullProfileCornerRecord c = profileKeys[k].corners[i];
                    if (c == null) throw new InvalidOperationException("Hull profile key " + k + " contains a null corner record.");
                    corners.Add(new ProfileCorner(new float2(c.position.x, c.position.y), c.bevel, c.hard, c.zoneId));
                }
                profiles.Add(new SectionProfileKey(profileKeys[k].t, new SectionProfile(id + ".profile." + k, corners)));
            }
            List<Float2CurveKey> scales = new List<Float2CurveKey>(scaleKeys.Count);
            for (int i = 0; i < scaleKeys.Count; i++)
            {
                if (scaleKeys[i] == null) throw new InvalidOperationException("Hull scale curve contains a null key.");
                scales.Add(new Float2CurveKey(scaleKeys[i].t, new float2(scaleKeys[i].value.x, scaleKeys[i].value.y)));
            }
            ScalarCurve twist = null;
            if (twistKeys.Count > 0)
            {
                List<ScalarCurveKey> twists = new List<ScalarCurveKey>(twistKeys.Count);
                for (int i = 0; i < twistKeys.Count; i++)
                {
                    if (twistKeys[i] == null) throw new InvalidOperationException("Hull twist curve contains a null key.");
                    twists.Add(new ScalarCurveKey(twistKeys[i].t, twistKeys[i].value));
                }
                twist = new ScalarCurve(twists);
            }
            return new HullPartDocument(id, new CatmullRomSpline(spine), new SectionProfileTrack(profiles), new Float2Curve(scales), twist,
                new float3(initialUp.x, initialUp.y, initialUp.z), startCap, endCap, startInset, endInset,
                previewRings, finalRings, maxSegmentLength, chordError, materialSlot, startCapDepth, endCapDepth);
        }

        public static ShipDesignHullPartRecord FromDocument(HullPartDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            ShipDesignHullPartRecord r = new ShipDesignHullPartRecord { id = document.Id,
                initialUp = new Vector3(document.InitialUp.x, document.InitialUp.y, document.InitialUp.z), startCap = document.StartCap,
                endCap = document.EndCap, startInset = document.StartInset, endInset = document.EndInset,
                startCapDepth = document.StartCapDepth, endCapDepth = document.EndCapDepth,
                previewRings = document.PreviewRings, finalRings = document.FinalRings,
                maxSegmentLength = document.MaxSegmentLength, chordError = document.ChordError, materialSlot = document.MaterialSlot };
            IReadOnlyList<float3> points = document.Spine.ControlPoints;
            for (int i = 0; i < points.Count; i++) r.spineControlPoints.Add(new Vector3(points[i].x, points[i].y, points[i].z));
            SectionProfileKey[] pkeys = document.ProfileKeys.CopyKeys();
            for (int k = 0; k < pkeys.Length; k++)
            {
                HullProfileKeyRecord key = new HullProfileKeyRecord { t = pkeys[k].T };
                for (int i = 0; i < pkeys[k].Profile.Count; i++)
                {
                    ProfileCorner c = pkeys[k].Profile.GetCorner(i);
                    key.corners.Add(new HullProfileCornerRecord { position = new Vector2(c.Position.x, c.Position.y), bevel = c.Bevel, hard = c.Hard, zoneId = c.ZoneId });
                }
                r.profileKeys.Add(key);
            }
            Float2CurveKey[] skeys = document.ScaleCurve.CopyKeys();
            for (int i = 0; i < skeys.Length; i++) r.scaleKeys.Add(new HullFloat2CurveKeyRecord { t = skeys[i].Time, value = new Vector2(skeys[i].Value.x, skeys[i].Value.y) });
            if (document.TwistCurve != null)
            {
                ScalarCurveKey[] tkeys = document.TwistCurve.CopyKeys();
                for (int i = 0; i < tkeys.Length; i++) r.twistKeys.Add(new HullScalarCurveKeyRecord { t = tkeys[i].Time, value = tkeys[i].Value });
            }
            return r;
        }
    }
}
