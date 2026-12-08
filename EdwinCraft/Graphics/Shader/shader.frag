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
#ifdef FLUID_DITHER
// Texture layer of the fluid (water) block. Fluid faces are drawn with a screen-door pattern
// (every other pixel) so terrain below stays visible without sorting. A separate program because
// discard disables early depth testing for everything it draws.
uniform float uFluidLayer;
#endif

out vec4 outColor;

void main()
{
#ifdef FLUID_DITHER
    if (abs(fragTexCoords.z - uFluidLayer) < 0.5 && ((int(gl_FragCoord.x) + int(gl_FragCoord.y)) & 1) == 0)
        discard;
#endif
    vec4 texColor = texture(uTexture, fragTexCoords);
    vec3 color = texColor.rgb * fragbrightness * uDaylight;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(color, texColor.a);
}
