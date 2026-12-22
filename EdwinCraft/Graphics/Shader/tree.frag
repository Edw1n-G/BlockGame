#version 460 core

in vec3 fragColor;
in vec3 fragUv;
in float fragHorizontalDistance;
in vec3 fragCarriedLight;
#include "add_light.glsl"
in float fragFadeDistance;
in vec3 fragStill;
in vec3 fragNormal;
#include "sun_shadow.glsl"
#include "light_grid.glsl"

uniform sampler2DArray uTexture; // TreeTextures: barks and leaf cards, nearest texels
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
// The tree meshes end here and fartree.vert takes over; the two share the pixels in between. 0 draws all.
uniform float uFadeEnd;

out vec4 outColor;
#include "hdr.glsl"

void main()
{
    if (uFadeEnd > 0.0)
    {
        float fade = smoothstep(uFadeEnd - 40.0, uFadeEnd, fragFadeDistance);
        // 4x4 ordered dither, stable on screen.
        ivec2 p = ivec2(gl_FragCoord.xy) & 3;
        int bayer[16] = int[16](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
        if (fade > (float(bayer[p.y * 4 + p.x]) + 0.5) / 16.0) discard;
    }
    vec4 texel = texture(uTexture, fragUv);
    if (texel.a < 0.5) discard; // Leaf cards are cut out, no sorting needed.
    // Also a little towards the sun: a leaf card shades only the leaves behind it.
    float daylight = uDaylight * sunAt(fragStill + 0.02 * fragNormal + 0.03 * uSunDirection, SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS);
    vec2 grid = gridLight(fragStill);
    vec3 light = max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y));
    vec3 color = texel.rgb * fragColor * addLight(light, fragCarriedLight);
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(toLinear(color), 1.0);
}
