using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum CertificationStatus
    {
        CertifiedValid = 0,
        CertifiedInvalid = 1,
        Unknown = 2
    }

    public enum CertificationSubcertificate
    {
        TopologyValid = 0,
        GeometryValid = 1,
        SelfIntersectionFree = 2,
        PenetrationFree = 3,
        ClearanceValid = 4
    }

    public sealed class CertificationEvidence
    {
        public CertificationSubcertificate Check { get; private set; }
        public CertificationStatus Status { get; private set; }
        public string Diagnostic { get; private set; }

        public CertificationEvidence(CertificationSubcertificate check, CertificationStatus status, string diagnostic)
        {
            Check = check;
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public sealed class GeometryCertificationReport
    {
        private readonly Dictionary<CertificationSubcertificate, CertificationEvidence> evidence;
        public CertificationStatus Status { get; private set; }
        public IReadOnlyList<CertificationEvidence> Evidence { get; private set; }
        public string Diagnostic { get; private set; }

        private GeometryCertificationReport(Dictionary<CertificationSubcertificate, CertificationEvidence> values)
        {
            evidence = values;
            var ordered = new List<CertificationEvidence>(5);
            bool hasInvalid = false;
            bool hasUnknown = false;
            foreach (CertificationSubcertificate check in Enum.GetValues(typeof(CertificationSubcertificate)))
            {
                CertificationEvidence item;
                if (!evidence.TryGetValue(check, out item))
                {
                    item = new CertificationEvidence(check, CertificationStatus.Unknown, "No certificate was supplied.");
                    evidence.Add(check, item);
                }
                ordered.Add(item);
                hasInvalid |= item.Status == CertificationStatus.CertifiedInvalid;
                hasUnknown |= item.Status == CertificationStatus.Unknown;
            }
            Evidence = ordered.AsReadOnly();
            Status = hasInvalid ? CertificationStatus.CertifiedInvalid :
                (hasUnknown ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            Diagnostic = BuildDiagnostic(ordered, Status);
        }

        public bool TryGet(CertificationSubcertificate check, out CertificationEvidence item)
        {
            return evidence.TryGetValue(check, out item);
        }

        public static GeometryCertificationReport Aggregate(IEnumerable<CertificationEvidence> certificates)
        {
            if (certificates == null) throw new ArgumentNullException(nameof(certificates));
            var map = new Dictionary<CertificationSubcertificate, CertificationEvidence>();
            foreach (CertificationEvidence certificate in certificates)
            {
                if (certificate == null) continue;
                if (map.ContainsKey(certificate.Check))
                    throw new ArgumentException("A subcertificate may be supplied only once: " + certificate.Check, nameof(certificates));
                map.Add(certificate.Check, certificate);
            }
            return new GeometryCertificationReport(map);
        }

        public static GeometryCertificationReport UnknownAll(string diagnostic)
        {
            var items = new List<CertificationEvidence>(5);
            foreach (CertificationSubcertificate check in Enum.GetValues(typeof(CertificationSubcertificate)))
                items.Add(new CertificationEvidence(check, CertificationStatus.Unknown, diagnostic));
            return Aggregate(items);
        }

        private static string BuildDiagnostic(List<CertificationEvidence> items, CertificationStatus status)
        {
            var parts = new List<string>();
            for (int i = 0; i < items.Count; i++)
                parts.Add(items[i].Check + "=" + items[i].Status +
                    (string.IsNullOrEmpty(items[i].Diagnostic) ? string.Empty : " (" + items[i].Diagnostic + ")"));
            return status + ": " + string.Join("; ", parts.ToArray());
        }
    }
}
