#version 460 core

layout(location = 0) in vec4 aPoint; // xyz: camera-relative position, w: -1 and 1 across the bolt
uniform mat4 uView;
uniform mat4 uProjection;
out float fragAcross;

void main()
{
    gl_Position = uProjection * uView * vec4(aPoint.xyz, 1.0);
    fragAcross = aPoint.w;
}
