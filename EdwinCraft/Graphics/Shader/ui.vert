#version 460 core

layout(location = 0) in vec2 aPosition; // in points from the top left
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec4 aColor;

uniform vec2 uScreenSize; // in points

out vec2 fragUv;
out vec4 fragColor;

void main()
{
    vec2 place = aPosition / uScreenSize;
    gl_Position = vec4(place.x * 2.0 - 1.0, 1.0 - place.y * 2.0, 0.0, 1.0);
    fragUv = aUv;
    fragColor = aColor;
}
