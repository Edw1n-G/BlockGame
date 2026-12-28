#version 460 core

in vec2 fragUv;
in vec4 fragColor;

uniform sampler2D uTexture;

out vec4 outColor;

void main()
{
    // A little noise, less than one step of the 8-bit picture, hides the bands in soft shadows.
    float noise = fract(52.9829189 * fract(0.06711056 * gl_FragCoord.x + 0.00583715 * gl_FragCoord.y));
    outColor = fragColor * texture(uTexture, fragUv);
    outColor.rgb += (noise - 0.5) * 0.95 / 255.0;
}
