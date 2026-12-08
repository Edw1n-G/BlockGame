#version 460 core

in float fragShade;
uniform vec3 uColor;
out vec4 outColor;

void main()
{
    outColor = vec4(uColor * fragShade, 1.0);
}
