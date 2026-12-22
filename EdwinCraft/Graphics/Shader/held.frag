#version 460 core

in vec3 fragTexture;
in float fragLight;
uniform sampler2DArray uTexture;
uniform float uDaylight;
out vec4 outColor;

void main()
{
    vec4 texel = texture(uTexture, fragTexture);
    if (texel.a < 0.5) discard; // Glass and leaves: holes instead of blending.
    outColor = vec4(texel.rgb * fragLight * uDaylight, 1.0);
}
