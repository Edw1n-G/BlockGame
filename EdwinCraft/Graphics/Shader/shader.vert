#version 460 core

layout(std430, binding = 0) readonly buffer FaceBuffer { uint faceWords[]; };
// gl_BaseInstance is an entry of the LOD node array. Must match cull.comp and LodCuller.Node.
struct LodNode { uint keyXZ; uint keyYL; uint runStart; uint runCount; uint starts12; uint starts34; uint starts56; uint reserved; };
layout(std430, binding = 1) readonly buffer NodeBuffer { LodNode nodes[]; };
layout(std430, binding = 3) readonly buffer CellBuffer { uint cells[]; };
// Bit i hides faces in octant i (x >= 8 -> 4, y >= 8 -> 2, z >= 8 -> 1), where a child one level down draws instead;
// bits 8-13 mark sides with a finer neighbor, bit 14 a coarse node with LOD0 chunks inside (see lod.comp).
layout(std430, binding = 2) readonly buffer HiddenBuffer { uint hiddenOctants[]; };

// Whole-block origin (exact at any world coordinate) and LOD scale of a chunk; smoothTerrain: far-terrain quads
// (SurfaceNets) instead of block faces; farFaces: a word per block face, without light (MeshFormat.FarFaces).
struct Chunk { ivec3 origin; float scale; uint hiddenOctants; bool smoothTerrain, farFaces, overNear; };

Chunk loadChunk()
{
    LodNode node = nodes[gl_BaseInstance];
    int level = int((node.keyYL >> 16) & 15u);
    ivec3 coord = ivec3(bitfieldExtract(int(node.keyXZ), 0, 16), bitfieldExtract(int(node.keyYL), 0, 16), bitfieldExtract(int(node.keyXZ), 16, 16));
    // What an entry of LOD0 has there is from a far chunk that had the entry before.
    uint hidden = level == 0 ? 0u : hiddenOctants[gl_BaseInstance];
    return Chunk(coord * (16 << level), float(1 << level), hidden, (node.keyYL >> 24 & 1u) != 0u, (node.keyYL >> 28 & 1u) != 0u, (hidden >> 14 & 1u) != 0u);
}
uniform mat4 uView;
uniform mat4 uProjection;
// Viewing camera split into whole blocks and a fraction in [0, 1); uView has no translation (see CameraOrigin).
uniform ivec3 uCameraBlock;
uniform vec3 uCameraFraction;
// Wrap-around world: period in blocks (0 = off) and the player position whose nearest copy of
// each chunk is drawn. Chosen per chunk (by its center) so a chunk is never split between copies.
uniform float uWrapPeriod;
uniform vec2 uWrapCenter;
// centroid: with MSAA a pixel that a face only partly covers is shaded once at the pixel center, which can lie
// outside the face. For a face seen almost edge-on (a block top at eye level) the values there are extrapolated
// far past the corner values and lit thin white dashes along block edges. Centroid keeps the shading point inside the face.
centroid out vec3 fragTexCoords;
centroid out float fragHorizontalDistance;
centroid out float fragbrightness;
centroid out vec3 fragWorld;
// Lantern light in front of the face, 0..1 (bits 8-11 of the second face word).
centroid out float fragBlockLight;
// 1 for smooth far terrain: the texture repeats (fragTexCoords.xy go past 1 and the fragment shader wraps them).
// -1 for block models, on which the texture may lie any way; -2 for those that sway in the wind.
centroid out float fragTiled;
// Debug view (F4): LOD level of the chunk, and 1 for smooth-terrain skirts.
flat out int fragLevel;
flat out int fragSkirt;
flat out vec3 fragNormal;
// The color plants give the ground they stand on, and how much of it; see BlockModels.GroundOf.
flat out vec4 fragGround;

#include "block_box.glsl"
#include "lod_nodes.glsl"
#include "block_model.glsl"
#include "wind.glsl"
uniform float uTime;
uniform float uWind; // 1 in dry weather, more in rain

// Whether a LOD0 chunk already shows the ground around a point (in cells) of a coarser chunk.
bool shownNear(Chunk chunk, vec3 point)
{
    return chunk.overNear && find(canonical((chunk.origin + ivec3(floor(point * chunk.scale))) >> 4, 0), 0) >= 0;
}

