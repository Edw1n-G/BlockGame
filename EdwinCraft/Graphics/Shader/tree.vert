#version 460 core

// Trees: bark tubes and leaf cards from TreeMesher, where tree_shape.glsl puts them. Bark is lit like blocks;
// leaves use wrapped light so crowns are not black inside.
layout(location = 1) in vec4 aNormal;   // signed bytes, normalized

uniform vec3 uLightDirection;
uniform int uHighlightTree;      // -1 for none
uniform ivec2 uHighlightBranches; // inclusive preorder range
uniform float uHighlight;        // brightness added to the highlighted part (negative darkens)

out vec3 fragColor;
out float fragHorizontalDistance;
out vec3 fragCarriedLight;
#include "carried_light.glsl"
// Where the vertex is without wind: the shape that casts the shadows does not sway.
out vec3 fragStill;
out vec3 fragNormal;
#include "tree_shape.glsl"

void main()
{
    vec3 relative = placeVertex(fragStill);

    vec3 n = normalize(mat3(uModel) * aNormal.xyz);
    fragNormal = n;
    float direct = dot(n, uLightDirection);
    float light = aColor.a > 0.5
        ? 0.72 + 0.28 * clamp(direct * 0.5 + 0.5, 0.0, 1.0)
        // Bark: what the sides of a block have (door.vert), blended around the trunk; the sun comes in tree.frag.
        : mix(mix(0.65, 0.8, n.z * n.z), n.y > 0.0 ? 1.0 : 0.5, n.y * n.y);
    vec3 color = aColor.rgb * light;
    int branch = int(aIds.z);
    if (int(aIds.y) == uHighlightTree && branch >= uHighlightBranches.x && branch <= uHighlightBranches.y)
        color *= 1.0 + uHighlight;
    fragColor = color;
    fragHorizontalDistance = length(relative.xz);
    fragCarriedLight = carriedLight(relative.xyz, vec3(0.0));
}
