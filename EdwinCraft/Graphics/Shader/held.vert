#version 460 core

// The block in the player's hand: a unit cube around the origin, placed by uModel in view space.
uniform mat4 uModel;
uniform mat4 uProjection;
uniform mat4 uView; // Of the world, only its turn.
uniform int uBox;
uniform float uLayers[6]; // Texture layer per face, in the order of the corners below.
#include "block_box.glsl"
#include "block_model.glsl"
uniform int uFirstQuad; // of a block that is a 3D model; -1 for others
out vec3 fragTexture;
out float fragLight;
out vec3 fragPlace, fragNormal; // Relative to the eyes, in the directions of the world.
// The hand has a space of its own: the light at the eyes counts, which is the same for the whole block.
flat out float fragSun;
flat out vec2 fragGrid;
#include "sun_shadow.glsl"
#include "light_grid.glsl"

#include "cube_corners.glsl"
const vec3 normals[6] = vec3[6](vec3(0,1,0), vec3(0,-1,0), vec3(0,0,1), vec3(0,0,-1), vec3(-1,0,0), vec3(1,0,0));
const vec2 uvs[4] = vec2[4](vec2(0,0), vec2(1,0), vec2(1,1), vec2(0,1));
const int quad[6] = int[6](0,1,2,0,2,3);
const float light[6] = float[6](1.0, 0.5, 0.8, 0.8, 0.65, 0.65);

void main()
{
    int face = gl_VertexID / 6;
    int corner = quad[gl_VertexID % 6];
    vec3 position, normal;
    if (uFirstQuad >= 0)
    {
        ModelVertex v = modelVertex(uFirstQuad + face, gl_VertexID % 6, (inverse(uModel) * vec4(0.0, 0.0, 0.0, 1.0)).xyz + 0.5);
        position = v.position; normal = v.normal; fragTexture = v.texture;
        vec3 n2 = normal * normal;
        fragLight = v.shade * (n2.x * light[4] + n2.z * light[2] + n2.y * (normal.y > 0.0 ? light[0] : light[1]));
    }
    else
    {
        position = boxCorner(uint(uBox), corners[face * 4 + corner]);
        normal = normals[face];
        fragTexture = vec3(uBox == 0 ? uvs[corner] : boxUv(uint(uBox), face, position), uLayers[face]);
        fragLight = light[face];
    }
    vec4 inView = uModel * vec4(position - 0.5, 1.0);
    mat3 toWorld = transpose(mat3(uView));
    fragPlace = toWorld * inView.xyz;
    fragNormal = toWorld * normalize(mat3(uModel) * normal);
    gl_Position = uProjection * inView;
    fragSun = sunAt(vec3(0.0), SHADOW_OF_WORLD);
    fragGrid = gridLight(vec3(0.0));
}
