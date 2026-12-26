#version 460 core

uniform vec3 uColor;
out vec4 outColor;
#include "hdr.glsl"

void main()
{
    outColor = vec4(toLinear(uColor), 1.0);
}
