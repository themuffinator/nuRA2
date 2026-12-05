#version {VERSION}
#ifdef GL_ES
precision highp float;
#endif

uniform sampler2D SourceTexture;
uniform sampler2D WeightsTexture;
uniform vec2 TextureSize;
uniform vec2 InvTextureSize;
uniform vec4 ClampUV;
uniform vec2 ActiveSize;
uniform bool OutputEdgeMask;

in vec2 vTexCoord;
out vec4 fragColor;

void main()
{
	ivec2 maxCoord = ivec2(ActiveSize);
	vec2 clampedUv = clamp(vTexCoord, ClampUV.xy, ClampUV.zw);
	ivec2 pos = clamp(ivec2(floor(clampedUv * TextureSize)), ivec2(0), maxCoord - ivec2(1));

	vec4 wCur = texelFetch(WeightsTexture, pos, 0);
	float wTop = wCur.r;
	float wLeft = wCur.b;
	float wBottom = (pos.y + 1 < maxCoord.y) ? texelFetch(WeightsTexture, pos + ivec2(0, 1), 0).g : 0.0;
	float wRight = (pos.x + 1 < maxCoord.x) ? texelFetch(WeightsTexture, pos + ivec2(1, 0), 0).a : 0.0;

	float totalWeight = wTop + wBottom + wLeft + wRight;
	if (totalWeight < 1e-5)
	{
		vec3 c = texture(SourceTexture, clampedUv).rgb;
		fragColor = vec4(c, OutputEdgeMask ? 0.0 : 1.0);
		return;
	}

	bool blendHoriz = max(wLeft, wRight) > max(wTop, wBottom);
	vec3 result;
	if (blendHoriz)
	{
		vec2 uvR = clamp(clampedUv + vec2(wRight * InvTextureSize.x, 0.0), ClampUV.xy, ClampUV.zw);
		vec2 uvL = clamp(clampedUv - vec2(wLeft * InvTextureSize.x, 0.0), ClampUV.xy, ClampUV.zw);
		result = (texture(SourceTexture, uvR).rgb * wRight + texture(SourceTexture, uvL).rgb * wLeft) / (wRight + wLeft);
	}
	else
	{
		vec2 uvB = clamp(clampedUv + vec2(0.0, wBottom * InvTextureSize.y), ClampUV.xy, ClampUV.zw);
		vec2 uvT = clamp(clampedUv - vec2(0.0, wTop * InvTextureSize.y), ClampUV.xy, ClampUV.zw);
		result = (texture(SourceTexture, uvB).rgb * wBottom + texture(SourceTexture, uvT).rgb * wTop) / (wBottom + wTop);
	}

	float edgeMask = clamp(max(max(wTop, wBottom), max(wLeft, wRight)) * 2.5, 0.0, 1.0);
	fragColor = vec4(result, OutputEdgeMask ? edgeMask : 1.0);
}
