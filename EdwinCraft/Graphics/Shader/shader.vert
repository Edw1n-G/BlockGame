#version 460 core

layout(std430, binding = 0) readonly buffer FaceBuffer { uint faceWords[]; };
uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
out vec3 fragTexCoords;
out float fragbrightness;

const float aoLookup[4] = float[4](1.0, 0.8, 0.6, 0.4);
// Two-bit triangle corner tables: 0,1,2,0,2,3 and 1,2,3,1,3,0.
const uint defaultCorners = 0xE24u;
const uint flippedCorners = 0x379u;
// One bit per corner, four corners per face: top, bottom, +Z, -Z, -X, +X.
// These axis tables retain the original CCW quad positions without vector-array indexing.
const uvec3 cornerAxes = uvec3(0xF09666u, 0xCCCC0Fu, 0x960FC3u);

void main()
{
    int faceIndex = gl_VertexID / 6;
    uint faceData = faceWords[faceIndex * 2];
    uint ao = faceWords[faceIndex * 2 + 1];
    bool flip = (ao & 3u) + ((ao >> 4) & 3u) > ((ao >> 2) & 3u) + ((ao >> 6) & 3u);
    uint corner = ((flip ? flippedCorners : defaultCorners) >> (2 * (gl_VertexID % 6))) & 3u;
    uint face = (faceData >> 12) & 7u;
    vec3 blockPosition = vec3(faceData & 15u, (faceData >> 4) & 15u, (faceData >> 8) & 15u);
    vec3 position = blockPosition + vec3((cornerAxes >> (face * 4u + corner)) & uvec3(1u));
    gl_Position = uProjection * uView * uModel * vec4(position, 1.0);
    vec2 uv = vec2(corner == 1u || corner == 2u, corner >= 2u);
    fragTexCoords = vec3(uv, float((faceData >> 15) & 65535u));
    fragbrightness = aoLookup[(ao >> (2u * corner)) & 3u];
}
