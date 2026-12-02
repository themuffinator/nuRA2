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
using System.ComponentModel;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace OpenRA.Primitives
{
	public sealed class SharedFileHandle : IDisposable
	{
		public readonly SafeFileHandle Handle;
		int refCount = 1;

		public SharedFileHandle(string path)
		{
			Handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
		}

		public bool TryAddRef()
		{
			while (true)
			{
				var current = Volatile.Read(ref refCount);
				if (current <= 0)
					return false;

				if (Interlocked.CompareExchange(ref refCount, current + 1, current) == current)
					return true;
			}
		}

		public void Release()
		{
			if (Interlocked.Decrement(ref refCount) == 0)
				Handle.Dispose();
		}

		public void Dispose()
		{
			Release();
		}
	}

	public sealed class SharedFileSegmentStream : Stream
	{
		const int SmallReadBufferSize = 4096;

		readonly SharedFileHandle sharedHandle;
		readonly long baseOffset;
		readonly long baseCount;
		long position;
		byte[] smallBuffer;
		long bufferFileOffset = -1;
		int bufferLength;
		bool disposed;

		public SharedFileSegmentStream(SharedFileHandle sharedHandle, long offset, long count)
		{
			ArgumentNullException.ThrowIfNull(sharedHandle);
			ArgumentOutOfRangeException.ThrowIfNegative(offset);
			ArgumentOutOfRangeException.ThrowIfNegative(count);

			ObjectDisposedException.ThrowIf(!sharedHandle.TryAddRef(), nameof(SharedFileHandle));

			this.sharedHandle = sharedHandle;
			baseOffset = offset;
			baseCount = count;
		}

		public SharedFileSegmentStream CreateSlice(long offset, long count)
		{
			ObjectDisposedException.ThrowIf(disposed, this);
			ArgumentOutOfRangeException.ThrowIfNegative(offset);
			ArgumentOutOfRangeException.ThrowIfNegative(count);
			return new SharedFileSegmentStream(sharedHandle, baseOffset + offset, count);
		}

		public override bool CanSeek => !disposed;
		public override bool CanRead => !disposed;
		public override bool CanWrite => false;
		public override long Length => baseCount;

		public override long Position
		{
			get => position;
			set
			{
				ArgumentOutOfRangeException.ThrowIfNegative(value);
				position = value;
			}
		}

		public override int ReadByte()
		{
			ObjectDisposedException.ThrowIf(disposed, this);
			if (position >= baseCount)
				return -1;

			var absPos = baseOffset + position;
			if (smallBuffer != null && absPos >= bufferFileOffset && absPos < bufferFileOffset + bufferLength)
			{
				position++;
				return smallBuffer[(int)(absPos - bufferFileOffset)];
			}

			Span<byte> single = stackalloc byte[1];
			return Read(single) == 1 ? single[0] : -1;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			return Read(buffer.AsSpan(offset, count));
		}

		public override int Read(Span<byte> buffer)
		{
			ObjectDisposedException.ThrowIf(disposed, this);
			var remaining = baseCount - position;
			if (remaining <= 0 || buffer.Length == 0)
				return 0;

			var toRead = (int)Math.Min(remaining, buffer.Length);
			var absPos = baseOffset + position;

			// Satisfy large reads directly via a single lock-free RandomAccess.Read call.
			if (toRead >= SmallReadBufferSize)
			{
				var totalRead = 0;
				while (totalRead < toRead)
				{
					var n = RandomAccess.Read(sharedHandle.Handle, buffer[totalRead..toRead], absPos + totalRead);
					if (n == 0)
						break;

					totalRead += n;
				}

				position += totalRead;
				return totalRead;
			}

			// Use a lazily-allocated small buffer so sequential BinaryReader / ReadByte calls avoid per-read syscalls.
			if (smallBuffer == null || absPos < bufferFileOffset || absPos >= bufferFileOffset + bufferLength)
			{
				smallBuffer ??= new byte[SmallReadBufferSize];
				var maxFill = (int)Math.Min(SmallReadBufferSize, baseCount - position);
				bufferFileOffset = absPos;
				bufferLength = RandomAccess.Read(sharedHandle.Handle, smallBuffer.AsSpan(0, maxFill), absPos);
				if (bufferLength == 0)
					return 0;
			}

			var bufOffset = (int)(absPos - bufferFileOffset);
			var available = bufferLength - bufOffset;
			var copy = Math.Min(toRead, available);
			smallBuffer.AsSpan(bufOffset, copy).CopyTo(buffer);
			position += copy;
			return copy;
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			ObjectDisposedException.ThrowIf(disposed, this);
			var target = origin switch
			{
				SeekOrigin.Begin => offset,
				SeekOrigin.Current => position + offset,
				SeekOrigin.End => baseCount + offset,
				_ => throw new InvalidEnumArgumentException(nameof(origin), (int)origin, typeof(SeekOrigin))
			};

			if (target < 0)
				throw new IOException("An attempt was made to move the position before the beginning of the stream.");

			position = target;
			return position;
		}

		public override void Flush() { }
		public override void SetLength(long value) { throw new NotSupportedException(); }
		public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

		protected override void Dispose(bool disposing)
		{
			if (!disposed)
			{
				disposed = true;
				if (disposing)
					sharedHandle.Release();
			}

			base.Dispose(disposing);
		}
	}

	public class SegmentStream : Stream
	{
		public readonly Stream BaseStream;
		public readonly long BaseOffset;
		public readonly long BaseCount;

		/// <summary>
		/// Creates a new <see cref="SegmentStream"/> that wraps a subset of the source stream. This takes ownership of
		/// the source stream. The <see cref="SegmentStream"/> is dependent on the source and changes its underlying
		/// position.
		/// </summary>
		/// <param name="stream">The source stream, of which only a segment should be exposed. Ownership is transferred
		/// to the <see cref="SegmentStream"/>.</param>
		/// <param name="offset">The offset at which the segment starts.</param>
		/// <param name="count">The length of the segment.</param>
		public SegmentStream(Stream stream, long offset, long count)
		{
			ArgumentNullException.ThrowIfNull(stream);
			if (!stream.CanSeek)
				throw new ArgumentException("stream must be seekable.", nameof(stream));
			if (offset < 0)
				throw new ArgumentOutOfRangeException(nameof(offset), "offset must be non-negative.");
			if (count < 0)
				throw new ArgumentOutOfRangeException(nameof(count), "count must be non-negative.");

			BaseStream = stream;
			BaseOffset = offset;
			BaseCount = count;

			stream.Seek(BaseOffset, SeekOrigin.Begin);
		}

		public override bool CanSeek => true;
		public override bool CanRead => BaseStream.CanRead;
		public override bool CanWrite => BaseStream.CanWrite;

		public override long Length => BaseCount;

		public override long Position
		{
			get => BaseStream.Position - BaseOffset;
			set
			{
				if (value < 0)
					throw new ArgumentOutOfRangeException(nameof(value), "Position must be non-negative.");

				BaseStream.Position = BaseOffset + value;
			}
		}

		public override int ReadByte()
		{
			var pos = Position;
			if (pos >= 0 && pos < Length)
				return BaseStream.ReadByte();
			return -1;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			return Read(buffer.AsSpan(offset, count));
		}

		public override int Read(Span<byte> buffer)
		{
			var pos = Position;
			if (pos < 0)
				throw new IOException("Stream position is before the beginning of the segment.");

			var remaining = Length - pos;
			if (remaining <= 0)
				return 0;
			return BaseStream.Read(buffer[..(int)Math.Min(remaining, buffer.Length)]);
		}

		public override void WriteByte(byte value)
		{
			var pos = Position;
			if (pos < 0 || pos >= Length)
				throw new IOException("Attempted to write outside the bounds of the stream.");

			BaseStream.WriteByte(value);
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			Write(buffer.AsSpan(offset, count));
		}

		public override void Write(ReadOnlySpan<byte> buffer)
		{
			var pos = Position;
			if (pos < 0 || pos + buffer.Length > Length)
				throw new IOException("Attempted to write outside the bounds of the stream.");

			BaseStream.Write(buffer);
		}

		public override void Flush() { BaseStream.Flush(); }
		public override long Seek(long offset, SeekOrigin origin)
		{
			var target = origin switch
			{
				SeekOrigin.Begin => offset,
				SeekOrigin.Current => Position + offset,
				SeekOrigin.End => BaseCount + offset,
				_ => throw new InvalidEnumArgumentException(nameof(origin), (int)origin, typeof(SeekOrigin))
			};

			if (target < 0)
				throw new IOException("An attempt was made to move the position before the beginning of the stream.");

			return BaseStream.Seek(BaseOffset + target, SeekOrigin.Begin) - BaseOffset;
		}

		public override void SetLength(long value) { throw new NotSupportedException(); }

		public override bool CanTimeout => BaseStream.CanTimeout;

		public override int ReadTimeout
		{
			get => BaseStream.ReadTimeout;
			set => BaseStream.ReadTimeout = value;
		}

		public override int WriteTimeout
		{
			get => BaseStream.WriteTimeout;
			set => BaseStream.WriteTimeout = value;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				BaseStream.Dispose();
			base.Dispose(disposing);
		}

		static long GetOverallNestedOffset(Stream stream, out Stream overallBaseStream)
		{
			var offset = 0L;
			overallBaseStream = stream;
			if (stream is SegmentStream segmentStream)
				offset += segmentStream.BaseOffset + GetOverallNestedOffset(segmentStream.BaseStream, out overallBaseStream);
			return offset;
		}

		/// <summary>
		/// Creates a new <see cref="Stream"/> that wraps a subset of the source stream without taking ownership of it,
		/// allowing it to be reused by the caller. The <see cref="Stream"/> is independent of the source stream and
		/// won't affect its position.
		/// </summary>
		/// <param name="stream">The source stream, of which only a segment should be exposed. Ownership is retained by
		/// the caller.</param>
		/// <param name="offset">The offset at which the segment starts.</param>
		/// <param name="count">The length of the segment.</param>
		public static Stream CreateWithoutOwningStream(Stream stream, long offset, int count)
		{
			ArgumentNullException.ThrowIfNull(stream);
			ArgumentOutOfRangeException.ThrowIfNegative(offset);
			ArgumentOutOfRangeException.ThrowIfNegative(count);

			var nestedOffset = offset + GetOverallNestedOffset(stream, out var parentStream);

			if (parentStream is SharedFileSegmentStream sharedSegment)
				return sharedSegment.CreateSlice(nestedOffset, count);

			// Special case FileStream - instead of creating an in-memory copy,
			// just reference the portion of the on-disk file that we need to save memory.
			// We use GetType instead of 'is' here since we can't handle any derived classes of FileStream.
			if (parentStream.GetType() == typeof(FileStream))
			{
				var path = ((FileStream)parentStream).Name;
				return new SegmentStream(File.OpenRead(path), nestedOffset, count);
			}

			// For all other streams, create a copy in memory.
			// This uses more memory but is the only way in general to ensure the returned streams won't clash.
			stream.Seek(offset, SeekOrigin.Begin);
			return new MemoryStream(stream.ReadBytes(count));
		}
	}
}
