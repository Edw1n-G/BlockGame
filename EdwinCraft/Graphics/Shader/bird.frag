#version 460 core

in vec3 fragColor;
in float fragHorizontalDistance;
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
out vec4 outColor;

void main()
{
    vec3 color = fragColor * uDaylight;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(color, 1.0);
}
