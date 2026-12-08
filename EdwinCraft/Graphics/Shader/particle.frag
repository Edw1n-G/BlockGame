#version 460 core

in vec3 fragTexture;
uniform sampler2DArray uTexture;
uniform float uDaylight;
out vec4 outColor;

void main()
{
    // Each piece shows a quarter of the block texture.
    vec2 uv = fragTexture.xy + gl_PointCoord * 0.25;
    outColor = vec4(texture(uTexture, vec3(uv, fragTexture.z)).rgb * uDaylight, 1.0);
}
