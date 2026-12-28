#version 460 core

in vec3 fragTexture;
in float fragLight;
in float fragHorizontalDistance;
in vec3 fragCarriedLight;
in vec3 fragPlace;
in vec3 fragNormal;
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
#include "block_material.glsl"

void main()
{
    vec4 texel = texture(uTexture, fragTexture);
    if (texel.a < 0.5) discard;
    float sun = sunAt(fragPlace, SHADOW_OF_WORLD), daylight = uDaylight * sun;
    vec2 grid = gridLight(fragPlace);
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * max(fragLight * addLight(light, fragCarriedLight), vec3(uGlow));
    float fog = uFogEnd > 0.0 ? smoothstep(uFogStart, uFogEnd, fragHorizontalDistance) : 0.0;
    vec3 normal = normalize(fragNormal);
    Material material = materialOf(texture(uBlockMaterial, fragTexture) * vec4(1.0, 1.0, uShine, 1.0), normal, 0.0);
    vec3 linear = withShine(toLinear(mix(color, uFogColor, fog)), texel.rgb, material, normal, fragPlace, light, grid.x * grid.x, sun, uFogColor, 1.0 - fog);
    outColor = vec4(linear + (1.0 - fog) * glowOf(texture(uBlockGlow, fragTexture).r, texel.rgb), 1.0);
}
