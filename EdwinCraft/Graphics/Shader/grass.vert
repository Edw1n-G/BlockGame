#version 460 core

// Grass blades on grass block tops: one instance per block from grass_collect.comp, a fixed number of blades each.
// Everything about a blade follows from hashes of its block and number, so it looks the same every frame, after every
// remesh and at every distance: far away blades only get fewer, wider and simpler (see GrassRenderer).
layout(std430, binding = 2) readonly buffer BlockBuffer { ivec4 blocks[]; };

const int NEAR_BLADES = 72, FAR_BLADES = 24; // must match GrassRenderer
const int TUFTS = 9; // on a block
const float TEXELS = 16.0;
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

#include "meadow.glsl"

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
    int bladeVertices = uDetailed ? 6 : 4;
    int blade = gl_VertexID / bladeVertices, corner = gl_VertexID % bladeVertices;

    // Hash the canonical block, so blades keep their place when the player crosses the border of a wrap-around world.
    ivec2 cell = item.xz;
    if (uWrapPeriod > 0.0) { int period = int(uWrapPeriod); cell -= period * ivec2(floor(vec2(cell) / float(period))); }
    uint seed = pcg(uint(cell.x) + pcg(uint(cell.y) + pcg(uint(item.y) + pcg(uint(blade)))));
    // Blades stand in tufts that share height and direction, on the grid of the texels of the blocks.
    uint tuft = pcg(uint(blade % TUFTS) + pcg(uint(cell.x) * 3u + pcg(uint(cell.y))));
    vec2 heart = vec2(random(tuft), random(tuft));
    float tuftHeight = random(tuft), tuftAngle = random(tuft) * 6.2831853;
    vec2 spot = fract(heart + (vec2(random(seed), random(seed)) - 0.5) * 0.75);
    spot = (floor(spot * TEXELS) + 0.5) / TEXELS;
    float variation = random(seed), angle = tuftAngle + (random(seed) - 0.5) * 2.2;

    vec3 root = vec3(item.xyz - uCameraBlock) - uCameraFraction + vec3(spot.x, (item.w >> 14 & 1) != 0 ? 0.5 : 1.0, spot.y);
    float distance = length(root.xz - uCullingCamera.xz);
    vec2 world = vec2(cell) + spot;
    float lush = lushness(world);
    // Thin grass has half the blades.
    float share = density(distance) * mix(0.5, 1.0, smoothstep(0.0, 0.4, lush));
    // Blades leave one after the other, each shrinking into the ground, so nothing pops.
    float grown = clamp((share * float(NEAR_BLADES) - float(blade)) / 3.0, 0.0, 1.0);
    if (grown <= 0.0) { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); fragColor = fragLight = vec3(0.0); fragHorizontalDistance = 0.0; return; }

    vec4 grass = uGrass[(item.w >> 12) & 3];
    float height = mix(grass.y, grass.z, lush) * mix(0.55, 1.1, tuftHeight) * mix(0.6, 1.15, variation) * grown;
    height = max(floor(height * TEXELS), 1.0) / TEXELS;

    // t: height along the blade, side: -1 left edge, 1 right edge. Blades end square, like everything made of blocks.
    float t = float(corner / 2) * (uDetailed ? 0.5 : 1.0), side = float(corner % 2) * 2.0 - 1.0;

    // Wider where fewer blades stand, and never much thinner than a pixel, which would flicker.
    float width = 0.5 / TEXELS * min(inversesqrt(max(share, 0.05)), 2.0);
    float pixel = 2.0 * length(root) / (uProjection[1][1] * uViewportHeight);
    width = max(width, min(pixel * 0.6, 0.1));

    // Wind: bands of gusts, bent by noise, that travel across the land; blades differ a little and also tremble.
    const vec2 windDirection = vec2(0.8, 0.6);
    float band = dot(world, windDirection) * 0.4 + 2.3 * tintNoise(world, 7.0);
    float gust = 0.5 + 0.5 * sin(band - uTime * 1.7);
    float sway = (0.1 + 0.55 * gust * gust) * mix(0.8, 1.0, variation) + 0.05 * sin(uTime * 6.0 + angle * 3.0);
    angle = floor(angle / 0.7853982 + 0.5) * 0.7853982; // eight directions, like the edges of blocks
    vec2 facing = vec2(cos(angle), sin(angle));
    // The root stays put and the tip moves most.
    vec2 lean = (facing * mix(0.2, 0.45, variation) + windDirection * sway * uWind) * height * t * t;
    float drop = dot(lean, lean) / max(height, 0.01) * 0.4; // a bent blade is lower

    // Whoever stands in it pushes it aside.
    vec2 away = root.xz - uCullingCamera.xz;
    float below = uCullingCamera.y - root.y;
    if (below > 0.0 && below < 2.2) lean += away / max(distance, 0.05) * 0.8 * (1.0 - smoothstep(0.2, 1.1, distance)) * min(height, 1.0) * t;

    if (uDetailed) lean = floor(lean * TEXELS + 0.5) / TEXELS;
    vec3 position = root + vec3(lean.x, height * t - drop, lean.y);
    position.xz += vec2(-facing.y, facing.x) * side * width;
    gl_Position = uProjection * uView * vec4(position, 1.0);

    // Colour: the ground's average, darker at the root (little light gets there) and brighter at the tip. The contrast
    // fades with distance, so the grass blends into the bare ground behind its edge.
    vec3 ground = textureLod(uTexture, vec3(0.5, 0.5, grass.x), 8.0).rgb;
    if (grass.w > 0.0) ground *= grassTint(vec2(item.xz) + spot);
    vec3 gradient = mix(mix(vec3(0.6, 0.66, 0.64), vec3(0.26, 0.34, 0.33), min(height, 1.0)), vec3(1.08, 1.12, 0.96), t) * mix(0.8, 1.12, floor(variation * 4.0) / 3.0);
    // High tufts bear seeds.
    gradient *= mix(vec3(1.0), vec3(1.14, 1.02, 0.7), smoothstep(0.4, 0.8, lush) * t * step(0.8, tuftHeight));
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
    if (corner != 2) return;
    float blockLight = float((light >> 8) & 15u) / 15.0;
    float daylight = uDaylight * sunAt(root + vec3(0.0, 0.05, 0.0), SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(root + vec3(0.0, 0.5, 0.0));
    vec3 lit = max(vec3(daylightAt(daylight, grid)), lanternLight(blockLight));
    fragLight = addLight(lit, carriedLight(root, vec3(0.0, 0.5, 0.0)));
}
