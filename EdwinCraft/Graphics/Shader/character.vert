#version 460 core

// Low-poly characters: each vertex belongs to one rigid part, moved by that part's animated matrix.
// Everything is camera-relative (uModel already holds feet - camera), so far-away coordinates stay precise.
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec3 aColor;
layout(location = 3) in float aPart;

const int MaxParts = 32;
uniform mat4 uParts[MaxParts];
uniform mat4 uModel;
uniform mat4 uViewRotation; // View matrix without its translation.
uniform mat4 uProjection;

out vec3 fragNormal;
out vec3 fragColor;
out float fragHorizontalDistance;

void main()
{
    mat4 toCamera = uModel * uParts[int(aPart + 0.5)];
    vec4 relative = toCamera * vec4(aPosition, 1.0);
    gl_Position = uProjection * uViewRotation * relative;
    fragNormal = mat3(toCamera) * aNormal;
    fragColor = aColor;
    fragHorizontalDistance = length(relative.xz);
}
