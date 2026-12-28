#version 460 core

in vec3 fragDirection;
uniform vec3 uHorizon;
uniform vec3 uZenith;
uniform vec3 uSunDirection;
// 0 by day, 1 at night: fades in stars and the moon.
uniform float uNight;
uniform float uSkyAngle;  // how far the sky has turned since midnight, radians
uniform float uMoonPhase; // 0 new, 0.5 full
// Share of the sky covered by clouds (0 = none), their drift offset and lit color.
uniform float uCloudCover;
uniform vec2 uCloudOffset;
uniform vec3 uCloudColor;
out vec4 outColor;
#include "hdr.glsl"

const float SUN = 25.0; // How much brighter than white the disc of the sun is.

float hash2(vec2 p)
{
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float valueNoise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash2(i), hash2(i + vec2(1, 0)), u.x),
               mix(hash2(i + vec2(0, 1)), hash2(i + vec2(1, 1)), u.x), u.y);
}

float fbm(vec2 p)
{
    float sum = 0.0;
    float amplitude = 0.5;
    for (int octave = 0; octave < 4; octave++)
    {
        sum += amplitude * valueNoise(p);
        p *= 2.03;
        amplitude *= 0.5;
    }
    return sum / 0.9375;
}

const float MOON_RADIUS = 0.045; // sine of its angular radius

// Stars and the band of the Milky Way, in directions that turn with the sky.
vec3 starLight(vec3 d)
{
    // The band is a great circle; most stars stand near it.
    float across = dot(d, normalize(vec3(0.55, 0.35, 0.76)));
    float band = exp(-across * across * 22.0);
    vec3 light = vec3(0.17, 0.18, 0.26) * band * smoothstep(0.35, 0.8, fbm(vec2(d.x + d.z * 0.7, d.y - d.z * 0.6) * 5.0));

    vec3 grid = d * 220.0, cell = floor(grid);
    float h = fract(sin(dot(cell, vec3(12.9898, 78.233, 37.719))) * 43758.5453);
    float threshold = mix(0.9975, 0.991, band);
    if (h < threshold) return light;
    // Few bright ones, many faint ones, from warm to bluish white.
    float pick = fract(h * 7919.0), brightness = 0.4 + 0.6 * pick * pick * pick;
    vec3 tint = mix(vec3(1.0, 0.82, 0.65), vec3(0.75, 0.85, 1.0), fract(h * 3571.0));
    float size = mix(0.3, 0.75, brightness);
    float disc = 1.0 - smoothstep(size * 0.6, size, length(d - normalize(cell + 0.5)) * 220.0);
    return light + tint * brightness * disc;
}

// Colour (rgb) and coverage (a) of the moon.
vec4 moonDisc(vec3 direction)
{
    vec3 center = -uSunDirection;
    if (dot(direction, center) < 0.0) return vec4(0.0);
    vec3 right = normalize(cross(center, vec3(0.0, 0.0, 1.0))), up = cross(right, center);
    vec2 p = vec2(dot(direction, right), dot(direction, up)) / MOON_RADIUS;
    float r2 = dot(p, p);
    if (r2 >= 1.0) return vec4(0.0);
    vec3 normal = vec3(p, sqrt(1.0 - r2));
    // The light goes around the moon once per cycle: from behind when new, from the viewer when full.
    float angle = uMoonPhase * 6.2831853;
    float lit = smoothstep(-0.05, 0.2, dot(normal, vec3(sin(angle), 0.0, -cos(angle))));
    // Dark plains, and craters with a bright rim.
    float ground = 1.0 - 0.38 * smoothstep(0.45, 0.65, fbm(p * 1.6 + 4.0));
    const vec3 craters[5] = vec3[5](vec3(-0.35, -0.55, 0.17), vec3(0.42, 0.38, 0.13), vec3(0.15, -0.2, 0.09), vec3(-0.5, 0.35, 0.12), vec3(0.55, -0.35, 0.1));
    for (int i = 0; i < 5; i++)
    {
        float distance = length(p - craters[i].xy) / craters[i].z;
        ground += 0.14 * (1.0 - smoothstep(0.0, 0.25, abs(distance - 1.0))) - 0.16 * (1.0 - smoothstep(0.7, 0.95, distance));
    }
    return vec4(vec3(0.93, 0.92, 0.86) * ground * mix(0.05, 1.0, lit), 1.0 - smoothstep(0.88, 1.0, r2));
}

void main()
{
    vec3 direction = normalize(fragDirection);
    // Below the horizon stays at the horizon (fog) color so the terrain edge blends in.
    float height = clamp(direction.y, 0.0, 1.0);
    vec3 color = mix(uHorizon, uZenith, sqrt(height));
    float sun = dot(direction, uSunDirection);
    float visible = smoothstep(-0.05, 0.05, uSunDirection.y);
    color += visible * pow(max(sun, 0.0), 64.0) * 0.25 * vec3(1.0, 0.8, 0.5);
    vec3 disc = visible * smoothstep(0.9990, 0.9995, sun) * SUN * vec3(1.0, 0.88, 0.62);
    // Moon opposite the sun, and stars; both only above the horizon at night.
    if (uNight > 0.0)
    {
        float above = smoothstep(0.0, 0.1, direction.y);
        float c = cos(uSkyAngle), s = sin(uSkyAngle);
        vec4 moon = moonDisc(direction);
        // The dark side of the moon hides the stars behind it.
        color += uNight * above * starLight(vec3(c * direction.x + s * direction.y, c * direction.y - s * direction.x, direction.z)) * (1.0 - moon.a);
        color = mix(color, max(color, moon.rgb), uNight * above * moon.a);
        // A soft glow around it, weaker the less of it is lit.
        float glow = 0.5 - 0.5 * cos(uMoonPhase * 6.2831853);
        color += uNight * above * glow * 0.10 * pow(max(dot(direction, -uSunDirection), 0.0), 180.0) * vec3(0.7, 0.78, 1.0);
    }
    // Clouds: noise on a plane above the camera, faded out toward the horizon.
    if (uCloudCover > 0.0 && direction.y > 0.01)
    {
        vec2 uv = direction.xz / direction.y * 0.6 + uCloudOffset;
        float n = fbm(uv * 3.0);
        float threshold = 1.0 - uCloudCover;
        float density = smoothstep(threshold - 0.05, threshold + 0.2, n);
        float fade = smoothstep(0.01, 0.25, direction.y);
        color = mix(color, uCloudColor, density * fade * 0.9);
        disc *= 1.0 - 0.99 * density * fade;
    }
    outColor = vec4(toLinear(min(color, vec3(1.0))) + disc, 1.0);
}
