using System;

namespace WW2.Sim
{
    /// <summary>
    /// Who holds the ground, on a coarse grid (default 2 km cells). The frontline is the boundary between Axis and Soviet cells.
    /// Water and neutral countries are never taken.
    /// </summary>
    public sealed class ControlGrid
    {
        public const byte Water = 255;

        public readonly int W, H;
        public readonly float CellKm;
        readonly byte[] side;

        /// <summary>Incremented whenever any cell changes owner.</summary>
        public int Version { get; private set; }

        public ControlGrid(int w, int h, float cellKm)
        {
            W = w; H = h; CellKm = cellKm;
            side = new byte[w * h];
        }

        /// <summary>Initial ownership from the terrain grid's country raster (majority-free: sample the cell centre).</summary>
        public static ControlGrid FromTerrain(TerrainGrid grid, MapFile map, float cellKm)
        {
            int w = (int)Math.Ceiling(grid.WidthKm / cellKm), h = (int)Math.Ceiling(grid.HeightKm / cellKm);
            var cg = new ControlGrid(w, h, cellKm);
            var sideById = new Side[256];
            if (map != null && map.countries != null) foreach (var c in map.countries) if (c.id >= 0 && c.id < 256) sideById[c.id] = c.Side;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float kx = (x + 0.5f) * cellKm, ky = (y + 0.5f) * cellKm;
                    var t = grid.TerrainAt(kx, ky);
                    cg.side[y * w + x] = TerrainGrid.IsWater(t) ? Water : (byte)sideById[grid.CountryAt(kx, ky)];
                }
            return cg;
        }

        public float WidthKm { get { return W * CellKm; } }
        public float HeightKm { get { return H * CellKm; } }

        public bool InBounds(int cx, int cy) { return cx >= 0 && cy >= 0 && cx < W && cy < H; }

        public byte Raw(int cx, int cy) { return side[cy * W + cx]; }
        public byte RawAt(int i) { return side[i]; }

        public Side At(int cx, int cy)
        {
            byte b = side[cy * W + cx];
            return b == Water ? Side.Neutral : (Side)b;
        }

        public Side AtKm(float x, float y)
        {
            int cx = (int)(x / CellKm), cy = (int)(y / CellKm);
            if (!InBounds(cx, cy)) return Side.Neutral;
            return At(cx, cy);
        }

        public bool IsWater(int cx, int cy) { return side[cy * W + cx] == Water; }

        /// <summary>Contestable land: held by Axis or Soviet (not water, not neutral).</summary>
        public bool IsContested(int cx, int cy)
        {
            byte b = side[cy * W + cx];
            return b == (byte)Side.Axis || b == (byte)Side.Soviet;
        }

        public void Set(int cx, int cy, Side s)
        {
            int i = cy * W + cx;
            if (side[i] == Water || side[i] == (byte)s) return;
            side[i] = (byte)s;
            Version++;
            if (cx < dirtyX0) dirtyX0 = cx; if (cx > dirtyX1) dirtyX1 = cx;
            if (cy < dirtyY0) dirtyY0 = cy; if (cy > dirtyY1) dirtyY1 = cy;
        }

        // Dirty rectangle (cells) since the view last took it
        int dirtyX0 = int.MaxValue, dirtyY0 = int.MaxValue, dirtyX1 = -1, dirtyY1 = -1;

        /// <summary>Returns and clears the changed cell rectangle. False when nothing changed.</summary>
        public bool TakeDirty(out int x0, out int y0, out int x1, out int y1)
        {
            x0 = dirtyX0; y0 = dirtyY0; x1 = dirtyX1; y1 = dirtyY1;
            bool any = dirtyX1 >= 0;
            dirtyX0 = dirtyY0 = int.MaxValue; dirtyX1 = dirtyY1 = -1;
            return any;
        }
    }
}
