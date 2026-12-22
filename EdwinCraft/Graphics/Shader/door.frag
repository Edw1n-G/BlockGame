#version 460 core

in vec3 fragTexture;
in float fragLight;
in float fragHorizontalDistance;
in vec3 fragCarriedLight;
in vec3 fragPlace;
flat in vec3 fragNormal;
#include "add_light.glsl"
#include "sun_shadow.glsl"
#include "light_grid.glsl"
uniform sampler2DArray uTexture;
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
out vec4 outColor;
#include "hdr.glsl"

void main()
{
    vec4 texel = texture(uTexture, fragTexture);
    if (texel.a < 0.5) discard;
    float daylight = uDaylight * sunOn(fragPlace, fragNormal, SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(fragPlace);
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * fragLight * addLight(light, fragCarriedLight);
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(toLinear(color), 1.0);
}
