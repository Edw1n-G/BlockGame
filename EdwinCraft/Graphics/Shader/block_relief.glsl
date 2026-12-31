// Height maps of blocks: close by, every texel is a small column that stands as high as the map says, with walls of its own.
// Needs block_material.glsl (textureAxes). See TextureArray.Height.
uniform sampler2DArray uBlockHeight; // 1 at the face of the block, 0 RELIEF_DEPTH below it.

const float RELIEF_DEPTH = 0.125; // Blocks; must match TextureArray.DepthInTexels.
const float RELIEF_END = 20.0;    // Blocks from the camera. The columns sink back into the face on the way there.
const int RELIEF_STEPS = 24, RELIEF_SHADE_STEPS = 6;

struct Relief
{
    vec2 uv;      // The texel one really sees.
    vec3 normal;  // Of the wall of a column, or of the face.
    bool wall;
    float open;   // 1 where the sun reaches it, 0 in the shade of a higher texel.
    float depth;  // 0 at the face, 1 at the deepest.
};

float depthAt(ivec2 texel, ivec2 size, float layer)
{
    // Goes on at the other side, as the picture does on the next block.
    texel = ((texel % size) + size) % size;
    return RELIEF_DEPTH * (1.0 - texelFetch(uBlockHeight, ivec3(texel, int(layer + 0.5)), 0).r);
}

// at: relative to the camera. Follows the look through the texels until it meets a column.
// u, v: the directions the picture runs in. Where it is drawn smaller or larger than a block, so is the depth.
Relief reliefAt(vec2 uv, float layer, vec3 normal, vec3 u, vec3 v, vec3 at)
{
    Relief found = Relief(uv, normal, false, 1.0, 0.0);
    float distance = length(at), strength = 1.0 - smoothstep(0.5 * RELIEF_END, RELIEF_END, distance);
    if (strength <= 0.0) return found;
    ivec2 size = textureSize(uBlockHeight, 0).xy;
    vec2 texels = vec2(size), start = clamp(uv, 0.0, 0.99999) * texels;
    ivec2 cell = ivec2(floor(start));
    float depth = strength * depthAt(cell, size, layer);
    vec3 look = at / distance;
    float down = max(-dot(look, normal), 0.05);
    vec2 along = vec2(dot(look, u), dot(look, v)) / down * texels; // Texels per block of depth.
    vec2 perCell = 1.0 / max(abs(along), vec2(1e-5));
    ivec2 way = ivec2(along.x < 0.0 ? -1 : 1, along.y < 0.0 ? -1 : 1);
    vec2 next = (vec2(along.x < 0.0 ? 0.0 : 1.0, along.y < 0.0 ? 0.0 : 1.0) - fract(start)) * vec2(way) * perCell;
    float reached = 0.0;
    for (int i = 0; i < RELIEF_STEPS && depth > reached; i++)
    {
        float border = min(next.x, next.y);
        if (border >= depth) { reached = depth; found.wall = false; break; } // Down on the top of this column.
        bool sideways = next.x < next.y;
        if (sideways) { cell.x += way.x; next.x += perCell.x; found.normal = -float(way.x) * u; }
        else { cell.y += way.y; next.y += perCell.y; found.normal = -float(way.y) * v; }
        reached = border;
        depth = strength * depthAt(cell, size, layer);
        found.wall = depth < reached;
    }
    if (!found.wall) found.normal = normal;
    vec2 hit = start + along * reached;
    found.uv = (vec2(((cell % size) + size) % size) + 0.5) / texels;
    found.depth = reached / RELIEF_DEPTH;

    // From there towards the sun.
    float up = dot(uSunDirection, normal);
    if (uSunShadow > 0.0 && up > 0.05 && reached > 0.0)
    {
        vec2 toSun = vec2(dot(uSunDirection, u), dot(uSunDirection, v)) / up * texels;
        // A wall starts in the texel before it.
        vec2 from = found.wall ? hit + 0.02 * vec2(dot(found.normal, u), dot(found.normal, v)) : hit;
        for (int i = 1; i <= RELIEF_SHADE_STEPS; i++)
        {
            float height = reached * (1.0 - float(i) / float(RELIEF_SHADE_STEPS));
            ivec2 over = ivec2(floor(from + toSun * (reached - height)));
            if (over != cell && strength * depthAt(over, size, layer) < height - 0.002) { found.open = 0.0; break; }
        }
    }
    return found;
}

// The same on a side of a block.
Relief reliefAt(vec2 uv, float layer, vec3 normal, vec3 at)
{
    vec3 u, v;
    textureAxes(normal, u, v);
    return reliefAt(uv, layer, normal, u, v, at);
}

// How bright the bumps and columns leave a texel; the shade between columns is in relief.open.
float reliefLight(Relief relief, Material material, vec3 normal) { return bumpLight(material, normal) * (1.0 - 0.35 * relief.depth); }

// Takes the sun from what stands in the shade of a higher texel or on the far side of a column. sun: result of sunOn.
float sunInRelief(Relief relief, float sun)
{
    if (relief.open >= 1.0 && !relief.wall) return sun;
    float open = relief.wall ? relief.open * step(0.0, dot(relief.normal, uSunDirection)) : relief.open;
    return min(sun, 1.0 - uSunShadow * (1.0 - open));
}
