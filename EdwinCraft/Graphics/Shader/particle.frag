#version 460 core

in vec4 fragTexture;
uniform sampler2DArray uTexture;
in vec3 fragLight;
out vec4 outColor;
#include "hdr.glsl"

void main()
{
    // Each piece shows a quarter of the block texture.
    vec2 uv = fragTexture.xy + gl_PointCoord * 0.25;
    vec3 color = mix(texture(uTexture, vec3(uv, fragTexture.z)).rgb, vec3(0.9, 0.95, 1.0), fragTexture.w);
    outColor = vec4(toLinear(color * fragLight), 1.0);
}
