#version 460 core

layout(location = 0) in vec4 aFly; // xyz: position, w: glow
uniform mat4 uView;
uniform mat4 uProjection;
uniform float uPointScale; // framebuffer height / (2 tan(fov / 2)) * glow size
out float fragGlow;

void main()
{
    vec4 view = uView * vec4(aFly.xyz, 1.0);
    gl_Position = uProjection * view;
    // Never smaller than 3 pixels, so distant flies still read as dots.
    gl_PointSize = clamp(uPointScale / max(-view.z, 0.1), 3.0, 48.0);
    fragGlow = aFly.w;
}
