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

void main()
{
    vec4 texel = treeTexel();
    // Also a little towards the sun: a leaf card shades only the leaves behind it.
    float daylight = uDaylight * sunAt(fragStill + 0.02 * fragNormal + 0.03 * uSunDirection, SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(fragStill);
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * fragColor * addLight(light, fragCarriedLight);
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(toLinear(color), 1.0);
}
