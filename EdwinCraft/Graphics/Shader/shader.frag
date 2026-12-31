#version 460 core
// Interpolated outputs from the vertex shader.
// centroid must match shader.vert (see there).
centroid in vec3 fragTexCoords;
centroid in float fragbrightness;
centroid in float fragHorizontalDistance;
centroid in vec3 fragWorld;
centroid in float fragBlockLight;
centroid in float fragTiled; // 1: the picture repeats on the face; 0: it fills a side of a block; -1: it lies in any way; -2: the same on a plant that sways.
flat in int fragLevel;
flat in int fragSkirt;
flat in vec3 fragNormal;
flat in vec4 fragGround;
const float GROUND_START = 5.0, GROUND_FULL = 30.0; // Blocks from the camera between which the ground takes on the color of its plants.
// Debug view (F4): tint by LOD level, skirts magenta.
uniform int uLodColors;
const vec3 levelColors[9] = vec3[9](vec3(1.0), vec3(0.2, 0.9, 0.2), vec3(0.2, 0.5, 1.0), vec3(1.0, 0.85, 0.1),
    vec3(1.0, 0.45, 0.1), vec3(0.9, 0.1, 0.1), vec3(0.5, 0.2, 0.9), vec3(0.1, 0.9, 0.9), vec3(0.4));

uniform sampler2DArray uTexture;
// Horizontal distance fog hides chunk streaming at the render distance edge. uFogEnd <= 0 disables it.
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
// Day-night light multiplier (1 at day).
uniform float uDaylight;
#include "carried_light.glsl"
#include "add_light.glsl"
#include "sun_shadow.glsl"
#include "light_grid.glsl"
uniform ivec3 uCameraBlock;
uniform vec3 uCameraFraction;
// Texture layer of leaves, tinted by region like grass, so large forests are not one flat green; -1 for none.
uniform float uLeavesLayer;
// Wrap-around world period in blocks (0 = off): the foliage tint repeats with it, so it has no seam.
uniform float uWrapPeriod;
// Texture layer of the fluid (water) block; -1 for none.
uniform float uFluidLayer;
#ifdef FLUID_DITHER
// Fluid faces are drawn with a screen-door pattern
// (every other pixel) so terrain below stays visible without sorting. A separate program because
// discard disables early depth testing for everything it draws. The same program cuts out transparent texels of
// see-through blocks (glass); with see-through water off, those texels show their colour instead.
#endif

// Moving textures: per entry (layer, scroll u, scroll v, wobble) from the block files' "scroll" and "wobble".
#define MAX_ANIMATIONS 8
uniform int uAnimCount;
uniform vec4 uAnim[MAX_ANIMATIONS];
uniform float uTime;

out vec4 outColor;
#include "hdr.glsl"
#include "block_glow.glsl"
#include "block_material.glsl"
#include "block_relief.glsl"

#include "wind.glsl"
#include "meadow.glsl"
// How far blades stand on the grass, 0 without any.
uniform float uGrassRadius;

// Waves on moving fluids in world space, on top of the ripples of their texture: the slope along x and z.
vec2 waveSlope(vec2 xz, float distance)
{
    vec2 slope = vec2(0.0);
    const vec4 waves[4] = vec4[4](vec4(0.9, 0.5, 1.1, 0.09), vec4(-0.6, 1.3, 1.7, 0.08), vec4(2.1, -1.4, 2.3, 0.06), vec4(-2.7, -2.3, 3.1, 0.05));
    for (int i = 0; i < 4; i++) slope += normalize(waves[i].xy) * waves[i].w * cos(dot(xz, waves[i].xy) + waves[i].z * uTime);
    return slope / (1.0 + 0.02 * distance);
}

#include "water.glsl"

