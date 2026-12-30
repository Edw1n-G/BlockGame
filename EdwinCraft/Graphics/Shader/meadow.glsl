// Colour and height of the grass, the same for the blades (grass.vert) and for the ground below and behind them
// (shader.frag). Needs uWrapPeriod.
uniform sampler2D uMeadow; // PlanetMeadows
// Block tops with blades: texture layer (-1 for none), height of the lowest and highest blades, 1 if tinted by region.
uniform vec4 uGrass[4];

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

// Lattice values repeat every `cells` cells when cells > 0.
float cellHash(vec2 i, float cells) { return hash(cells > 0.0 ? mod(i, cells) : i); }

float valueNoise(vec2 p, float cells)
{
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(cellHash(i, cells), cellHash(i + vec2(1, 0), cells), f.x),
               mix(cellHash(i + vec2(0, 1), cells), cellHash(i + vec2(1, 1), cells), f.x), f.y);
}

// Noise with cells of about `size` blocks; on a wrap-around world the size is adjusted so a whole
// number of cells fits the period.
float tintNoise(vec2 xz, float size)
{
    if (uWrapPeriod <= 0.0) return valueNoise(xz / size, 0.0);
    float cells = max(1.0, floor(uWrapPeriod / size + 0.5));
    return valueNoise(xz * (cells / uWrapPeriod), cells);
}

// Dry yellow-green to lush blue-green over a few hundred blocks, with smaller patches on top.
vec3 foliageTint(vec2 xz)
{
    float n = tintNoise(xz, 160.0) * 0.7 + tintNoise(xz, 40.0) * 0.3;
    return mix(vec3(1.10, 1.03, 0.75), vec3(0.80, 1.0, 0.90), smoothstep(0.2, 0.8, n));
}

// 0 where grass hardly grows, 1 where it grows best.
float growthAt(vec2 xz) { return textureLod(uMeadow, uWrapPeriod > 0.0 ? xz / uWrapPeriod + 0.5 : vec2(0.5), 0.0).r; }

// On a planet the land decides on the colour, too: lush where it grows well, yellowish where it does not.
vec3 grassTint(vec2 xz)
{
    vec3 anywhere = foliageTint(xz);
    if (textureSize(uMeadow, 0).x == 1) return anywhere;
    return mix(anywhere, mix(vec3(1.12, 1.0, 0.72), vec3(0.66, 0.87, 0.72), growthAt(xz)), 0.65);
}

// How high and thick the grass stands, 0 to 1: overgrown patches between lower ones where the land lets it grow.
float lushness(vec2 xz)
{
    float growth = growthAt(xz);
    float patches = smoothstep(0.2, 0.65, tintNoise(xz, 26.0) * 0.7 + tintNoise(xz, 7.0) * 0.3);
    return growth * mix(0.3, 1.0, patches);
}
