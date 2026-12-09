#version 460 core

uniform mat4 uView;
uniform mat4 uProjection;
// Frustum corners relative to the viewing camera: near plane 0-3, far plane 4-7, each in the order
// bottom-left, bottom-right, top-right, top-left.
uniform vec3 uCorners[8];

// Twelve frustum edges as line pairs; positions come from uCorners, so no vertex buffer is bound.
const int edges[24] = int[24](
    0, 1, 1, 2, 2, 3, 3, 0,
    4, 5, 5, 6, 6, 7, 7, 4,
    0, 4, 1, 5, 2, 6, 3, 7);

void main()
{
    gl_Position = uProjection * uView * vec4(uCorners[edges[gl_VertexID]], 1.0);
}