// Between high blades the ground lies in the dark. Behind the last ones it takes on the look of a field: the colour of the
// tips, the flowers and plumes, and the gusts that roll over it.
vec3 meadow(vec3 color, int kind, vec2 xz, float distance)
{
    vec4 grass = uGrass[kind], tip = uBlades[kind * 6 + 1], plume = uBlades[kind * 6 + 2];
    float growth = lushness(xz);
    // High blades hide more of it.
    float lush = min(mix(grass.y, grass.z, growth), 1.0);
    if (grass.w > 0.0) color *= grassTint(xz);
    float below = uGrassRadius > 0.0 ? 1.0 - smoothstep(0.35, 0.95, distance / uGrassRadius) : 0.0;
    if (below >= 1.0) return color * mix(1.0, 0.45, lush);
    vec3 field = mix(vec3(1.0), tip.rgb, 0.45 * lush);
    float near = 1.0 - smoothstep(300.0, 500.0, distance);
    if (near <= 0.0) return color * field;
    float tufts = distance < 200.0 ? mix(mix(0.78, 1.16, valueNoise(floor(xz * 4.0) / 4.0 * 1.7, 0.0)), 0.95, smoothstep(60.0, 200.0, distance)) : 0.95;
    float light = mix(1.0, tufts + 0.22 * (gustAt(xz, uTime) - 0.4), lush * near);
    color *= mix(field * light, vec3(mix(1.0, 0.45, lush)), below);

    // In spots like the real ones; far away they melt into one colour.
    float plumes = 4.0 * tip.w, flowers = 4.0 * plume.w, shown = near * (1.0 - below);
    if (plumes + flowers <= 0.0) return color;
    plumes *= plumesAt(xz, growth);
    flowers *= flowersAt(xz) * smoothstep(0.1, 0.3, growth);
    if (plumes + flowers <= 0.0) return color;
    float spots = distance < 250.0 ? mix(smoothstep(0.45, 0.75, valueNoise(xz * 2.3, 0.0)) * 2.0, 1.0, smoothstep(80.0, 250.0, distance)) : 1.0;
    return mix(color, (plume.rgb * plumes + flowerColor(kind, xz) * flowers) / (plumes + flowers), min((plumes + flowers) * spots, 0.8) * shown);
}

