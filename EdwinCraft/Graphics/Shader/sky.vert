#version 460 core

// Rotation-only inverse of view * projection: maps clip space to a world-space view direction.
uniform mat4 uInverseViewProjection;
out vec3 fragDirection;

void main()
{
    // One triangle covering the screen; positions are generated, so no vertex buffer is bound.
    vec2 ndc = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2) * 2.0 - 1.0;
    vec4 world = uInverseViewProjection * vec4(ndc, 1.0, 1.0);
    fragDirection = world.xyz / world.w;
    gl_Position = vec4(ndc, 0.0, 1.0);
}
