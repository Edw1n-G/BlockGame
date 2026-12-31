#version 460 core

in vec3 fragColor;
flat in vec3 fragLight;
flat in float fragSun;
in vec3 fragGlow;
in float fragHorizontalDistance;

uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;

out vec4 outColor;
#include "hdr.glsl"

void main()
{
    vec3 color = fragColor * fragLight + fragGlow * fragSun;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(toLinear(color), 1.0);
}
