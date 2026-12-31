// How a block's surface takes the light: small bumps, and the sun and the sky mirrored in smooth ones. See
// TextureArray.MaterialOf. Needs hdr.glsl, sun_shadow.glsl and light_grid.glsl.
uniform sampler2DArray uBlockMaterial; // Slope of a texel along u and v, smoothness, metal.
uniform float uShine;    // 0 switches all of this off.
uniform float uSunShine; // How strongly the sun is mirrored; 0 at night and in the rain.
uniform vec3 uSkyZenith; // The sky straight up; uFogColor is its colour at the horizon.

const float BUMPS_END = 40.0;  // Blocks from the camera; farther away a texel is smaller than a pixel.
const float SUN_MIRRORED = 1.5;

struct Material { vec3 normal; float smoothness; float metal; };

// The directions a block's texture runs in on a face with this normal, as in shader.vert.
void textureAxes(vec3 normal, out vec3 u, out vec3 v)
{
    u = abs(normal.y) > 0.7 ? vec3(1.0, 0.0, 0.0) : normalize(cross(vec3(0.0, 1.0, 0.0), normal));
    v = cross(normal, u);
}

// The same for a face the picture lies on in any way, from how both change from pixel to pixel.
void textureAxes(vec3 normal, vec3 placeDx, vec3 placeDy, vec2 uvDx, vec2 uvDy, out vec3 u, out vec3 v)
{
    float turn = uvDx.x * uvDy.y - uvDx.y * uvDy.x;
    if (abs(turn) < 1e-12) { textureAxes(normal, u, v); return; }
    u = normalize((placeDx * uvDy.y - placeDy * uvDx.y) * sign(turn));
    v = normalize((placeDy * uvDx.x - placeDx * uvDy.x) * sign(turn));
}

Material materialOf(vec4 texel, vec3 normal, vec3 u, vec3 v, float distance)
{
    vec2 slope = (texel.rg * 255.0 - 128.0) / 127.0 * (1.0 - smoothstep(0.5 * BUMPS_END, BUMPS_END, distance));
    return Material(normalize(normal - slope.x * u - slope.y * v), texel.b, texel.a);
}

Material materialOf(vec4 texel, vec3 normal, float distance)
{
    vec3 u, v;
    textureAxes(normal, u, v);
    return materialOf(texel, normal, u, v, distance);
}

// How much brighter or darker the bumps make a texel: what leans towards the sun, or up at night, gets more light.
float bumpLight(Material material, vec3 normal)
{
    vec3 from = normalize(mix(vec3(0.35, 0.8, 0.45), uSunDirection, uSunShine > 0.0 ? 0.7 : 0.0));
    return clamp(1.0 + 0.9 * dot(material.normal - normal, from), 0.5, 1.4);
}

// Adds what a surface mirrors to its own light, in linear light.
// at: relative to the camera. light: what falls on it, in shown colours. sky: how much of the sky it sees. sun: result of
// sunOn. horizon: uFogColor. near: 1 without fog, 0 in full fog.
vec3 withShine(vec3 own, vec3 texel, Material material, vec3 normal, vec3 at, vec3 light, float sky, float sun, vec3 horizon, float near)
{
    if (material.smoothness <= 0.02 || near <= 0.0) return own;
    vec3 view = -normalize(at);
    float facing = max(dot(material.normal, view), 0.05);
    float rough = 1.0 - material.smoothness;
    vec3 straight = mix(vec3(0.04), toLinear(texel), material.metal);
    // The flatter one looks at a surface, the more it mirrors.
    vec3 mirrored = straight + (max(vec3(material.smoothness), straight) - straight) * pow(1.0 - facing, 5.0);

    // Earth and bark scatter what they would mirror: without this a grey veil lies on dark blocks.
    mirrored *= mix(smoothstep(0.0, 0.4, material.smoothness), 1.0, material.metal);

    // The sky above and darker ground below; rough surfaces blur the line. Clouds and the land make it less blue than the
    // open sky is.
    vec3 to = reflect(-view, material.normal);
    float blur = 0.08 + 0.6 * rough;
    vec3 above = mix(horizon, uSkyZenith, sqrt(clamp(to.y, 0.0, 1.0)));
    vec3 around = mix(horizon * 0.6, above, smoothstep(-blur, blur, to.y));
    around = mix(around, vec3(max(around.r, max(around.g, around.b))), 0.65);
    // Things around are lit as well, by lanterns and in caves too.
    around = max(around * sky, light * 0.45);
    // Metal keeps some light of its own, so its picture stays readable.
    vec3 color = mix(own, 1.2 * toLinear(around), mirrored * near * mix(1.0, 0.75, material.metal));

    // The sun as a spot, wider and weaker on rough surfaces.
    float lit = uSunShadow > 0.0 ? clamp(1.0 - (1.0 - sun) / uSunShadow, 0.0, 1.0) : 1.0;
    float turned = max(dot(material.normal, uSunDirection), 0.0) * step(0.0, dot(normal, uSunDirection));
    if (uSunShine * lit * turned * sky > 0.0)
    {
        vec3 middle = normalize(view + uSunDirection);
        float a = max(rough * rough, 0.03), towards = max(dot(material.normal, middle), 0.0);
        float d = towards * towards * (a * a - 1.0) + 1.0;
        float spot = min(a * a / (3.14159 * d * d) * 0.25 / max(facing, 0.25), 12.0);
        color += near * SUN_MIRRORED * uSunShine * lit * turned * sky * spot * mirrored * vec3(1.0, 0.88, 0.68);
    }
    return color;
}
