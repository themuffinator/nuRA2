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
using System.IO;

namespace OpenRA.Primitives
{
	public class MergedStream : Stream
	{
		public Stream Stream1 { get; set; }
		public Stream Stream2 { get; set; }

		long VirtualLength { get; }
		long position;

		public MergedStream(Stream stream1, Stream stream2)
		{
			Stream1 = stream1;
			Stream2 = stream2;

			VirtualLength = Stream1.Length + Stream2.Length;
		}

		public override void Flush()
		{
			Stream1.Flush();
			Stream2.Flush();
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			var target = origin switch
			{
				SeekOrigin.Begin => offset,
				SeekOrigin.Current => position + offset,
				SeekOrigin.End => Length + offset,
				_ => throw new ArgumentOutOfRangeException(nameof(origin))
			};

			if (target < 0)
				throw new IOException("An attempt was made to move the position before the beginning of the stream.");

			if (target >= Stream1.Length)
				position = Stream1.Length + Stream2.Seek(target - Stream1.Length, SeekOrigin.Begin);
			else
				position = Stream1.Seek(target, SeekOrigin.Begin);

			return position;
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}

		public override int ReadByte()
		{
			if (position >= Length)
				return -1;

			int value;
			if (position >= Stream1.Length)
			{
				var target2 = position - Stream1.Length;
				if (Stream2.Position != target2)
					Stream2.Seek(target2, SeekOrigin.Begin);

				value = Stream2.ReadByte();
			}
			else
			{
				if (Stream1.Position != position)
					Stream1.Seek(position, SeekOrigin.Begin);

				value = Stream1.ReadByte();
			}

			if (value != -1)
				position++;

			return value;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			return Read(buffer.AsSpan(offset, count));
		}

		public override int Read(Span<byte> buffer)
		{
			if (buffer.IsEmpty || position >= Length)
				return 0;

			var totalRead = 0;

			if (position < Stream1.Length)
			{
				if (Stream1.Position != position)
					Stream1.Seek(position, SeekOrigin.Begin);

				var remaining1 = (int)Math.Min(buffer.Length, Stream1.Length - position);
				var read1 = Stream1.Read(buffer[..remaining1]);
				position += read1;
				totalRead += read1;

				if (read1 < remaining1 || totalRead == buffer.Length)
					return totalRead;
			}

			if (position >= Stream1.Length && totalRead < buffer.Length)
			{
				var target2 = position - Stream1.Length;
				if (Stream2.Position != target2)
					Stream2.Seek(target2, SeekOrigin.Begin);

				var read2 = Stream2.Read(buffer[totalRead..]);
				position += read2;
				totalRead += read2;
			}

			return totalRead;
		}

		public override void WriteByte(byte value)
		{
			throw new NotSupportedException();
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}

		public override void Write(ReadOnlySpan<byte> buffer)
		{
			throw new NotSupportedException();
		}

		public override bool CanRead => Stream1.CanRead && Stream2.CanRead;

		public override bool CanSeek => Stream1.CanSeek && Stream2.CanSeek;

		public override bool CanWrite => false;

		public override long Length => VirtualLength;

		public override long Position
		{
			get => position;
			set => Seek(value, SeekOrigin.Begin);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				Stream1?.Dispose();
				Stream2?.Dispose();
			}

			base.Dispose(disposing);
		}
	}
}
