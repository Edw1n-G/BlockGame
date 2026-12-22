#version 460 core

// The glow around what is brighter than white, see HdrPostProcess.cs: first only the light above white, half as big,
// then smaller and smaller pictures of it, then each added to the next bigger one.
uniform sampler2D uSource;
uniform vec2 uTexel; // Size of a texel of the source.
uniform int uStep;   // 0: take what is above white, 1: make smaller, 2: make bigger
in vec2 fragUv;
out vec4 outColor;

const float BRIGHTEST = 12.0; // One very bright pixel must not flicker as a big spot.

vec3 aboveWhite(vec3 light)
{
    float peak = max(light.r, max(light.g, light.b));
    return light * clamp(peak - 1.0, 0.0, BRIGHTEST) / max(peak, 0.001);
}

vec3 at(float x, float y)
{
    vec3 light = textureLod(uSource, fragUv + vec2(x, y) * uTexel, 0.0).rgb;
    return uStep == 0 ? aboveWhite(light) : light;
}

void main()
{
    vec3 sum;
    if (uStep < 2) sum = 0.25 * (at(-1.0, -1.0) + at(1.0, -1.0) + at(-1.0, 1.0) + at(1.0, 1.0));
    else sum = (4.0 * at(0.0, 0.0) + 2.0 * (at(-1.0, 0.0) + at(1.0, 0.0) + at(0.0, -1.0) + at(0.0, 1.0))
        + at(-1.0, -1.0) + at(1.0, -1.0) + at(-1.0, 1.0) + at(1.0, 1.0)) / 16.0;
    outColor = vec4(sum, 1.0);
}
