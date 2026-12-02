#version {VERSION}
#ifdef GL_ES
precision mediump float;
#endif

uniform sampler2D VortexTexture;
uniform sampler2D SourceTexture;

in vec2 vTexCoord;
out vec4 fragColor;

void main()
{
	vec4 vtx = texture(VortexTexture, vTexCoord.xy);

	vec2 delta = (vtx.bg - 0.5) * 256.0;
	float frac = 16.0 * vtx.r + 0.0625;
	if (vtx.r > 0.055)
		discard;

	ivec2 maxCoord = max(textureSize(SourceTexture, 0) - ivec2(1), ivec2(0));
	ivec2 sampleCoord = clamp(ivec2(gl_FragCoord.xy + delta), ivec2(0), maxCoord);
	fragColor = texelFetch(SourceTexture, sampleCoord, 0) * vec4(frac, frac, frac, 1);
}
