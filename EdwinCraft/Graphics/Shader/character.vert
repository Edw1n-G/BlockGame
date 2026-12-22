#version 460 core

// Characters: each vertex follows up to four parts (bones) by weight. Shape-built models use one part per vertex.
// Everything is camera-relative (uModel already holds feet - camera), so far-away coordinates stay precise.
// Lighting is per vertex (Gouraud) without specular, as on the PlayStation.
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec3 aColor;
layout(location = 3) in vec2 aUv;
layout(location = 4) in vec4 aJoints;
layout(location = 5) in vec4 aWeights;

const int MaxParts = 32;
uniform mat4 uParts[MaxParts]; // Rest-to-posed transform of each part, in model space.
uniform mat4 uModel;
uniform mat4 uViewRotation; // View matrix without its translation.
uniform mat4 uProjection;
uniform vec3 uLightDirection; // Towards the light, unit length.
uniform float uAmbient;

out vec3 fragColor;
out vec2 fragUv;
out float fragHorizontalDistance;
out vec3 fragCarriedLight;
out vec3 fragPlace; // relative to the viewing camera
uniform bool uHeld; // The own arm in first person, which has a space of its own: the light at the eyes counts.
#include "carried_light.glsl"

void main()
{
    mat4 skin = uParts[int(aJoints.x + 0.5)] * aWeights.x
              + uParts[int(aJoints.y + 0.5)] * aWeights.y
              + uParts[int(aJoints.z + 0.5)] * aWeights.z
              + uParts[int(aJoints.w + 0.5)] * aWeights.w;
    mat4 toCamera = uModel * skin;
    vec4 relative = toCamera * vec4(aPosition, 1.0);
    gl_Position = uProjection * uViewRotation * relative;
    vec3 n = normalize(mat3(toCamera) * aNormal);
    float light = uAmbient + (1.0 - uAmbient) * max(dot(n, uLightDirection), 0.0);
    fragColor = aColor * light;
    fragUv = aUv;
    fragHorizontalDistance = length(relative.xz);
    fragPlace = uHeld ? vec3(0.0) : relative.xyz;
    fragCarriedLight = carriedLight(relative.xyz, vec3(0.0));
}
