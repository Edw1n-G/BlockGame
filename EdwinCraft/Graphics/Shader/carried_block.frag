#version 460 core

in vec3 fragTexture;
in float fragLight;
in float fragHorizontalDistance;
in vec3 fragCarriedLight;
in vec3 fragPlace;
#include "add_light.glsl"
#include "sun_shadow.glsl"
#include "light_grid.glsl"
uniform sampler2DArray uTexture;
uniform float uDaylight;
uniform float uGlow; // 1 for a block that gives light: it shows at full brightness.
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
out vec4 outColor;
#include "hdr.glsl"
#include "block_glow.glsl"

void main()
{
    vec4 texel = texture(uTexture, fragTexture);
    if (texel.a < 0.5) discard;
    float daylight = uDaylight * sunAt(fragPlace, SHADOW_OF_WORLD);
    vec2 grid = gridLight(fragPlace);
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * max(fragLight * addLight(light, fragCarriedLight), vec3(uGlow));
    float fog = uFogEnd > 0.0 ? smoothstep(uFogStart, uFogEnd, fragHorizontalDistance) : 0.0;
    outColor = vec4(toLinear(mix(color, uFogColor, fog)) + (1.0 - fog) * glowOf(texture(uBlockGlow, fragTexture).r, texel.rgb), 1.0);
}
