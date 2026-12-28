#version 460 core

in float fragAcross;
uniform float uBrightness;
out vec4 outColor;
#include "hdr.glsl"

void main()
{
    // White core with a blue glow, added to the picture.
    float d = abs(fragAcross);
    float core = smoothstep(0.35, 0.15, d);
    float glow = (1.0 - d) * (1.0 - d);
    outColor = vec4(4.0 * toLinear((vec3(core) + vec3(0.35, 0.45, 1.0) * glow * 0.6) * uBrightness), 1.0);
}
