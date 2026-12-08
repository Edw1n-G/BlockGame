#version 460 core

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uMin;
uniform vec3 uMax;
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
    vec3 position = mix(uMin, uMax, corners[gl_VertexID]);
    gl_Position = uProjection * uView * vec4(position, 1.0);
    fragShade = faceShade[gl_VertexID / 6];
}
