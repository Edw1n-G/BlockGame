// Light of a glowing block in the player's hand: position relative to the camera and brightness in 0..1 (0 = none).
// It has the colour and reach of a placed lantern but fades more evenly, so it lights the way ahead and not only the
// player's feet. Nothing blocks it, which is not seen from the player's eyes: what it could not reach is hidden there too.
uniform vec4 uCarriedLight;

vec3 carriedLight(vec3 relative)
{
    float level = clamp(uCarriedLight.w - length(relative - uCarriedLight.xyz) / 15.0, 0.0, 1.0);
    return level * vec3(1.0, 0.82, 0.55);
}
