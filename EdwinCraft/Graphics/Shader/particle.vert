#version 460 core

layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec4 aTexture; // xy: texture corner offset, z: texture layer, w: share of white
layout(location = 2) in float aSize; // share of the usual edge length
uniform mat4 uView;
uniform mat4 uProjection;
uniform float uPointScale; // framebuffer height / (2 tan(fov / 2)) * piece size
out vec4 fragTexture;

void main()
{
    vec4 view = uView * vec4(aPosition, 1.0);
    gl_Position = uProjection * view;
    gl_PointSize = clamp(uPointScale * aSize / max(-view.z, 0.1), 1.0, 64.0);
    fragTexture = aTexture;
}
