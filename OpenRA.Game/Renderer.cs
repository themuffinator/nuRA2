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
using System.Threading;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Support;

namespace OpenRA
{
	public sealed class Renderer : IDisposable
	{
		enum RenderType { None, World, UI }

		public SpriteRenderer WorldSpriteRenderer { get; }
		public RgbaSpriteRenderer WorldRgbaSpriteRenderer { get; }
		public RgbaColorRenderer WorldRgbaColorRenderer { get; }
		public SmoothShroudRenderer SmoothShroudRenderer { get; }
		readonly WorldAntiAliasingRenderer worldAntiAliasingRenderer;
		public IRenderer[] WorldRenderers = [];
		public RgbaColorRenderer RgbaColorRenderer { get; }
		public SpriteRenderer SpriteRenderer { get; }
		public RgbaSpriteRenderer RgbaSpriteRenderer { get; }

		public bool WindowHasInputFocus => Window.HasInputFocus;
		public bool WindowIsSuspended => Window.IsSuspended;

		public IReadOnlyDictionary<string, SpriteFont> Fonts;

		internal IPlatformWindow Window { get; }
		internal IGraphicsContext Context { get; }

		internal int TempVertexBufferSize { get; }
		internal int TempIndexBufferSize { get; }

		readonly IVertexBuffer<Vertex> tempVertexBuffer;
		readonly IIndexBuffer quadIndexBuffer;
		readonly Stack<Rectangle> scissorState = [];
		readonly ITexture bufferSnapshot;

		IFrameBuffer screenBuffer;
		Sprite screenSprite;

		IFrameBuffer worldBuffer;
		Sheet worldSheet;
		Sprite worldSprite;
		Size lastMaximumViewportSize;
		Size lastWorldViewportSize;

		public Size WorldFrameBufferSize => worldSheet.Size;
		public int WorldDownscaleFactor { get; private set; } = 1;

		/// <summary>
		/// Copies and returns the currently rendered state as a temporary texture.
		/// </summary>
		public ITexture GetRenderBufferSnapshot()
		{
			var size = renderType == RenderType.World
				? worldSheet.Size
				: (screenBuffer?.Texture.Size ?? new Size(Math.Max(1, Window.SurfaceSize.Width), Math.Max(1, Window.SurfaceSize.Height)).NextPowerOf2());
			bufferSnapshot.SetDataFromReadBuffer(new Rectangle(int2.Zero, size));
			return bufferSnapshot;
		}

		SheetBuilder fontSheetBuilder;
		int fontSheetSize;
		Action<float, float, float, float> windowScaleChangedHandler;
		Action<Size, Size> windowSizeChangedHandler;
		readonly IPlatform platform;

		public event Action<Size, Size> OnWindowSizeChanged = (oldEffective, newEffective) => { };

		float depthMargin;

		Vector2 lastBufferSize = new(-1, -1);

		Rectangle lastWorldViewport;
		Vector2 lastViewportLocation;
		ITexture currentPaletteTexture;
		int currentPaletteHeight = 0;
		IBatchRenderer currentBatchRenderer;
		RenderType renderType = RenderType.None;

		public Renderer(IPlatform platform, GraphicSettings graphicSettings, int vertexBatchSize)
		{
			this.platform = platform;
			var resolution = GetResolution(graphicSettings);

			TempVertexBufferSize = vertexBatchSize - vertexBatchSize % 4;
			TempIndexBufferSize = TempVertexBufferSize / 4 * 6;

			Window = platform.CreateWindow(new Size(resolution.Width, resolution.Height),
				graphicSettings.Mode, graphicSettings.UIScale, TempVertexBufferSize, TempIndexBufferSize,
				graphicSettings.VideoDisplay, graphicSettings.GLProfile, graphicSettings.DisplayController);

			Context = Window.Context;

			tempVertexBuffer = Context.CreateEmptyVertexBuffer<Vertex>(TempVertexBufferSize);
			quadIndexBuffer = Context.CreateIndexBuffer(Util.CreateQuadIndices(TempIndexBufferSize / 6));

			var combinedBindings = new CombinedShaderBindings();
			WorldSpriteRenderer = new SpriteRenderer(this, tempVertexBuffer, quadIndexBuffer, Context.CreateShader(combinedBindings));
			WorldRgbaSpriteRenderer = new RgbaSpriteRenderer(WorldSpriteRenderer);
			WorldRgbaColorRenderer = new RgbaColorRenderer(WorldSpriteRenderer);
			SmoothShroudRenderer = new SmoothShroudRenderer(this);
			worldAntiAliasingRenderer = new WorldAntiAliasingRenderer(this);
			SpriteRenderer = new SpriteRenderer(this, tempVertexBuffer, quadIndexBuffer, Context.CreateShader(combinedBindings));
			RgbaSpriteRenderer = new RgbaSpriteRenderer(SpriteRenderer);
			RgbaColorRenderer = new RgbaColorRenderer(SpriteRenderer);

			bufferSnapshot = Context.CreateTexture();

			windowSizeChangedHandler = (oldEffective, newEffective) =>
			{
				lastBufferSize = new(-1, -1);
				Game.RunAfterTick(() =>
				{
					if (disposed)
						return;

					if (lastMaximumViewportSize.Width > 0 && lastMaximumViewportSize.Height > 0)
						SetMaximumViewportSize(lastMaximumViewportSize);

					Widgets.Ui.RecalculateLayout();
					OnWindowSizeChanged(oldEffective, newEffective);
				});
			};
			Window.OnWindowSizeChanged += windowSizeChangedHandler;
		}

