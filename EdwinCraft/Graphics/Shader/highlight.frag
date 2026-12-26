#version 460 core

uniform vec3 uColor;

out vec4 FragColor;
#include "hdr.glsl"

void main()
{
    FragColor = vec4(toLinear(uColor), 1.0);
}
