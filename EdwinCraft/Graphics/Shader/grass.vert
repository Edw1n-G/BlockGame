#version 460 core

// Grass blades on grass block tops: one instance per block from grass_collect.comp, a fixed number of blades each.
// Everything about a blade follows from hashes of its block and number, so it looks the same every frame, after every
// remesh and at every distance: far away blades only get fewer, wider and simpler (see GrassRenderer).
layout(std430, binding = 2) readonly buffer BlockBuffer { ivec4 blocks[]; };

const int NEAR_BLADES = 32, FAR_BLADES = 16; // must match GrassRenderer
const float aoLookup[4] = float[4](1.0, 0.8, 0.6, 0.4); // see shader.vert

uniform mat4 uView;
uniform mat4 uProjection;
uniform ivec3 uCameraBlock;
uniform vec3 uCameraFraction;
uniform vec3 uCullingCamera; // the player's camera relative to the viewing one; distances count from there
uniform float uWrapPeriod;
uniform float uRadius;
uniform float uNearRadius;
uniform float uViewportHeight;
uniform float uTime;
uniform float uWind;
uniform bool uDetailed;
uniform sampler2DArray uTexture;
uniform float uGrassLayer;
uniform float uDaylight;
#include "carried_light.glsl"
#include "add_light.glsl"
#include "sun_shadow.glsl"
#include "light_grid.glsl"

out vec3 fragColor;
flat out vec3 fragLight; // of the first corner of each triangle
out float fragHorizontalDistance;

uint pcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}
float random(inout uint seed) { seed = pcg(seed); return float(seed >> 8) / 16777216.0; }

// The next four must match shader.frag, so blades have the colour of the ground they stand on.
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float cellHash(vec2 i, float cells) { return hash(cells > 0.0 ? mod(i, cells) : i); }
float valueNoise(vec2 p, float cells)
{
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(cellHash(i, cells), cellHash(i + vec2(1, 0), cells), f.x),
               mix(cellHash(i + vec2(0, 1), cells), cellHash(i + vec2(1, 1), cells), f.x), f.y);
}
float tintNoise(vec2 xz, float size)
{
    if (uWrapPeriod <= 0.0) return valueNoise(xz / size, 0.0);
    float cells = max(1.0, floor(uWrapPeriod / size + 0.5));
    return valueNoise(xz * (cells / uWrapPeriod), cells);
}
vec3 foliageTint(vec2 xz)
{
    float n = tintNoise(xz, 160.0) * 0.7 + tintNoise(xz, 40.0) * 0.3;
    return mix(vec3(1.10, 1.03, 0.75), vec3(0.80, 1.0, 0.90), smoothstep(0.2, 0.8, n));
}

// Share of the near blades that stand at a distance: all of them close by, the far blade count where the simple blade
// takes over, thinning out to none at the radius.
float density(float d)
{
    const float far = float(FAR_BLADES) / float(NEAR_BLADES);
    if (d < uNearRadius) return mix(1.0, far, smoothstep(uNearRadius * 0.4, uNearRadius, d));
    float t = clamp((d - uNearRadius) / max(uRadius - uNearRadius, 1.0), 0.0, 1.0);
    return far * mix(1.0, 0.5, t) * (1.0 - smoothstep(0.75, 1.0, t));
}

