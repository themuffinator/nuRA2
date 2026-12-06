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
using System.Numerics;
using System.Text;
using OpenRA.Graphics;

namespace OpenRA.Platforms.Default
{
	sealed class Shader : ThreadAffine, IShader, IDisposable
	{
		readonly Dictionary<string, int> samplers = [];
		readonly Dictionary<string, int> uniformCache = [];
		readonly Dictionary<int, ITexture> textures = [];
		readonly Queue<int> unbindTextures = [];
		readonly IShaderBindings bindings;
		uint program;
		bool disposed;

		static uint CompileShaderObject(int type, string code, string name)
		{
			var version = OpenGL.Profile == GLProfile.Embedded ? "300 es" : "140";

			code = code.Replace("{VERSION}", version);

			var shader = OpenGL.glCreateShader(type);
			OpenGL.CheckGLErrorAlways();
			unsafe
			{
				var length = code.Length;
				OpenGL.glShaderSource(shader, 1, [code], new IntPtr(&length));
			}

			OpenGL.CheckGLErrorAlways();
			OpenGL.glCompileShader(shader);
			OpenGL.CheckGLErrorAlways();
			OpenGL.glGetShaderiv(shader, OpenGL.GL_COMPILE_STATUS, out var success);
			OpenGL.CheckGLErrorAlways();
			if (success == OpenGL.GL_FALSE)
			{
				OpenGL.glGetShaderiv(shader, OpenGL.GL_INFO_LOG_LENGTH, out var len);
				var log = new StringBuilder(len);
				OpenGL.glGetShaderInfoLog(shader, len, out _, log);
				OpenGL.glDeleteShader(shader);

				Log.Write("graphics", $"GL Info Log:\n{log}");
				throw new InvalidProgramException($"Compile error in shader object {name}.");
			}

			return shader;
		}

		public Shader(IShaderBindings bindings)
		{
			var vertexShader = 0u;
			var fragmentShader = 0u;
			try
			{
				vertexShader = CompileShaderObject(OpenGL.GL_VERTEX_SHADER, bindings.VertexShaderCode, bindings.VertexShaderName);
				fragmentShader = CompileShaderObject(OpenGL.GL_FRAGMENT_SHADER, bindings.FragmentShaderCode, bindings.FragmentShaderName);

				// Assemble program
				program = OpenGL.glCreateProgram();
				OpenGL.CheckGLErrorAlways();

				this.bindings = bindings;
				for (ushort i = 0; i < bindings.Attributes.Length; i++)
				{
					OpenGL.glBindAttribLocation(program, i, bindings.Attributes[i].Name);
					OpenGL.CheckGLErrorAlways();
				}

				if (OpenGL.Profile == GLProfile.Modern)
				{
					OpenGL.glBindFragDataLocation(program, 0, "fragColor");
					OpenGL.CheckGLErrorAlways();
				}

				OpenGL.glAttachShader(program, vertexShader);
				OpenGL.CheckGLErrorAlways();
				OpenGL.glAttachShader(program, fragmentShader);
				OpenGL.CheckGLErrorAlways();

				OpenGL.glLinkProgram(program);
				OpenGL.CheckGLErrorAlways();
				OpenGL.glGetProgramiv(program, OpenGL.GL_LINK_STATUS, out var success);
				OpenGL.CheckGLErrorAlways();
				if (success == OpenGL.GL_FALSE)
				{
					OpenGL.glGetProgramiv(program, OpenGL.GL_INFO_LOG_LENGTH, out var len);

					var log = new StringBuilder(len);
					OpenGL.glGetProgramInfoLog(program, len, out _, log);
					Log.Write("graphics", $"GL Info Log:\n{log}");
					throw new InvalidProgramException($"Link error in shader program '{bindings.VertexShaderName}' and '{bindings.FragmentShaderName}'");
				}

				OpenGL.glDetachShader(program, vertexShader);
				OpenGL.glDetachShader(program, fragmentShader);
			}
			catch
			{
				if (program != 0)
				{
					OpenGL.glDeleteProgram(program);
					program = 0;
				}

				throw;
			}
			finally
			{
				if (vertexShader != 0)
					OpenGL.glDeleteShader(vertexShader);
				if (fragmentShader != 0)
					OpenGL.glDeleteShader(fragmentShader);
			}

			OpenGL.BindProgram(program);

			OpenGL.glGetProgramiv(program, OpenGL.GL_ACTIVE_UNIFORMS, out var numUniforms);

			OpenGL.CheckGLErrorAlways();

			var nextTexUnit = 0;
			for (var i = 0; i < numUniforms; i++)
			{
				var sb = new StringBuilder(128);
				OpenGL.glGetActiveUniform(program, i, 128, out _, out _, out var type, sb);
				OpenGL.CheckGLErrorAlways();

				var sampler = sb.ToString();
				var loc = OpenGL.glGetUniformLocation(program, sampler);
				OpenGL.CheckGLErrorAlways();
				uniformCache[sampler] = loc;

				if (type == OpenGL.GL_SAMPLER_2D)
				{
					samplers.Add(sampler, nextTexUnit);

					OpenGL.glUniform1i(loc, nextTexUnit);
					OpenGL.CheckGLErrorAlways();
					nextTexUnit++;
				}
			}
		}

