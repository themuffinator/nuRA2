#version {VERSION}
#ifdef GL_ES
precision highp float;
#endif

uniform sampler2D EdgesTexture;
uniform vec2 TextureSize;
uniform vec2 ActiveSize;

in vec2 vTexCoord;
out vec4 fragColor;

const int MaxSearchSteps = 16;
const int MaxDiagSteps = 8;
const float CornerKeepFactor = 0.25;

vec2 FetchEdge(ivec2 p, ivec2 maxCoord)
{
	if (p.x < 0 || p.y < 0 || p.x >= maxCoord.x || p.y >= maxCoord.y)
		return vec2(0.0);
	return texelFetch(EdgesTexture, p, 0).rg;
}

vec2 ComputeSegmentArea(float y0, float y1)
{
	if (y0 >= 0.0 && y1 >= 0.0)
		return vec2(0.5 * (y0 + y1), 0.0);
	if (y0 <= 0.0 && y1 <= 0.0)
		return vec2(0.0, -0.5 * (y0 + y1));

	float t = y0 / (y0 - y1);
	if (y0 > 0.0)
		return vec2(0.5 * t * y0, -0.5 * (1.0 - t) * y1);

	return vec2(0.5 * (1.0 - t) * y1, -0.5 * t * y0);
}

vec2 ComputeOrthoArea(int d1, int d2, float upL, float dnL, float upR, float dnR)
{
	// Ignore T-junctions on an end (treat them as clamped to zero like open ends)
	float leftSign = (dnL > 0.5 && upL < 0.5) ? 1.0 : ((upL > 0.5 && dnL < 0.5) ? -1.0 : 0.0);
	float rightSign = (dnR > 0.5 && upR < 0.5) ? 1.0 : ((upR > 0.5 && dnR < 0.5) ? -1.0 : 0.0);

	if (leftSign == 0.0 && rightSign == 0.0)
		return vec2(0.0);

	float total = float(d1 + d2 + 1);
	float x0 = float(d1);
	float x1 = x0 + 1.0;

	// Symmetric U-pattern: split cleanly at midpoint so peaks/valleys don't invert
	if (leftSign == rightSign)
	{
		float halfLen = 0.5 * total;
		float peak = 0.5 * leftSign;
		float u0 = abs(x0 - halfLen) / halfLen;
		float u1 = abs(x1 - halfLen) / halfLen;

		if (x0 < halfLen && x1 > halfLen)
		{
			// Pixel straddles the exact midpoint of an odd-length U-span
			float a = 0.25 * (u0 * (halfLen - x0) + u1 * (x1 - halfLen));
			return leftSign > 0.0 ? vec2(a, 0.0) : vec2(0.0, a);
		}

		return ComputeSegmentArea(peak * u0, peak * u1);
	}

	// L-pattern or Z-pattern (including 2:1 isometric steps)
	float yL = 0.5 * leftSign;
	float yR = 0.5 * rightSign;
	float y0 = mix(yL, yR, x0 / total);
	float y1 = mix(yL, yR, x1 / total);
	return ComputeSegmentArea(y0, y1);
}

vec2 ComputeDiagArea(int d1, int d2, bool end1Shift, bool end2Shift)
{
	if (end1Shift == end2Shift)
		return vec2(0.25, 0.25);

	float total = float(d1 + d2 + 1);
	float t = (float(d1) + 0.5) / total;
	if (end1Shift)
		return vec2(0.5 * (1.0 - t), 0.5 * t);

	return vec2(0.5 * t, 0.5 * (1.0 - t));
}

