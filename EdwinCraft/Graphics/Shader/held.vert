#version 460 core

// The block in the player's hand: a unit cube around the origin, placed by uModel in view space.
uniform mat4 uModel;
uniform mat4 uProjection;
uniform int uBox;
uniform float uLayers[6]; // Texture layer per face, in the order of the corners below.
#include "block_box.glsl"
out vec3 fragTexture;
out float fragLight;

// Per face (top, bottom, +Z, -Z, -X, +X), counter-clockwise from outside.
const vec3 corners[24] = vec3[24](
    vec3(0,1,1), vec3(1,1,1), vec3(1,1,0), vec3(0,1,0),
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,1), vec3(0,0,1),
    vec3(0,0,1), vec3(1,0,1), vec3(1,1,1), vec3(0,1,1),
    vec3(1,0,0), vec3(0,0,0), vec3(0,1,0), vec3(1,1,0),
    vec3(0,0,0), vec3(0,0,1), vec3(0,1,1), vec3(0,1,0),
    vec3(1,0,1), vec3(1,0,0), vec3(1,1,0), vec3(1,1,1));
const vec2 uvs[4] = vec2[4](vec2(0,0), vec2(1,0), vec2(1,1), vec2(0,1));
const int quad[6] = int[6](0,1,2,0,2,3);
const float light[6] = float[6](1.0, 0.5, 0.8, 0.8, 0.65, 0.65);

void main()
{
    int face = gl_VertexID / 6;
    int corner = quad[gl_VertexID % 6];
    vec3 position = boxCorner(uint(uBox), corners[face * 4 + corner]);
    fragTexture = vec3(uBox == 0 ? uvs[corner] : boxUv(face, position), uLayers[face]);
    fragLight = light[face];
    gl_Position = uProjection * uModel * vec4(position - 0.5, 1.0);
}