void main()
{
    ivec4 item = blocks[gl_InstanceIndex];
    int bladeVertices = uDetailed ? 7 : 3;
    int blade = gl_VertexID / bladeVertices, corner = gl_VertexID % bladeVertices;

    // Hash the canonical block, so blades keep their place when the player crosses the border of a wrap-around world.
    ivec2 cell = item.xz;
    if (uWrapPeriod > 0.0) { int period = int(uWrapPeriod); cell -= period * ivec2(floor(vec2(cell) / float(period))); }
    uint seed = pcg(uint(cell.x) + pcg(uint(cell.y) + pcg(uint(item.y) + pcg(uint(blade)))));
    vec2 spot = vec2(random(seed), random(seed)) * 0.96 + 0.02;
    float variation = random(seed), angle = random(seed) * 6.2831853;

    vec3 root = vec3(item.xyz - uCameraBlock) - uCameraFraction + vec3(spot.x, 1.0, spot.y);
    float distance = length(root.xz - uCullingCamera.xz);
    float share = density(distance);
    // Blades leave one after the other, each shrinking into the ground, so nothing pops.
    float grown = clamp((share * float(NEAR_BLADES) - float(blade)) / 3.0, 0.0, 1.0);
    if (grown <= 0.0) { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); fragColor = fragLight = vec3(0.0); fragHorizontalDistance = 0.0; return; }

    vec2 world = vec2(cell) + spot;
    float patches = valueNoise(world / 5.0, 0.0);
    float height = mix(0.2, 0.55, patches * patches * (3.0 - 2.0 * patches)) * mix(0.7, 1.15, variation) * grown;

    // t: height along the blade, side: -1 left edge, 1 right edge, 0 tip.
    float t, side;
    if (!uDetailed) { t = corner == 2 ? 1.0 : 0.0; side = corner == 2 ? 0.0 : corner == 0 ? -1.0 : 1.0; }
    else { t = corner == 6 ? 1.0 : float(corner / 2) * 0.36; side = corner == 6 ? 0.0 : float(corner % 2) * 2.0 - 1.0; }

    // Wider where fewer blades stand, and never much thinner than a pixel, which would flicker.
    float width = 0.03 * mix(0.8, 1.2, variation) * min(inversesqrt(max(share, 0.05)), 2.0);
    float pixel = 2.0 * length(root) / (uProjection[1][1] * uViewportHeight);
    width = max(width, min(pixel * 0.6, 0.1)) * (1.0 - 0.45 * t * t);

    // Wind: bands of gusts, bent by noise, that travel across the land; blades differ a little and also tremble.
    const vec2 windDirection = vec2(0.8, 0.6);
    float band = dot(world, windDirection) * 0.4 + 2.3 * valueNoise(world / 7.0, 0.0);
    float gust = 0.5 + 0.5 * sin(band - uTime * 1.7);
    float sway = (0.1 + 0.55 * gust * gust) * mix(0.8, 1.0, variation) + 0.05 * sin(uTime * 6.0 + angle * 3.0);
    vec2 facing = vec2(cos(angle), sin(angle));
    // The root stays put and the tip moves most.
    vec2 lean = (facing * mix(0.2, 0.45, variation) + windDirection * sway * uWind) * height * t * t;
    float drop = dot(lean, lean) / max(height, 0.01) * 0.4; // a bent blade is lower

    vec3 position = root + vec3(lean.x, height * t - drop, lean.y);
    position.xz += vec2(-facing.y, facing.x) * side * width;
    gl_Position = uProjection * uView * vec4(position, 1.0);

    // Colour: the ground's average, darker at the root (little light gets there) and brighter at the tip. The contrast
    // fades with distance, so the grass blends into the bare ground behind its edge.
    vec3 ground = textureLod(uTexture, vec3(0.5, 0.5, uGrassLayer), 8.0).rgb * foliageTint(vec2(item.xz) + spot);
    vec3 gradient = mix(vec3(0.55, 0.62, 0.6), vec3(1.18, 1.22, 1.05), t) * mix(0.88, 1.1, variation);
    gradient *= 1.0 + 0.12 * gust * t;
    vec3 color = ground * mix(gradient, vec3(1.0), 0.8 * smoothstep(0.3, 1.0, distance / uRadius));
    // Light of the block top at the root: corner AO (order (0,1), (1,1), (1,0), (0,0) in x and z) and lantern light.
    uint light = uint(item.w);
    vec4 ao = vec4(aoLookup[light & 3u], aoLookup[(light >> 2) & 3u], aoLookup[(light >> 4) & 3u], aoLookup[(light >> 6) & 3u]);
    color *= mix(mix(ao.w, ao.z, spot.x), mix(ao.x, ao.y, spot.x), spot.y);
    fragColor = color;
    fragHorizontalDistance = length(position.xz);

    // A blade is lit evenly, by the light at its root. Only the corners that triangles start with ask for it (see
    // GrassRenderer.Indices): the ray to the sun costs more than all the rest.
    fragLight = vec3(0.0);
    if (uDetailed ? corner != 3 && corner != 5 : corner != 0) return;
    float blockLight = float((light >> 8) & 15u) / 15.0;
    float daylight = uDaylight * sunAt(root + vec3(0.0, 0.05, 0.0), SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(root + vec3(0.0, 0.5, 0.0));
    vec3 lit = max(vec3(daylightAt(daylight, grid)), lanternLight(blockLight));
    fragLight = addLight(lit, carriedLight(root, vec3(0.0, 0.5, 0.0)));
}
