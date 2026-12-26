// The world is drawn in linear light, where 1 is a white surface in full daylight and what glows is brighter; see
// HdrPostProcess.cs. The other shaders count in colours as a screen shows them (0..1), as the textures do, and turn
// the result over at the very end with toLinear.
vec3 toLinear(vec3 shown)
{
    shown = max(shown, vec3(0.0));
    return mix(shown / 12.92, pow((shown + 0.055) / 1.055, vec3(2.4)), greaterThan(shown, vec3(0.04045)));
}

vec3 toShown(vec3 light)
{
    light = max(light, vec3(0.0));
    return mix(light * 12.92, 1.055 * pow(light, vec3(1.0 / 2.4)) - 0.055, greaterThan(light, vec3(0.0031308)));
}

// Brings light of any strength into 0..1: nothing changes up to TONE_START, what is brighter gets closer and closer to
// white. Each colour for itself, so that what glows turns yellow and then white, as hot things do.
const float TONE_START = 0.76;
vec3 toneMap(vec3 light)
{
    const float room = 1.0 - TONE_START;
    vec3 over = max(light - TONE_START, vec3(0.0));
    return min(light, vec3(TONE_START)) + room * over / (over + room);
}
