#version 460 core

// Grass blades on grass block tops: one instance per block from grass_collect.comp, a fixed number of blades each.
// Everything about a blade follows from hashes of its block and number, so it looks the same every frame, after every
// remesh and at every distance: far away blades only get fewer, wider and simpler (see GrassRenderer).
layout(std430, binding = 2) readonly buffer BlockBuffer { ivec4 blocks[]; };

const int NEAR_BLADES = 72, FAR_BLADES = 24; // must match GrassRenderer
const int TUFTS = 9; // on a block
const float CLUMP_SIZE = 2.1; // blocks between the hearts of two clumps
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
flat out float fragSun; // the share of it that comes straight from the sun
out vec3 fragGlow; // what the sun adds: it shines through the blades and on their bent backs
out float fragHorizontalDistance;

uint pcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}
float random(inout uint seed) { seed = pcg(seed); return float(seed >> 8) / 16777216.0; }

#include "wind.glsl"
#include "grass_reach.glsl"
#include "meadow.glsl"

// Blades belong to the nearest of the scattered hearts of clumps, as in Ghost of Tsushima. A clump shares height, colour and
// direction and goes on across the borders of blocks, so that a field looks grown and not sown.
struct Clump { vec2 outwards; float height, hue, angle; };
Clump clumpAt(vec2 world)
{
    float cells = 0.0, scale = 1.0 / CLUMP_SIZE;
    if (uWrapPeriod > 0.0) { cells = floor(uWrapPeriod * scale); scale = cells / uWrapPeriod; }
    vec2 p = world * scale, cell = floor(p), nearest = vec2(0.0), away = vec2(0.0);
    float best = 9.0;
    for (int i = 0; i < 9; i++)
    {
        vec2 c = cell + vec2(i % 3 - 1, i / 3 - 1);
        vec2 d = p - c - vec2(cellHash(c, cells), cellHash(c + 0.37, cells));
        if (dot(d, d) < best) { best = dot(d, d); nearest = c; away = d; }
    }
    return Clump(away, cellHash(nearest + 0.13, cells), cellHash(nearest + 0.71, cells), cellHash(nearest + 0.53, cells) * 6.2831853);
}

// Share of the near blades that stand at a distance: all of them close by, the far blade count where the simple blade
// takes over, thinning out to none at the radius.
float density(float d, float radius)
{
    const float far = float(FAR_BLADES) / float(NEAR_BLADES);
    if (d < uNearRadius) return mix(1.0, far, smoothstep(uNearRadius * 0.4, uNearRadius, d));
    float t = clamp((d - uNearRadius) / max(radius - uNearRadius, 1.0), 0.0, 1.0);
    return far * mix(1.0, 0.5, t) * (1.0 - smoothstep(0.75, 1.0, t));
}

