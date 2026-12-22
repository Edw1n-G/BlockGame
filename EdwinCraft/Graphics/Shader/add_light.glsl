// Adds a light to what is already there, up to full brightness: by day a lantern changes nothing.
vec3 addLight(vec3 light, vec3 added) { return light + added * max(1.0 - light, 0.0); }
