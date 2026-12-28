#version 460 core

// 0..1 mining progress: cracks spread from the middle of each face outward as it grows.
uniform float uProgress;
in vec2 fragUv;
flat in int fragFace;
out vec4 outColor;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

// Distance from a cell to a jagged line through the face centre in direction d.
float crackLine(vec2 p, vec2 d, vec2 cell, float seed)
{
    vec2 n = vec2(-d.y, d.x);
    return abs(dot(p, n) + (hash(cell + seed) - 0.5) * 0.08);
}

void main()
{
    // 16x16 blocky cells, matching the chunky texture pixels.
    vec2 cell = floor(fragUv * 16.0);
    vec2 p = (cell + 0.5) / 16.0 - 0.5;
    float seed = float(fragFace) * 7.3;
    float a = hash(vec2(seed, 1.0)) * 3.1416;
    // Three crack lines from the centre, rotated per face; they grow outward with the progress.
    float line = min(crackLine(p, vec2(cos(a), sin(a)), cell, seed),
                 min(crackLine(p, vec2(cos(a + 2.1), sin(a + 2.1)), cell, seed + 3.0),
                     crackLine(p, vec2(cos(a + 4.0), sin(a + 4.0)), cell, seed + 5.0)));
    float reach = length(p) * 1.5;
    bool cracked = line < 0.045 + 0.03 * uProgress && reach < uProgress * 1.15;
    // Loose chips appear near the cracks late in the progress.
    bool chip = hash(cell + seed + 11.0) > 1.05 - uProgress * 0.25 && line < 0.2 && reach < uProgress;
    if (!cracked && !chip) discard;
    // Of the linear light: on the screen that is 70 % and 45 % darker.
    outColor = vec4(0.0, 0.0, 0.0, cracked ? 0.93 : 0.74);
}