void main()
{
    ivec4 item = blocks[gl_InstanceIndex];
    int bladeVertices = uDetailed ? 7 : 4;
    int blade = gl_VertexID / bladeVertices, corner = gl_VertexID % bladeVertices;

    // Hash the canonical block, so blades keep their place when the player crosses the border of a wrap-around world.
    ivec2 cell = item.xz;
    if (uWrapPeriod > 0.0) { int period = int(uWrapPeriod); cell -= period * ivec2(floor(vec2(cell) / float(period))); }
    uint seed = pcg(uint(cell.x) + pcg(uint(cell.y) + pcg(uint(item.y) + pcg(uint(blade)))));
    // Blades stand in tufts, on the grid of the texels of the blocks.
    uint tuft = pcg(uint(blade % TUFTS) + pcg(uint(cell.x) * 3u + pcg(uint(cell.y))));
    vec2 heart = vec2(random(tuft), random(tuft));
    vec2 spot = fract(heart + (vec2(random(seed), random(seed)) - 0.5) * 0.75);
    spot = (floor(spot * TEXELS) + 0.5) / TEXELS;

    vec3 root = vec3(item.xyz - uCameraBlock) - uCameraFraction + vec3(spot.x, (item.w >> 15 & 1) != 0 ? 0.5 : 1.0, spot.y);
    float distance = length(root.xz - uCullingCamera.xz);
    vec2 world = vec2(cell) + spot;
    float lush = lushness(world);
    int kind = (item.w >> 12) & 7;
    // Thin grass has half the blades.
    float share = density(distance, uRadius * grassReach(uGrass[kind])) * mix(0.5, 1.0, smoothstep(0.0, 0.4, lush));
    // Blades leave one after the other, each shrinking into the ground, so nothing pops.
    float grown = clamp((share * float(NEAR_BLADES) - float(blade)) / 3.0, 0.0, 1.0);
    fragColor = fragLight = fragGlow = vec3(0.0); fragSun = fragHorizontalDistance = 0.0;
    if (grown <= 0.0) { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); return; }

    vec4 grass = uGrass[kind], look = uBlades[kind * 6], tip = uBlades[kind * 6 + 1], plume = uBlades[kind * 6 + 2];
    float variation = random(seed), turn = random(seed) - 0.5, phase = random(seed) * 6.2831853, chance = random(seed);
    Clump clump = clumpAt(world);

    // Some blades are stalks with a plume or a flower.
    const int BLADE = 0, PLUME = 1, FLOWER = 2;
    int form = BLADE;
    if (chance < tip.w + plume.w)
    {
        if (chance < tip.w * plumesAt(world, lush)) form = PLUME;
        else if (chance >= tip.w && chance < tip.w + plume.w * flowersAt(world) * smoothstep(0.1, 0.3, lush)) form = FLOWER;
    }

    float height = mix(grass.y, grass.z, lush) * mix(1.0, mix(0.55, 1.25, clump.height), look.z) * mix(0.65, 1.1, variation);
    if (form == PLUME) height = max(height, grass.z * 0.7) * 1.25;
    if (form == FLOWER) height = max(height * 1.1, 0.35);
    height = clamp(height, 0.03, 1.95) * grown;

    // The rows of corners of a near blade are 0, 1, 2 and its tip; a far one has only the first and the last.
    int row = corner / 2;
    float side = corner == 6 ? 0.0 : float(corner % 2) * 2.0 - 1.0;
    // Before the far blade takes over, the near one becomes as straight and wide as it.
    float simple = uDetailed ? smoothstep(uNearRadius * 0.7, uNearRadius, distance) : 1.0;
    float t, profile;
    if (!uDetailed) { t = float(row); profile = row == 0 ? 1.0 : 0.4; }
    else { t = float[4](0.0, 0.4, 0.75, 1.0)[row]; profile = float[4](1.0, 0.95, 0.66, 0.0)[row]; }
    bool head = row >= (uDetailed ? 2 : 1) && form != BLADE;
    if (form == PLUME)
    {
        if (uDetailed) t = float[4](0.0, 0.55, 0.72, 1.0)[row];
        profile = head && corner != 6 ? 1.15 : corner == 6 ? 0.0 : 0.4;
    }
    else if (form == FLOWER)
    {
        if (uDetailed) t = float[4](0.0, 1.0 - 0.2 / max(height, 0.25), 1.0 - 0.08 / max(height, 0.25), 1.0)[row];
        profile = head && corner != 6 ? 2.0 : corner == 6 ? 0.0 : 0.35;
    }

    // Of far stalks only the heads are drawn: the grass hides the rest.
    if (!uDetailed && form != BLADE)
    {
        t = row == 1 ? 1.0 : form == PLUME ? 0.62 : 1.0 - 0.18 / max(height, 0.25);
        profile = form == FLOWER ? 1.7 : row == 1 ? 0.4 : 1.2;
        head = true;
    }

    // Wider where fewer blades stand, and never much thinner than a pixel, which would flicker.
    float width = 0.5 / TEXELS * look.y * (form == BLADE ? min(inversesqrt(max(share, 0.05)), 2.0) : 1.0);
    float pixel = 2.0 * length(root) / (uProjection[1][1] * uViewportHeight);
    width = max(width, min(pixel * 0.6, 0.1));

    // Which way the blade leans and how far: with its clump, out of the middle of it, down in the wind, and away from whoever
    // stands in the grass.
    float angle = clump.angle + turn * mix(5.0, 2.2, look.z), gust = gustAt(world, uTime);
    vec2 facing = vec2(cos(angle), sin(angle));
    vec2 lean = facing * look.x * mix(0.5, 1.3, variation) + clump.outwards * look.x * look.z * 1.4;
    lean += WIND_DIRECTION * (0.1 + 0.75 * gust) * uWind * mix(0.75, 1.0, variation);
    lean += facing * 0.07 * (0.4 + gust) * sin(uTime * 4.0 + phase);
    if (form != BLADE) lean *= 0.55; // stalks are stiff
    vec2 away = root.xz - uCullingCamera.xz;
    float under = uCullingCamera.y - root.y;
    if (under > 0.0 && under < 2.2) lean = mix(lean, away / max(distance, 0.05) * 1.4, 1.0 - smoothstep(0.2, 1.1, distance));

    // The blade is a curve that keeps its length: its lower half stands steeper than its upper one.
    float bend = length(lean);
    vec2 to = lean / max(bend, 1e-4);
    bend = min(bend, 1.3);
    vec3 middle = 0.5 * height * vec3(to * sin(bend * 0.45), cos(bend * 0.45)).xzy;
    vec3 end = middle + 0.5 * height * vec3(to * sin(min(bend * 1.45, 1.75)), cos(min(bend * 1.45, 1.75))).xzy;
    vec3 along = mix(mix(middle, end - middle, t), end * 0.5, simple); // half the slope of the curve
    vec3 bow = mix(2.0 * t * (1.0 - t) * middle + t * t * end, t * end, simple);

    // Blades show their flat side to where they lean. One seen from its edge turns a little, or it would vanish.
    vec2 across = form == BLADE ? normalize(mix(vec2(-facing.y, facing.x), vec2(-to.y, to.x) * (dot(facing, to) < 0.0 ? -1.0 : 1.0), 0.7) + 1e-4) : vec2(0.0);
    vec2 view = normalize(root.xz + 1e-4), broad = vec2(-view.y, view.x);
    float edge = abs(dot(across, view));
    across = form != BLADE ? broad : normalize(mix(across, broad * (dot(across, broad) < 0.0 ? -1.0 : 1.0), 0.75 * smoothstep(0.6, 1.0, edge)));
    vec3 position = root + bow;
    position.xz += across * side * width * profile;
    gl_Position = uProjection * uView * vec4(position, 1.0);

    // Colour: the ground's average, darker at the root (little light gets there) and brighter at the tip. The contrast
    // fades with distance, so the grass blends into the bare ground behind its edge.
    vec3 ground = textureLod(uTexture, vec3(0.5, 0.5, grass.x), 8.0).rgb;
    if (grass.w > 0.0) ground *= grassTint(vec2(item.xz) + spot);
    vec3 low = mix(vec3(0.6, 0.66, 0.64), vec3(0.22, 0.3, 0.3), min(height, 1.0));
    vec3 gradient = mix(low, tip.rgb * 1.04, t) * mix(0.86, 1.1, variation);
    // Clumps differ from fresh to dry.
    gradient *= mix(vec3(1.0), mix(vec3(0.8, 0.95, 0.92), vec3(1.17, 1.04, 0.8), clump.hue), look.z * (0.4 + 0.6 * t));
    gradient *= 1.0 + 0.16 * (gust - 0.4) * t;
    vec3 color = ground * mix(gradient, mix(vec3(1.0), tip.rgb, 0.45), 0.8 * smoothstep(0.3, 1.0, distance / uRadius));
    if (head) color = (form == PLUME ? plume.rgb : flowerColor(kind, world)) * mix(0.85, 1.1, variation) * (row == 2 && uDetailed ? 0.9 : 1.05);
    // Light of the block top at the root: corner AO (order (0,1), (1,1), (1,0), (0,0) in x and z) and lantern light.
    uint light = uint(item.w);
    vec4 ao = vec4(aoLookup[light & 3u], aoLookup[(light >> 2) & 3u], aoLookup[(light >> 4) & 3u], aoLookup[(light >> 6) & 3u]);
    color *= mix(mix(ao.w, ao.z, spot.x), mix(ao.x, ao.y, spot.x), spot.y);
    fragColor = color;
    fragHorizontalDistance = length(position.xz);

    // The sun shines through blades that stand against it, and on what of them lies across its rays. The normal is rounded
    // towards the edges.
    vec3 broadside = vec3(across.x, 0.0, across.y), normal = normalize(cross(broadside, along) + 1e-5);
    normal = normalize(normal + broadside * side * 0.5);
    float through = pow(max(dot(normalize(position), uSunDirection), 0.0), 4.0);
    fragGlow = color * t * (vec3(1.0, 0.95, 0.45) * 0.7 * through + 0.3 * abs(dot(normal, uSunDirection)));

    // A blade is lit evenly, by the light at its root. Only the corners that triangles start with ask for it (see
    // GrassRenderer.Indices): the ray to the sun costs more than all the rest.
    if (corner != 2) return;
    float blockLight = float((light >> 8) & 15u) / 15.0;
    float sun = sunAt(root + vec3(0.0, 0.05, 0.0), SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(root + vec3(0.0, 0.5, 0.0));
    float daylight = daylightAt(uDaylight * sun, grid);
    fragSun = max(daylight - daylightAt(uDaylight * (1.0 - uSunShadow), grid), 0.0);
    fragLight = addLight(max(vec3(daylight), lanternLight(blockLight)), carriedLight(root, vec3(0.0, 0.5, 0.0)));
}
