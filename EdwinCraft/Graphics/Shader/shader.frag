#version 460 core
            // Interpolated outputs from the vertex shader.
            in vec3 fragTexCoords;
            in float fragbrightness;
            
uniform sampler2DArray uTexture;


out vec4 outColor;

void main()
{   
    
    //outColor = vec4(fragTexCoords.x,fragTexCoords.y, 0.0, 1.0);
    vec4 texColor = texture(uTexture, fragTexCoords);
    outColor = vec4(texColor.rgb * fragbrightness, texColor.a);
    
}
