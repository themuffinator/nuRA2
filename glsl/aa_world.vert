#version {VERSION}

uniform vec2 DestOrigin;
uniform vec2 DestScale;
uniform vec2 SourceOrigin;
uniform vec2 SourceScale;

in vec2 aVertexPosition;
out vec2 vTexCoord;

void main()
{
	vec2 destPos = DestOrigin + aVertexPosition * DestScale;
	gl_Position = vec4(destPos * 2.0 - 1.0, 0.0, 1.0);
	vTexCoord = SourceOrigin + aVertexPosition * SourceScale;
}
