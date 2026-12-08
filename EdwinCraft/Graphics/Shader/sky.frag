#version 460 core

in vec3 fragDirection;
uniform vec3 uHorizon;
uniform vec3 uZenith;
uniform vec3 uSunDirection;
// 0 by day, 1 at night: fades in stars and the moon.
uniform float uNight;
out vec4 outColor;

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
    outColor = vec4(min(color, vec3(1.0)), 1.0);
}
