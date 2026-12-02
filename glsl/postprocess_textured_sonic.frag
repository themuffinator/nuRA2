#version {VERSION}
#ifdef GL_ES
precision mediump float;
#endif

uniform sampler2D SourceTexture;
uniform float Scale;

in vec2 vTexCoord;
out vec4 fragColor;

void main()
{
    if (dot(vTexCoord, vTexCoord) >= 1.0)
	    discard;

	ivec2 maxCoord = max(textureSize(SourceTexture, 0) - ivec2(1), ivec2(0));
	ivec2 sampleCoord = clamp(ivec2(gl_FragCoord.xy + Scale * vTexCoord), ivec2(0), maxCoord);
	fragColor = texelFetch(SourceTexture, sampleCoord, 0);
}
