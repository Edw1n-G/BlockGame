#version 460 core

in vec3 fragTexture;
in float fragLight;
in vec3 fragPlace, fragNormal;
uniform sampler2DArray uTexture;
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uGlow; // Brightness of a block that gives light, which also shows its sides evenly; 0 for the others.
out vec4 outColor;
#include "carried_light.glsl"
#include "add_light.glsl"
#include "sun_shadow.glsl"
#include "light_grid.glsl"
#include "hdr.glsl"
#include "block_glow.glsl"
#include "block_material.glsl"

void main()
{
    vec4 texel = texture(uTexture, fragTexture);
    if (texel.a < 0.5) discard; // Glass and leaves: holes instead of blending.
    // The hand has a space of its own: the light at the eyes counts.
    float sun = sunAt(vec3(0.0), SHADOW_OF_WORLD), daylight = uDaylight * sun;
    vec2 grid = gridLight(vec3(0.0));
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * max(addLight(fragLight * light, carriedLight(uCarriedLights[0].xyz, vec3(0.0)) * fragLight), vec3(uGlow));
    vec3 normal = normalize(fragNormal);
    Material material = materialOf(texture(uBlockMaterial, fragTexture) * vec4(1.0, 1.0, uShine, 1.0), normal, 0.0);
    vec3 linear = withShine(toLinear(color), texel.rgb, material, normal, fragPlace, light, grid.x * grid.x, sun, uFogColor, 1.0);
    outColor = vec4(linear + glowOf(texture(uBlockGlow, fragTexture).r, texel.rgb), 1.0);
}