vec2 CalculateDiagWeights(ivec2 pos, vec2 edge, ivec2 maxCoord)
{
	// Case 1: "/" diagonal (top + left edges at pos)
	if (edge.r > 0.5 && edge.g > 0.5)
	{
		int d1 = 0;
		for (int i = 1; i <= MaxDiagSteps; i++)
		{
			vec2 e = FetchEdge(pos + ivec2(-i, i), maxCoord);
			if (e.r > 0.5 && e.g > 0.5)
				d1 = i;
			else
				break;
		}

		int d2 = 0;
		for (int i = 1; i <= MaxDiagSteps; i++)
		{
			vec2 e = FetchEdge(pos + ivec2(i, -i), maxCoord);
			if (e.r > 0.5 && e.g > 0.5)
				d2 = i;
			else
				break;
		}

		if (d1 + d2 >= 1)
		{
			bool end1H = FetchEdge(pos + ivec2(-(d1 + 1), d1 + 1), maxCoord).g > 0.5;
			bool end1V = FetchEdge(pos + ivec2(-d1, d1 + 1), maxCoord).r > 0.5;
			bool end2H = FetchEdge(pos + ivec2(d2 + 1, -d2), maxCoord).g > 0.5;
			bool end2V = FetchEdge(pos + ivec2(d2 + 1, -(d2 + 1)), maxCoord).r > 0.5;
			return ComputeDiagArea(d1, d2, end1H && !end1V, end2H && !end2V);
		}
	}

	// Case 2: "\" diagonal (top edge at pos + right edge at pos + (1, 0))
	if (edge.g > 0.5 && FetchEdge(pos + ivec2(1, 0), maxCoord).r > 0.5)
	{
		int d1 = 0;
		for (int i = 1; i <= MaxDiagSteps; i++)
		{
			ivec2 q = pos + ivec2(-i, -i);
			if (FetchEdge(q, maxCoord).g > 0.5 && FetchEdge(q + ivec2(1, 0), maxCoord).r > 0.5)
				d1 = i;
			else
				break;
		}

		int d2 = 0;
		for (int i = 1; i <= MaxDiagSteps; i++)
		{
			ivec2 q = pos + ivec2(i, i);
			if (FetchEdge(q, maxCoord).g > 0.5 && FetchEdge(q + ivec2(1, 0), maxCoord).r > 0.5)
				d2 = i;
			else
				break;
		}

		if (d1 + d2 >= 1)
		{
			bool end1H = FetchEdge(pos + ivec2(-(d1 + 1), -d1), maxCoord).g > 0.5;
			bool end1V = FetchEdge(pos + ivec2(-d1 + 1, -(d1 + 1)), maxCoord).r > 0.5;
			bool end2H = FetchEdge(pos + ivec2(d2 + 1, d2 + 1), maxCoord).g > 0.5;
			bool end2V = FetchEdge(pos + ivec2(d2 + 1, d2 + 1), maxCoord).r > 0.5;
			return ComputeDiagArea(d1, d2, end1H && !end1V, end2H && !end2V);
		}
	}

	return vec2(0.0);
}

