#version 460 core
// Interpolated outputs from the vertex shader.
in vec3 fragTexCoords;
in float fragbrightness;
in float fragHorizontalDistance;

uniform sampler2DArray uTexture;
// Horizontal distance fog hides chunk streaming at the render distance edge. uFogEnd <= 0 disables it.
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
// Day-night light multiplier (1 at day).
uniform float uDaylight;

out vec4 outColor;

void main()
{
    vec4 texColor = texture(uTexture, fragTexCoords);
    vec3 color = texColor.rgb * fragbrightness * uDaylight;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(color, texColor.a);
}
