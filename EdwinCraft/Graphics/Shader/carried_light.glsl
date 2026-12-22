// Light of glowing blocks in players' hands: position relative to the camera and brightness in 0..1, the burning ones
// first (CarriedLights.cs). It has the colour and reach of a placed lantern but fades more evenly, so it lights the way
// ahead and not only the player's feet. Nothing blocks it: from the own eyes that is not seen, and other players' lights
// are left out while a wall is between (Systems/CarriedLight.cs).
const int CARRIED_LIGHTS = 4;
uniform vec4 uCarriedLights[CARRIED_LIGHTS];

vec3 carriedLight(vec3 relative)
{
    float level = 0.0;
    for (int i = 0; i < CARRIED_LIGHTS && uCarriedLights[i].w > 0.0; i++)
        level = max(level, uCarriedLights[i].w - length(relative - uCarriedLights[i].xyz) / 15.0);
    return min(level, 1.0) * vec3(1.0, 0.82, 0.55);
}
