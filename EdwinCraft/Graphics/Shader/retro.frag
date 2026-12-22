#version 460 core

// Low-resolution scene, sampled nearest so each scene pixel becomes a crisp block on screen.
uniform sampler2D uScene;
// Scene size in pixels; the dither pattern repeats every 4 scene pixels.
uniform vec2 uSceneSize;
in vec2 fragUv;
out vec4 outColor;
#include "hdr.glsl"

// 4x4 ordered (Bayer) dither like the PS1 GPU applied before writing 15-bit color.
const float bayer[16] = float[16](
     0.0,  8.0,  2.0, 10.0,
    12.0,  4.0, 14.0,  6.0,
     3.0, 11.0,  1.0,  9.0,
    15.0,  7.0, 13.0,  5.0);

void main()
{
    ivec2 texel = ivec2(fragUv * uSceneSize);
    vec3 color = toShown(toneMap(texelFetch(uScene, texel, 0).rgb));
    float threshold = bayer[(texel.y & 3) * 4 + (texel.x & 3)] / 16.0 - 0.5;
    // 5 bits per channel: 31 steps. The dither spreads the banding into a fine pattern.
    color = floor(clamp(color * 31.0 + threshold, 0.0, 31.0) + 0.5) / 31.0;
    outColor = vec4(color, 1.0);
}
