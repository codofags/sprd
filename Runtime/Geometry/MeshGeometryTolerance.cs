namespace SporeShipCreator
{
    /// <summary>Shared geometric tolerances for profile deduplication, mesh edge welding and region tessellation.</summary>
    public static class MeshGeometryTolerance
    {
        // A single 1e-5 m positional/profile tolerance avoids the previous 1e-6 scanline
        // vertices being welded together by the mesh topology validator at 1e-5.
        public const float Position = 0.00001f;
        public const float Profile = Position;
        public const float Polygon = Position;
        public const float MinimumFeature = Position * 10f;
    }
}