const float aoLookup[4] = float[4](1.0, 0.8, 0.6, 0.4);
// Fixed light per face direction (top, bottom, +Z, -Z, -X, +X) so block edges stay readable.
const float faceShade[6] = float[6](1.0, 0.55, 0.85, 0.85, 0.7, 0.7);
const vec3 normals[6] = vec3[6](vec3(0,1,0), vec3(0,-1,0), vec3(0,0,1), vec3(0,0,-1), vec3(-1,0,0), vec3(1,0,0));
const vec2 quadUVs[4] = vec2[4](vec2(0,0), vec2(1,0), vec2(1,1), vec2(0,1));
const int defaultCorners[6] = int[6](0,1,2,0,2,3);
const int flippedCorners[6] = int[6](1,2,3,1,3,0);
// Original CCW quad order: top, bottom, +Z, -Z, -X, +X.
const vec3 corners[24] = vec3[24](
    vec3(0,1,1), vec3(1,1,1), vec3(1,1,0), vec3(0,1,0),
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,1), vec3(0,0,1),
    vec3(0,0,1), vec3(1,0,1), vec3(1,1,1), vec3(0,1,1),
    vec3(1,0,0), vec3(0,0,0), vec3(0,1,0), vec3(1,1,0),
    vec3(0,0,0), vec3(0,0,1), vec3(0,1,1), vec3(0,1,0),
    vec3(1,0,1), vec3(1,0,0), vec3(1,1,0), vec3(1,1,1)
);

void hide()
{
    gl_Position = vec4(0.0, 0.0, 0.0, 1.0);
    fragLevel = 0; fragSkirt = 0; fragNormal = vec3(0.0); fragGround = vec4(0.0);
    fragTexCoords = vec3(0.0); fragHorizontalDistance = 0.0; fragbrightness = 0.0; fragWorld = vec3(0.0); fragBlockLight = 0.0; fragTiled = 0.0;
}

// Places a chunk-local position (in cells; one cell = scale blocks) camera-relative and sets the shared outputs.
void place(ivec3 origin, float scale, vec3 position)
{
    // Camera-relative: the integer subtraction is exact, so precision depends only on the distance to the camera.
    vec3 relative = vec3(origin - uCameraBlock) - uCameraFraction + position * scale;
    gl_Position = uProjection * uView * vec4(relative, 1.0);
    fragWorld = vec3(origin) + position * scale;
    fragHorizontalDistance = length(relative.xz);
}

vec3 decodeCorner(uint word) { return vec3(word & 1023u, (word >> 10) & 1023u, (word >> 20) & 1023u) / 32.0 - 2.0; } // SurfaceNets.Steps, Offset

// The corner of a skirt below the one in word; way holds 7 signed bits per axis.
vec3 lowerCorner(uint word, uint way)
{
    ivec3 corner = ivec3(word & 1023u, (word >> 10) & 1023u, (word >> 20) & 1023u);
    return vec3(max(ivec3(0), corner + ivec3(bitfieldExtract(int(way), 0, 7), bitfieldExtract(int(way), 7, 7), bitfieldExtract(int(way), 14, 7)))) / 32.0 - 2.0;
}

// A corner from its place (6 bits per axis) in one of the four cells around an edge along axis.
vec3 quadCorner(ivec3 edge, int axis, uint place, int first, int second)
{
    edge[(axis + 1) % 3] += first - 1;
    edge[(axis + 2) % 3] += second - 1;
    return vec3(edge - 1) + vec3(place & 63u, place >> 6 & 63u, place >> 12 & 63u) / 32.0;
}

// How far something of this height above the ground leans in the gusts that also bend the grass.
vec2 windAt(vec2 world, float height)
{
    float gust = gustAt(world, uTime), tremble = sin(uTime * 5.0 + dot(world, vec2(5.1, 3.7)));
    return (WIND_DIRECTION * (0.02 + 0.14 * gust) + vec2(-WIND_DIRECTION.y, WIND_DIRECTION.x) * 0.02 * tremble) * uWind * height * height;
}

