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
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Threading;
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
	/// <summary>
	/// Creates a dedicated thread for the graphics device. An internal message queue is used to perform actions on the
	/// device. This allows calls to be enqueued to be processed asynchronously and thus free up the calling thread.
	/// </summary>
	sealed class ThreadedGraphicsContext : IGraphicsContext
	{
		// PERF: Maintain several object pools to reduce allocations.
		// Keep pooled texture upload chunks below the 85 KB Large Object Heap (LOH) threshold.
		internal const int TextureUploadChunkSize = 65536;
		const int MaxPooledVertexBuffers = 16;
		const int MaxPooledTextureBuffers = 16;

		readonly Lock vertexBufferPoolsLock = new();
		readonly Dictionary<Type, object> vertexBufferPools = [];
		readonly Lock textureBufferPoolLock = new();
		readonly Stack<byte[]> textureBufferPool = [];
		readonly Lock messagePoolLock = new();
		readonly Stack<Message> messagePool = [];
		readonly object messagesMonitor = new();
		readonly Queue<Message> messages = [];

		public readonly int VertexBatchSize;
		public readonly int IndexBatchSize;
		readonly object constructorMonitor = new();
		readonly Thread renderThread;
		volatile ExceptionDispatchInfo initException;
		volatile ExceptionDispatchInfo messageException;
		bool threadExited;
		bool disposed;

		// Delegates that perform actions on the real device.
		Func<object> doClear;
		Action doClearDepthBuffer;
		Action doDisableDepthBuffer;
		Action doEnableDepthBuffer;
		Action<object> doSetDepthWrite;
		Action doDisableScissor;
		Action doPresent;
		Func<string> getGLVersion;
		Func<ITexture> getCreateTexture;
		Func<object, IFrameBuffer> getCreateFrameBuffer;
		Func<object, IShader> getCreateShader;
		Func<object, object> getCreateEmptyVertexBuffer;
		Func<object, object> getCreateVertexBuffer;
		Func<object, IIndexBuffer> getCreateIndexBuffer;
		Action<object> doDrawPrimitives;
		Action<object> doDrawElements;
		Action<object> doEnableScissor;
		Action<object> doSetBlendMode;
		Action<object> doSetVSync;

		public ThreadedGraphicsContext(Sdl2GraphicsContext context, int vertexBatchSize, int indexBatchSize)
		{
			VertexBatchSize = vertexBatchSize;
			IndexBatchSize = indexBatchSize;
			renderThread = new Thread(RenderThread)
			{
				Name = "ThreadedGraphicsContext RenderThread",
				IsBackground = true
			};
			lock (constructorMonitor)
			{
				// Start and wait for the rendering thread to have initialized before returning.
				// Otherwise, the delegates may not have been set yet.
				renderThread.Start(context);
				Monitor.Wait(constructorMonitor);
			}

			initException?.Throw();
		}

		void RenderThread(object contextObject)
		{
			using (var context = (Sdl2GraphicsContext)contextObject)
			{
				// This lock allows the constructor to block until initialization completes.
				var initialized = false;
				lock (constructorMonitor)
				{
					try
					{
						context.InitializeOpenGL();

						doClear = () => { context.Clear(); return null; };
						doClearDepthBuffer = context.ClearDepthBuffer;
						doDisableDepthBuffer = context.DisableDepthBuffer;
						doEnableDepthBuffer = context.EnableDepthBuffer;
						doSetDepthWrite = enabled => context.SetDepthWrite((bool)enabled);
						doDisableScissor = context.DisableScissor;
						doPresent = context.Present;
						getGLVersion = () => context.GLVersion;
						getCreateTexture = () => new ThreadedTexture(this, (ITextureInternal)context.CreateTexture());
						getCreateFrameBuffer =
							tuple =>
							{
								var t = ((Size, Color, bool))tuple;
								return new ThreadedFrameBuffer(this,
									context.CreateFrameBuffer(t.Item1, (ITextureInternal)CreateTexture(), t.Item2, t.Item3));
							};
						getCreateShader = bindings => new ThreadedShader(this, context.CreateShader((IShaderBindings)bindings));
						getCreateEmptyVertexBuffer =
							tuple =>
							{
								(object t, var type) = ((int, Type))tuple;
								var vertexBuffer = context.GetType()
									.GetMethod(nameof(CreateEmptyVertexBuffer))
									.MakeGenericMethod(type)
									.Invoke(context, [t]);

								return typeof(ThreadedVertexBuffer<>).MakeGenericType(type).GetConstructors()[0].Invoke([this, vertexBuffer]);
							};
						getCreateVertexBuffer =
							tuple =>
							{
								var (array, dynamic, type) = ((object, bool, Type))tuple;
								var vertexBuffer = context.GetType()
									.GetMethod(nameof(CreateVertexBuffer))
									.MakeGenericMethod(type)
									.Invoke(context, [array, dynamic]);
								return typeof(ThreadedVertexBuffer<>).MakeGenericType(type).GetConstructors()[0].Invoke([this, vertexBuffer]);
							};
						getCreateIndexBuffer = indices => new ThreadedIndexBuffer(this, context.CreateIndexBuffer((uint[])indices));
						doDrawPrimitives =
							tuple =>
							{
								var t = ((PrimitiveType, int, int))tuple;
								context.DrawPrimitives(t.Item1, t.Item2, t.Item3);
							};
						doDrawElements =
							tuple =>
							{
								var t = ((int, int))tuple;
								context.DrawElements(t.Item1, t.Item2);
							};
						doEnableScissor =
							tuple =>
							{
								var t = ((int, int, int, int))tuple;
								context.EnableScissor(t.Item1, t.Item2, t.Item3, t.Item4);
							};
						doSetBlendMode = mode => context.SetBlendMode((BlendMode)mode);
						doSetVSync = enabled => context.SetVSyncEnabled((bool)enabled);
						initialized = true;
					}
					catch (Exception ex)
					{
						initException = ExceptionDispatchInfo.Capture(ex);
					}
					finally
					{
						Monitor.Pulse(constructorMonitor);
					}
				}

				if (!initialized)
					return;

				// Run a message loop.
				// Only this rendering thread can perform actions on the real device,
				// so other threads must send us a message which we process here.
				try
				{
					Message message;
					while (true)
					{
						lock (messagesMonitor)
						{
							while (messages.Count == 0)
							{
								if (messageException != null)
								{
									threadExited = true;
									return;
								}

								Monitor.Wait(messagesMonitor);
							}

							message = messages.Dequeue();
							if (message == null)
							{
								threadExited = true;
								return;
							}
						}

						message.Execute();
					}
				}
				finally
				{
					lock (messagesMonitor)
						threadExited = true;
				}
			}
		}

		internal T[] GetVertices<T>(int size)
		{
			lock (vertexBufferPoolsLock)
			{
				Stack<T[]> pool;
				if (!vertexBufferPools.TryGetValue(typeof(T), out var poolObject))
				{
					pool = new Stack<T[]>();
					vertexBufferPools.Add(typeof(T), pool);
				}
				else
					pool = (Stack<T[]>)poolObject;

				if (size <= VertexBatchSize && pool.Count > 0)
					return pool.Pop();
			}

			return new T[size < VertexBatchSize ? VertexBatchSize : size];
		}

		internal void ReturnVertices<T>(T[] vertices)
		{
			if (vertices.Length == VertexBatchSize)
			{
				lock (vertexBufferPoolsLock)
				{
					if (!vertexBufferPools.TryGetValue(typeof(T), out var poolObject))
					{
						poolObject = new Stack<T[]>();
						vertexBufferPools.Add(typeof(T), poolObject);
					}

					var pool = (Stack<T[]>)poolObject;
					if (pool.Count < MaxPooledVertexBuffers)
						pool.Push(vertices);
				}
			}
		}

		internal byte[] GetTextureBuffer()
		{
			lock (textureBufferPoolLock)
			{
				if (textureBufferPool.Count > 0)
					return textureBufferPool.Pop();
			}

			return new byte[TextureUploadChunkSize];
		}

		internal void ReturnTextureBuffer(byte[] buffer)
		{
			if (buffer == null || buffer.Length != TextureUploadChunkSize)
				return;

			lock (textureBufferPoolLock)
			{
				if (textureBufferPool.Count < MaxPooledTextureBuffers)
					textureBufferPool.Push(buffer);
			}
		}

		sealed class Message
		{
			public Message(ThreadedGraphicsContext device)
			{
				this.device = device;
			}

			readonly AutoResetEvent completed = new(false);
			readonly ThreadedGraphicsContext device;
			volatile Action action;
			volatile Action<object> actionWithParam;
			volatile Func<object> func;
			volatile Func<object, object> funcWithParam;
			volatile object param;
			volatile object result;
			volatile ExceptionDispatchInfo edi;

			public void SetAction(Action method)
			{
				action = method;
			}

			public void SetAction(Action<object> method, object state)
			{
				actionWithParam = method;
				param = state;
			}

			public void SetAction(Func<object> method)
			{
				func = method;
			}

			public void SetAction(Func<object, object> method, object state)
			{
				funcWithParam = method;
				param = state;
			}

			public void Execute()
			{
				var wasPost = action != null || actionWithParam != null;
				try
				{
					if (action != null)
					{
						action();
						result = null;
						action = null;
					}
					else if (actionWithParam != null)
					{
						actionWithParam(param);
						result = null;
						actionWithParam = null;
						param = null;
					}
					else if (func != null)
					{
						result = func();
						func = null;
					}
					else
					{
						result = funcWithParam(param);
						funcWithParam = null;
						param = null;
					}
				}
				catch (Exception ex)
				{
					edi = ExceptionDispatchInfo.Capture(ex);

					if (wasPost)
					{
						device.messageException = edi;
						edi = null;
					}

					result = null;
					param = null;
					action = null;
					actionWithParam = null;
					func = null;
					funcWithParam = null;
				}

				if (wasPost)
				{
					lock (device.messagePoolLock)
						device.messagePool.Push(this);
				}
				else
				{
					completed.Set();
				}
			}

			public object Result()
			{
				completed.WaitOne();

				var localEdi = edi;
				edi = null;
				var localResult = result;
				result = null;

				localEdi?.Throw();
				return localResult;
			}

			public void Dispose()
			{
				completed.Dispose();
			}
		}

		Message GetMessage()
		{
			lock (messagePoolLock)
				if (messagePool.Count > 0)
					return messagePool.Pop();

			return new Message(this);
		}

		void QueueMessage(Message message)
		{
			lock (messagesMonitor)
			{
				var exception = messageException;
				exception?.Throw();

				ObjectDisposedException.ThrowIf(threadExited, nameof(ThreadedGraphicsContext));

				messages.Enqueue(message);
				if (messages.Count == 1)
					Monitor.Pulse(messagesMonitor);
			}
		}

		object RunMessage(Message message)
		{
			QueueMessage(message);
			var result = message.Result();
			lock (messagePoolLock)
				messagePool.Push(message);
			return result;
		}

		/// <summary>
		/// Sends a message to the rendering thread.
		/// This method blocks until the message is processed, and returns the result.
		/// </summary>
		public T Send<T>(Func<T> method) where T : class
		{
			if (renderThread == Thread.CurrentThread)
				return method();

			var message = GetMessage();
			message.SetAction(method);
			return (T)RunMessage(message);
		}

		/// <summary>
		/// Sends a message to the rendering thread.
		/// This method blocks until the message is processed, and returns the result.
		/// </summary>
		public T Send<T>(Func<object, T> method, object state) where T : class
		{
			if (renderThread == Thread.CurrentThread)
				return method(state);

			var message = GetMessage();
			message.SetAction(method, state);
			return (T)RunMessage(message);
		}

		/// <summary>
		/// Posts a message to the rendering thread.
		/// This method then returns immediately and does not wait for the message to be processed.
		/// </summary>
		public void Post(Action method)
		{
			if (renderThread == Thread.CurrentThread)
			{
				method();
				return;
			}

			var message = GetMessage();
			message.SetAction(method);
			QueueMessage(message);
		}

		/// <summary>
		/// Posts a message to the rendering thread.
		/// This method then returns immediately and does not wait for the message to be processed.
		/// </summary>
		public void Post(Action<object> method, object state)
		{
			if (renderThread == Thread.CurrentThread)
			{
				method(state);
				return;
			}

			var message = GetMessage();
			message.SetAction(method, state);
			QueueMessage(message);
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;

			// Use a null message to signal the rendering thread to clean up, then wait for it to complete.
			lock (messagesMonitor)
			{
				if (!threadExited)
				{
					messages.Enqueue(null);
					Monitor.Pulse(messagesMonitor);
				}
			}

			if (renderThread.Join(2000))
			{
				lock (messagePoolLock)
				{
					while (messagePool.Count > 0)
						messagePool.Pop().Dispose();
				}
			}
		}

		public string GLVersion => Send(getGLVersion);

		public void Clear()
		{
			// We send the clear even though we could just post it.
			// This ensures all previous messages have been processed before we return.
			// This prevents us from queuing up work faster than it can be processed if rendering is behind.
			Send(doClear);
		}

		public void ClearDepthBuffer()
		{
			Post(doClearDepthBuffer);
		}

		public IFrameBuffer CreateFrameBuffer(Size s)
		{
			return Send(getCreateFrameBuffer, (s, Color.FromArgb(0), true));
		}

		public IFrameBuffer CreateFrameBuffer(Size s, Color clearColor)
		{
			return Send(getCreateFrameBuffer, (s, clearColor, true));
		}

		public IFrameBuffer CreateFrameBuffer(Size s, Color clearColor, bool enableDepthBuffer)
		{
			return Send(getCreateFrameBuffer, (s, clearColor, enableDepthBuffer));
		}

		public IShader CreateShader(IShaderBindings bindings)
		{
			return Send(getCreateShader, bindings);
		}

		public ITexture CreateTexture()
		{
			return Send(getCreateTexture);
		}

		public IVertexBuffer<T> CreateEmptyVertexBuffer<T>(int size) where T : struct
		{
			return (IVertexBuffer<T>)Send(getCreateEmptyVertexBuffer, (size, typeof(T)));
		}

		public IVertexBuffer<T> CreateVertexBuffer<T>(T[] data, bool dynamic = true) where T : struct
		{
			return (IVertexBuffer<T>)Send(getCreateVertexBuffer, ((object)data, dynamic, typeof(T)));
		}

		public IIndexBuffer CreateIndexBuffer(uint[] indices)
		{
			return Send(getCreateIndexBuffer, indices);
		}

		public T[] CreateVertices<T>(int size) where T : struct
		{
			return GetVertices<T>(size);
		}

		public void DisableDepthBuffer()
		{
			Post(doDisableDepthBuffer);
		}

		public void DisableScissor()
		{
			Post(doDisableScissor);
		}

		public void DrawPrimitives(PrimitiveType type, int firstVertex, int numVertices)
		{
			Post(doDrawPrimitives, (type, firstVertex, numVertices));
		}

		public void DrawElements(int numIndices, int offset)
		{
			Post(doDrawElements, (numIndices, offset));
		}

		public void EnableDepthBuffer()
		{
			Post(doEnableDepthBuffer);
		}

		public void SetDepthWrite(bool enabled)
		{
			Post(doSetDepthWrite, enabled);
		}

		public void EnableScissor(int left, int top, int width, int height)
		{
			Post(doEnableScissor, (left, top, width, height));
		}

		public void Present()
		{
			Post(doPresent);
		}

		public void SetBlendMode(BlendMode mode)
		{
			Post(doSetBlendMode, mode);
		}

		public void SetVSyncEnabled(bool enabled)
		{
			Post(doSetVSync, enabled);
		}

		internal void Sync()
		{
			if (disposed || renderThread == Thread.CurrentThread)
				return;

			Send<object>(static () => null);
		}
	}

	sealed class ThreadedFrameBuffer : IFrameBuffer
	{
		readonly ThreadedGraphicsContext device;
		readonly Action bind;
		readonly Action unbind;
		readonly Action dispose;
		readonly Action<object> enableScissor;
		readonly Action disableScissor;

		public ThreadedFrameBuffer(ThreadedGraphicsContext device, IFrameBuffer frameBuffer)
		{
			this.device = device;
			Texture = frameBuffer.Texture;
			bind = frameBuffer.Bind;
			unbind = frameBuffer.Unbind;
			dispose = frameBuffer.Dispose;

			enableScissor = rect => frameBuffer.EnableScissor((Rectangle)rect);
			disableScissor = frameBuffer.DisableScissor;
		}

		public ITexture Texture { get; }

		public void Bind()
		{
			device.Post(bind);
		}

		public void Unbind()
		{
			device.Post(unbind);
		}

		public void EnableScissor(Rectangle rect)
		{
			device.Post(enableScissor, rect);
		}

		public void DisableScissor()
		{
			device.Post(disableScissor);
		}

		public void Dispose()
		{
			device.Post(dispose);
		}
	}

	sealed class ThreadedVertexBuffer<T> : IVertexBuffer<T> where T : struct
	{
		readonly ThreadedGraphicsContext device;
		readonly Action bind;
		readonly Action<object> setData1;
		readonly Action<object> setData2;
		readonly Action dispose;

		public ThreadedVertexBuffer(ThreadedGraphicsContext device, IVertexBuffer<T> vertexBuffer)
		{
			this.device = device;
			bind = vertexBuffer.Bind;
			setData1 = tuple =>
			{
				var t = ((T[], int))tuple;
				try
				{
					vertexBuffer.SetData(t.Item1, t.Item2);
				}
				finally
				{
					device.ReturnVertices(t.Item1);
				}
			};

			setData2 = tuple =>
			{
				var t = ((T[], int, int, int))tuple;
				try
				{
					vertexBuffer.SetData(t.Item1, t.Item2, t.Item3, t.Item4);
				}
				finally
				{
					device.ReturnVertices(t.Item1);
				}
			};

			dispose = vertexBuffer.Dispose;
		}

		public void Bind()
		{
			device.Post(bind);
		}

		public void SetData(T[] vertices, int length)
		{
			var buffer = device.GetVertices<T>(length);
			Array.Copy(vertices, buffer, length);
			device.Post(setData1, (buffer, length));
		}

		/// <summary>
		/// PERF: The vertices array is passed without copying to the render thread. Upon return `vertices` may reference another
		/// array object of at least the same size - containing random values.
		/// </summary>
		public void SetData(ref T[] vertices, int length)
		{
			device.Post(setData1, (vertices, length));
			vertices = device.GetVertices<T>(vertices.Length);
		}

		public void SetData(T[] vertices, int offset, int start, int length)
		{
			ArgumentNullException.ThrowIfNull(vertices);
			if (length <= 0)
				return;

			if (offset < 0 || start < 0 || (long)offset + length > vertices.Length)
				throw new ArgumentOutOfRangeException(nameof(length), $"Vertex buffer upload ({offset}+{length}) exceeds source array length {vertices.Length}.");

			// Split uploads larger than VertexBatchSize into pooled async chunks so terrain/shroud row runs
			// never stall the main thread waiting synchronously on the render thread.
			var batchSize = Math.Max(1, device.VertexBatchSize);
			var remaining = length;
			var srcOffset = offset;
			var dstStart = start;
			while (remaining > 0)
			{
				var chunk = Math.Min(remaining, batchSize);
				var buffer = device.GetVertices<T>(chunk);
				Array.Copy(vertices, srcOffset, buffer, 0, chunk);
				device.Post(setData2, (buffer, 0, dstStart, chunk));
				srcOffset += chunk;
				dstStart += chunk;
				remaining -= chunk;
			}
		}

		public void Dispose()
		{
			device.Post(dispose);
		}
	}

	sealed class ThreadedIndexBuffer : IIndexBuffer
	{
		readonly ThreadedGraphicsContext device;
		readonly Action bind;
		readonly Action dispose;

		public ThreadedIndexBuffer(ThreadedGraphicsContext device, IIndexBuffer indexBuffer)
		{
			this.device = device;
			bind = indexBuffer.Bind;
			dispose = indexBuffer.Dispose;
		}

		public void Bind()
		{
			device.Post(bind);
		}

		public void Dispose()
		{
			device.Post(dispose);
		}
	}

	sealed class ThreadedTexture : ITextureInternal
	{
		readonly ThreadedGraphicsContext device;
		readonly ITextureInternal inner;
		readonly Action<object> setScaleFilter;
		readonly Action<object> setEmpty;
		readonly Func<byte[]> getData;
		readonly Action<object> setData1;
		readonly Func<object, object> setData2;
		readonly Action<object> setSubData1;
		readonly Func<object, object> setSubData2;
		readonly Action<object> setPackedSubData;
		readonly Action<object> setPackedSubDataPooled;
		readonly Func<object, object> setPackedSubDataSync;
		readonly Action<object> setData3;
		readonly Func<object, object> setData4;
		readonly Action<object> setData5;
		readonly Action dispose;
		TextureScaleFilter scaleFilter;
		bool disposePosted;

		public ThreadedTexture(ThreadedGraphicsContext device, ITextureInternal texture)
		{
			this.device = device;
			inner = texture;
			ID = texture.ID;
			scaleFilter = texture.ScaleFilter;
			Size = texture.Size;
			setScaleFilter = value => texture.ScaleFilter = (TextureScaleFilter)value;
			setEmpty = tuple => { var t = ((int, int))tuple; texture.SetEmpty(t.Item1, t.Item2); };
			getData = texture.GetData;
			setData1 = tuple => { var t = ((byte[], int, int))tuple; texture.SetData(t.Item1, t.Item2, t.Item3); };
			setData2 = tuple => { setData1(tuple); return null; };
			setSubData1 = tuple => { var t = ((byte[], int, int, int, int))tuple; texture.SetSubData(t.Item1, t.Item2, t.Item3, t.Item4, t.Item5); };
			setSubData2 = tuple => { setSubData1(tuple); return null; };
			setPackedSubData = tuple => { var t = ((byte[], int, int, int, int))tuple; texture.SetPackedSubData(t.Item1, t.Item2, t.Item3, t.Item4, t.Item5); };
			setPackedSubDataPooled = tuple =>
			{
				var t = ((byte[], int, int, int, int))tuple;
				try
				{
					texture.SetPackedSubData(t.Item1, t.Item2, t.Item3, t.Item4, t.Item5);
				}
				finally
				{
					device.ReturnTextureBuffer(t.Item1);
				}
			};
			setPackedSubDataSync = tuple => { setPackedSubData(tuple); return null; };
			setData3 = tuple => { var t = ((float[], int, int))tuple; texture.SetFloatData(t.Item1, t.Item2, t.Item3); };
			setData4 = tuple => { setData3(tuple); return null; };
			setData5 = rect => texture.SetDataFromReadBuffer((Rectangle)rect);
			dispose = texture.Dispose;
		}

		public uint ID { get; }
		public bool IsDisposed => inner.IsDisposed;

		public TextureScaleFilter ScaleFilter
		{
			get => scaleFilter;

			set
			{
				if (scaleFilter == value)
					return;

				scaleFilter = value;
				device.Post(setScaleFilter, value);
			}
		}

		public Size Size { get; private set; }

		public void SetEmpty(int width, int height)
		{
			Size = new Size(width, height);
			device.Post(setEmpty, (width, height));
		}

		public byte[] GetData()
		{
			return device.Send(getData);
		}

		public void SetData(byte[] colors, int width, int height)
		{
			Size = new Size(width, height);

			// Objects 85000 bytes or more will be directly allocated in the Large Object Heap (LOH).
			// https://docs.microsoft.com/en-us/dotnet/standard/garbage-collection/large-object-heap
			if (colors.Length < 85000)
			{
				// If we are able to create a small array the GC can collect easily, post a message to avoid blocking.
				var temp = new byte[colors.Length];
				Array.Copy(colors, temp, temp.Length);
				device.Post(setData1, (temp, width, height));
			}
			else
			{
				// If the length is large and would result in an array on the Large Object Heap (LOH),
				// send a message and block to avoid LOH allocation as this requires a Gen2 collection.
				device.Send(setData2, (colors, width, height));
			}
		}

		public void SetSubData(byte[] colors, int xoffset, int yoffset, int width, int height)
		{
			ArgumentNullException.ThrowIfNull(colors);
			if (width <= 0 || height <= 0)
				return;

			// Pack sub-rectangle uploads into pooled <85 KB horizontal strips and Post asynchronously
			// so radar updates, palette animations, font glyphs, and video frames never stall the main thread
			// waiting synchronously on the render thread or trigger Large Object Heap allocations.
			var rowBytesLong = 4L * width;
			if (rowBytesLong <= ThreadedGraphicsContext.TextureUploadChunkSize && Size.Width > 0 && xoffset >= 0 && yoffset >= 0 &&
				xoffset + width <= Size.Width && yoffset + height <= Size.Height &&
				colors.Length >= 4L * ((long)(yoffset + height - 1) * Size.Width + xoffset + width))
			{
				var rowBytes = (int)rowBytesLong;
				var rowsPerChunk = Math.Max(1, ThreadedGraphicsContext.TextureUploadChunkSize / rowBytes);
				var srcStride = 4 * Size.Width;
				for (var row = 0; row < height; row += rowsPerChunk)
				{
					var chunkRows = Math.Min(rowsPerChunk, height - row);
					var packed = device.GetTextureBuffer();
					var srcOffset = (yoffset + row) * srcStride + 4 * xoffset;
					if (width == Size.Width && xoffset == 0)
						Buffer.BlockCopy(colors, srcOffset, packed, 0, chunkRows * rowBytes);
					else
					{
						for (var r = 0; r < chunkRows; r++)
							Buffer.BlockCopy(colors, srcOffset + r * srcStride, packed, r * rowBytes, rowBytes);
					}

					device.Post(setPackedSubDataPooled, (packed, xoffset, yoffset + row, width, chunkRows));
				}

				return;
			}

			if (colors.Length < 85000)
			{
				var temp = new byte[colors.Length];
				Array.Copy(colors, temp, temp.Length);
				device.Post(setSubData1, (temp, xoffset, yoffset, width, height));
			}
			else
			{
				// Large updates avoid LOH allocations by blocking until uploaded.
				device.Send(setSubData2, (colors, xoffset, yoffset, width, height));
			}
		}

		public void SetPackedSubData(byte[] packedColors, int xoffset, int yoffset, int width, int height)
		{
			ArgumentNullException.ThrowIfNull(packedColors);
			if (width <= 0 || height <= 0)
				return;

			var rowBytesLong = 4L * width;
			var totalBytes = rowBytesLong * height;
			if (rowBytesLong <= ThreadedGraphicsContext.TextureUploadChunkSize && packedColors.Length >= totalBytes)
			{
				var rowBytes = (int)rowBytesLong;
				var rowsPerChunk = Math.Max(1, ThreadedGraphicsContext.TextureUploadChunkSize / rowBytes);
				for (var row = 0; row < height; row += rowsPerChunk)
				{
					var chunkRows = Math.Min(rowsPerChunk, height - row);
					var packed = device.GetTextureBuffer();
					Buffer.BlockCopy(packedColors, row * rowBytes, packed, 0, chunkRows * rowBytes);
					device.Post(setPackedSubDataPooled, (packed, xoffset, yoffset + row, width, chunkRows));
				}

				return;
			}

			if (packedColors.Length < 85000)
			{
				var temp = new byte[packedColors.Length];
				Array.Copy(packedColors, temp, temp.Length);
				device.Post(setPackedSubData, (temp, xoffset, yoffset, width, height));
			}
			else
				device.Send(setPackedSubDataSync, (packedColors, xoffset, yoffset, width, height));
		}

		public void SetFloatData(float[] data, int width, int height)
		{
			Size = new Size(width, height);

			// Objects 85000 bytes or more will be directly allocated in the Large Object Heap (LOH).
			// https://docs.microsoft.com/en-us/dotnet/standard/garbage-collection/large-object-heap
			if (data.Length < 21250)
			{
				// If we are able to create a small array the GC can collect easily, post a message to avoid blocking.
				var temp = new float[data.Length];
				Array.Copy(data, temp, temp.Length);
				device.Post(setData3, (temp, width, height));
			}
			else
			{
				// If the length is large and would result in an array on the Large Object Heap (LOH),
				// send a message and block to avoid LOH allocation as this requires a Gen2 collection.
				device.Send(setData4, (data, width, height));
			}
		}

		public void SetDataFromReadBuffer(Rectangle rect)
		{
			Size = new Size(rect.Width, rect.Height);
			device.Post(setData5, rect);
		}

		public void Dispose()
		{
			if (disposePosted)
				return;

			disposePosted = true;
			device.Post(dispose);
		}
	}

	sealed class ThreadedShader : IShader
	{
		readonly ThreadedGraphicsContext device;
		readonly Action prepareRender;
		readonly Action<object> setBool;
		readonly Action<object> setMatrix;
		readonly Action<object> setMatrix4x4;
		readonly Action<object> setTexture;
		readonly Action<object> setVec1;
		readonly Action<object> setVec2;
		readonly Action<object> setVec3;
		readonly Action<object> setVec4;
		readonly Action<object> setVec5;
		readonly Action bind;

		public ThreadedShader(ThreadedGraphicsContext device, IShader shader)
		{
			this.device = device;
			bind = shader.Bind;
			prepareRender = shader.PrepareRender;
			setBool = tuple => { var t = ((string, bool))tuple; shader.SetBool(t.Item1, t.Item2); };
			setMatrix = tuple => { var t = ((string, float[]))tuple; shader.SetMatrix(t.Item1, t.Item2); };
			setMatrix4x4 = tuple => { var t = ((string, Matrix4x4))tuple; shader.SetMatrix(t.Item1, t.Item2); };
			setTexture = tuple => { var t = ((string, ITexture))tuple; shader.SetTexture(t.Item1, t.Item2); };
			setVec1 = tuple => { var t = ((string, float))tuple; shader.SetVec(t.Item1, t.Item2); };
			setVec2 = tuple => { var t = ((string, ReadOnlyMemory<float>, int))tuple; shader.SetVec(t.Item1, t.Item2, t.Item3); };
			setVec3 = tuple => { var t = ((string, float, float))tuple; shader.SetVec(t.Item1, t.Item2, t.Item3); };
			setVec4 = tuple => { var t = ((string, float, float, float))tuple; shader.SetVec(t.Item1, t.Item2, t.Item3, t.Item4); };
			setVec5 = tuple => { var t = ((string, float, float, float, float))tuple; shader.SetVec(t.Item1, t.Item2, t.Item3, t.Item4, t.Item5); };
		}

		public void Bind()
		{
			device.Post(bind);
		}

		public void PrepareRender()
		{
			device.Post(prepareRender);
		}

		public void SetBool(string name, bool value)
		{
			device.Post(setBool, (name, value));
		}

		public void SetMatrix(string param, float[] mtx)
		{
			device.Post(setMatrix, (param, mtx));
		}

		public void SetMatrix(string param, in Matrix4x4 mtx)
		{
			device.Post(setMatrix4x4, (param, mtx));
		}

		public void SetTexture(string param, ITexture texture)
		{
			device.Post(setTexture, (param, texture));
		}

		public void SetVec(string name, float x)
		{
			device.Post(setVec1, (name, x));
		}

		public void SetVec(string name, ReadOnlyMemory<float> vec, int length)
		{
			device.Post(setVec2, (name, vec, length));
		}

		public void SetVec(string name, float x, float y)
		{
			device.Post(setVec3, (name, x, y));
		}

		public void SetVec(string name, float x, float y, float z)
		{
			device.Post(setVec4, (name, x, y, z));
		}

		public void SetVec(string name, float x, float y, float z, float w)
		{
			device.Post(setVec5, (name, x, y, z, w));
		}
	}
}