		static Size GetResolution(GraphicSettings graphicsSettings)
		{
			var size = (graphicsSettings.Mode == WindowMode.Windowed)
				? graphicsSettings.WindowedSize
				: graphicsSettings.FullscreenSize;
			return new Size(size.X, size.Y);
		}

		public void SetUIScale(float scale)
		{
			Window.SetScaleModifier(scale);
		}

		public bool SetDisplayMode(WindowMode windowMode, int2 windowedSize, int2 fullscreenSize, int videoDisplay)
		{
			var size = windowMode == WindowMode.Windowed
				? new Size(windowedSize.X, windowedSize.Y)
				: new Size(fullscreenSize.X, fullscreenSize.Y);
			if (!Window.SetDisplayMode(windowMode, size, videoDisplay))
				return false;

			lastBufferSize = new(-1, -1);
			return true;
		}

		public void InitializeFonts(ModData modData)
		{
			if (windowScaleChangedHandler != null)
			{
				Window.OnWindowScaleChanged -= windowScaleChangedHandler;
				windowScaleChangedHandler = null;
			}

			if (Fonts != null)
				foreach (var font in Fonts.Values)
					font.Dispose();
			using (new PerfTimer("SpriteFonts"))
			{
				fontSheetBuilder?.Dispose();
				fontSheetSize = modData.Manifest.RendererConstants.FontSheetSize;
				fontSheetBuilder = new SheetBuilder(SheetType.BGRA, fontSheetSize);
				Fonts = modData.GetOrCreate<Fonts>().FontList.ToDictionary(x => x.Key,
					x =>
					{
						using var fontStream = modData.DefaultFileSystem.Open(x.Value.Font);
						return new SpriteFont(
							platform, x.Value.Font, fontStream.ReadAllBytes(),
							x.Value.Size, x.Value.Ascender, Window.EffectiveWindowScale, fontSheetBuilder);
					});
			}

			windowScaleChangedHandler = (oldNative, oldEffective, newNative, newEffective) =>
			{
				Game.RunAfterTick(() =>
				{
					if (disposed)
						return;

					// Recalculate downscaling factor for the new window scale
					if (lastMaximumViewportSize.Width > 0 && lastMaximumViewportSize.Height > 0)
						SetMaximumViewportSize(lastMaximumViewportSize);

					ChromeProvider.SetDPIScale(newEffective);

					if (Fonts != null)
					{
						var oldBuilder = fontSheetBuilder;
						fontSheetBuilder = new SheetBuilder(SheetType.BGRA, fontSheetSize);
						foreach (var f in Fonts)
							f.Value.SetScale(newEffective, fontSheetBuilder);
						oldBuilder?.Dispose();
					}
				});
			};
			Window.OnWindowScaleChanged += windowScaleChangedHandler;
		}

		public void SetDepthMargin(float depthMargin)
		{
			this.depthMargin = depthMargin;
		}

