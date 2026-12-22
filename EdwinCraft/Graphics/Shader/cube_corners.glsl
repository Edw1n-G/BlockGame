// Corners of a unit cube. Per face (top, bottom, +Z, -Z, -X, +X), counter-clockwise from outside.
const vec3 corners[24] = vec3[24](
    vec3(0,1,1), vec3(1,1,1), vec3(1,1,0), vec3(0,1,0),
    vec3(0,0,0), vec3(1,0,0), vec3(1,0,1), vec3(0,0,1),
    vec3(0,0,1), vec3(1,0,1), vec3(1,1,1), vec3(0,1,1),
    vec3(1,0,0), vec3(0,0,0), vec3(0,1,0), vec3(1,1,0),
    vec3(0,0,0), vec3(0,0,1), vec3(0,1,1), vec3(0,1,0),
    vec3(1,0,1), vec3(1,0,0), vec3(1,1,0), vec3(1,1,1));
