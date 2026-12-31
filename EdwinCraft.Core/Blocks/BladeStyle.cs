using System.Numerics;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// How the blades of grass on a block look (<c>properties.bladeStyle</c>). All shares are of the blades, all colours from 0 to 1.
/// </summary>
/// <param name="Lean">How far blades lean without wind, in radians.</param>
/// <param name="Width">Width of a blade in texels of a block.</param>
/// <param name="Clumps">How much clumps differ in height, colour and direction: 0 for a lawn, 1 for a wild meadow.</param>
/// <param name="Tip">What the colour of the ground is multiplied with at the tips.</param>
/// <param name="Plumes">Share of stalks with a plume where the grass stands high.</param>
/// <param name="PlumeColor">Colour of the plumes.</param>
/// <param name="Flowers">Share of flowers where they grow.</param>
/// <param name="FlowerColors">Up to <see cref="MostFlowerColors"/> colours; each patch of flowers has one of them.</param>
public sealed record BladeStyle(float Lean, float Width, float Clumps, Vector3 Tip, float Plumes, Vector3 PlumeColor, float Flowers, IReadOnlyList<Vector3> FlowerColors)
{
    public const int MostFlowerColors = 3;
    /// <summary>Most of a field that may be plumes or flowers.</summary>
    public const float MostHeads = 0.5f;

    /// <summary>What a block gets that names only the height of its blades.</summary>
    public static readonly BladeStyle Plain = new(0.35f, 1, 1, new(1.08f, 1.12f, 0.96f), 0, Vector3.One, 0, [Vector3.One]);

    internal static BladeStyle From(BlockDefinitionLoader.BladeStyleFile? file, string path)
    {
        if (file == null) return Plain;
        float Within(float? value, float standard, float most, string name) => value is not { } v ? standard : v >= 0 && v <= most ? v
            : throw new InvalidDataException(FormattableString.Invariant($"{path}: \"bladeStyle.{name}\" must be from 0 to {most}."));
        Vector3 Color(float[]? value, Vector3 standard, float most, string name) => value == null ? standard : value.Length == 3 && value.All(c => c >= 0 && c <= most) ? new(value)
            : throw new InvalidDataException(FormattableString.Invariant($"{path}: \"bladeStyle.{name}\" must be three numbers [red, green, blue] from 0 to {most}."));
        var flowers = file.FlowerColors ?? [];
        if (flowers.Length > MostFlowerColors) throw new InvalidDataException($"{path}: \"bladeStyle.flowerColors\" has more than {MostFlowerColors} colours.");
        return new(Within(file.Lean, Plain.Lean, 1.2f, "lean"), Math.Max(0.25f, Within(file.Width, Plain.Width, 4, "width")), Within(file.Clumps, Plain.Clumps, 1, "clumps"),
            Color(file.Tip, Plain.Tip, 2, "tip"), Within(file.Plumes, 0, MostHeads, "plumes"), Color(file.PlumeColor, Plain.PlumeColor, 1, "plumeColor"),
            Within(file.Flowers, 0, MostHeads, "flowers"), flowers.Length == 0 ? Plain.FlowerColors : [.. flowers.Select(c => Color(c, default, 1, "flowerColors"))]);
    }
}
