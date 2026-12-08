#version 460 core

in vec3 fragDirection;
uniform vec3 uHorizon;
uniform vec3 uZenith;
uniform vec3 uSunDirection;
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
    outColor = vec4(min(color, vec3(1.0)), 1.0);
}