		void BeginFrame()
		{
			Context.Clear();

			var surfaceSize = Window.SurfaceSize;
			var clampedSurfaceSize = new Size(Math.Max(1, surfaceSize.Width), Math.Max(1, surfaceSize.Height));
			var surfaceBufferSize = clampedSurfaceSize.NextPowerOf2();

			if (screenSprite == null || screenSprite.Sheet.Size != surfaceBufferSize)
			{
				screenBuffer?.Dispose();

				// Render the screen into a frame buffer to simplify reading back screenshots
				screenBuffer = Context.CreateFrameBuffer(surfaceBufferSize, Color.FromArgb(0xFF, 0, 0, 0));
			}

			if (screenSprite == null || clampedSurfaceSize.Width != screenSprite.Bounds.Width || -clampedSurfaceSize.Height != screenSprite.Bounds.Height)
			{
				var screenSheet = new Sheet(SheetType.BGRA, screenBuffer.Texture);

				// Flip sprite in Y to match OpenGL's bottom-left origin
				var screenBounds = Rectangle.FromLTRB(0, clampedSurfaceSize.Height, clampedSurfaceSize.Width, 0);
				screenSprite = new Sprite(screenSheet, screenBounds, TextureChannel.RGBA);
			}

			// In HiDPI windows we follow Apple's convention of defining window coordinates as for standard resolution windows
			// but to have a higher resolution backing surface with more than 1 texture pixel per viewport pixel.
			// We must convert the surface buffer size to a viewport size - in general this is NOT just the window size
			// rounded to the next power of two, as the NextPowerOf2 calculation is done in the surface pixel coordinates
			var scale = Window.EffectiveWindowScale;
			var bufferSize = new Vector2(surfaceBufferSize.Width / scale, surfaceBufferSize.Height / scale);
			if (lastBufferSize != bufferSize)
			{
				SpriteRenderer.SetViewportParams(bufferSize, 1, 0f, int2.Zero);
				lastBufferSize = bufferSize;
			}
		}

		public void SetMaximumViewportSize(Size size)
		{
			// Aim to render the world into a framebuffer at 1:1 scaling which is then up/downscaled using a custom
			// filter to provide crisp scaling and avoid rendering glitches when the depth buffer is used and samples don't match.
			// This approach does not scale well to large sizes, first saturating GPU fill rate and then crashing when
			// reaching the framebuffer size limits (typically 16k). We therefore clamp the maximum framebuffer size to
			// twice the window surface size, which strikes a reasonable balance between rendering quality and performance.
			// Mods that use the depth buffer must instead limit their artwork resolution or maximum zoom-out levels.
			Size worldBufferSize;
			if (depthMargin == 0)
			{
				var surfaceSize = Window.SurfaceSize;
				var maxWidth = Math.Max(1, Math.Min(size.Width, 2 * Math.Max(1, surfaceSize.Width)));
				var maxHeight = Math.Max(1, Math.Min(size.Height, 2 * Math.Max(1, surfaceSize.Height)));
				worldBufferSize = new Size(maxWidth, maxHeight).NextPowerOf2();
			}
			else
				worldBufferSize = new Size(Math.Max(1, size.Width), Math.Max(1, size.Height)).NextPowerOf2();

			if (worldSprite == null || worldSheet.Size != worldBufferSize)
			{
				worldBuffer?.Dispose();

				// If enableWorldFrameBufferDownscale and the world is more than twice the size of the final output size do we allow it to be downsampled!
				worldBuffer = Context.CreateFrameBuffer(worldBufferSize);

				// Pixel art scaling mode is a customized bilinear sampling
				worldBuffer.Texture.ScaleFilter = TextureScaleFilter.Linear;
				worldSheet = new Sheet(SheetType.BGRA, worldBuffer.Texture);

				// Invalidate cached state to force a shader update
				lastWorldViewport = Rectangle.Empty;
				worldSprite = null;
			}

			lastMaximumViewportSize = size;
		}

