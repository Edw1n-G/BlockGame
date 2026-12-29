#version 460 core

// One of the flat layers the clouds of a planet are made of; see CloudPass.cs.
in vec3 fragRelative;
flat in float fragHeight;
flat in float fragThickness;
uniform vec3 uCamera;
uniform float uReach;
out vec4 outColor;
#include "hdr.glsl"
#include "clouds.glsl"

void main()
{
    float away = length(fragRelative.xz);
    if (away > uReach) discard;
    vec2 place = uCamera.xz + fragRelative.xz;
    vec4 weather = weatherAt(place);
    float up = upIn(weather, fragHeight);
    float density = cloudDensity(place, weather, up);
    if (density <= 0.0) discard;
    vec3 direction = normalize(fragRelative);
    float through = fragThickness / max(abs(direction.y), 0.12);
    float alpha = 1.0 - exp(-density * 0.09 * through);
    // A layer must not blink when the viewer passes it, nor end at an edge.
    alpha *= smoothstep(2.0, 24.0, length(fragRelative)) * (1.0 - smoothstep(0.6, 1.0, away / uReach));
    outColor = vec4(cloudColor(weather, up, density, direction, away), alpha);
}
