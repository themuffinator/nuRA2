#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	public class RgbaColorRenderer
	{
		static readonly Vector3 Offset = new(0.5f, 0.5f, 0f);

		readonly SpriteRenderer parent;
		readonly Vertex[] vertices = new Vertex[4];

		public RgbaColorRenderer(SpriteRenderer parent)
		{
			this.parent = parent;
		}

		public void DrawLine(in Vector3 start, in Vector3 end, float width, Color startColor, Color endColor, BlendMode blendMode = BlendMode.Alpha)
		{
			var direction = end - start;
			var length = direction.AsVector2().Length();
			if (length <= 1e-6f)
				return;

			var delta = direction / length;
			var corner = width / 2 * new Vector3(-delta.Y, delta.X, 0);

			var sc = Util.PremultiplyAlpha(startColor).ToVector4();
			var ec = Util.PremultiplyAlpha(endColor).ToVector4();

			vertices[0] = new Vertex(start - corner + Offset, sc.X, sc.Y, sc.Z, sc.W, 0);
			vertices[1] = new Vertex(start + corner + Offset, sc.X, sc.Y, sc.Z, sc.W, 0);
			vertices[2] = new Vertex(end + corner + Offset, ec.X, ec.Y, ec.Z, ec.W, 0);
			vertices[3] = new Vertex(end - corner + Offset, ec.X, ec.Y, ec.Z, ec.W, 0);

			parent.DrawRGBAQuad(vertices, blendMode);
		}

		public void DrawLine(in Vector2 start, in Vector2 end, float width, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			DrawLine(start.AsVector3(), end.AsVector3(), width, color, blendMode);
		}

		public void DrawLine(in Vector3 start, in Vector3 end, float width, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			var direction = end - start;
			var length = direction.AsVector2().Length();
			if (length <= 1e-6f)
				return;

			var delta = direction / length;
			var corner = width / 2 * new Vector3(-delta.Y, delta.X, 0);

			var c = Util.PremultiplyAlpha(color).ToVector4();

			vertices[0] = new Vertex(start - corner + Offset, c.X, c.Y, c.Z, c.W, 0);
			vertices[1] = new Vertex(start + corner + Offset, c.X, c.Y, c.Z, c.W, 0);
			vertices[2] = new Vertex(end + corner + Offset, c.X, c.Y, c.Z, c.W, 0);
			vertices[3] = new Vertex(end - corner + Offset, c.X, c.Y, c.Z, c.W, 0);
			parent.DrawRGBAQuad(vertices, blendMode);
		}

		/// <summary>
		/// Calculate the 2D intersection of two lines.
		/// Falls back to midpoint if the lines are parallel/collinear.
		/// Z position is the average of a and b (ignores actual intersection point if it exists).
		/// </summary>
		static Vector3 IntersectionOf(in Vector3 a, in Vector3 da, in Vector3 b, in Vector3 db)
		{
			var d = da.X * db.Y - da.Y * db.X;
			var midpoint = 0.5f * (a + b);
			if (Math.Abs(d) <= 1e-6f)
				return midpoint;

			var crossA = a.X * (a.Y + da.Y) - a.Y * (a.X + da.X);
			var crossB = b.X * (b.Y + db.Y) - b.Y * (b.X + db.X);
			var x = (da.X * crossB - db.X * crossA) / d;
			var y = (da.Y * crossB - db.Y * crossA) / d;
			var result = new Vector3(x, y, midpoint.Z);

			// Clamp extreme miter spikes on acute hairpin corners.
			var sepSq = (a - b).AsVector2().LengthSquared();
			var miterSq = (result - midpoint).AsVector2().LengthSquared();
			var maxMiterSq = Math.Max(16f, sepSq * 16f);
			if (miterSq > maxMiterSq)
				return midpoint;

			return result;
		}

		void DrawDisconnectedLine(IEnumerable<Vector3> points, float width, Color color, BlendMode blendMode)
		{
			using (var e = points.GetEnumerator())
			{
				if (!e.MoveNext())
					return;

				var lastPoint = e.Current;
				while (e.MoveNext())
				{
					var point = e.Current;
					DrawLine(lastPoint, point, width, color, blendMode);
					lastPoint = point;
				}
			}
		}

		void DrawConnectedLine(ReadOnlySpan<Vector2> points, float width, Color color, bool closed, BlendMode blendMode)
		{
			if (points.Length < 2)
				return;

			var points3D = points.Length <= 1024 ? stackalloc Vector3[points.Length] : new Vector3[points.Length];
			for (var i = 0; i < points.Length; i++)
				points3D[i] = points[i].AsVector3();

			DrawConnectedLine(points3D, width, color, closed, blendMode);
		}

		void DrawConnectedLine(ReadOnlySpan<Vector3> points, float width, Color color, bool closed, BlendMode blendMode)
		{
			// Not a line
			if (points.Length < 2)
				return;

			// Single segment
			if (points.Length == 2)
			{
				DrawLine(points[0], points[1], width, color, blendMode);
				return;
			}

			var c = Util.PremultiplyAlpha(color).ToVector4();

			var start = points[0];
			var end = points[1];
			var delta = end - start;
			var deltaLen = delta.AsVector2().Length();
			var dir = deltaLen > 1e-6f ? delta / deltaLen : new Vector3(1, 0, 0);
			var corner = width / 2 * new Vector3(-dir.Y, dir.X, 0);

			// Corners for start of line segment
			var ca = start - corner;
			var cb = start + corner;

			// Segment is part of closed loop
			if (closed)
			{
				var prev = points[^1];
				var prevDelta = start - prev;
				var prevLen = prevDelta.AsVector2().Length();
				var prevDir = prevLen > 1e-6f ? prevDelta / prevLen : dir;
				var prevCorner = width / 2 * new Vector3(-prevDir.Y, prevDir.X, 0);
				ca = IntersectionOf(start - prevCorner, prevDir, start - corner, dir);
				cb = IntersectionOf(start + prevCorner, prevDir, start + corner, dir);
			}

			var limit = closed ? points.Length : points.Length - 1;
			for (var i = 0; i < limit; i++)
			{
				var next = points[(i + 2) % points.Length];
				var nextDelta = next - end;
				var nextLen = nextDelta.AsVector2().Length();
				var nextDir = nextLen > 1e-6f ? nextDelta / nextLen : dir;
				var nextCorner = width / 2 * new Vector3(-nextDir.Y, nextDir.X, 0);

				// Vertices for the corners joining start-end to end-next
				var cc = closed || i < limit - 1 ? IntersectionOf(end + corner, dir, end + nextCorner, nextDir) : end + corner;
				var cd = closed || i < limit - 1 ? IntersectionOf(end - corner, dir, end - nextCorner, nextDir) : end - corner;

				// Fill segment
				vertices[0] = new Vertex(ca + Offset, c.X, c.Y, c.Z, c.W, 0);
				vertices[1] = new Vertex(cb + Offset, c.X, c.Y, c.Z, c.W, 0);
				vertices[2] = new Vertex(cc + Offset, c.X, c.Y, c.Z, c.W, 0);
				vertices[3] = new Vertex(cd + Offset, c.X, c.Y, c.Z, c.W, 0);
				parent.DrawRGBAQuad(vertices, blendMode);

				// Advance line segment
				end = next;
				dir = nextDir;
				corner = nextCorner;

				ca = cd;
				cb = cc;
			}
		}

		public void DrawLine(ReadOnlySpan<Vector3> points, float width, Color color, bool connectSegments = false, BlendMode blendMode = BlendMode.Alpha)
		{
			if (!connectSegments)
			{
				for (var i = 1; i < points.Length; i++)
					DrawLine(points[i - 1], points[i], width, color, blendMode);
			}
			else
				DrawConnectedLine(points, width, color, false, blendMode);
		}

		public void DrawLine(IEnumerable<Vector3> points, float width, Color color, bool connectSegments = false, BlendMode blendMode = BlendMode.Alpha)
		{
			if (!connectSegments)
				DrawDisconnectedLine(points, width, color, blendMode);
			else if (points is Vector3[] array)
				DrawConnectedLine(array, width, color, false, blendMode);
			else if (points is List<Vector3> list)
				DrawConnectedLine(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list), width, color, false, blendMode);
			else
				DrawConnectedLine(points.ToArray(), width, color, false, blendMode);
		}

		public void DrawPolygon(ReadOnlySpan<Vector3> vertices, float width, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			DrawConnectedLine(vertices, width, color, true, blendMode);
		}

		public void DrawPolygon(ReadOnlySpan<Vector2> vertices, float width, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			DrawConnectedLine(vertices, width, color, true, blendMode);
		}

		public void DrawRect(in Vector3 tl, in Vector3 br, float width, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			var tr = new Vector3(br.X, tl.Y, tl.Z);
			var bl = new Vector3(tl.X, br.Y, br.Z);
			DrawPolygon([tl, tr, br, bl], width, color, blendMode);
		}

		public void FillRect(in Vector3 tl, in Vector3 br, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			var tr = new Vector3(br.X, tl.Y, tl.Z);
			var bl = new Vector3(tl.X, br.Y, br.Z);
			FillRect(tl, tr, br, bl, color, blendMode);
		}

		public void FillRect(in Vector3 a, in Vector3 b, in Vector3 c, in Vector3 d, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			var cv = Util.PremultiplyAlpha(color).ToVector4();

			vertices[0] = new Vertex(a + Offset, cv.X, cv.Y, cv.Z, cv.W, 0);
			vertices[1] = new Vertex(b + Offset, cv.X, cv.Y, cv.Z, cv.W, 0);
			vertices[2] = new Vertex(c + Offset, cv.X, cv.Y, cv.Z, cv.W, 0);
			vertices[3] = new Vertex(d + Offset, cv.X, cv.Y, cv.Z, cv.W, 0);
			parent.DrawRGBAQuad(vertices, blendMode);
		}

		public void FillRect(in Vector3 a, in Vector3 b, in Vector3 c, in Vector3 d,
			Color topLeftColor, Color topRightColor, Color bottomRightColor, Color bottomLeftColor, BlendMode blendMode = BlendMode.Alpha)
		{
			vertices[0] = VertexWithColor(a + Offset, topLeftColor);
			vertices[1] = VertexWithColor(b + Offset, topRightColor);
			vertices[2] = VertexWithColor(c + Offset, bottomRightColor);
			vertices[3] = VertexWithColor(d + Offset, bottomLeftColor);

			parent.DrawRGBAQuad(vertices, blendMode);
		}

		static Vertex VertexWithColor(in Vector3 xyz, Color color)
		{
			var c = Util.PremultiplyAlpha(color).ToVector4();
			return new Vertex(xyz, c.X, c.Y, c.Z, c.W, 0);
		}

		public void FillEllipse(in Vector3 tl, in Vector3 br, Color color, BlendMode blendMode = BlendMode.Alpha)
		{
			// TODO: Create an ellipse polygon instead
			var a = (br.X - tl.X) / 2;
			var b = (br.Y - tl.Y) / 2;
			var xc = (br.X + tl.X) / 2;
			var yc = (br.Y + tl.Y) / 2;

			var height = br.Y - tl.Y;
			if (height <= 0 || a <= 0 || b <= 0)
				return;

			for (var y = tl.Y; y <= br.Y; y++)
			{
				var z = Util.Lerp(tl.Z, br.Z, (y - tl.Y) / height);
				var t = (y - yc) / b;
				var rad = 1f - t * t;
				if (rad <= 0f)
					continue;

				var dx = a * (float)Math.Sqrt(rad);
				DrawLine(new Vector3(xc - dx, y, z), new Vector3(xc + dx, y, z), 1, color, blendMode);
			}
		}

		public void FillCircle(in Vector3 center, float radius, Color color, int segments = 48, BlendMode blendMode = BlendMode.Alpha)
		{
			if (radius <= 0f)
				return;

			var stepCount = Math.Max(6, (segments + 1) & ~1);
			var angleStep = 2f * MathF.PI / stepCount;
			var cv = Util.PremultiplyAlpha(color).ToVector4();
			var centerOffset = center + Offset;

			for (var i = 0; i < stepCount; i += 2)
			{
				var (sin0, cos0) = MathF.SinCos(i * angleStep);
				var (sin1, cos1) = MathF.SinCos((i + 1) * angleStep);
				var (sin2, cos2) = MathF.SinCos((i + 2) * angleStep);

				vertices[0] = new Vertex(centerOffset, cv.X, cv.Y, cv.Z, cv.W, 0);
				vertices[1] = new Vertex(new Vector3(centerOffset.X + radius * cos0, centerOffset.Y + radius * sin0, centerOffset.Z), cv.X, cv.Y, cv.Z, cv.W, 0);
				vertices[2] = new Vertex(new Vector3(centerOffset.X + radius * cos1, centerOffset.Y + radius * sin1, centerOffset.Z), cv.X, cv.Y, cv.Z, cv.W, 0);
				vertices[3] = new Vertex(new Vector3(centerOffset.X + radius * cos2, centerOffset.Y + radius * sin2, centerOffset.Z), cv.X, cv.Y, cv.Z, cv.W, 0);
				parent.DrawRGBAQuad(vertices, blendMode);
			}
		}

		public void FillRing(in Vector3 center, float innerRadius, float outerRadius, float startAngle, float sweepAngle, Color color,
			int segments = 48, BlendMode blendMode = BlendMode.Alpha)
		{
			FillRing(center, innerRadius, outerRadius, startAngle, sweepAngle, color, color, segments, blendMode);
		}

		public void FillRing(in Vector3 center, float innerRadius, float outerRadius, float startAngle, float sweepAngle,
			Color innerColor, Color outerColor, int segments = 48, BlendMode blendMode = BlendMode.Alpha)
		{
			var clampedInner = Math.Max(0f, innerRadius);
			var clampedSweep = Math.Clamp(sweepAngle, -2f * MathF.PI, 2f * MathF.PI);
			if (outerRadius <= clampedInner || outerRadius <= 0f || MathF.Abs(clampedSweep) <= 1e-4f)
				return;

			var stepCount = Math.Max(1, (int)MathF.Ceiling(Math.Max(6, segments) * MathF.Abs(clampedSweep) / (2f * MathF.PI)));
			var angleStep = clampedSweep / stepCount;
			var ic = Util.PremultiplyAlpha(innerColor).ToVector4();
			var oc = Util.PremultiplyAlpha(outerColor).ToVector4();
			var centerOffset = center + Offset;

			var (prevSin, prevCos) = MathF.SinCos(startAngle);
			for (var i = 1; i <= stepCount; i++)
			{
				var (sin, cos) = MathF.SinCos(startAngle + i * angleStep);

				vertices[0] = new Vertex(new Vector3(centerOffset.X + clampedInner * prevCos, centerOffset.Y + clampedInner * prevSin, centerOffset.Z), ic.X, ic.Y, ic.Z, ic.W, 0);
				vertices[1] = new Vertex(new Vector3(centerOffset.X + outerRadius * prevCos, centerOffset.Y + outerRadius * prevSin, centerOffset.Z), oc.X, oc.Y, oc.Z, oc.W, 0);
				vertices[2] = new Vertex(new Vector3(centerOffset.X + outerRadius * cos, centerOffset.Y + outerRadius * sin, centerOffset.Z), oc.X, oc.Y, oc.Z, oc.W, 0);
				vertices[3] = new Vertex(new Vector3(centerOffset.X + clampedInner * cos, centerOffset.Y + clampedInner * sin, centerOffset.Z), ic.X, ic.Y, ic.Z, ic.W, 0);
				parent.DrawRGBAQuad(vertices, blendMode);

				prevSin = sin;
				prevCos = cos;
			}
		}
	}
}
