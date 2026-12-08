#version 460 core

in vec3 fragDirection;
uniform vec3 uHorizon;
uniform vec3 uZenith;
uniform vec3 uSunDirection;
// 0 by day, 1 at night: fades in stars and the moon.
uniform float uNight;
// Share of the sky covered by clouds (0 = none), their drift offset and lit color.
uniform float uCloudCover;
uniform vec2 uCloudOffset;
uniform vec3 uCloudColor;
out vec4 outColor;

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

void main()
{
    vec3 direction = normalize(fragDirection);
    // Below the horizon stays at the horizon (fog) color so the terrain edge blends in.
    float height = clamp(direction.y, 0.0, 1.0);
    vec3 color = mix(uHorizon, uZenith, sqrt(height));
    float sun = dot(direction, uSunDirection);
    float visible = smoothstep(-0.05, 0.05, uSunDirection.y);
    color += visible * (smoothstep(0.9990, 0.9995, sun) * vec3(1.0, 0.95, 0.8)
                        + pow(max(sun, 0.0), 64.0) * 0.25 * vec3(1.0, 0.8, 0.5));
    // Moon opposite the sun, and stars on a direction grid; both only above the horizon at night.
    float above = smoothstep(0.0, 0.1, direction.y);
    float moon = smoothstep(0.9993, 0.9996, dot(direction, -uSunDirection));
    color += uNight * moon * vec3(0.8, 0.82, 0.9);
    vec3 cell = floor(direction * 300.0);
    float h = fract(sin(dot(cell, vec3(12.9898, 78.233, 37.719))) * 43758.5453);
    color += uNight * above * step(0.997, h) * vec3(0.9) * (0.5 + 0.5 * fract(h * 1000.0));
    // Clouds: noise on a plane above the camera, faded out toward the horizon.
    if (uCloudCover > 0.0 && direction.y > 0.01)
    {
        vec2 uv = direction.xz / direction.y * 0.6 + uCloudOffset;
        float n = fbm(uv * 3.0);
        float threshold = 1.0 - uCloudCover;
        float density = smoothstep(threshold - 0.05, threshold + 0.2, n);
        float fade = smoothstep(0.01, 0.25, direction.y);
        color = mix(color, uCloudColor, density * fade * 0.9);
    }
    outColor = vec4(min(color, vec3(1.0)), 1.0);
}