// A quad of a block that is a 3D model; its number is in the upper half of the second word.
void placeModel(ivec3 origin, vec3 block, uint second)
{
    vec3 cell = vec3(origin - uCameraBlock) - uCameraFraction + block; // relative to the camera
    ModelVertex v = modelVertex(int(second >> 16), gl_VertexID % 6, -cell);
    bool plant = v.sway > 0.0;
    if (plant) v.position.xz += v.sway * windAt(vec2(origin.xz) + block.xz + v.position.xz, max(v.position.y, 0.0));
    place(origin, 1.0, block + v.position);
    fragTexCoords = v.texture;
    vec3 n2 = v.normal * v.normal;
    // Thin leaves let light through, so plants have less contrast, and are lit by the sky above them like the grass.
    fragbrightness = v.shade * (plant ? 0.82 + 0.18 * abs(dot(v.normal, vec3(0.5, 0.7, 0.5)))
        : n2.x * faceShade[4] + n2.z * faceShade[2] + n2.y * (v.normal.y > 0.0 ? faceShade[0] : faceShade[1]));
    fragNormal = plant ? vec3(0.0, 1.0, 0.0) : v.normal;
    fragBlockLight = float((second >> 8) & 15u) / 15.0;
    fragTiled = plant ? -2.0 : -1.0;
}

