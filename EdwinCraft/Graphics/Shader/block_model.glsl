// Quads of the blocks that are 3D models; must match BlockModels.cs. For every quad four corners of x, y, z and one word
// with texture coordinates (13 bits each, 4096 is 1) and brightness (6 bits), then a word with the texture layer (16 bits),
// whether it is seen from both sides (1 bit) and how far it sways in the wind (4 bits).
layout(std430, binding = 4) readonly buffer ModelBuffer { uint modelWords[]; };

const int MODEL_CORNERS[6] = int[6](0, 1, 2, 0, 2, 3), MODEL_CORNERS_BEHIND[6] = int[6](0, 2, 1, 0, 3, 2);

vec3 modelCorner(int quad, int corner)
{
    int at = quad * 17 + corner * 4;
    return uintBitsToFloat(uvec3(modelWords[at], modelWords[at + 1], modelWords[at + 2]));
}

struct ModelVertex { vec3 position; vec3 texture; float shade; vec3 normal; float sway; };

// One of the six vertices of a quad, in the block's cell. eye: the camera in the cell, so that the back of a leaf turns its
// normal and its triangles towards it.
ModelVertex modelVertex(int quad, int vertex, vec3 eye)
{
    uint kind = modelWords[quad * 17 + 16];
    vec3 a = modelCorner(quad, 0), b = modelCorner(quad, 1), c = modelCorner(quad, 2), d = modelCorner(quad, 3);
    vec3 across = cross(c - a, d - b);
    vec3 normal = across / max(length(across), 1e-9);
    bool behind = (kind >> 16 & 1u) != 0u && dot(normal, eye - (a + c) * 0.5) < 0.0;
    int corner = behind ? MODEL_CORNERS_BEHIND[vertex] : MODEL_CORNERS[vertex];
    uint rest = modelWords[quad * 17 + corner * 4 + 3];
    return ModelVertex(corner == 0 ? a : corner == 1 ? b : corner == 2 ? c : d,
        vec3(vec2(rest & 8191u, rest >> 13 & 8191u) / 4096.0, float(kind & 65535u)), float(rest >> 26) / 63.0,
        behind ? -normal : normal, float(kind >> 17 & 15u) / 15.0);
}
