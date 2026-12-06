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
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace OpenRA.Platforms.Default
{
	sealed class VertexBuffer<T> : ThreadAffine, IDisposable, IVertexBuffer<T>
			where T : struct
	{
		static readonly int VertexSize = Marshal.SizeOf<T>();
		readonly int capacity;
		readonly bool isDynamic;
		uint buffer;
		bool disposed;

		public VertexBuffer(int size)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(size);
			capacity = size;
			isDynamic = true;

			OpenGL.glGenBuffers(1, out buffer);
			OpenGL.CheckGLError();
			Bind();

			// Generates a buffer with uninitialized memory.
			OpenGL.glBufferData(OpenGL.GL_ARRAY_BUFFER,
					new IntPtr((nint)VertexSize * size),
					IntPtr.Zero,
					OpenGL.GL_DYNAMIC_DRAW);
			OpenGL.CheckGLError();

			// We need to zero all the memory. Let's generate a smallish array and copy that over the whole buffer.
			var zeroedArrayElementSize = Math.Min(size, 2048);
			if (zeroedArrayElementSize > 0)
			{
				var zeroed = new T[zeroedArrayElementSize];
				unsafe
				{
					fixed (byte* ptr = &Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(zeroed)))
					{
						var intPtr = new IntPtr(ptr);
						for (var offset = 0; offset < size; offset += zeroedArrayElementSize)
						{
							var length = Math.Min(zeroedArrayElementSize, size - offset);
							OpenGL.glBufferSubData(OpenGL.GL_ARRAY_BUFFER,
								new IntPtr((nint)VertexSize * offset),
								new IntPtr((nint)VertexSize * length),
								intPtr);
							OpenGL.CheckGLError();
						}
					}
				}
			}
		}

		public VertexBuffer(T[] data, bool dynamic = true)
		{
			ArgumentNullException.ThrowIfNull(data);
			capacity = data.Length;
			isDynamic = dynamic;

			OpenGL.glGenBuffers(1, out buffer);
			OpenGL.CheckGLError();
			Bind();

			unsafe
			{
				fixed (byte* ptr = &Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(data)))
				{
					OpenGL.glBufferData(OpenGL.GL_ARRAY_BUFFER,
						new IntPtr((nint)VertexSize * data.Length),
						data.Length > 0 ? new IntPtr(ptr) : IntPtr.Zero,
						dynamic ? OpenGL.GL_DYNAMIC_DRAW : OpenGL.GL_STATIC_DRAW);
				}
			}

			OpenGL.CheckGLError();
		}

		public void SetData(T[] data, int length)
		{
			SetDataInternal(data, 0, 0, length, orphanDynamic: true);
		}

		public void SetData(ref T[] data, int length)
		{
			SetDataInternal(data, 0, 0, length, orphanDynamic: true);
		}

		public void SetData(T[] data, int offset, int start, int length)
		{
			SetDataInternal(data, offset, start, length, orphanDynamic: false);
		}

		void SetDataInternal(T[] data, int offset, int start, int length, bool orphanDynamic)
		{
			ArgumentNullException.ThrowIfNull(data);
			if (length <= 0)
				return;

			if (offset < 0 || start < 0 || (long)offset + length > data.Length || (long)start + length > capacity)
				throw new ArgumentOutOfRangeException(nameof(length), $"Vertex buffer upload ({offset}+{length} -> {start}/{capacity}) out of bounds.");

			Bind();

			unsafe
			{
				fixed (byte* ptr = &Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(data)))
				{
					var srcPtr = new IntPtr(ptr + (nint)VertexSize * offset);
					if (isDynamic && start == 0 && length == capacity)
					{
						// Full dynamic buffer replacement: orphan prior storage to avoid implicit driver sync stalls.
						OpenGL.glBufferData(OpenGL.GL_ARRAY_BUFFER,
							new IntPtr((nint)VertexSize * length),
							srcPtr,
							OpenGL.GL_DYNAMIC_DRAW);
					}
					else
					{
						if (isDynamic && orphanDynamic && start == 0)
						{
							// Orphan streaming scratch VBO storage before partial upload to avoid GPU pipeline sync stalls.
							OpenGL.glBufferData(OpenGL.GL_ARRAY_BUFFER,
								new IntPtr((nint)VertexSize * capacity),
								IntPtr.Zero,
								OpenGL.GL_DYNAMIC_DRAW);
						}

						OpenGL.glBufferSubData(OpenGL.GL_ARRAY_BUFFER,
							new IntPtr((nint)VertexSize * start),
							new IntPtr((nint)VertexSize * length),
							srcPtr);
					}
				}
			}

			OpenGL.CheckGLError();
		}

		public void Bind()
		{
			VerifyThreadAffinity();
			OpenGL.glBindBuffer(OpenGL.GL_ARRAY_BUFFER, buffer);
		}

		public void Dispose()
		{
			if (disposed)
				return;
			disposed = true;
			OpenGL.glDeleteBuffers(1, ref buffer);
			OpenGL.CheckGLError();
		}
	}
}