void main()
{
#ifdef FLUID_DITHER
    // Farther levels draw no ground under water, so there the sky would shine through.
    // Towards them fewer and fewer pixels are left out, so that no edge shows where they begin.
    const int order[16] = int[16](0, 8, 2, 8, 8, 4, 8, 6, 3, 8, 1, 8, 8, 7, 8, 5); // 8: always drawn
    ivec2 pixel = ivec2(gl_FragCoord.xy) & 3;
    int turn = order[pixel.y * 4 + pixel.x];
    if (fragLevel == 0 && abs(fragTexCoords.z - uFluidLayer) < 0.5 && turn < 8 && float(turn) + 0.5 > 8.0 * smoothstep(24.0, 100.0, fragHorizontalDistance))
        discard;
#endif
    // Derivatives outside any branch, so mip selection stays right when an animated layer or tiled far terrain wraps
    // its coordinates; smooth far terrain repeats the texture per cell, so distant slopes blend to the average colour.
    vec2 uvDx = dFdx(fragTexCoords.xy), uvDy = dFdy(fragTexCoords.xy);
    vec3 place = fragTexCoords;
    vec2 worldDx = dFdx(fragWorld.xz), worldDy = dFdy(fragWorld.xz);
    int anim = -1;
    vec2 current = vec2(0.0);
    for (int i = 0; i < uAnimCount; i++)
        if (abs(fragTexCoords.z - uAnim[i].x) < 0.5) anim = i;
    if (anim >= 0)
    {
        vec4 a = uAnim[anim];
        vec2 uv = fragTexCoords.xy + a.yz * uTime;
        // Ripples in world space, so neighbouring faces sway together without seams.
        uv += a.w * vec2(sin(6.2831853 * (fragWorld.z * 0.25 + fragWorld.y * 0.25 + uTime * 0.35)),
                         sin(6.2831853 * (fragWorld.x * 0.25 - fragWorld.y * 0.25 + uTime * 0.27)));
        if (abs(fragTexCoords.z - uFluidLayer) < 0.5) current = currentAt(fragWorld.xz);
        // Falling from one step of a river to the next.
        if (abs(fragNormal.y) < 0.5) uv.y += 2.0 * min(length(current), 1.0) * uTime;
        place.xy = fract(uv);
    }
    else if (fragTiled > 0.5) place.xy = fract(place.xy);
    bool flows = fragNormal.y > 0.5 && dot(current, current) > 0.0004;
    vec3 relative = fragWorld - vec3(uCameraBlock) - uCameraFraction;
    vec3 relativeDx = dFdx(relative), relativeDy = dFdy(relative);
    Relief relief = Relief(place.xy, fragNormal, false, 1.0, 0.0);
    if (uShine > 0.0 && anim < 0 && fragLevel == 0 && abs(fragTiled) < 0.5)
    {
        relief = reliefAt(place.xy, place.z, fragNormal, relative);
        place.xy = relief.uv;
    }
    vec4 texColor = anim >= 0 || fragTiled > 0.5 || uShine > 0.0 ? textureGrad(uTexture, place, uvDx, uvDy) : texture(uTexture, place);
    if (flows)
    {
        texColor = mix(textureGrad(uTexture, vec3(fract(fragWorld.xz - carriedBy(current, uTime, 0)), place.z), worldDx, worldDy),
                       textureGrad(uTexture, vec3(fract(fragWorld.xz - carriedBy(current, uTime, 1)), place.z), worldDx, worldDy), secondCopy(uTime));
        texColor.rgb = mix(texColor.rgb, vec3(0.85, 0.93, 1.0), 0.55 * foam(fragWorld.xz, current, uTime));
    }
#ifdef FLUID_DITHER
    // See-through blocks (glass) cut out their transparent texels; every other block texture is opaque.
    if (texColor.a < 0.5)
        discard;
#endif
    for (int i = 0; i < GRASS_KINDS && uGrass[i].x >= 0.0; i++)
        if (abs(fragTexCoords.z - uGrass[i].x) < 0.5) texColor.rgb = meadow(texColor.rgb, i, fragWorld.xz, fragHorizontalDistance);
    if (abs(fragTexCoords.z - uLeavesLayer) < 0.5)
        texColor.rgb *= foliageTint(fragWorld.xz);
    // Thin plants leave most of the ground bare. Close by it is seen between them, some way off the field is one color.
    float grown = fragGround.a > 0.0 ? smoothstep(GROUND_START, GROUND_FULL, length(relative)) : 0.0, covered = grown * fragGround.a;
    // Not evenly: a field is denser in some places than in others.
    if (grown > 0.0) texColor.rgb = mix(texColor.rgb, fragGround.rgb * (0.74 + 0.28 * tintNoise(fragWorld.xz, 0.5) + 0.24 * tintNoise(fragWorld.xz, 4.5)), covered);
    float blockLight = clamp(fragBlockLight, 0.0, 1.0);
    // Half a block out of the face: the middle of the cell the light comes through.
    vec2 grid = gridLight(relative + 0.5 * fragNormal);
    // Where the sky does not reach, no ray has to look for the sun.
    uint casters = groundCasters(relative);
    // The shapes of plants stand still, so a swaying one would flicker in its own shade.
    if (fragTiled < -1.5) casters &= ~SHADOW_OF_MODELS;
    // The color of the plants stands for them, so it does not lie in their shade. On the way there one texel after the
    // other leaves it, which takes no second ray.
    if (grown > 0.0 && hash(mod(floor(fragWorld.xz * 32.0), 1024.0)) < grown) casters &= ~SHADOW_OF_MODELS;
    float sun = grid.x > 0.0 ? sunOn(relative, fragNormal, casters) : 1.0;
    sun = sunInRelief(relief, sun);
    float daylight = uDaylight * sun;
    // Lantern light comes with the mesh here, so it also shows beyond the grid.
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(blockLight));
    if (uCarriedLights[0].w > 0.0)
        light = addLight(light, carriedLight(relative, 0.5 * fragNormal));
    // Corner values lie in 0..1; clamp in case a driver still evaluates slightly outside the face.
    vec3 color = texColor.rgb * clamp(fragbrightness, 0.0, 1.0) * light;
    Material material = Material(fragNormal, 0.0, 0.0);
    if (uShine > 0.0)
    {
        float distance = length(relative);
        vec3 u, v;
        if (fragTiled < -0.5) textureAxes(fragNormal, relativeDx, relativeDy, uvDx, uvDy, u, v);
        else textureAxes(fragNormal, u, v);
        material = materialOf(textureGrad(uBlockMaterial, place, uvDx, uvDy), fragNormal, u, v, distance);
        if (anim >= 0 && fragNormal.y > 0.5)
        {
            vec2 slope = flows ? mix(waveSlope(fragWorld.xz - carriedBy(current, uTime, 0), distance), waveSlope(fragWorld.xz - carriedBy(current, uTime, 1), distance), secondCopy(uTime))
                : waveSlope(fragWorld.xz, distance);
            material.normal = normalize(fragNormal - vec3(slope.x, 0.0, slope.y));
        }
        material.smoothness *= 1.0 - covered;
        if (relief.wall) material = Material(relief.normal, 0.0, 0.0);
        color *= reliefLight(relief, material, fragNormal);
    }
    float fog = uFogEnd > 0.0 ? smoothstep(uFogStart, uFogEnd, fragHorizontalDistance) : 0.0;
    color = mix(color, uFogColor, fog);
    vec3 glow = (1.0 - fog) * glowOf(textureGrad(uBlockGlow, place, uvDx, uvDy).r, texColor.rgb);
    // After the fog, so the far levels stay readable.
    if (uLodColors != 0)
        color = fragSkirt != 0 ? vec3(1.0, 0.0, 1.0) : mix(color, levelColors[min(fragLevel, 8)], 0.5);
    vec3 linear = withShine(toLinear(color), texColor.rgb, material, fragNormal, relative, light, grid.x * grid.x * (1.0 - 0.7 * relief.depth), sun, uFogColor, 1.0 - fog);
    outColor = vec4(linear + glow, texColor.a);
}
