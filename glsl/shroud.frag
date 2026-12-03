#version {VERSION}
#ifdef GL_ES
precision highp float;
#endif

uniform sampler2D VisibilityTexture;
uniform vec2 InvTextureSize;
uniform vec4 ShroudColor;
uniform vec4 FogColor;
uniform vec4 SmoothParams;

in vec2 vTexelPos;

out vec4 fragColor;

vec2 SampleSmoothGaussian(vec2 p)
{
	// Separable 6x6 isotropic Gaussian (sigma = 0.90 cells) evaluated in 3x3 hardware bilinear taps.
	const float InvTwoSigmaSq = 0.61728395;

	vec2 i = floor(p);
	vec2 f = p - i;

	vec2 d0 = f + vec2(2.0);
	vec2 d1 = f + vec2(1.0);
	vec2 d2 = f;
	vec2 d3 = vec2(1.0) - f;
	vec2 d4 = vec2(2.0) - f;
	vec2 d5 = vec2(3.0) - f;

	vec2 w0 = exp(-(d0 * d0) * InvTwoSigmaSq);
	vec2 w1 = exp(-(d1 * d1) * InvTwoSigmaSq);
	vec2 w2 = exp(-(d2 * d2) * InvTwoSigmaSq);
	vec2 w3 = exp(-(d3 * d3) * InvTwoSigmaSq);
	vec2 w4 = exp(-(d4 * d4) * InvTwoSigmaSq);
	vec2 w5 = exp(-(d5 * d5) * InvTwoSigmaSq);

	vec2 g0 = w0 + w1;
	vec2 g1 = w2 + w3;
	vec2 g2 = w4 + w5;
	vec2 invSum = vec2(1.0) / (g0 + g1 + g2);

	vec2 s0 = (i - vec2(1.5) + w1 / g0) * InvTextureSize;
	vec2 s1 = (i + vec2(0.5) + w3 / g1) * InvTextureSize;
	vec2 s2 = (i + vec2(2.5) + w5 / g2) * InvTextureSize;

	g0 *= invSum;
	g1 *= invSum;
	g2 *= invSum;

	vec2 row0 = texture(VisibilityTexture, vec2(s0.x, s0.y)).rg * g0.x
		+ texture(VisibilityTexture, vec2(s1.x, s0.y)).rg * g1.x
		+ texture(VisibilityTexture, vec2(s2.x, s0.y)).rg * g2.x;
	vec2 row1 = texture(VisibilityTexture, vec2(s0.x, s1.y)).rg * g0.x
		+ texture(VisibilityTexture, vec2(s1.x, s1.y)).rg * g1.x
		+ texture(VisibilityTexture, vec2(s2.x, s1.y)).rg * g2.x;
	vec2 row2 = texture(VisibilityTexture, vec2(s0.x, s2.y)).rg * g0.x
		+ texture(VisibilityTexture, vec2(s1.x, s2.y)).rg * g1.x
		+ texture(VisibilityTexture, vec2(s2.x, s2.y)).rg * g2.x;

	return row0 * g0.y + row1 * g1.y + row2 * g2.y;
}

void main()
{
	vec2 raw = SampleSmoothGaussian(vTexelPos);

	float shroudDensity = smoothstep(SmoothParams.x, SmoothParams.y, raw.r);
	float fogDensity = smoothstep(SmoothParams.z, SmoothParams.w, raw.g);

	float shroudA = shroudDensity * ShroudColor.a;
	float fogA = fogDensity * FogColor.a;

	float outA = shroudA + fogA * (1.0 - shroudA);
	if (outA <= 0.001)
		discard;

	vec3 outRgb = ShroudColor.rgb * shroudA + FogColor.rgb * fogA * (1.0 - shroudA);
	fragColor = vec4(outRgb, outA);
}
