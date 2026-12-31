#version 460 core

// The block in a character's hand: a unit cube around the origin, placed by uModel relative to the camera.
uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
uniform int uBox;
uniform float uLayers[6]; // Texture layer per face, in the order of the corners.
#include "block_box.glsl"
#include "block_model.glsl"
uniform int uFirstQuad; // of a block that is a 3D model; -1 for others
#include "carried_light.glsl"
#include "cube_corners.glsl"
out vec3 fragTexture;
out float fragLight;
out float fragHorizontalDistance;
out vec3 fragCarriedLight;
out vec3 fragPlace;
out vec3 fragNormal;

const vec2 uvs[4] = vec2[4](vec2(0,0), vec2(1,0), vec2(1,1), vec2(0,1));
const vec3 normals[6] = vec3[6](vec3(0,1,0), vec3(0,-1,0), vec3(0,0,1), vec3(0,0,-1), vec3(-1,0,0), vec3(1,0,0));
const int quad[6] = int[6](0,1,2,0,2,3);

void main()
{
    int face = gl_VertexID / 6;
    int corner = quad[gl_VertexID % 6];
    vec3 position, normal;
    float shade = 1.0;
    if (uFirstQuad >= 0)
    {
        ModelVertex v = modelVertex(uFirstQuad + face, gl_VertexID % 6, (inverse(uModel) * vec4(0.0, 0.0, 0.0, 1.0)).xyz + 0.5);
        position = v.position; normal = v.normal; fragTexture = v.texture; shade = v.shade;
    }
    else
    {
        position = boxCorner(uint(uBox), corners[face * 4 + corner]);
        normal = normals[face];
        fragTexture = vec3(uBox == 0 ? uvs[corner] : boxUv(uint(uBox), face, position), uLayers[face]);
    }
    // The brightness terrain faces have, blended while the block turns with the arm.
    vec3 n = normalize(mat3(uModel) * normal);
    fragLight = shade * mix(mix(0.65, 0.8, n.z * n.z), n.y > 0.0 ? 1.0 : 0.5, n.y * n.y);
    vec4 relative = uModel * vec4(position - 0.5, 1.0);
    fragHorizontalDistance = length(relative.xz);
    fragPlace = relative.xyz;
    fragNormal = n;
    fragCarriedLight = carriedLight(relative.xyz, vec3(0.0));
    gl_Position = uProjection * uView * relative;
}
