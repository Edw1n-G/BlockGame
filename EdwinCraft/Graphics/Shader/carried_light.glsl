// Light of glowing blocks in players' hands, see CarriedLights.cs for the numbers. It has the colour and reach of a placed
// lantern but fades more evenly, so it lights the way ahead and not only the player's feet. Walls stop the light of other
// players (LightWays.cs). They do not stop the own one: from the own eyes that is not seen.
const int CARRIED_LIGHTS = 4;
const float LIGHT_WAYS_SIZE = 32.0, LIGHT_WAYS_CUBES = 3.0;
uniform vec4 uCarriedLights[2 * CARRIED_LIGHTS];
layout(binding = 7) uniform sampler3D uLightWays;

float lightWay(vec3 relative, vec4 cube)
{
    vec3 cell = relative - cube.xyz;
    // The cubes lie behind each other: no blending into the next one.
    cell.z = clamp(cell.z, 0.5, LIGHT_WAYS_SIZE - 0.5) + (cube.w - 1.0) * LIGHT_WAYS_SIZE;
    vec2 way = textureLod(uLightWays, cell / vec3(LIGHT_WAYS_SIZE, LIGHT_WAYS_SIZE, LIGHT_WAYS_SIZE * LIGHT_WAYS_CUBES), 0.0).rg;
    return way.g > 0.02 ? way.r / way.g : 0.0;
}

// towardsOpen leads from a point on a block's face to the middle of the open cell before it; 0 for what stands in the open.
vec3 carriedLight(vec3 relative, vec3 towardsOpen)
{
    float level = 0.0;
    for (int i = 0; i < CARRIED_LIGHTS && uCarriedLights[i].w > 0.0; i++)
    {
        float here = uCarriedLights[i].w - length(relative - uCarriedLights[i].xyz) / 15.0;
        if (here <= level) continue;
        vec4 cube = uCarriedLights[CARRIED_LIGHTS + i];
        if (cube.w > 0.0) here *= lightWay(relative + towardsOpen, cube);
        level = max(level, here);
    }
    return min(level, 1.0) * vec3(1.0, 0.82, 0.55);
}
