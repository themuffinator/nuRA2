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
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
	sealed class Texture : ThreadAffine, ITextureInternal
	{
		uint texture;
		TextureScaleFilter scaleFilter;
		bool parametersInitialized;

		public uint ID => texture;
		public bool IsDisposed { get; private set; }
		public Size Size { get; private set; }

		public TextureScaleFilter ScaleFilter
		{
			get => scaleFilter;

			set
			{
				VerifyThreadAffinity();
				if (scaleFilter == value)
					return;

				scaleFilter = value;
				parametersInitialized = false;
				PrepareTexture();
			}
		}

		public Texture()
		{
			OpenGL.glGenTextures(1, out texture);
			OpenGL.CheckGLError();
		}

		void PrepareTexture()
		{
			OpenGL.CheckGLError();
			OpenGL.BindTexture2D(OpenGL.ActiveTextureUnit, texture);
			OpenGL.CheckGLError();

			if (parametersInitialized)
				return;

			var filter = scaleFilter == TextureScaleFilter.Linear ? OpenGL.GL_LINEAR : OpenGL.GL_NEAREST;
			OpenGL.glTexParameteri(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_MAG_FILTER, filter);
			OpenGL.CheckGLError();
			OpenGL.glTexParameteri(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_MIN_FILTER, filter);
			OpenGL.CheckGLError();

			OpenGL.glTexParameterf(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_WRAP_S, OpenGL.GL_CLAMP_TO_EDGE);
			OpenGL.CheckGLError();
			OpenGL.glTexParameterf(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_WRAP_T, OpenGL.GL_CLAMP_TO_EDGE);
			OpenGL.CheckGLError();

			OpenGL.glTexParameteri(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_BASE_LEVEL, 0);
			OpenGL.CheckGLError();
			OpenGL.glTexParameteri(OpenGL.GL_TEXTURE_2D, OpenGL.GL_TEXTURE_MAX_LEVEL, 0);
			OpenGL.CheckGLError();
			parametersInitialized = true;
		}

		void SetData(IntPtr data, int width, int height)
		{
			PrepareTexture();
			var glInternalFormat = OpenGL.Profile == GLProfile.Embedded ? OpenGL.GL_BGRA : OpenGL.GL_RGBA8;
			OpenGL.glTexImage2D(OpenGL.GL_TEXTURE_2D, 0, glInternalFormat, width, height,
				0, OpenGL.GL_BGRA, OpenGL.GL_UNSIGNED_BYTE, data);
			OpenGL.CheckGLError();
		}

		bool allocatedReadBufferFormat;

		public void SetData(byte[] colors, int width, int height)
		{
			VerifyThreadAffinity();
			if (!Exts.IsPowerOf2(width) || !Exts.IsPowerOf2(height))
				throw new InvalidDataException($"Non-power-of-two array {width}x{height}");

			if (colors == null || colors.Length < 4L * width * height)
				throw new ArgumentException($"Texture buffer too small for {width}x{height}.", nameof(colors));

			allocatedReadBufferFormat = false;
			Size = new Size(width, height);
			unsafe
			{
				fixed (byte* ptr = &colors[0])
					SetData(new IntPtr(ptr), width, height);
			}
		}

		void SetSubData(IntPtr data, int xoffset, int yoffset, int width, int height)
		{
			PrepareTexture();

			OpenGL.glPixelStorei(OpenGL.GL_UNPACK_ROW_LENGTH, Size.Width);
			OpenGL.glPixelStorei(OpenGL.GL_UNPACK_SKIP_PIXELS, xoffset);
			OpenGL.glPixelStorei(OpenGL.GL_UNPACK_SKIP_ROWS, yoffset);

			OpenGL.glTexSubImage2D(OpenGL.GL_TEXTURE_2D, 0, xoffset, yoffset, width, height,
				OpenGL.GL_BGRA, OpenGL.GL_UNSIGNED_BYTE, data);

			OpenGL.glPixelStorei(OpenGL.GL_UNPACK_ROW_LENGTH, 0);
			OpenGL.glPixelStorei(OpenGL.GL_UNPACK_SKIP_PIXELS, 0);
			OpenGL.glPixelStorei(OpenGL.GL_UNPACK_SKIP_ROWS, 0);

			OpenGL.CheckGLError();
		}

		public void SetSubData(byte[] colors, int xoffset, int yoffset, int width, int height)
		{
			VerifyThreadAffinity();
			if (width <= 0 || height <= 0)
				return;

			if (xoffset < 0 || yoffset < 0 || xoffset + width > Size.Width || yoffset + height > Size.Height)
				throw new ArgumentOutOfRangeException(nameof(xoffset), $"Sub-rectangle ({xoffset},{yoffset},{width},{height}) exceeds texture bounds {Size}.");

			var requiredBytes = 4L * ((long)(yoffset + height - 1) * Size.Width + xoffset + width);
			if (colors == null || colors.Length < requiredBytes)
				throw new ArgumentException("Texture sub-data buffer too small.", nameof(colors));

			unsafe
			{
				fixed (byte* ptr = &colors[0])
					SetSubData(new IntPtr(ptr), xoffset, yoffset, width, height);
			}
		}

		public void SetPackedSubData(byte[] packedColors, int xoffset, int yoffset, int width, int height)
		{
			VerifyThreadAffinity();
			if (width <= 0 || height <= 0)
				return;

			if (xoffset < 0 || yoffset < 0 || xoffset + width > Size.Width || yoffset + height > Size.Height)
				throw new ArgumentOutOfRangeException(nameof(xoffset), $"Sub-rectangle ({xoffset},{yoffset},{width},{height}) exceeds texture bounds {Size}.");

			if (packedColors == null || packedColors.Length < 4L * width * height)
				throw new ArgumentException("Packed texture sub-data buffer too small.", nameof(packedColors));

			PrepareTexture();
			unsafe
			{
				fixed (byte* ptr = &packedColors[0])
				{
					OpenGL.glTexSubImage2D(OpenGL.GL_TEXTURE_2D, 0, xoffset, yoffset, width, height,
						OpenGL.GL_BGRA, OpenGL.GL_UNSIGNED_BYTE, new IntPtr(ptr));
				}
			}

			OpenGL.CheckGLError();
		}

		public void SetFloatData(float[] data, int width, int height)
		{
			VerifyThreadAffinity();
			if (!Exts.IsPowerOf2(width) || !Exts.IsPowerOf2(height))
				throw new InvalidDataException($"Non-power-of-two array {width}x{height}");

			if (data == null || data.Length < 4L * width * height)
				throw new ArgumentException($"Float texture buffer too small for {width}x{height}.", nameof(data));

			allocatedReadBufferFormat = false;
			Size = new Size(width, height);
			unsafe
			{
				fixed (float* ptr = &data[0])
				{
					PrepareTexture();
					OpenGL.glTexImage2D(OpenGL.GL_TEXTURE_2D, 0, OpenGL.GL_RGBA16F, width, height,
						0, OpenGL.GL_RGBA, OpenGL.GL_FLOAT, new IntPtr(ptr));
					OpenGL.CheckGLError();
				}
			}
		}

		public void SetDataFromReadBuffer(Rectangle rect)
		{
			VerifyThreadAffinity();
			if (!Exts.IsPowerOf2(rect.Width) || !Exts.IsPowerOf2(rect.Height))
				throw new InvalidDataException($"Non-power-of-two rectangle {rect.Width}x{rect.Height}");

			PrepareTexture();

			if (allocatedReadBufferFormat && Size.Width == rect.Width && Size.Height == rect.Height)
			{
				OpenGL.glCopyTexSubImage2D(OpenGL.GL_TEXTURE_2D, 0, 0, 0, rect.X, rect.Y, rect.Width, rect.Height);
			}
			else
			{
				Size = new Size(rect.Width, rect.Height);
				var glInternalFormat = OpenGL.Profile == GLProfile.Embedded ? OpenGL.GL_BGRA : OpenGL.GL_RGBA8;
				OpenGL.glCopyTexImage2D(OpenGL.GL_TEXTURE_2D, 0, glInternalFormat, rect.X, rect.Y, rect.Width, rect.Height, 0);
				allocatedReadBufferFormat = true;
			}

			OpenGL.CheckGLError();
		}

		public byte[] GetData()
		{
			VerifyThreadAffinity();
			if (Size.Width <= 0 || Size.Height <= 0)
				return [];

			var data = new byte[4 * Size.Width * Size.Height];

			// GLES doesn't support glGetTexImage so data must be read back via a frame buffer
			if (OpenGL.Profile == GLProfile.Embedded)
			{
				// Query the active framebuffer so we can restore it afterwards
				OpenGL.glGetIntegerv(OpenGL.GL_FRAMEBUFFER_BINDING, out var lastFramebuffer);

				OpenGL.glGenFramebuffers(1, out var framebuffer);
				try
				{
					OpenGL.glBindFramebuffer(OpenGL.GL_FRAMEBUFFER, framebuffer);
					OpenGL.CheckGLError();

					OpenGL.glFramebufferTexture2D(OpenGL.GL_FRAMEBUFFER, OpenGL.GL_COLOR_ATTACHMENT0, OpenGL.GL_TEXTURE_2D, texture, 0);
					OpenGL.CheckGLError();

					var canReadBGRA = OpenGL.Features.HasFlag(OpenGL.GLFeatures.ESReadFormatBGRA);

					unsafe
					{
						fixed (byte* ptr = &data[0])
						{
							var intPtr = new IntPtr(ptr);

							var format = canReadBGRA ? OpenGL.GL_BGRA : OpenGL.GL_RGBA;
							OpenGL.glReadPixels(0, 0, Size.Width, Size.Height, format, OpenGL.GL_UNSIGNED_BYTE, intPtr);
							OpenGL.CheckGLError();
						}
					}

					// Convert RGBA to BGRA
					if (!canReadBGRA)
					{
						for (var i = 0; i < 4 * Size.Width * Size.Height; i += 4)
						{
							(data[i + 2], data[i]) = (data[i], data[i + 2]);
						}
					}
				}
				finally
				{
					OpenGL.glBindFramebuffer(OpenGL.GL_FRAMEBUFFER, (uint)lastFramebuffer);
					OpenGL.glDeleteFramebuffers(1, ref framebuffer);
					OpenGL.CheckGLError();
				}
			}
			else
			{
				OpenGL.BindTexture2D(OpenGL.ActiveTextureUnit, texture);
				unsafe
				{
					fixed (byte* ptr = &data[0])
					{
						var intPtr = new IntPtr(ptr);
						OpenGL.glGetTexImage(OpenGL.GL_TEXTURE_2D, 0, OpenGL.GL_BGRA,
							OpenGL.GL_UNSIGNED_BYTE, intPtr);
					}
				}

				OpenGL.CheckGLError();
			}

			return data;
		}

		public void SetEmpty(int width, int height)
		{
			VerifyThreadAffinity();
			if (!Exts.IsPowerOf2(width) || !Exts.IsPowerOf2(height))
				throw new InvalidDataException($"Non-power-of-two array {width}x{height}");

			Size = new Size(width, height);
			SetData(IntPtr.Zero, width, height);
		}

		public void Dispose()
		{
			if (IsDisposed)
				return;
			IsDisposed = true;
			OpenGL.InvalidateTextureBinding(texture);
			OpenGL.glDeleteTextures(1, ref texture);
		}
	}
}
