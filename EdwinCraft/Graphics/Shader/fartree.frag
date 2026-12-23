#version 460 core

in vec3 fragUv;
flat in float fragNear;
flat in float fragFar;
in float fragHorizontalDistance;
flat in float fragSun;

uniform sampler2DArray uPictures; // FarPlantRenderer: lit trees, transparent around them
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;

out vec4 outColor;
#include "hdr.glsl"

void main()
{
    // The same screen pattern as tree.frag, which leaves out exactly the pixels drawn here while the two change over.
    ivec2 p = ivec2(gl_FragCoord.xy) & 3;
    int bayer[16] = int[16](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
    float threshold = (float(bayer[p.y * 4 + p.x]) + 0.5) / 16.0;
    if (fragNear <= threshold || fragFar > threshold) discard;

    vec4 texel = texture(uPictures, fragUv);
    // Smaller mip levels average a crown with the gaps around it; a lower limit keeps distant crowns from thinning out.
    float level = textureQueryLod(uPictures, fragUv.xy).x;
    if (texel.a < mix(0.5, 0.25, clamp(level / 4.0, 0.0, 1.0))) discard;
    vec3 color = toShown(texel.rgb) * uDaylight * fragSun;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(toLinear(color), 1.0);
}
