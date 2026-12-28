#version 460 core

layout(location = 0) in vec3 aPosition; // Relative to the camera.
layout(location = 1) in vec3 aColor;
uniform mat4 uView;
uniform mat4 uProjection;
out vec3 fragColor; // lit
uniform float uDaylight;
#include "light_grid.glsl"
out float fragHorizontalDistance;

void main()
{
    gl_Position = uProjection * uView * vec4(aPosition, 1.0);
    vec2 grid = gridLight(aPosition);
    fragColor = aColor * max(vec3(daylightAt(uDaylight, grid)), lanternLight(grid.y));
    fragHorizontalDistance = length(aPosition.xz);
}
