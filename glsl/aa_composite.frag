#version {VERSION}
#ifdef GL_ES
precision highp float;
#endif

uniform sampler2D SourceTexture;
uniform vec2 TextureSize;
uniform vec4 ClampUV;
uniform vec2 TexelStep;

in vec2 vTexCoord;
out vec4 fragColor;

vec3 SampleRgb(vec2 uv)
{
	return texture(SourceTexture, clamp(uv, ClampUV.xy, ClampUV.zw)).rgb;
}

void main()
{
	vec2 texelsPerPixel = TexelStep * TextureSize;

	// When downscaling (zoomed-out observer / map editor), apply 4-tap Rotated Grid Supersampling (RGSS)
	if (max(texelsPerPixel.x, texelsPerPixel.y) > 1.05)
	{
		vec2 dx = vec2(TexelStep.x, 0.0);
		vec2 dy = vec2(0.0, TexelStep.y);
		vec3 c = 0.25 * (
			SampleRgb(vTexCoord + 0.125 * dx + 0.375 * dy) +
			SampleRgb(vTexCoord - 0.125 * dx - 0.375 * dy) +
			SampleRgb(vTexCoord + 0.375 * dx - 0.125 * dy) +
			SampleRgb(vTexCoord - 0.375 * dx + 0.125 * dy)
		);
		fragColor = vec4(c, 1.0);
		return;
	}

	// Edge-adaptive sharp-bilinear upscale:
	// Interior pixel-art texels (edgeMask == 0) stay razor crisp while AA'd edge texels (edgeMask > 0)
	// interpolate smoothly to native display resolution even at 2x/3x integer zoom.
	vec2 clampedUv = clamp(vTexCoord, ClampUV.xy, ClampUV.zw);
	vec4 linearSample = texture(SourceTexture, clampedUv);
	vec2 vUv = vTexCoord * TextureSize;
	vec2 offset = fract(vUv);
	vec2 pixelsPerTexel = 1.0 / max(texelsPerPixel, vec2(1e-6));

	float ik = 1.43;
	vec2 interp = clamp(offset * ik * pixelsPerTexel, 0.0, 0.5)
		+ clamp((offset - 1.0) * ik * pixelsPerTexel + 0.5, 0.0, 0.5);
	vec2 sharpCoords = clamp((floor(vUv) + interp) / TextureSize, ClampUV.xy, ClampUV.zw);

	if (linearSample.a <= 0.001)
	{
		fragColor = vec4(texture(SourceTexture, sharpCoords).rgb, 1.0);
		return;
	}

	vec2 finalCoords = mix(sharpCoords, clampedUv, linearSample.a * 0.85);
	fragColor = vec4(texture(SourceTexture, finalCoords).rgb, 1.0);
}
