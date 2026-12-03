#version {VERSION}

uniform vec2 Scroll;
uniform vec2 WorldExtent;
uniform vec2 CellOrigin;
uniform vec2 TileSize;
uniform bool IsIsometric;

in vec2 aVertexPosition;

out vec2 vTexelPos;

void main()
{
	gl_Position = vec4(aVertexPosition, 0.0, 1.0);

	vec2 uv = (aVertexPosition + vec2(1.0)) * 0.5;
	vec2 worldPx = Scroll + uv * WorldExtent;

	vec2 cellPos;
	if (IsIsometric)
	{
		float a = worldPx.x / (TileSize.x * 0.5) - 1.0;
		float b = worldPx.y / (TileSize.y * 0.5) - 1.0;
		cellPos = vec2(0.5 * (b + a), 0.5 * (b - a));
	}
	else
	{
		cellPos = worldPx / TileSize - vec2(0.5);
	}

	vTexelPos = cellPos - CellOrigin;
}