		public void Bind()
		{
			var attribCount = bindings.Attributes.Length;
			for (var i = OpenGL.EnabledVertexAttribCount; i < attribCount; i++)
				OpenGL.glEnableVertexAttribArray(i);
			for (var i = attribCount; i < OpenGL.EnabledVertexAttribCount; i++)
				OpenGL.glDisableVertexAttribArray(i);
			OpenGL.EnabledVertexAttribCount = attribCount;

			for (ushort i = 0; i < attribCount; i++)
			{
				var attribute = bindings.Attributes[i];
				if (attribute.Type == ShaderVertexAttributeType.Float)
					OpenGL.glVertexAttribPointer(i, attribute.Components, OpenGL.GL_FLOAT, false, bindings.Stride, new IntPtr(attribute.Offset));
				else
					OpenGL.glVertexAttribIPointer(i, attribute.Components, (int)attribute.Type, bindings.Stride, new IntPtr(attribute.Offset));
				OpenGL.CheckGLError();
			}
		}

		public void PrepareRender()
		{
			VerifyThreadAffinity();
			OpenGL.BindProgram(program);

			// bind the textures
			foreach (var kv in textures)
			{
				var texture = (ITextureInternal)kv.Value;

				// Evict disposed textures from the cache without synchronous glIsTexture queries
				if (!texture.IsDisposed)
					OpenGL.BindTexture2D(kv.Key, texture.ID);
				else
					unbindTextures.Enqueue(kv.Key);
			}

			while (unbindTextures.Count > 0)
				textures.Remove(unbindTextures.Dequeue());

			OpenGL.CheckGLError();
		}

		public void SetTexture(string name, ITexture t)
		{
			VerifyThreadAffinity();
			if (t == null)
				return;

			if (samplers.TryGetValue(name, out var texUnit))
				textures[texUnit] = t;
		}

		public void SetBool(string name, bool value)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);
			OpenGL.glUniform1i(loc, value ? 1 : 0);
			OpenGL.CheckGLError();
		}

		public void SetVec(string name, float x)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);
			OpenGL.glUniform1f(loc, x);
			OpenGL.CheckGLError();
		}

		public void SetVec(string name, float x, float y)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);
			OpenGL.glUniform2f(loc, x, y);
			OpenGL.CheckGLError();
		}

		public void SetVec(string name, float x, float y, float z)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);
			OpenGL.glUniform3f(loc, x, y, z);
			OpenGL.CheckGLError();
		}

		public void SetVec(string name, float x, float y, float z, float w)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);
			var vec = new Vector4(x, y, z, w);
			unsafe
			{
				OpenGL.glUniform4fv(loc, 1, new IntPtr(&vec));
			}

			OpenGL.CheckGLError();
		}

		public void SetVec(string name, ReadOnlyMemory<float> vec, int length)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var param) || param < 0)
				return;

			OpenGL.BindProgram(program);
			unsafe
			{
				fixed (float* pVec = vec.Span)
				{
					var ptr = new IntPtr(pVec);
					switch (length)
					{
						case 1: OpenGL.glUniform1fv(param, 1, ptr); break;
						case 2: OpenGL.glUniform2fv(param, 1, ptr); break;
						case 3: OpenGL.glUniform3fv(param, 1, ptr); break;
						case 4: OpenGL.glUniform4fv(param, 1, ptr); break;
						default: throw new InvalidDataException("Invalid vector length");
					}
				}
			}

			OpenGL.CheckGLError();
		}

		public void SetMatrix(string name, float[] mtx)
		{
			VerifyThreadAffinity();
			if (mtx.Length != 16)
				throw new InvalidDataException("Invalid 4x4 matrix");

			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);

			unsafe
			{
				fixed (float* pMtx = mtx)
					OpenGL.glUniformMatrix4fv(loc, 1, false, new IntPtr(pMtx));
			}

			OpenGL.CheckGLError();
		}

		public void SetMatrix(string name, in Matrix4x4 mtx)
		{
			VerifyThreadAffinity();
			if (!uniformCache.TryGetValue(name, out var loc) || loc < 0)
				return;

			OpenGL.BindProgram(program);
			var m = mtx;
			unsafe
			{
				OpenGL.glUniformMatrix4fv(loc, 1, false, new IntPtr(&m));
			}

			OpenGL.CheckGLError();
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;
			if (program != 0)
			{
				if (OpenGL.ActiveProgram == program)
					OpenGL.ActiveProgram = 0;
				OpenGL.glDeleteProgram(program);
				program = 0;
			}
		}
	}
}
