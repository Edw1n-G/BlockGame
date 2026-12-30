// The clouds of a planet, for the flat layers (cloud.frag) and the cylinders around the viewer (rain_far.frag); see
// CloudPass.cs. Needs toLinear.
uniform sampler2D uWeather; // cover, rain, wind; PlanetWeather.Paint
uniform sampler2D uNoise;
uniform float uPeriod;
uniform float uCarriedSeconds;
uniform float uPhase;
uniform vec3 uSunDirection;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform float uFogEnd;
uniform float uDaylight;

const float FASTEST = 8.0; // PlanetWeather.FastestWind
const float NOISE_BLOCKS = 1024.0;
const float THICKNESS = 26.0, STORM_THICKNESS = 110.0; // PlanetWeather.ThicknessAt

vec4 weatherAt(vec2 place) { return textureLod(uWeather, place / uPeriod + 0.5, 0.0); }

// 0 on the lower side of a cloud, 1 at the top of its heads.
float upIn(vec4 weather, float height) { return height / mix(THICKNESS, STORM_THICKNESS, weather.g); }

float cloudDensity(vec2 place, vec4 weather, float up)
{
    if (up >= 1.3) return 0.0;
    // Carried by the wind in two copies that take turns, as the water of the rivers is (water.glsl).
    vec2 wind = (weather.ba * 2.0 - 1.0) * FASTEST * uCarriedSeconds;
    float first = texture(uNoise, (place - wind * (uPhase - 0.5)) / NOISE_BLOCKS).r;
    float second = texture(uNoise, (place - wind * (fract(uPhase + 0.5) - 0.5)) / NOISE_BLOCKS + 0.37).r;
    float puffs = mix(first, second, abs(1.0 - 2.0 * uPhase));
    puffs = mix(puffs, texture(uNoise, place / (4.0 * NOISE_BLOCKS)).r, 0.3);
    puffs = clamp((puffs - 0.5) * 1.35 + 0.5, 0.0, 1.0); // Mixing made them more alike.
    // Heaped up: wide below, single heads above.
    return smoothstep(0.0, 0.16, puffs + weather.r - 1.0 - 0.55 * up * up) * (1.0 - smoothstep(1.0, 1.3, up));
}

vec3 cloudColor(vec4 weather, float up, float density, vec3 direction, float away)
{
    float light = mix(mix(0.72, 0.42, weather.g), 1.0, smoothstep(0.0, 0.9, up));
    vec3 color = mix(uFogColor, vec3(uDaylight), 0.75) * light;
    // The rim of a cloud glows in front of the sun.
    color += uDaylight * 0.25 * (1.0 - density) * pow(max(dot(direction, uSunDirection), 0.0), 12.0) * vec3(1.0, 0.85, 0.6);
    if (uFogEnd > 0.0) color = mix(color, uFogColor, smoothstep(uFogStart, uFogEnd, away));
    return toLinear(color);
}
