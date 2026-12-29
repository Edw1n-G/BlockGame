namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>A map of a planet to look at, seen from above with light from the north-west.</summary>
/// <param name="Size">Pixels along one side.</param>
/// <param name="Rgba">Row by row from the north, four bytes per pixel.</param>
public sealed record PlanetPicture(int Size, byte[] Rgba)
{
    private readonly record struct Color(float R, float G, float B)
    {
        public static Color operator *(Color c, float f) => new(c.R * f, c.G * f, c.B * f);
        public Color To(Color other, float part)
        {
            part = Math.Clamp(part, 0, 1);
            return new(R + (other.R - R) * part, G + (other.G - G) * part, B + (other.B - B) * part);
        }
    }

    private static readonly Color ShallowSea = new(104, 160, 190), DeepSea = new(38, 78, 122), Ice = new(214, 228, 238), Lake = new(70, 130, 176), River = new(44, 104, 168),
        BareGround = new(168, 160, 128), Rock = new(128, 122, 116), Snow = new(238, 242, 246), Sand = new(226, 202, 138), Steppe = new(190, 184, 122),
        ColdGround = new(158, 162, 142), Grass = new(140, 178, 92), Trees = new(70, 124, 62), ColdTrees = new(66, 104, 80), HotTrees = new(36, 104, 46), GiantTrees = new(20, 84, 74);
    private static readonly Color RoadColor = new(120, 72, 40), TrailColor = new(206, 60, 150), Outline = new(20, 20, 20);

    /// <summary>The planet while it is made: with what is known so far.</summary>
    internal static PlanetPicture Of(PlanetGrid grid, float[] height, bool[] sea, float[]? temperature, float[]? moisture, float[]? discharge)
    {
        var rgba = new byte[grid.Count * 4];
        grid.ForEach(p =>
        {
            float warmth = temperature?[p] ?? 12;
            var ground = temperature == null || moisture == null ? BareGround : GroundColor(warmth, moisture[p], 0);
            var color = sea[p] ? SeaColor(height[p], warmth)
                : discharge?[p] > PlanetAtlas.RiverDischarge ? River
                : Lit(grid, height, p, Rocky(ground, warmth, PlanetAtlas.SlopeOf(grid, height, p)));
            Put(rgba, p, color);
        });
        return new PlanetPicture(grid.Size, rgba);
    }

    /// <summary>The finished planet with its places and roads.</summary>
    public static PlanetPicture Of(PlanetAtlas atlas)
    {
        var grid = atlas.Grid;
        var rgba = new byte[grid.Count * 4];
        var height = new float[grid.Count];
        grid.ForEach(p => height[p] = atlas.HeightAt(p));
        grid.ForEach(p =>
        {
            float warmth = atlas.TemperatureAt(p);
            Put(rgba, p, atlas.IsSea(p) ? SeaColor(height[p], warmth) : atlas.IsLake(p) ? Lake : WideRiver(p) ? River
                : Lit(grid, height, p, Rocky(GroundColor(warmth, atlas.MoistureAt(p), atlas.MagicAt(p)), warmth, atlas.SlopeAt(p))));
        });
        foreach (var road in atlas.Roads)
            foreach (int point in road.Points) Put(rgba, point, road.Trail ? TrailColor : RoadColor);
        foreach (var place in atlas.Places.OrderByDescending(p => p.Kind)) Dot(place.Point, Mark(place.Kind));
        if (atlas.Start is { } start) Dot(start, (4, new Color(255, 255, 60)));
        return new PlanetPicture(grid.Size, rgba);

        // Large rivers are drawn wider than one point, or the map would hardly show them.
        bool WideRiver(int p)
        {
            if (atlas.IsRiver(p)) return true;
            for (int d = 0; d < 8; d++)
                if (atlas.IsRiver(grid.Next(p, d)) && atlas.Discharge(grid.Next(p, d)) > PlanetAtlas.RiverDischarge * ((d & 1) == 0 ? 5 : 14)) return true;
            return false;
        }

        void Dot(int middle, (int Radius, Color Color) mark)
        {
            int reach = mark.Radius + 1;
            for (int row = -reach; row <= reach; row++)
            for (int column = -reach; column <= reach; column++)
            {
                float distance = MathF.Sqrt(row * row + column * column);
                if (distance <= mark.Radius + 1.2f) Put(rgba, grid.Offset(middle, column, row), distance <= mark.Radius ? mark.Color : Outline);
            }
        }
    }

    private static (int Radius, Color Color) Mark(PlaceKind kind) => kind switch
    {
        PlaceKind.City => (6, new Color(220, 50, 40)),
        PlaceKind.Town => (3, new Color(250, 160, 50)),
        PlaceKind.Village => (1, new Color(255, 245, 210)),
        PlaceKind.Outpost => (3, new Color(255, 120, 210)),
        PlaceKind.GiantForest => (5, new Color(90, 230, 160)),
        _ => (5, new Color(190, 120, 240))
    };

    private static Color SeaColor(float height, float warmth) => warmth < -4 ? Ice : ShallowSea.To(DeepSea, -height / 90);

    // No list of biomes: the colour slides with warmth and water, as the plants will.
    private static Color GroundColor(float warmth, float moisture, float magic)
    {
        var open = Sand.To(Steppe, (moisture - 0.15f) / 0.3f).To(Grass, (moisture - 0.4f) / 0.45f);
        if (warmth < 12) open = Steppe.To(Grass, (moisture - 0.3f) / 0.5f).To(open, warmth / 12);
        var trees = ColdTrees.To(Trees, (warmth - 4) / 7).To(HotTrees, (warmth - 17) / 6);
        var color = open.To(trees, (moisture - 0.7f) / 0.8f);
        color = ColdGround.To(color, (warmth - 0.5f) / 4.5f);
        return Snow.To(color, (warmth + 3) / 2.5f).To(GiantTrees, (magic - 0.62f) * 2.5f);
    }

    private static Color Rocky(Color ground, float warmth, float slope) => warmth > -2 ? ground.To(Rock, (slope - 0.55f) * 2) : ground;

    private static Color Lit(PlanetGrid grid, float[] height, int p, Color color)
    {
        float Ground(int direction) => MathF.Max(0, height[grid.Next(p, direction)]);
        float light = (Ground(0) - Ground(4) + Ground(2) - Ground(6)) / (2 * grid.Spacing);
        return color * Math.Clamp(1 + 0.95f * light, 0.45f, 1.35f);
    }

    private static void Put(byte[] rgba, int point, Color color)
    {
        rgba[point * 4] = (byte)Math.Clamp(color.R, 0, 255);
        rgba[point * 4 + 1] = (byte)Math.Clamp(color.G, 0, 255);
        rgba[point * 4 + 2] = (byte)Math.Clamp(color.B, 0, 255);
        rgba[point * 4 + 3] = 255;
    }
}
