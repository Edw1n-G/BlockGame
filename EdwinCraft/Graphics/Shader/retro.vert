#version 460 core

out vec2 fragUv;

void main()
{
    // One triangle covering the screen; positions are generated, so no vertex buffer is bound.
    vec2 ndc = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2) * 2.0 - 1.0;
    fragUv = ndc * 0.5 + 0.5;
    gl_Position = vec4(ndc, 0.0, 1.0);
}
