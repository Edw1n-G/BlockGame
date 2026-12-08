#version 460 core

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uBlock;
uniform float uSize;

// Twelve cube edges as line pairs; positions are generated, so no vertex buffer is bound.
const vec3 edges[24] = vec3[24](
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,0), vec3(1,0,1), vec3(1,0,1), vec3(0,0,1), vec3(0,0,1), vec3(0,0,0),
    vec3(0,1,0), vec3(1,1,0), vec3(1,1,0), vec3(1,1,1), vec3(1,1,1), vec3(0,1,1), vec3(0,1,1), vec3(0,1,0),
    vec3(0,0,0), vec3(0,1,0), vec3(1,0,0), vec3(1,1,0), vec3(1,0,1), vec3(1,1,1), vec3(0,0,1), vec3(0,1,1));

void main()
{
    // Grow the box slightly so the outline is not hidden by the block's own faces.
    vec3 corner = (edges[gl_VertexID] * 1.004 - 0.002) * uSize;
    gl_Position = uProjection * uView * vec4(uBlock + corner, 1.0);
}
