// Noise that repeats with the world, and the gusts of wind made of it: the same for the grass (grass.vert), for the ground
// behind it (shader.frag) and for models that sway (shader.vert). Needs uWrapPeriod.
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

// Lattice values repeat every `cells` cells when cells > 0.
float cellHash(vec2 i, float cells) { return hash(cells > 0.0 ? mod(i, cells) : i); }

float valueNoise(vec2 p, float cells)
{
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(cellHash(i, cells), cellHash(i + vec2(1, 0), cells), f.x),
               mix(cellHash(i + vec2(0, 1), cells), cellHash(i + vec2(1, 1), cells), f.x), f.y);
}

// Noise with cells of about `size` blocks; on a wrap-around world the size is adjusted so a whole
// number of cells fits the period.
float tintNoise(vec2 xz, float size)
{
    if (uWrapPeriod <= 0.0) return valueNoise(xz / size, 0.0);
    float cells = max(1.0, floor(uWrapPeriod / size + 0.5));
    return valueNoise(xz * (cells / uWrapPeriod), cells);
}

const vec2 WIND_DIRECTION = vec2(0.8, 0.6);

// How strongly a gust blows at a place, 0 to 1. Two layers of noise that travel with the wind, the small one faster, so that
// waves roll over the fields and never look the same twice.
float gustAt(vec2 xz, float time)
{
    float large = tintNoise(xz - WIND_DIRECTION * time * 5.0, 17.0), small = tintNoise(xz - WIND_DIRECTION * time * 7.5, 5.0);
    return smoothstep(0.3, 0.8, large * 0.7 + small * 0.3);
}
