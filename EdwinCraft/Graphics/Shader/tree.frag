#version 460 core

in vec3 fragColor;
in float fragHorizontalDistance;
in vec3 fragCarriedLight;
#include "add_light.glsl"
in vec3 fragStill;
in vec3 fragNormal;
#include "sun_shadow.glsl"
#include "light_grid.glsl"
#include "tree_cutout.glsl"

uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;

out vec4 outColor;
#include "hdr.glsl"
#include "block_material.glsl"
#include "block_relief.glsl"

uniform sampler2DArray uBlockColor;
uniform vec3 uBarks; // The block texture layer of each bark.

vec3 withFog(vec3 color, out float fog)
{
    fog = uFogEnd > 0.0 ? smoothstep(uFogStart, uFogEnd, fragHorizontalDistance) : 0.0;
    return mix(color, uFogColor, fog);
}

// Lit like the blocks beside it.
vec4 bark()
{
    // Before any branch: they need the neighbouring pixels.
    vec2 uvDx = dFdx(fragUv.xy), uvDy = dFdy(fragUv.xy);
    vec3 placeDx = dFdx(fragStill), placeDy = dFdy(fragStill);
    // The bark repeats, but the block textures end at their edge.
    vec3 normal = normalize(fragNormal), place = vec3(fract(fragUv.xy), uBarks[int(fragUv.z + 0.5)]);
    float distance = length(fragStill);
    Relief relief = Relief(place.xy, normal, false, 1.0, 0.0);
    // Farther away a texel is smaller than a pixel, and a wood has many trunks there.
    bool close = uShine > 0.0 && distance < BUMPS_END;
    vec3 u, v;
    if (close)
    {
        textureAxes(normal, placeDx, placeDy, uvDx, uvDy, u, v);
        relief = reliefAt(place.xy, place.z, normal, u, v, fragStill);
        if (distance < RELIEF_END) place.xy = relief.uv;
    }
    vec3 texel = textureGrad(uBlockColor, place, uvDx, uvDy).rgb;
    vec2 grid = gridLight(fragStill);
    // No ray has to look where the sky does not reach.
    float sun = grid.x > 0.0 ? sunOn(fragStill + 0.01 * normal + 0.03 * uSunDirection, normal, SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS) : 1.0;
    sun = sunInRelief(relief, sun);
    vec3 light = addLight(max(vec3(daylightAt(uDaylight * sun, grid)), lanternLight(grid.y)), fragCarriedLight);
    vec3 own = texel * fragColor;
    float fog;
    if (!close) return vec4(toLinear(withFog(own * light, fog)), 1.0);
    Material material = materialOf(textureGrad(uBlockMaterial, place, uvDx, uvDy), normal, u, v, distance);
    if (relief.wall) material = Material(relief.normal, 0.0, 0.0);
    vec3 color = withFog(own * light * reliefLight(relief, material, normal), fog);
    // Under the crown there is little sky to mirror: without the square a grey veil lies on dark bark.
    float sky = grid.x * grid.x * light.g * light.g * (1.0 - 0.7 * relief.depth);
    return vec4(withShine(toLinear(color), own, material, normal, fragStill, light, min(sky, 1.0), sun, uFogColor, 1.0 - fog), 1.0);
}

void main()
{
    vec4 texel = treeTexel();
    if (isBark()) { outColor = bark(); return; }
    // Also a little towards the sun: a leaf card shades only the leaves behind it.
    float daylight = uDaylight * sunAt(fragStill + 0.02 * fragNormal + 0.03 * uSunDirection, SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(fragStill);
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * fragColor * addLight(light, fragCarriedLight);
    float fog;
    outColor = vec4(toLinear(withFog(color, fog)), 1.0);
}
