#version 460 core

// Trees: bark tubes and leaf cards from TreeMesher. Positions are relative to the batch origin; uOrigin is that
// origin minus the camera, so coordinates stay small. Wind bends each vertex by its sway weight (0 at the trunk base),
// leaves also flutter. Gouraud lighting like the characters; leaves use wrapped light so crowns are not black inside.
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec4 aNormal;   // signed bytes, normalized
layout(location = 2) in vec4 aColor;    // rgb colour, a = leaf flutter
layout(location = 3) in vec2 aUv;
layout(location = 4) in uvec4 aIds;     // texture layer, tree, branch, sway (0..65535)

uniform vec3 uOrigin;
uniform mat4 uViewRotation;
uniform mat4 uProjection;
uniform vec3 uLightDirection;
uniform float uAmbient;
uniform float uTime;
uniform float uWind;
uniform int uHighlightTree;      // -1 for none
uniform ivec2 uHighlightBranches; // inclusive preorder range
uniform float uHighlight;        // brightness added to the highlighted part (negative darkens)
uniform vec3 uFadeCenter;          // the player minus the camera: distances for the fade count from there
uniform float uFadeVertical;       // vertical distance counts this many times
uniform mat4 uModel;             // extra transform in batch space (falling trees); identity otherwise

out vec3 fragColor;
out vec3 fragUv;
out float fragHorizontalDistance;
out vec3 fragCarriedLight;
#include "carried_light.glsl"
out float fragFadeDistance;
// Where the vertex is without wind: the shape that casts the shadows does not sway.
out vec3 fragStill;
out vec3 fragNormal;

void main()
{
    vec3 p = (uModel * vec4(aPosition, 1.0)).xyz;
    fragStill = uOrigin + p;
    float sway = float(aIds.w) / 65535.0;
    float phase = (aPosition.x * 0.7 + aPosition.z * 0.9) * 0.11;
    float gust = 0.6 + 0.4 * sin(uTime * 0.31 + phase * 0.5);
    p.x += sin(uTime * 1.3 + phase) * 0.16 * sway * uWind * gust;
    p.z += cos(uTime * 0.97 + phase * 1.3) * 0.11 * sway * uWind * gust;
    p.y += aColor.a * sin(uTime * 5.3 + phase * 9.0 + aPosition.y * 2.1) * 0.035 * uWind;
    vec3 relative = uOrigin + p;
    gl_Position = uProjection * uViewRotation * vec4(relative, 1.0);

    vec3 n = normalize(mat3(uModel) * aNormal.xyz);
    fragNormal = n;
    float direct = dot(n, uLightDirection);
    float light = aColor.a > 0.5
        ? 0.72 + 0.28 * clamp(direct * 0.5 + 0.5, 0.0, 1.0)
        : uAmbient + (1.0 - uAmbient) * max(direct, 0.0);
    vec3 color = aColor.rgb * light;
    int branch = int(aIds.z);
    if (int(aIds.y) == uHighlightTree && branch >= uHighlightBranches.x && branch <= uHighlightBranches.y)
        color *= 1.0 + uHighlight;
    fragColor = color;
    fragUv = vec3(aUv, float(aIds.x));
    fragHorizontalDistance = length(relative.xz);
    vec3 away = relative - uFadeCenter;
    fragFadeDistance = max(length(away.xz), abs(away.y) * uFadeVertical);
    fragCarriedLight = carriedLight(relative.xyz, vec3(0.0));
}
