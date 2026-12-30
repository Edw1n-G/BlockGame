#version 460 core

const int CYLINDERS = 14; // CloudPass.Radii
uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uCamera;
uniform float uTop;
uniform float uRadii[CYLINDERS];
uniform int uSides;
out vec3 fragRelative;
out float fragAround; // a whole number of times around the cylinder, one for about 420 blocks

void main()
{
    int quad = gl_VertexID / 6, corner = gl_VertexID % 6;
    float radius = uRadii[quad / uSides];
    int side = quad % uSides + (corner == 1 || corner == 2 || corner == 4 ? 1 : 0);
    bool top = corner == 2 || corner == 4 || corner == 5;
    float angle = 6.2831853 * float(side) / float(uSides);
    fragAround = float(side) / float(uSides) * round(6.2831853 * radius / 420.0);
    fragRelative = vec3(cos(angle) * radius, (top ? uTop : 0.0) - uCamera.y, sin(angle) * radius);
    gl_Position = uProjection * uView * vec4(fragRelative, 1.0);
}