void main()
{
    Chunk chunk = loadChunk();
    fragLevel = findMSB(int(chunk.scale));
    fragSkirt = 0;
    fragGround = vec4(0.0);
    ivec3 origin = chunk.origin;
    if (uWrapPeriod > 0.0)
    {
        // Whole periods only, so the camera-relative subtraction stays exact.
        vec2 chunkCenter = vec2(origin.xz) + 8.0 * chunk.scale;
        origin.xz -= ivec2(floor((chunkCenter - uWrapCenter) / uWrapPeriod + 0.5)) * int(uWrapPeriod);
    }

    if (chunk.smoothTerrain)
    {
        // Smooth far terrain: four words per quad, see SurfaceNets, whose Triangles reads them the same way.
        int quad = gl_VertexID / 6 * 4, triangle = gl_VertexID % 6 / 3;
        uint word0 = faceWords[quad], word1 = faceWords[quad + 1], word2 = faceWords[quad + 2], word3 = faceWords[quad + 3];
        bool skirt = (word0 >> 31) != 0u;
        uint octant, layer;
        vec3 a, b, c;
        if (skirt)
        {
            octant = word2 >> 21 & 7u;
            layer = word3 & 65535u;
            if ((chunk.hiddenOctants & (1u << octant)) != 0u) { hide(); return; }
            // A skirt only where a finer level is across its side: a hidden octant of this node, or (bits 8-13, see
            // lod.comp) a refined neighbor. Elsewhere the surface continues at this level and the strip would stick out.
            bool needed = false;
            for (int side = 0; side < 6; side++)
            {
                if ((word2 & (1u << (24 + side))) == 0u) continue;
                uint axisBit = 4u >> (side >> 1);
                bool high = (octant & axisBit) != 0u, positive = (side & 1) == 0;
                needed = needed || (positive != high
                    ? (chunk.hiddenOctants & (1u << (octant ^ axisBit))) != 0u
                    : (chunk.hiddenOctants & (1u << (8 + side))) != 0u);
            }
            if (!needed) { hide(); return; }
            vec3 lower = lowerCorner(word1, word2);
            a = decodeCorner(word0);
            b = triangle == 0 ? decodeCorner(word1) : lower;
            c = triangle == 0 ? lower : lowerCorner(word0, word2);
        }
        else
        {
            ivec3 edge = ivec3(word0 >> 18 & 31u, word0 >> 23 & 31u, word1 >> 18 & 31u);
            int axis = int(word0 >> 28 & 3u);
            octant = (edge.x > 8 ? 4u : 0u) | (edge.y > 8 ? 2u : 0u) | (edge.z > 8 ? 1u : 0u);
            layer = word3 >> (16 * triangle) & 65535u;
            if ((word1 >> (25 + triangle) & 1u) == 0u || (chunk.hiddenOctants & (1u << octant)) != 0u) { hide(); return; }
            vec3 first = quadCorner(edge, axis, word0, 0, 0), second = quadCorner(edge, axis, word1, 1, 0), third = quadCorner(edge, axis, word2, 1, 1),
                fourth = quadCorner(edge, axis, word2 >> 18 | word1 >> 27 << 14, 0, 1);
            bool other = (word0 >> 30 & 1u) != 0u;
            a = triangle == 1 && other ? second : first;
            b = triangle == 0 ? second : third;
            c = triangle == 0 && !other ? third : fourth;
            if ((word1 >> (23 + triangle) & 1u) != 0u) { vec3 swapped = b; b = c; c = swapped; }
        }
        if (shownNear(chunk, (a + b + c) / 3.0)) { hide(); return; }
        int cornerIndex = gl_VertexID % 3;
        vec3 position = cornerIndex == 0 ? a : cornerIndex == 1 ? b : c;
        // Flat normal per triangle: a faceted low-poly look, lit like the block faces (top 1, sides 0.85/0.7, bottom 0.55).
        vec3 n = normalize(cross(b - a, c - a));
        fragNormal = n;
        vec3 n2 = n * n;
        fragbrightness = n2.x * faceShade[4] + n2.z * faceShade[2] + n2.y * (n.y > 0.0 ? faceShade[0] : faceShade[1]);
        // One texture repeat per cell, projected along the main axis of the normal.
        vec3 an = abs(n);
        vec2 uv = an.y >= an.x && an.y >= an.z ? position.xz : an.x >= an.z ? position.zy : position.xy;
        fragTexCoords = vec3(uv, float(layer));
        fragBlockLight = 0.0;
        fragTiled = 1.0;
        fragSkirt = skirt ? 1 : 0;
        place(origin, chunk.scale, position);
        return;
    }

    int faceIndex = gl_VertexID / 6;
    uint faceData = faceWords[chunk.farFaces ? faceIndex : faceIndex * 2];
    uint ao = chunk.farFaces ? 0u : faceWords[faceIndex * 2 + 1];
    vec3 blockPosition = vec3(faceData & 15u, (faceData >> 4) & 15u, (faceData >> 8) & 15u);
    if ((ao >> 15 & 1u) != 0u) { placeModel(origin, blockPosition, ao); return; } // only in LOD0
    bool flip = (ao & 3u) + ((ao >> 4) & 3u) > ((ao >> 2) & 3u) + ((ao >> 6) & 3u);
    int corner = flip ? flippedCorners[gl_VertexID % 6] : defaultCorners[gl_VertexID % 6];
    int face = int((faceData >> 12) & 7u);
    vec3 inCell = corners[face * 4 + corner];
    vec2 uv = quadUVs[corner];
    // Bits 12-14: a part of a slab or of stairs, which shows that part of the picture.
    uint box = (ao >> 12) & 7u;
    if (box != 0u) { inCell = boxCorner(box, inCell); uv = boxUv(box, face, inCell); }
    vec3 position = blockPosition + inCell;
    // A face belongs to the octant of its block (a boundary face to the block that emits it), so all six
    // vertices agree and the whole quad collapses to a point that rasterizes nothing.
    int octant = ((faceData & 8u) != 0u ? 4 : 0) | ((faceData & 128u) != 0u ? 2 : 0) | ((faceData & 2048u) != 0u ? 1 : 0);
    if ((chunk.hiddenOctants & (1u << octant)) != 0u || shownNear(chunk, blockPosition + 0.5)) { hide(); return; }
    place(origin, chunk.scale, position);
    fragTexCoords = vec3(uv, float((faceData >> 15) & 65535u));
    fragbrightness = aoLookup[(ao >> (2 * corner)) & 3u] * faceShade[face];
    fragBlockLight = float((ao >> 8) & 15u) / 15.0;
    fragTiled = 0.0;
    fragNormal = normals[face];
    fragGround = vec4(ao >> 16 & 15u, ao >> 20 & 15u, ao >> 24 & 15u, ao >> 28) / 15.0;
}
