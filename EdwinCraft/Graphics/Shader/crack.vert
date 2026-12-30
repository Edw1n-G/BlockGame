#version 460 core

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uBlock;
uniform int uBox;
#include "block_box.glsl"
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
    vec3 corner01 = boxCorner(uint(uBox), corners[face * 4 + corner]);
    // Slightly larger than the block so the cracks sit on top of its faces.
    vec3 position = uBlock + corner01 * 1.006 - 0.003;
    fragUv = uBox == 0 ? uvs[corner] : boxUv(uint(uBox), face, corner01);
    fragFace = face;
    gl_Position = uProjection * uView * vec4(position, 1.0);
}
