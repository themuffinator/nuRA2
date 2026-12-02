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
using System.IO;

namespace OpenRA.Primitives
{
	/// <summary>
	/// Provides a read-only buffering layer so data can be streamed from sources where reading arbitrary amounts of
	/// data is difficult.
	/// </summary>
	public abstract class ReadOnlyAdapterStream : Stream
	{
		Queue<byte> legacyQueue;
		byte[] flatBuffer = new byte[4096];
		int readPos;
		int writePos;
		readonly Stream baseStream;
		bool baseStreamEmpty;

		protected ReadOnlyAdapterStream(Stream stream)
		{
			ArgumentNullException.ThrowIfNull(stream);
			if (!stream.CanRead)
				throw new ArgumentException("stream must be readable.", nameof(stream));

			baseStream = stream;
		}

		public sealed override bool CanSeek => false;
		public sealed override bool CanRead => true;
		public sealed override bool CanWrite => false;

		public override long Length => throw new NotSupportedException();

		public sealed override long Position
		{
			get => throw new NotSupportedException();
			set => throw new NotSupportedException();
		}

		public sealed override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
		public sealed override void SetLength(long value) { throw new NotSupportedException(); }
		public sealed override void WriteByte(byte value) { throw new NotSupportedException(); }
		public sealed override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
		public override void Write(ReadOnlySpan<byte> buffer) { throw new NotSupportedException(); }
		public sealed override void Flush() { throw new NotSupportedException(); }

		public sealed override int ReadByte()
		{
			if (readPos < writePos)
				return flatBuffer[readPos++];

			while (!baseStreamEmpty)
			{
				FillBuffer();
				if (readPos < writePos)
					return flatBuffer[readPos++];
			}

			return -1;
		}

		public sealed override int Read(byte[] buffer, int offset, int count)
		{
			return Read(buffer.AsSpan(offset, count));
		}

		public override int Read(Span<byte> buffer)
		{
			var copied = 0;
			ConsumeData(buffer, ref copied);

			while (copied < buffer.Length && !baseStreamEmpty)
			{
				FillBuffer();
				ConsumeData(buffer, ref copied);
			}

			return copied;
		}

		void FillBuffer()
		{
			if (readPos == writePos)
				readPos = writePos = 0;

			baseStreamEmpty = BufferData(baseStream);
		}

		protected void EnsureWriteCapacity(int additionalBytes)
		{
			if (writePos + additionalBytes <= flatBuffer.Length)
				return;

			var buffered = writePos - readPos;
			if (buffered > 0 && readPos > 0)
			{
				Buffer.BlockCopy(flatBuffer, readPos, flatBuffer, 0, buffered);
				readPos = 0;
				writePos = buffered;
				if (writePos + additionalBytes <= flatBuffer.Length)
					return;
			}
			else if (buffered == 0)
				readPos = writePos = 0;

			var newLength = Math.Max(flatBuffer.Length * 2, writePos + additionalBytes);
			Array.Resize(ref flatBuffer, newLength);
		}

		protected void WriteBufferedBytes(ReadOnlySpan<byte> source)
		{
			if (source.IsEmpty)
				return;

			EnsureWriteCapacity(source.Length);
			source.CopyTo(flatBuffer.AsSpan(writePos, source.Length));
			writePos += source.Length;
		}

		protected void WriteBufferedInt16(short sample)
		{
			EnsureWriteCapacity(2);
			flatBuffer[writePos++] = (byte)sample;
			flatBuffer[writePos++] = (byte)(sample >> 8);
		}

		/// <summary>
		/// Reads data into the internal buffer using <see cref="WriteBufferedBytes"/> or <see cref="WriteBufferedInt16"/>.
		/// Override this for bulk zero-queue buffering; by default falls back to <see cref="BufferData(Stream, Queue{byte})"/>.
		/// </summary>
		protected virtual bool BufferData(Stream baseStream)
		{
			legacyQueue ??= new Queue<byte>(1024);
			var done = BufferData(baseStream, legacyQueue);
			if (legacyQueue.Count > 0)
			{
				EnsureWriteCapacity(legacyQueue.Count);
				while (legacyQueue.Count > 0)
					flatBuffer[writePos++] = legacyQueue.Dequeue();
			}

			return done;
		}

		/// <summary>
		/// Reads data into a buffer, which will be used to satisfy <see cref="ReadByte()"/>,
		/// <see cref="Read(byte[], int, int)"/> and <see cref="Read(Span{byte})"/> calls.
		/// </summary>
		/// <param name="baseStream">The source stream from which bytes should be read.</param>
		/// <param name="data">The queue where bytes should be enqueued. Do not dequeue from this buffer.</param>
		/// <returns>Return true if all data has been read; otherwise, false.</returns>
		protected virtual bool BufferData(Stream baseStream, Queue<byte> data)
		{
			return true;
		}

		void ConsumeData(Span<byte> buffer, ref int copied)
		{
			var available = writePos - readPos;
			if (available <= 0)
				return;

			var toCopy = Math.Min(available, buffer.Length - copied);
			flatBuffer.AsSpan(readPos, toCopy).CopyTo(buffer.Slice(copied, toCopy));
			readPos += toCopy;
			copied += toCopy;
			if (readPos == writePos)
				readPos = writePos = 0;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				baseStream.Dispose();
			base.Dispose(disposing);
		}
	}
}
