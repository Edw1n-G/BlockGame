// How far from the player blades stand, as a share of the grass distance: low ones end earlier, nobody sees them there.
float grassReach(vec4 grass) { return clamp(grass.z * 1.6, 0.4, 1.0); }
