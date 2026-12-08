#version 460 core

uniform mat4 uView;
uniform mat4 uProjection;
// Box corners relative to the feet, in the figure's frame: y up, z forward (x is the third axis of a right-handed frame).
uniform vec3 uMin;
uniform vec3 uMax;
uniform vec3 uFeet;
uniform vec2 uFacing; // Horizontal forward direction (x, z), unit length.
out float fragShade;

// Unit cube as 12 triangles (top, bottom, +Z, -Z, -X, +X); positions are generated, so no vertex buffer is bound.
const vec3 corners[36] = vec3[36](
    vec3(0,1,0), vec3(0,1,1), vec3(1,1,1), vec3(0,1,0), vec3(1,1,1), vec3(1,1,0),
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,1), vec3(0,0,0), vec3(1,0,1), vec3(0,0,1),
    vec3(0,0,1), vec3(1,0,1), vec3(1,1,1), vec3(0,0,1), vec3(1,1,1), vec3(0,1,1),
    vec3(1,0,0), vec3(0,0,0), vec3(0,1,0), vec3(1,0,0), vec3(0,1,0), vec3(1,1,0),
    vec3(0,0,0), vec3(0,0,1), vec3(0,1,1), vec3(0,0,0), vec3(0,1,1), vec3(0,1,0),
    vec3(1,0,1), vec3(1,0,0), vec3(1,1,0), vec3(1,0,1), vec3(1,1,0), vec3(1,1,1));
// Same light per face direction as the terrain.
const float faceShade[6] = float[6](1.0, 0.55, 0.85, 0.85, 0.7, 0.7);

void main()
{
    vec3 local = mix(uMin, uMax, corners[gl_VertexID]);
    vec3 forward = vec3(uFacing.x, 0.0, uFacing.y);
    vec3 right = vec3(uFacing.y, 0.0, -uFacing.x); // right x up = forward keeps the winding (and back-face culling) intact.
    vec3 position = uFeet + right * local.x + vec3(0.0, local.y, 0.0) + forward * local.z;
    gl_Position = uProjection * uView * vec4(position, 1.0);
    fragShade = faceShade[gl_VertexID / 6];
}
