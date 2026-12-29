#version 460 core

const int LAYERS = 16; // CloudPass.Heights
uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uCamera;
uniform float uBase;
uniform float uReach;
uniform float uLayers[LAYERS];
uniform float uThickness[LAYERS];
out vec3 fragRelative;
flat out float fragHeight;    // above the lower side of the clouds
flat out float fragThickness; // of this layer

const vec2 corners[6] = vec2[6](vec2(-1, -1), vec2(1, -1), vec2(1, 1), vec2(-1, -1), vec2(1, 1), vec2(-1, 1));

void main()
{
    int layer = gl_VertexID / 6;
    fragHeight = uLayers[layer];
    fragThickness = uThickness[layer];
    vec2 at = corners[gl_VertexID % 6] * uReach;
    fragRelative = vec3(at.x, uBase + fragHeight - uCamera.y, at.y);
    gl_Position = uProjection * uView * vec4(fragRelative, 1.0);
}
