#version {VERSION}
#ifdef GL_ES
precision highp float;
#endif

uniform sampler2D SourceTexture;
uniform vec2 InvTextureSize;
uniform vec4 ClampUV;
uniform bool OutputEdgeMask;

in vec2 vTexCoord;
out vec4 fragColor;

const float EdgeThresholdMin = 0.0312;
const float EdgeThresholdMax = 0.10;
const float SubpixQuality = 0.35;
const int SearchIterations = 8;

float Luma(vec3 rgb)
{
	return dot(rgb, vec3(0.299, 0.587, 0.114));
}

vec3 SampleClamped(vec2 uv)
{
	return texture(SourceTexture, clamp(uv, ClampUV.xy, ClampUV.zw)).rgb;
}

float SearchStep(int i)
{
	if (i == 0)
		return 1.0;
	if (i == 1)
		return 1.5;
	if (i < 6)
		return 2.0;
	if (i == 6)
		return 4.0;
	return 8.0;
}

void main()
{
	vec2 uv = clamp(vTexCoord, ClampUV.xy, ClampUV.zw);
	vec3 rgbM = SampleClamped(uv);
	float lumaM = Luma(rgbM);

	float lumaN = Luma(SampleClamped(uv + vec2(0.0, -InvTextureSize.y)));
	float lumaS = Luma(SampleClamped(uv + vec2(0.0, InvTextureSize.y)));
	float lumaW = Luma(SampleClamped(uv + vec2(-InvTextureSize.x, 0.0)));
	float lumaE = Luma(SampleClamped(uv + vec2(InvTextureSize.x, 0.0)));

	float lumaMin = min(lumaM, min(min(lumaN, lumaS), min(lumaW, lumaE)));
	float lumaMax = max(lumaM, max(max(lumaN, lumaS), max(lumaW, lumaE)));
	float lumaRange = lumaMax - lumaMin;

	if (lumaRange < max(EdgeThresholdMin, lumaMax * EdgeThresholdMax))
	{
		fragColor = vec4(rgbM, OutputEdgeMask ? 0.0 : 1.0);
		return;
	}

	float lumaNW = Luma(SampleClamped(uv + vec2(-InvTextureSize.x, -InvTextureSize.y)));
	float lumaNE = Luma(SampleClamped(uv + vec2(InvTextureSize.x, -InvTextureSize.y)));
	float lumaSW = Luma(SampleClamped(uv + vec2(-InvTextureSize.x, InvTextureSize.y)));
	float lumaSE = Luma(SampleClamped(uv + vec2(InvTextureSize.x, InvTextureSize.y)));

	float lumaNS = lumaN + lumaS;
	float lumaWE = lumaW + lumaE;
	float lumaNWSW = lumaNW + lumaSW;
	float lumaNENE = lumaNW + lumaNE;
	float lumaSWSE = lumaSW + lumaSE;
	float lumaNESE = lumaNE + lumaSE;

	float edgeHorz = abs(-2.0 * lumaW + lumaNWSW) + 2.0 * abs(-2.0 * lumaM + lumaNS) + abs(-2.0 * lumaE + lumaNESE);
	float edgeVert = abs(-2.0 * lumaN + lumaNENE) + 2.0 * abs(-2.0 * lumaM + lumaWE) + abs(-2.0 * lumaS + lumaSWSE);
	bool isHorizontal = edgeHorz >= edgeVert;

	float luma1 = isHorizontal ? lumaN : lumaW;
	float luma2 = isHorizontal ? lumaS : lumaE;
	float gradient1 = abs(luma1 - lumaM);
	float gradient2 = abs(luma2 - lumaM);
	bool is1Steepest = gradient1 >= gradient2;
	float gradientScaled = 0.25 * max(gradient1, gradient2);

	float stepLength = isHorizontal ? InvTextureSize.y : InvTextureSize.x;
	float lumaLocalAvg;
	if (is1Steepest)
	{
		stepLength = -stepLength;
		lumaLocalAvg = 0.5 * (luma1 + lumaM);
	}
	else
	{
		lumaLocalAvg = 0.5 * (luma2 + lumaM);
	}

	vec2 currentUv = uv;
	if (isHorizontal)
		currentUv.y += stepLength * 0.5;
	else
		currentUv.x += stepLength * 0.5;

	vec2 offset = isHorizontal ? vec2(InvTextureSize.x, 0.0) : vec2(0.0, InvTextureSize.y);
	vec2 uv1 = currentUv - offset;
	vec2 uv2 = currentUv + offset;

	float lumaEnd1 = Luma(SampleClamped(uv1)) - lumaLocalAvg;
	float lumaEnd2 = Luma(SampleClamped(uv2)) - lumaLocalAvg;
	bool reached1 = abs(lumaEnd1) >= gradientScaled;
	bool reached2 = abs(lumaEnd2) >= gradientScaled;
	bool reachedBoth = reached1 && reached2;

	if (!reached1)
		uv1 -= offset;
	if (!reached2)
		uv2 += offset;

	if (!reachedBoth)
	{
		for (int i = 0; i < SearchIterations; i++)
		{
			float stepScale = SearchStep(i);
			if (!reached1)
				lumaEnd1 = Luma(SampleClamped(uv1)) - lumaLocalAvg;
			if (!reached2)
				lumaEnd2 = Luma(SampleClamped(uv2)) - lumaLocalAvg;

			reached1 = abs(lumaEnd1) >= gradientScaled;
			reached2 = abs(lumaEnd2) >= gradientScaled;
			reachedBoth = reached1 && reached2;

			if (!reached1)
				uv1 -= offset * stepScale;
			if (!reached2)
				uv2 += offset * stepScale;

			if (reachedBoth)
				break;
		}
	}

	float distance1 = isHorizontal ? (uv.x - uv1.x) : (uv.y - uv1.y);
	float distance2 = isHorizontal ? (uv2.x - uv.x) : (uv2.y - uv.y);
	bool isDirection1 = distance1 < distance2;
	float distanceFinal = min(distance1, distance2);
	float edgeThickness = max(distance1 + distance2, 1e-6);

	bool isLumaCenterSmaller = lumaM < lumaLocalAvg;
	bool correctVariation = ((isDirection1 ? lumaEnd1 : lumaEnd2) < 0.0) != isLumaCenterSmaller;
	float pixelOffset = -distanceFinal / edgeThickness + 0.5;
	float finalOffset = correctVariation ? max(pixelOffset, 0.0) : 0.0;

	// Conservative subpixel smoothing tuned to preserve classic isometric pixel-art detail
	float lumaAvg = (1.0 / 12.0) * (2.0 * (lumaNS + lumaWE) + lumaNWSW + lumaNESE);
	float subpixOffset1 = clamp(abs(lumaAvg - lumaM) / lumaRange, 0.0, 1.0);
	float subpixOffset2 = (-2.0 * subpixOffset1 + 3.0) * subpixOffset1 * subpixOffset1;
	float subpixOffsetFinal = subpixOffset2 * subpixOffset2 * SubpixQuality;

	finalOffset = max(finalOffset, subpixOffsetFinal);

	vec2 finalUv = uv;
	if (isHorizontal)
		finalUv.y += finalOffset * stepLength;
	else
		finalUv.x += finalOffset * stepLength;

	vec3 result = SampleClamped(finalUv);
	float edgeMask = clamp(finalOffset * 2.5, 0.0, 1.0);
	fragColor = vec4(result, OutputEdgeMask ? edgeMask : 1.0);
}
