#version 460 core

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uBlock;
uniform float uHeight; // 0.5 for a slab
out vec2 fragUv;
flat out int fragFace;

// Unit cube corners per face (top, bottom, +Z, -Z, -X, +X), counter-clockwise from outside.
const vec3 corners[24] = vec3[24](
    vec3(0,1,1), vec3(1,1,1), vec3(1,1,0), vec3(0,1,0),
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,1), vec3(0,0,1),
    vec3(0,0,1), vec3(1,0,1), vec3(1,1,1), vec3(0,1,1),
    vec3(1,0,0), vec3(0,0,0), vec3(0,1,0), vec3(1,1,0),
    vec3(0,0,0), vec3(0,0,1), vec3(0,1,1), vec3(0,1,0),
    vec3(1,0,1), vec3(1,0,0), vec3(1,1,0), vec3(1,1,1));
const vec2 uvs[4] = vec2[4](vec2(0,0), vec2(1,0), vec2(1,1), vec2(0,1));
const int quad[6] = int[6](0,1,2,0,2,3);

void main()
{
    int face = gl_VertexID / 6;
    int corner = quad[gl_VertexID % 6];
    // Slightly larger than the block so the cracks sit on top of its faces.
    vec3 position = uBlock + corners[face * 4 + corner] * vec3(1.0, uHeight, 1.0) * 1.006 - 0.003;
    fragUv = face >= 2 ? vec2(uvs[corner].x, (uvs[corner].y - 0.5) * uHeight + 0.5) : uvs[corner];
    fragFace = face;
    gl_Position = uProjection * uView * vec4(position, 1.0);
}