		public void BeginWorld(Vector2 viewportLocation, Size viewportSize)
		{
			if (renderType != RenderType.None)
				throw new InvalidOperationException($"BeginWorld called with renderType = {renderType}, expected RenderType.None.");

			BeginFrame();

			if (worldSheet == null)
				throw new InvalidOperationException("BeginWorld called before SetMaximumViewportSize has been set.");

			var centerLocation = int2.FromVector(viewportLocation);
			if (worldSprite == null || viewportSize != lastWorldViewportSize || viewportLocation != lastViewportLocation)
			{
				lastViewportLocation = viewportLocation;
				lastWorldViewportSize = viewportSize;

				// Downscale world rendering if needed to fit within the framebuffer
				var vw = Math.Max(1, viewportSize.Width);
				var vh = Math.Max(1, viewportSize.Height);
				var bw = Math.Max(1, worldSheet.Size.Width);
				var bh = Math.Max(1, worldSheet.Size.Height);
				WorldDownscaleFactor = 1;
				while (vw / WorldDownscaleFactor > bw || vh / WorldDownscaleFactor > bh)
					WorldDownscaleFactor++;

				// We need to add 1 to scroll in order to handle interpixel 0-0.99 fractionalOffset.
				var scaledW = Math.Max(1, vw / WorldDownscaleFactor);
				var scaledH = Math.Max(1, vh / WorldDownscaleFactor);
				var s = new Size(Math.Min(bw, scaledW + 1), Math.Min(bh, scaledH + 1));
				var fractionalOffset = centerLocation.ToVector2() - viewportLocation;

				// If scaling by an integer factor (including 1:1) we must round the offset
				// to an integer number of screen-space pixels to preserve sharp pixel edges
				var renderScale = screenSprite.Size.X / Math.Max(1f, s.Width - 1f);
				if (float.IsInteger(renderScale))
					fractionalOffset = Vector2.Round(fractionalOffset * renderScale) / renderScale;

				worldSprite = new Sprite(worldSheet, new Rectangle(int2.Zero, s), 0, fractionalOffset.AsVector3(), TextureChannel.RGBA);
			}

			worldBuffer.Bind();
			var rect = new Rectangle(centerLocation, viewportSize);
			if (lastWorldViewport != rect)
			{
				var topLeft = centerLocation - viewportSize.ToInt2() / 2;
				WorldSpriteRenderer.SetViewportParams(worldSheet.Size, WorldDownscaleFactor, depthMargin, topLeft);
				lastWorldViewport = rect;
			}

			renderType = RenderType.World;
		}

		public void BeginUI()
		{
			if (renderType == RenderType.World)
			{
				// Complete world rendering
				Flush();
				worldBuffer.Unbind();

				// Render the world buffer into the UI buffer (with optional world-space anti-aliasing)
				var aaMode = Game.Settings?.Graphics?.AntiAliasing ?? AntiAliasingMode.Off;
				if (!worldAntiAliasingRenderer.Draw(aaMode, worldBuffer, worldSprite, screenBuffer, screenSprite))
				{
					screenBuffer.Bind();

					var scale = Window.EffectiveWindowScale;

					// We added 1 to worldSprite now we need to subtract.
					var bufferScale = new Vector3(
						screenSprite.Bounds.Width / scale / Math.Max(1f, worldSprite.Size.X - 1),
						-screenSprite.Bounds.Height / scale / Math.Max(1f, worldSprite.Size.Y - 1),
						1f);

					SpriteRenderer.EnablePixelArtScaling(true);
					RgbaSpriteRenderer.DrawSprite(worldSprite, Vector3.Zero, bufferScale);
					Flush();
					SpriteRenderer.EnablePixelArtScaling(false);
				}
			}
			else
			{
				// World rendering was skipped
				BeginFrame();
				screenBuffer.Bind();
			}

			renderType = RenderType.UI;
		}

		public void SetPalette(HardwarePalette palette)
		{
			// Note: palette.Texture and palette.ColorShifts are updated at the same time
			// so we only need to check one of the two to know whether we must update the textures
			// also compare heights in case new palettes have been added
			if (palette.Texture == currentPaletteTexture && palette.Height == currentPaletteHeight)
				return;

			Flush();
			currentPaletteTexture = palette.Texture;
			currentPaletteHeight = palette.Height;

			SpriteRenderer.SetPalette(palette);
			WorldSpriteRenderer.SetPalette(palette);

			foreach (var r in WorldRenderers)
				r.SetPalette(palette);
		}

		public void EndFrame(IInputHandler inputHandler)
		{
			if (renderType != RenderType.UI)
				throw new InvalidOperationException($"EndFrame called with renderType = {renderType}, expected RenderType.UI.");

			Flush();

			screenBuffer.Unbind();

			// Render the compositor buffers to the screen
			// HACK / PERF: Fudge the coordinates to cover the actual window while keeping the buffer viewport parameters
			// This saves us two redundant (and expensive) SetViewportParams each frame
			RgbaSpriteRenderer.DrawSprite(screenSprite, new Vector3(0, lastBufferSize.Y, 0),
				new Vector3(lastBufferSize.X / screenSprite.Size.X, -lastBufferSize.Y / screenSprite.Size.Y, 1f));
			Flush();

			Window.PumpInput(inputHandler);
			Context.Present();

			renderType = RenderType.None;
		}

