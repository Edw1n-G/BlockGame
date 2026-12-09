#version 460 core

in vec3 fragColor;
in vec2 fragUv;
in float fragHorizontalDistance;

uniform sampler2D uTexture; // Nearest filtering, no mipmaps: crisp PS1 texels. White 1x1 for shape-built models.
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;

out vec4 outColor;

void main()
{
    vec4 texel = texture(uTexture, fragUv);
    if (texel.a < 0.5) discard; // Cut-out texels (hair tips) without sorting.
    vec3 color = texel.rgb * fragColor * uDaylight;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(color, 1.0);
}
