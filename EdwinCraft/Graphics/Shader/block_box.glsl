// Part of a block, as BlockShapes.BoxCodes numbers them: 0 the whole block, 1 its lower half, 2 its upper half, 3 to 6 the
// step of stairs at +X, -X, +Z, -Z (half of the upper half), 7 a small box on the floor, from 64 on a column of so many
// eighths. Moves a corner of the unit cube there.
vec3 boxCorner(uint box, vec3 corner)
{
    vec3 low = vec3(0.0), high = vec3(1.0);
    if (box == 1u) high.y = 0.5;
    if (box >= 2u && box <= 6u) low.y = 0.5;
    if (box == 3u) low.x = 0.5;
    if (box == 4u) high.x = 0.5;
    if (box == 5u) low.z = 0.5;
    if (box == 6u) high.z = 0.5;
    if (box == 7u) { low.xz = vec2(0.3); high = vec3(0.7, 0.4, 0.7); }
    if (box >= 64u)
    {
        float reach = float((box & 7u) + 1u) / 16.0;
        low.xz = vec2(0.5 - reach);
        high = vec3(0.5 + reach, float((box >> 3 & 7u) + 1u) / 8.0, 0.5 + reach);
    }
    return mix(low, high, corner);
}

// The part of the block's picture at a point of a face (top, bottom, +Z, -Z, -X, +X). A lower half shows the upper half of
// it on its sides, so that grass hangs over the edge of half a block too.
vec2 boxUv(uint box, int face, vec3 p)
{
    if (box == 1u) p.y += 0.5;
    if (face == 0) return vec2(p.x, 1.0 - p.z);
    if (face == 1) return p.xz;
    if (face == 2) return p.xy;
    if (face == 3) return vec2(1.0 - p.x, p.y);
    if (face == 4) return p.zy;
    return vec2(1.0 - p.z, p.y);
}
