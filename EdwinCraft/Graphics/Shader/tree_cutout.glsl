// Which pixels of a tree's triangles are there, for tree.frag and tree_depth.frag: both must leave out the same ones.
in vec3 fragUv;
in float fragFadeDistance;

uniform sampler2DArray uTexture; // TreeTextures: barks and leaf cards, nearest texels
// The tree meshes end here and fartree.vert takes over; the two share the pixels in between. 0 draws all.
uniform float uFadeEnd;

vec4 treeTexel()
{
    if (uFadeEnd > 0.0)
    {
        float fade = smoothstep(uFadeEnd - 40.0, uFadeEnd, fragFadeDistance);
        // 4x4 ordered dither, stable on screen.
        ivec2 p = ivec2(gl_FragCoord.xy) & 3;
        int bayer[16] = int[16](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
        if (fade > (float(bayer[p.y * 4 + p.x]) + 0.5) / 16.0) discard;
    }
    vec4 texel = texture(uTexture, fragUv);
    if (texel.a < 0.5) discard; // Leaf cards are cut out, no sorting needed.
    return texel;
}
