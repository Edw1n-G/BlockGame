#version 460 core

// Brings the finished picture of the world onto the screen, see HdrPostProcess.cs.
uniform sampler2D uScene;
uniform sampler2D uGlow;
uniform int uScaled;         // 1 when the picture is smaller than the screen
uniform float uGlowStrength; // 0 for no glow
in vec2 fragUv;
out vec4 outColor;
#include "hdr.glsl"

void main()
{
    vec3 light = uScaled == 1 ? textureLod(uScene, fragUv, 0.0).rgb : texelFetch(uScene, ivec2(gl_FragCoord.xy), 0).rgb;
    if (uGlowStrength > 0.0) light += textureLod(uGlow, fragUv, 0.0).rgb * uGlowStrength;
    // A little noise, less than one step of the 8-bit picture, hides bands in the sky and in the dark.
    float noise = fract(52.9829189 * fract(0.06711056 * gl_FragCoord.x + 0.00583715 * gl_FragCoord.y));
    outColor = vec4(toShown(toneMap(light)) + (noise - 0.5) / 255.0, 1.0);
}
