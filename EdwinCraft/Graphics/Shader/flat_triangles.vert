#version 460 core

layout(location = 0) in vec3 aPosition; // Relative to the camera.
layout(location = 1) in vec3 aColor;
uniform mat4 uView;
uniform mat4 uProjection;
out vec3 fragColor;
out float fragHorizontalDistance;

void main()
{
    gl_Position = uProjection * uView * vec4(aPosition, 1.0);
    fragColor = aColor;
    fragHorizontalDistance = length(aPosition.xz);
}
