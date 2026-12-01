#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class MergedStreamTest
	{
		[TestCase(TestName = "MergedStream seeks accurately with Begin, Current, and End across boundary")]
		public void SeekAcrossBoundary()
		{
			var part1 = new byte[] { 10, 11, 12, 13 };
			var part2 = new byte[] { 20, 21, 22, 23, 24 };
			using var merged = new MergedStream(new MemoryStream(part1), new MemoryStream(part2));

			Assert.That(merged.Seek(2, SeekOrigin.Begin), Is.EqualTo(2));
			Assert.That(merged.ReadByte(), Is.EqualTo(12));

			Assert.That(merged.Seek(3, SeekOrigin.Current), Is.EqualTo(6));
			Assert.That(merged.ReadByte(), Is.EqualTo(22));

			Assert.That(merged.Seek(-2, SeekOrigin.End), Is.EqualTo(7));
			Assert.That(merged.ReadByte(), Is.EqualTo(23));

			Assert.That(merged.Seek(-5, SeekOrigin.Current), Is.EqualTo(3));
			Assert.That(merged.ReadByte(), Is.EqualTo(13));
			Assert.That(merged.ReadByte(), Is.EqualTo(20));

			Assert.Throws<IOException>(() => merged.Seek(-1, SeekOrigin.Begin));
		}

		[TestCase(TestName = "MergedStream reads contiguously across Stream1 and Stream2 from non-zero offsets")]
		public void ReadAcrossBoundaryFromNonZeroOffset()
		{
			var part1 = Enumerable.Range(0, 10).Select(i => (byte)i).ToArray();
			var part2 = Enumerable.Range(10, 10).Select(i => (byte)i).ToArray();
			using var merged = new MergedStream(new MemoryStream(part1), new MemoryStream(part2));

			merged.Seek(6, SeekOrigin.Begin);
			var buf = new byte[8];
			var read = merged.Read(buf, 0, buf.Length);
			Assert.That(read, Is.EqualTo(8));
			Assert.That(buf, Is.EqualTo(new byte[] { 6, 7, 8, 9, 10, 11, 12, 13 }));
			Assert.That(merged.Position, Is.EqualTo(14));
		}

		[TestCase(TestName = "MergedStream over non-zero SegmentStream seeks and reads accurately")]
		public void MergedStreamOverNonZeroOffsetSegmentStream()
		{
			var outer = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray();
			var header = new byte[] { 1, 2, 3, 4 };
			using var segment = new SegmentStream(new MemoryStream(outer), 100, 20);
			using var merged = new MergedStream(new MemoryStream(header), segment);

			Assert.That(segment.Seek(0, SeekOrigin.Begin), Is.EqualTo(0));
			Assert.That(segment.Seek(5, SeekOrigin.Current), Is.EqualTo(5));
			Assert.That(segment.Seek(-3, SeekOrigin.End), Is.EqualTo(17));

			Assert.That(merged.Seek(4, SeekOrigin.Begin), Is.EqualTo(4));
			var payload = merged.ReadBytes(20);
			Assert.That(payload, Is.EqualTo(Enumerable.Range(100, 20).Select(i => (byte)i).ToArray()));
		}
	}
}