		public void DrawBatch<T>(IVertexBuffer<T> vertices, IShader shader,
			int firstVertex, int numVertices, PrimitiveType type)
			where T : struct
		{
			vertices.Bind();
			shader.Bind();
			Context.DrawPrimitives(type, firstVertex, numVertices);
			PerfHistory.Increment("batches", 1);
		}

		public void DrawBoundPrimitives(int firstVertex, int numVertices, PrimitiveType type)
		{
			Context.DrawPrimitives(type, firstVertex, numVertices);
			PerfHistory.Increment("batches", 1);
		}

		public void DrawQuadBatch<T>(IVertexBuffer<T> vertices, IIndexBuffer indices, IShader shader, int numIndices, int start)
			where T : struct
		{
			vertices.Bind();
			indices.Bind();
			shader.Bind();
			Context.DrawElements(numIndices, start);
			PerfHistory.Increment("batches", 1);
		}

		public void Flush()
		{
			CurrentBatchRenderer = null;
		}

		public Size Resolution => Window.EffectiveWindowSize;
		public Size NativeResolution => Window.NativeWindowSize;
		public Size SurfaceSize => Window.SurfaceSize;
		public float WindowScale => Window.EffectiveWindowScale;
		public float NativeWindowScale => Window.NativeWindowScale;
		public GLProfile GLProfile => Window.GLProfile;
		public GLProfile[] SupportedGLProfiles => Window.SupportedGLProfiles;
		public DisplayController[] AvailableDisplayControllers => Window.AvailableDisplayControllers;
		public string ActiveDisplayController => Window.ActiveDisplayController;

		public interface IBatchRenderer { void Flush(); }

		public IBatchRenderer CurrentBatchRenderer
		{
			get => currentBatchRenderer;

			set
			{
				if (currentBatchRenderer == value)
					return;
				currentBatchRenderer?.Flush();
				currentBatchRenderer = value;
			}
		}

		public ITexture CreateTexture()
		{
			return Context.CreateTexture();
		}

		public IFrameBuffer CreateFrameBuffer(Size s)
		{
			return Context.CreateFrameBuffer(s);
		}

		public IFrameBuffer CreateFrameBuffer(Size s, Color clearColor, bool enableDepthBuffer)
		{
			return Context.CreateFrameBuffer(s, clearColor, enableDepthBuffer);
		}

		public IShader CreateShader(IShaderBindings bindings)
		{
			return Context.CreateShader(bindings);
		}

		public IVertexBuffer<T> CreateVertexBuffer<T>(T[] data, bool dynamic) where T : struct
		{
			return Context.CreateVertexBuffer(data, dynamic);
		}

		public void EnableScissor(Rectangle rect)
		{
			// Must remain inside the current scissor rect
			if (scissorState.Count > 0)
				rect = Rectangle.Intersect(rect, scissorState.Peek());

			Flush();

			if (renderType == RenderType.World)
			{
				var r = Rectangle.FromLTRB(
					rect.Left / WorldDownscaleFactor,
					rect.Top / WorldDownscaleFactor,
					(rect.Right + WorldDownscaleFactor - 1) / WorldDownscaleFactor,
					(rect.Bottom + WorldDownscaleFactor - 1) / WorldDownscaleFactor);
				worldBuffer.EnableScissor(r);
			}
			else
				Context.EnableScissor(rect.X, rect.Y, rect.Width, rect.Height);

			scissorState.Push(rect);
		}

		public void DisableScissor()
		{
			scissorState.Pop();
			Flush();

			if (renderType == RenderType.World)
			{
				// Restore previous scissor rect
				if (scissorState.Count > 0)
				{
					var rect = scissorState.Peek();
					var r = Rectangle.FromLTRB(
						rect.Left / WorldDownscaleFactor,
						rect.Top / WorldDownscaleFactor,
						(rect.Right + WorldDownscaleFactor - 1) / WorldDownscaleFactor,
						(rect.Bottom + WorldDownscaleFactor - 1) / WorldDownscaleFactor);
					worldBuffer.EnableScissor(r);
				}
				else
					worldBuffer.DisableScissor();
			}
			else
			{
				// Restore previous scissor rect
				if (scissorState.Count > 0)
				{
					var rect = scissorState.Peek();
					Context.EnableScissor(rect.X, rect.Y, rect.Width, rect.Height);
				}
				else
					Context.DisableScissor();
			}
		}

