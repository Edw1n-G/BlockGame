#version 460 core

in float fragGlow;
out vec4 outColor;
#include "hdr.glsl"

void main()
{
    // Bright core with a soft halo, added on top of the scene.
    float r = length(gl_PointCoord - 0.5) * 2.0;
    if (r > 1.0) discard;
    float core = smoothstep(0.45, 0.0, r);
    float halo = (1.0 - r) * 0.5;
    outColor = vec4(3.0 * toLinear(vec3(0.75, 1.0, 0.3) * (core + halo) * fragGlow), 1.0);
}
