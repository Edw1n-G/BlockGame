#version 460 core

// Rain or snow in the distance, and the sides of the clouds above it, on cylinders around the viewer; see CloudPass.cs.
in vec3 fragRelative;
in float fragAround;
uniform vec3 uCamera;
uniform sampler2D uGround; // PlanetWeather.PaintGround
uniform float uBase;
uniform float uReach;
uniform float uFall;
out vec4 outColor;
#include "hdr.glsl"
#include "clouds.glsl"

void main()
{
    float away = length(fragRelative.xz);
    if (away > uReach) discard;
    vec2 place = uCamera.xz + fragRelative.xz;
    vec4 weather = weatherAt(place);
    float rain = weather.g;
    if (rain <= 0.0) discard;
    float y = uCamera.y + fragRelative.y, fade = 1.0 - smoothstep(0.7, 1.0, away / uReach);
    if (y > uBase)
    {
        // Seen from the side, the flat layers would show the gaps between them; from below only they are seen.
        fade *= smoothstep(uBase - 70.0, uBase + 10.0, uCamera.y);
        vec3 direction = normalize(fragRelative);
        float up = upIn(weather, y - uBase), density = cloudDensity(place, weather, up);
        float alpha = density * smoothstep(0.0, 0.4, rain) * (1.0 - smoothstep(0.1, 0.3, abs(direction.y))) * fade;
        outColor = vec4(cloudColor(weather, up, density, direction, away), alpha);
        return;
    }
    float ground = textureLod(uGround, place / uPeriod + 0.5, 0.0).r * 510.0;
    // Long threads, and thinner towards the ground, so that no line shows where the cylinder meets it.
    float threads = texture(uNoise, vec2(fragAround, y / 1600.0 + uFall)).r;
    float alpha = rain * mix(0.1, 0.45, threads * threads) * mix(0.45, 1.0, smoothstep(ground, uBase, y)) * smoothstep(ground - 2.0, ground + 45.0, y) * fade;
    vec3 color = mix(uFogColor, vec3(uDaylight), 0.4) * 0.5;
    if (uFogEnd > 0.0) color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, away));
    outColor = vec4(toLinear(color), alpha);
}
