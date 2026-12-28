// What a texel of a block that gives light shines by itself, in linear light; see TextureArray.Glow. Needs hdr.glsl.
uniform sampler2DArray uBlockGlow;
const float GLOW = 3.0;
vec3 glowOf(float strength, vec3 texel) { return toLinear(texel) * strength * GLOW; }
