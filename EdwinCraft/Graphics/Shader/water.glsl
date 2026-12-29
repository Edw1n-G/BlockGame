// How the water of rivers and lakes moves (PlanetCurrent, CurrentTexture.cs). Needs valueNoise and uWrapPeriod.
uniform sampler2D uCurrent;
const float fastestCurrent = 4.0; // PlanetCurrent.Fastest

// Blocks per second along x and z.
vec2 currentAt(vec2 xz)
{
    if (uWrapPeriod <= 0.0) return vec2(0.0);
    return textureLod(uCurrent, xz / uWrapPeriod + 0.5, 0.0).xy * fastestCurrent;
}

// The surface is carried along for so many seconds, then starts again where it was. Two copies take turns, so that the
// start is never seen; without that, places of different speed would drift apart for ever.
const float carriedSeconds = 3.0;
vec2 carriedBy(vec2 current, float time, int copy) { return current * carriedSeconds * (fract(time / carriedSeconds + 0.5 * float(copy)) - 0.5); }
float secondCopy(float time) { return abs(1.0 - 2.0 * fract(time / carriedSeconds)); }

// Bright streaks along the current, more of them where it is fast, in squares of the size of texels.
float foam(vec2 xz, vec2 current, float time)
{
    float speed = length(current);
    vec2 along = current / speed;
    float streaks[2];
    for (int copy = 0; copy < 2; copy++)
    {
        vec2 at = floor((xz - carriedBy(current, time, copy)) * 16.0) / 16.0;
        float sum = 0.0;
        for (int i = -2; i <= 2; i++) sum += valueNoise((at + along * float(i) * 0.45) * 3.5, 0.0);
        streaks[copy] = sum / 5.0;
    }
    float streak = mix(streaks[0], streaks[1], secondCopy(time));
    return smoothstep(0.62, 0.72, streak + 0.06 * min(speed, 2.5)) * smoothstep(0.15, 1.0, speed);
}
