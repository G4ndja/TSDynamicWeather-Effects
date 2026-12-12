using System;

namespace TSDynamicWeatherEffects
{
    // A column stores the highest tile underside. A sloping roof is always above its
    // own underside, so it can collect snow without needing a slope approximation.
    internal sealed class SnowRoofMap
    {
        public const float OpenSky = -1000000f;
        private const int MaxSide = 2048;
        public int MinX { get; private set; }
        public int MinZ { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public float CellsPerUnit { get; private set; }
        public float[] Heights { get; private set; } = Array.Empty<float>();

        public void Begin(int minX, int minZ, int maxX, int maxZ)
        {
            // Tiles snap to half-unit steps. Bound memory even for widely separated sectors.
            MinX = minX;
            MinZ = minZ;
            CellsPerUnit = 2f;
            while (Math.Max(maxX - minX, maxZ - minZ) * CellsPerUnit > MaxSide)
                CellsPerUnit *= 0.5f;
            Width = Math.Max(1, (int)Math.Ceiling((maxX - minX) * CellsPerUnit));
            Height = Math.Max(1, (int)Math.Ceiling((maxZ - minZ) * CellsPerUnit));
            if (Heights.Length != Width * Height) Heights = new float[Width * Height];
            Array.Fill(Heights, OpenSky);
        }

        public void AddTile(float left, float bottom, float right, float top, float underside)
        {
            int x0 = Math.Max(0, (int)Math.Ceiling((left - MinX) * CellsPerUnit - 0.5f));
            int z0 = Math.Max(0, (int)Math.Ceiling((bottom - MinZ) * CellsPerUnit - 0.5f));
            int x1 = Math.Min(Width, (int)Math.Ceiling((right - MinX) * CellsPerUnit - 0.5f));
            int z1 = Math.Min(Height, (int)Math.Ceiling((top - MinZ) * CellsPerUnit - 0.5f));
            for (int z = z0; z < z1; z++)
            for (int i = z * Width + x0, end = z * Width + x1; i < end; i++)
                if (Heights[i] < underside) Heights[i] = underside;
        }
    }
}