void main()
{
	ivec2 maxCoord = ivec2(ActiveSize);
	ivec2 pos = ivec2(floor(vTexCoord * TextureSize));
	vec2 e = FetchEdge(pos, maxCoord);
	if (dot(e, vec2(1.0)) < 0.5)
		discard;

	vec4 weights = vec4(0.0);
	bool usedDiag = false;

	// Horizontal edge (top border of pos)
	if (e.g > 0.5)
	{
		weights.rg = CalculateDiagWeights(pos, e, maxCoord);
		if (dot(weights.rg, vec2(1.0)) > 0.0)
		{
			usedDiag = true;
		}
		else
		{
			int d1 = 0;
			for (int i = 0; i < MaxSearchSteps; i++)
			{
				ivec2 cur = pos + ivec2(-i, 0);
				if (FetchEdge(cur, maxCoord).r > 0.5 || FetchEdge(cur + ivec2(0, -1), maxCoord).r > 0.5)
					break;
				if (FetchEdge(cur + ivec2(-1, 0), maxCoord).g < 0.5)
					break;
				d1 = i + 1;
			}

			int d2 = 0;
			for (int i = 0; i < MaxSearchSteps; i++)
			{
				ivec2 next = pos + ivec2(i + 1, 0);
				if (FetchEdge(next, maxCoord).r > 0.5 || FetchEdge(next + ivec2(0, -1), maxCoord).r > 0.5)
					break;
				if (FetchEdge(next, maxCoord).g < 0.5)
					break;
				d2 = i + 1;
			}

			ivec2 leftPos = pos + ivec2(-d1, 0);
			ivec2 rightPos = pos + ivec2(d2 + 1, 0);
			float dnL = FetchEdge(leftPos, maxCoord).r;
			float upL = FetchEdge(leftPos + ivec2(0, -1), maxCoord).r;
			float dnR = FetchEdge(rightPos, maxCoord).r;
			float upR = FetchEdge(rightPos + ivec2(0, -1), maxCoord).r;

			vec2 area = ComputeOrthoArea(d1, d2, upL, dnL, upR, dnR);

			// Preserve sharp 90-degree corners (where the crossing edge extends >= 2 pixels)
			if (d1 <= d2)
			{
				if (dnL > 0.5 && FetchEdge(leftPos + ivec2(0, 1), maxCoord).r > 0.5)
					area.x *= CornerKeepFactor;
				if (upL > 0.5 && FetchEdge(leftPos + ivec2(0, -2), maxCoord).r > 0.5)
					area.y *= CornerKeepFactor;
			}
			if (d2 <= d1)
			{
				if (dnR > 0.5 && FetchEdge(rightPos + ivec2(0, 1), maxCoord).r > 0.5)
					area.x *= CornerKeepFactor;
				if (upR > 0.5 && FetchEdge(rightPos + ivec2(0, -2), maxCoord).r > 0.5)
					area.y *= CornerKeepFactor;
			}

			weights.rg = area;
		}
	}

	// Vertical edge (left border of pos)
	if (e.r > 0.5 && !usedDiag)
	{
		int d1 = 0;
		for (int i = 0; i < MaxSearchSteps; i++)
		{
			ivec2 cur = pos + ivec2(0, -i);
			if (FetchEdge(cur, maxCoord).g > 0.5 || FetchEdge(cur + ivec2(-1, 0), maxCoord).g > 0.5)
				break;
			if (FetchEdge(cur + ivec2(0, -1), maxCoord).r < 0.5)
				break;
			d1 = i + 1;
		}

		int d2 = 0;
		for (int i = 0; i < MaxSearchSteps; i++)
		{
			ivec2 next = pos + ivec2(0, i + 1);
			if (FetchEdge(next, maxCoord).g > 0.5 || FetchEdge(next + ivec2(-1, 0), maxCoord).g > 0.5)
				break;
			if (FetchEdge(next, maxCoord).r < 0.5)
				break;
			d2 = i + 1;
		}

		ivec2 topPos = pos + ivec2(0, -d1);
		ivec2 botPos = pos + ivec2(0, d2 + 1);
		float rightT = FetchEdge(topPos, maxCoord).g;
		float leftT = FetchEdge(topPos + ivec2(-1, 0), maxCoord).g;
		float rightB = FetchEdge(botPos, maxCoord).g;
		float leftB = FetchEdge(botPos + ivec2(-1, 0), maxCoord).g;

		vec2 area = ComputeOrthoArea(d1, d2, leftT, rightT, leftB, rightB);

		// Preserve sharp 90-degree corners
		if (d1 <= d2)
		{
			if (rightT > 0.5 && FetchEdge(topPos + ivec2(1, 0), maxCoord).g > 0.5)
				area.x *= CornerKeepFactor;
			if (leftT > 0.5 && FetchEdge(topPos + ivec2(-2, 0), maxCoord).g > 0.5)
				area.y *= CornerKeepFactor;
		}
		if (d2 <= d1)
		{
			if (rightB > 0.5 && FetchEdge(botPos + ivec2(1, 0), maxCoord).g > 0.5)
				area.x *= CornerKeepFactor;
			if (leftB > 0.5 && FetchEdge(botPos + ivec2(-2, 0), maxCoord).g > 0.5)
				area.y *= CornerKeepFactor;
		}

		weights.ba = area;
	}

	if (dot(weights, vec4(1.0)) <= 1e-5)
		discard;

	fragColor = weights;
}
