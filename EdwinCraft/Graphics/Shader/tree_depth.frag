#version 460 core

#include "tree_cutout.glsl"

out vec4 outColor;

void main()
{
    outColor = treeTexel(); // Not written: DrawState.DepthOnly.
}
