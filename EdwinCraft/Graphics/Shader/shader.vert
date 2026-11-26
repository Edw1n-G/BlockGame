#version 460 core

layout (location = 0) in vec3 aPos;
layout (location = 1) in uint aLayer;   // Texture layer stored as an unsigned 16-bit integer
layout (location = 2) in int aAoLevel;  // AO level 0..3 stored as an unsigned byte

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;

out vec3 fragTexCoords;
out float fragbrightness;

// AO lookup: level 0 is brightest, level 3 is darkest.
const float aoLookup[4] = float[4](1.0, 0.8, 0.6, 0.4);

void main()
{
    // UV coordinates for the four corners of each quad.
    vec2 quadUVs[4] = vec2[4](
    vec2(0.0, 0.0), // Vertex 0: bottom left
    vec2(1.0, 0.0), // Vertex 1: bottom right
    vec2(1.0, 1.0), // Vertex 2: top right
    vec2(0.0, 1.0)  // Vertex 3: top left
    );
    
    int cornerIndex = gl_VertexID % 4;
    
    vec2 uv = quadUVs[cornerIndex];
    
    gl_Position = uProjection * uView * uModel* vec4(aPos, 1.0);
    fragTexCoords = vec3(uv.x, uv.y, float(aLayer));
    fragbrightness = aoLookup[aAoLevel];
}