		public void EnableDepthBuffer()
		{
			Flush();
			Context.EnableDepthBuffer();
		}

		public void DisableDepthBuffer()
		{
			Flush();
			Context.DisableDepthBuffer();
		}

		public void ClearDepthBuffer()
		{
			Flush();
			Context.ClearDepthBuffer();
		}

		public void EnableAntialiasingFilter()
		{
			if (renderType != RenderType.UI)
				throw new InvalidOperationException($"EndFrame called with renderType = {renderType}, expected RenderType.UI.");

			Flush();
			SpriteRenderer.EnablePixelArtScaling(true);
		}

		public void DisableAntialiasingFilter()
		{
			if (renderType != RenderType.UI)
				throw new InvalidOperationException($"EndFrame called with renderType = {renderType}, expected RenderType.UI.");

			Flush();
			SpriteRenderer.EnablePixelArtScaling(false);
		}

		public void GrabWindowMouseFocus()
		{
			Window.GrabWindowMouseFocus();
		}

		public void ReleaseWindowMouseFocus()
		{
			Window.ReleaseWindowMouseFocus();
		}

		int pendingScreenshots;
		readonly ManualResetEventSlim screenshotsIdle = new(true);
		bool disposed;

		public void SaveScreenshot(string path)
		{
			if (disposed || screenBuffer == null || screenSprite == null)
				return;

			// Pull the data from the Texture directly to prevent the sheet from buffering it
			var src = screenBuffer.Texture.GetData();
			var srcWidth = screenSprite.Sheet.Size.Width;
			var destWidth = screenSprite.Bounds.Width;
			var destHeight = -screenSprite.Bounds.Height;
			if (destWidth <= 0 || destHeight <= 0)
				return;

			Interlocked.Increment(ref pendingScreenshots);
			screenshotsIdle.Reset();

			ThreadPool.QueueUserWorkItem(_ =>
			{
				try
				{
					// Extract the screen rect from the (larger) backing surface
					var dest = new byte[4 * destWidth * destHeight];
					for (var y = 0; y < destHeight; y++)
						Array.Copy(src, 4 * y * srcWidth, dest, 4 * y * destWidth, 4 * destWidth);

					new Png(dest, SpriteFrameType.Bgra32, destWidth, destHeight).Save(path);
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"Failed to save screenshot '{path}': {ex}");
				}
				finally
				{
					if (Interlocked.Decrement(ref pendingScreenshots) == 0)
						screenshotsIdle.Set();
				}
			});
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;

			screenshotsIdle.Wait(2000);
			screenshotsIdle.Dispose();

			if (windowScaleChangedHandler != null)
			{
				Window.OnWindowScaleChanged -= windowScaleChangedHandler;
				windowScaleChangedHandler = null;
			}

			if (windowSizeChangedHandler != null)
			{
				Window.OnWindowSizeChanged -= windowSizeChangedHandler;
				windowSizeChangedHandler = null;
			}

			worldAntiAliasingRenderer?.Dispose();
			WorldSpriteRenderer?.Dispose();
			SpriteRenderer?.Dispose();
			worldBuffer?.Dispose();
			screenBuffer?.Dispose();
			bufferSnapshot?.Dispose();
			SmoothShroudRenderer?.Dispose();
			tempVertexBuffer?.Dispose();
			quadIndexBuffer?.Dispose();
			fontSheetBuilder?.Dispose();
			if (Fonts != null)
				foreach (var font in Fonts.Values)
					font.Dispose();
			Window?.Dispose();
		}

		public void SetVSyncEnabled(bool enabled)
		{
			Window.Context.SetVSyncEnabled(enabled);
		}

		public string GetClipboardText()
		{
			return Window.GetClipboardText();
		}

		public bool SetClipboardText(string text)
		{
			return Window.SetClipboardText(text);
		}

		public bool TryOpenUrl(string url)
		{
			return Window.TryOpenUrl(url);
		}

		public string GLVersion => Context.GLVersion;

		public int DisplayCount => Window.DisplayCount;

		public int CurrentDisplay => Window.CurrentDisplay;
	}
}
