#version 460 core

// Half a door leaf: a unit cube around the origin, made thin, hung and turned by uModel relative to the camera.
uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
uniform float uDepth; // Thickness of the leaf in blocks: the narrow sides show that much of the texture.
uniform float uLayer;
out vec3 fragTexture;
out float fragLight;
out float fragHorizontalDistance;
out vec3 fragCarriedLight;
#include "carried_light.glsl"

// Per face (top, bottom, +Z, -Z, -X, +X), counter-clockwise from outside.
const vec3 corners[24] = vec3[24](
    vec3(0,1,1), vec3(1,1,1), vec3(1,1,0), vec3(0,1,0),
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,1), vec3(0,0,1),
    vec3(0,0,1), vec3(1,0,1), vec3(1,1,1), vec3(0,1,1),
    vec3(1,0,0), vec3(0,0,0), vec3(0,1,0), vec3(1,1,0),
    vec3(0,0,0), vec3(0,0,1), vec3(0,1,1), vec3(0,1,0),
    vec3(1,0,1), vec3(1,0,0), vec3(1,1,0), vec3(1,1,1));
const vec3 normals[6] = vec3[6](vec3(0,1,0), vec3(0,-1,0), vec3(0,0,1), vec3(0,0,-1), vec3(-1,0,0), vec3(1,0,0));
const int quad[6] = int[6](0,1,2,0,2,3);

void main()
{
    int face = gl_VertexID / 6;
    vec3 corner = corners[face * 4 + quad[gl_VertexID % 6]];
    // Both sides show the picture from the hinge on, so the handle is never at the hinge.
    vec2 uv = face < 2 ? vec2(corner.x, corner.z * uDepth) : face < 4 ? corner.xy : vec2(corner.z * uDepth, corner.y);
    fragTexture = vec3(uv, uLayer);
    // The brightness terrain faces have, blended while the leaf turns.
    vec3 n = normalize(mat3(uModel) * normals[face]);
    fragLight = n.y > 0.5 ? 1.0 : n.y < -0.5 ? 0.5 : mix(0.65, 0.8, n.z * n.z);
    vec4 relative = uModel * vec4(corner - 0.5, 1.0);
    fragHorizontalDistance = length(relative.xz);
    fragCarriedLight = carriedLight(relative.xyz);
    gl_Position = uProjection * uView * relative;
}
