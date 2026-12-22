// Occlusion test against the depth pyramid (DepthPyramid, hiz.comp), shared by cull.comp (chunks), occlusion.comp
// (trees, plants, characters) and grass_collect.comp (grass blocks).
uniform sampler2D uDepthPyramid;
uniform mat4 uViewProjection; // relative to the culling camera, with y pointing down like the rows of the pyramid
uniform vec2 uViewport;
uniform vec2 uSnapMargin; // NDC distance the PS1 look may move a vertex

// Whether some pixel of the box (relative to the culling camera) may lie in front of what is drawn. depthPull is the
// share of its distance the object's depth is moved towards the camera (see fartree.vert), 0 for most.
bool isUnoccluded(vec3 low, vec3 high, float depthPull)
{
    vec2 ndcLow = vec2(1.0), ndcHigh = vec2(-1.0);
    // Reversed depth (DepthConvention): clip z / w is the depth itself, 1 near and 0 far.
    float nearest = 0.0;
    for (int i = 0; i < 8; i++)
    {
        vec3 corner = vec3((i & 1) != 0 ? high.x : low.x, (i & 2) != 0 ? high.y : low.y, (i & 4) != 0 ? high.z : low.z);
        vec4 clip = uViewProjection * vec4(corner, 1.0);
        if (clip.w <= 0.01) return true; // reaches behind the camera: no useful rectangle
        vec3 ndc = clip.xyz / clip.w;
        ndcLow = min(ndcLow, ndc.xy); ndcHigh = max(ndcHigh, ndc.xy);
        vec4 pulled = uViewProjection * vec4(corner * (1.0 - depthPull), 1.0);
        nearest = max(nearest, pulled.z / pulled.w);
    }
    // One pixel of margin: multisampling covers pixels whose centers lie outside the box.
    ivec2 last = ivec2(uViewport) - 1;
    ivec2 from = clamp(ivec2(floor(((ndcLow - uSnapMargin) * 0.5 + 0.5) * uViewport)) - 1, ivec2(0), last);
    ivec2 to = clamp(ivec2(floor(((ndcHigh + uSnapMargin) * 0.5 + 0.5) * uViewport)) + 1, ivec2(0), last);
    // The finest level where the rectangle spans at most 2x2 texels; level n has texels of 2^(n + 1) pixels.
    int level = max(0, findMSB(max(to.x - from.x, to.y - from.y)) - 1);
    while (any(greaterThan((to >> (level + 1)) - (from >> (level + 1)), ivec2(1)))) level++;
    from >>= level + 1; to >>= level + 1;
    float farthest = min(min(texelFetch(uDepthPyramid, from, level).r, texelFetch(uDepthPyramid, to, level).r),
        min(texelFetch(uDepthPyramid, ivec2(from.x, to.y), level).r, texelFetch(uDepthPyramid, ivec2(to.x, from.y), level).r));
    // A few 24-bit depth steps (more than enough float steps), so a face on the box's own border never hides its chunk.
    return nearest >= farthest - 5e-7;
}
