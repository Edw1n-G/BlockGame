// Colour and height of the grass, the same for the blades (grass.vert) and for the ground below and behind them
// (shader.frag). Needs uWrapPeriod and wind.glsl.
uniform sampler2D uMeadow; // PlanetMeadows
// Block tops with blades: texture layer (-1 for none), height of the lowest and highest blades, 1 if tinted by region.
const int GRASS_KINDS = 8; // must match GrassRenderer.MostTops
uniform vec4 uGrass[GRASS_KINDS];
// How the blades of each kind look (see GrassRenderer.Looks): lean, width, how much clumps differ; tip and share of plumes;
// plumes and share of flowers; the three colours of the flowers.
uniform vec4 uBlades[GRASS_KINDS * 6];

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

// Where flowers stand together, 0 to 1. Each patch has one of the colours of its kind of grass.
float flowersAt(vec2 xz) { return smoothstep(0.52, 0.72, tintNoise(xz + 91.0, 23.0)); }
vec3 flowerColor(int kind, vec2 xz) { return uBlades[kind * 6 + 3 + int(clamp((tintNoise(xz + 37.0, 47.0) - 0.25) * 2.0, 0.0, 0.99) * 3.0)].rgb; }

// Where high grass bears plumes, 0 to 1.
float plumesAt(vec2 xz, float lush) { return smoothstep(0.35, 0.7, lush) * smoothstep(0.35, 0.65, tintNoise(xz + 53.0, 31.0)); }
