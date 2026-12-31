#version 460 core

in vec3 fragTexture;
in float fragLight;
in float fragHorizontalDistance;
in vec3 fragCarriedLight;
in vec3 fragPlace;
flat in vec3 fragNormal;
flat in int fragBroad;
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
#include "block_material.glsl"
#include "block_relief.glsl"

void main()
{
    vec2 uvDx = dFdx(fragTexture.xy), uvDy = dFdy(fragTexture.xy);
    vec3 u, v, place = fragTexture;
    // The picture runs the other way on the back of the leaf.
    textureAxes(fragNormal, dFdx(fragPlace), dFdy(fragPlace), uvDx, uvDy, u, v);
    Relief relief = Relief(place.xy, fragNormal, false, 1.0, 0.0);
    // The narrow sides show only a strip of the picture, too little to look into.
    if (uShine > 0.0 && fragBroad != 0)
    {
        relief = reliefAt(place.xy, place.z, fragNormal, u, v, fragPlace);
        place.xy = relief.uv;
    }
    vec4 texel = textureGrad(uTexture, place, uvDx, uvDy);
    if (texel.a < 0.5) discard;
    float sun = sunInRelief(relief, sunOn(fragPlace, fragNormal, SHADOW_OF_WORLD | SHADOW_OF_CHARACTERS));
    float daylight = uDaylight * sun;
    vec2 grid = gridLight(fragPlace);
    vec3 light = addLight(max(vec3(daylightAt(daylight, grid)), lanternLight(grid.y)), fragCarriedLight);
    vec3 color = texel.rgb * fragLight * light;
    Material material = Material(fragNormal, 0.0, 0.0);
    if (uShine > 0.0)
    {
        material = relief.wall ? Material(relief.normal, 0.0, 0.0)
            : materialOf(textureGrad(uBlockMaterial, place, uvDx, uvDy), fragNormal, u, v, length(fragPlace));
        color *= reliefLight(relief, material, fragNormal);
    }
    float fog = uFogEnd > 0.0 ? smoothstep(uFogStart, uFogEnd, fragHorizontalDistance) : 0.0;
    color = mix(color, uFogColor, fog);
    // As in tree.frag: less to mirror in the shade, or dark wood turns grey.
    float sky = grid.x * grid.x * light.g * light.g * (1.0 - 0.7 * relief.depth);
    outColor = vec4(withShine(toLinear(color), texel.rgb, material, fragNormal, fragPlace, light, min(sky, 1.0), sun, uFogColor, 1.0 - fog), 1.0);
}
