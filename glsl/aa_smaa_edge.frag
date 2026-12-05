#version {VERSION}
#ifdef GL_ES
precision highp float;
#endif

uniform sampler2D SourceTexture;
uniform vec2 InvTextureSize;
uniform vec4 ClampUV;

in vec2 vTexCoord;
out vec4 fragColor;

const float EdgeThreshold = 0.08;
const float LocalContrastAdaptationFactor = 2.0;

vec3 SampleClamped(vec2 uv)
{
	return texture(SourceTexture, clamp(uv, ClampUV.xy, ClampUV.zw)).rgb;
}

float ColorDelta(vec3 a, vec3 b)
{
	vec3 d = abs(a - b);
	return max(max(d.r, d.g), d.b);
}

void main()
{
	vec3 c = SampleClamped(vTexCoord);
	vec3 cLeft = SampleClamped(vTexCoord + vec2(-InvTextureSize.x, 0.0));
	vec3 cTop = SampleClamped(vTexCoord + vec2(0.0, -InvTextureSize.y));

	float dLeft = ColorDelta(c, cLeft);
	float dTop = ColorDelta(c, cTop);

	vec2 edges = step(vec2(EdgeThreshold), vec2(dLeft, dTop));
	if (dot(edges, vec2(1.0)) == 0.0)
		discard;

	// Local contrast adaptation suppresses false edge triggers inside fine pixel-art textures
	float dRight = ColorDelta(c, SampleClamped(vTexCoord + vec2(InvTextureSize.x, 0.0)));
	float dBottom = ColorDelta(c, SampleClamped(vTexCoord + vec2(0.0, InvTextureSize.y)));
	float dLeft2 = ColorDelta(cLeft, SampleClamped(vTexCoord + vec2(-2.0 * InvTextureSize.x, 0.0)));
	float dTop2 = ColorDelta(cTop, SampleClamped(vTexCoord + vec2(0.0, -2.0 * InvTextureSize.y)));

	float maxDelta = max(max(dLeft, dTop), max(max(dRight, dBottom), max(dLeft2, dTop2)));
	edges *= step(vec2(maxDelta), LocalContrastAdaptationFactor * vec2(dLeft, dTop));
	if (dot(edges, vec2(1.0)) == 0.0)
		discard;

	fragColor = vec4(edges, 0.0, 1.0);
}
