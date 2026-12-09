#version 460 core

in vec3 fragNormal;
in vec3 fragColor;
in float fragHorizontalDistance;

uniform vec3 uLightDirection; // Towards the light, unit length.
uniform float uDaylight;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;

out vec4 outColor;

void main()
{
    // Flat Lambert light with a generous ambient term, like the vertex-lit models of the N64/PS1 era.
    vec3 n = normalize(fragNormal);
    float light = 0.62 + 0.38 * max(dot(n, uLightDirection), 0.0);
    vec3 color = fragColor * light * uDaylight;
    if (uFogEnd > 0.0)
        color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, fragHorizontalDistance));
    outColor = vec4(color, 1.0);
}
