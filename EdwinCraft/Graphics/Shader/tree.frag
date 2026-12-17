#version 460 core

in vec3 fragColor;
in vec3 fragUv;
in float fragHorizontalDistance;

uniform sampler2DArray uTexture; // TreeTextures: barks and leaf cards, nearest texels
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;

out vec4 outColor;

void main()
{
    vec4 texel = texture(uTexture, fragUv);
    if (texel.a < 0.5) discard; // Leaf cards are cut out, no sorting needed.
    vec3 color = texel.rgb * fragColor * uDaylight;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(color, 1.0);
}
