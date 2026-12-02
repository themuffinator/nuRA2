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
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using OpenRA.Primitives;
using SDL2;

namespace OpenRA.Platforms.Default
{
	sealed class Sdl2PlatformWindow : ThreadAffine, IPlatformWindow
	{
		readonly Sdl2Input input;

		public IGraphicsContext Context { get; }

		readonly IntPtr window;
		bool disposed;

		readonly Lock syncObject = new();
		Size windowSize;
		Size surfaceSize;
		float windowScale = 1f;
		int2? lockedMousePosition;
		bool relativeMouseModeActive;
		float scaleModifier;
		WindowMode currentWindowMode;
		readonly GLProfile profile;
		readonly GLProfile[] supportedProfiles;
		readonly DisplayController[] availableDisplayControllers;

		internal readonly DisplayControllerInfo SelectedDisplayController;
		internal readonly bool UseAngleEgl;

		internal IntPtr Window
		{
			get
			{
				lock (syncObject)
					return window;
			}
		}

		public Size NativeWindowSize
		{
			get
			{
				lock (syncObject)
					return windowSize;
			}
		}

		public Size EffectiveWindowSize
		{
			get
			{
				lock (syncObject)
					return new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
			}
		}

		public float NativeWindowScale
		{
			get
			{
				lock (syncObject)
					return windowScale;
			}
		}

		public float EffectiveWindowScale
		{
			get
			{
				lock (syncObject)
					return windowScale * scaleModifier;
			}
		}

		public Size SurfaceSize
		{
			get
			{
				lock (syncObject)
					return surfaceSize;
			}
		}

		public int CurrentDisplay => SDL.SDL_GetWindowDisplayIndex(window);

		public int DisplayCount => SDL.SDL_GetNumVideoDisplays();

		public bool HasInputFocus { get; internal set; }

		public bool IsSuspended { get; internal set; }

		public GLProfile GLProfile
		{
			get
			{
				lock (syncObject)
					return profile;
			}
		}

		public GLProfile[] SupportedGLProfiles
		{
			get
			{
				lock (syncObject)
					return supportedProfiles;
			}
		}

		public DisplayController[] AvailableDisplayControllers
		{
			get
			{
				lock (syncObject)
					return availableDisplayControllers;
			}
		}

		public string ActiveDisplayController => SelectedDisplayController?.Descriptor.Id;

		public event Action<float, float, float, float> OnWindowScaleChanged = (oldNative, oldEffective, newNative, newEffective) => { };
		public event Action<Size, Size> OnWindowSizeChanged = (oldEffective, newEffective) => { };

		[DllImport("user32.dll")]
		static extern bool SetProcessDPIAware();

		[DllImport("libX11")]
		static extern IntPtr XInternAtom(IntPtr display, string atom_name, bool only_if_exists);

		[DllImport("libX11", CharSet = CharSet.Ansi)]
		static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, IntPtr mode, string data, int elements);

		[DllImport("libX11")]
		static extern IntPtr XFlush(IntPtr display);

		public Sdl2PlatformWindow(Size requestEffectiveWindowSize, WindowMode windowMode,
			float scaleModifier, int vertexBatchSize, int indexBatchSize, int videoDisplay, GLProfile requestProfile,
			string requestDisplayController = null)
		{
			// Lock the Window/Surface properties until initialization is complete
			lock (syncObject)
			{
				this.scaleModifier = float.IsFinite(scaleModifier) && scaleModifier > 0f ? scaleModifier : 1f;
				currentWindowMode = windowMode;

				// Disable legacy scaling on Windows
				if (Platform.CurrentPlatform == PlatformType.Windows)
					SetProcessDPIAware();

				var discoveredControllers = DisplayControllerManager.EnumerateControllers();
				availableDisplayControllers = discoveredControllers.Select(c => c.Descriptor).ToArray();
				SelectedDisplayController = DisplayControllerManager.ResolveSelection(discoveredControllers, requestDisplayController);
				if (SelectedDisplayController != null)
				{
					Console.WriteLine($"Using display controller: {SelectedDisplayController.Descriptor.Name}");
					DisplayControllerManager.ApplyLinuxEnvironmentSelection(SelectedDisplayController);
				}

				var canUseDirectAngleEgl = Platform.CurrentPlatform == PlatformType.Windows &&
					SelectedDisplayController?.Candidate.HasLuid == true;

				// Decide which OpenGL profile to use.
				// Prefer standard GL over GLES provided by the native driver
				var testProfiles = new List<GLProfile> { GLProfile.ANGLE, GLProfile.Modern, GLProfile.Embedded };
				var errorLog = new List<string>();
				supportedProfiles = testProfiles
					.Where(p => p == GLProfile.ANGLE && canUseDirectAngleEgl
						? AngleEglContext.CanInitialize(SelectedDisplayController.Candidate, errorLog)
						: CanCreateGLWindow(p, errorLog))
					.ToArray();

				if (supportedProfiles.Length == 0)
				{
					foreach (var error in errorLog)
						Log.Write("graphics", error);

					throw new InvalidOperationException("No supported OpenGL profiles were found.");
				}

				profile = supportedProfiles.Contains(requestProfile) ? requestProfile : supportedProfiles[0];
				UseAngleEgl = profile == GLProfile.ANGLE && canUseDirectAngleEgl;

				// Note: This must be called after the CanCreateGLWindow checks above,
				// which needs to create and destroy its own SDL contexts as a workaround for specific buggy drivers
				if (SDL.SDL_Init(SDL.SDL_INIT_VIDEO) != 0)
					Log.Write("graphics", $"SDL initialisation failed: {SDL.SDL_GetError()}");

				if (!UseAngleEgl)
					SetSDLAttributes(profile);

				Console.WriteLine($"Using SDL {GetSDLVersion()} with OpenGL ({profile}) renderer");
				if (videoDisplay < 0 || videoDisplay >= DisplayCount)
					videoDisplay = 0;

				if (SDL.SDL_GetCurrentDisplayMode(videoDisplay, out var display) != 0 || display.w <= 0 || display.h <= 0)
				{
					display.w = Math.Max(requestEffectiveWindowSize.Width, 1024);
					display.h = Math.Max(requestEffectiveWindowSize.Height, 768);
				}

				// Windows and Linux define window sizes in native pixel units.
				// Query the display/dpi scale so we can convert our requested effective size to pixels.
				// This is not necessary on macOS, which defines window sizes in effective units ("points").
				if (Platform.CurrentPlatform == PlatformType.Windows)
				{
					// Launch the game with OPENRA_DISPLAY_SCALE to force a specific scaling factor
					// Otherwise fall back to Windows's DPI configuration
					var scaleVariable = Environment.GetEnvironmentVariable("OPENRA_DISPLAY_SCALE");
					if (scaleVariable == null || !float.TryParse(scaleVariable, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out windowScale) || windowScale <= 0)
						if (SDL.SDL_GetDisplayDPI(videoDisplay, out var ddpi, out _, out _) == 0 && ddpi > 0)
							windowScale = ddpi / 96f;
				}
				else if (Platform.CurrentPlatform == PlatformType.Linux)
				{
					// Launch the game with OPENRA_DISPLAY_SCALE to force a specific scaling factor
					// Otherwise fall back to GDK_SCALE or parsing the x11 DPI configuration
					var scaleVariable = Environment.GetEnvironmentVariable("OPENRA_DISPLAY_SCALE") ?? Environment.GetEnvironmentVariable("GDK_SCALE");
					if (scaleVariable == null || !float.TryParse(scaleVariable, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out windowScale) || windowScale <= 0)
					{
						// Attempt to automatically detect DPI
						try
						{
							var psi = new ProcessStartInfo("/usr/bin/xrdb", "-query")
							{
								UseShellExecute = false,
								RedirectStandardOutput = true
							};

							using var p = Process.Start(psi);
							if (p != null)
							{
								var lines = p.StandardOutput.ReadToEnd().Split('\n');
								p.WaitForExit(1000);

								foreach (var line in lines)
									if (line.StartsWith("Xft.dpi", StringComparison.Ordinal) && int.TryParse(line.AsSpan(8), out var dpi) && dpi > 0)
										windowScale = dpi / 96f;
							}
						}
						catch { }
					}
				}

				if (windowScale <= 0f)
					windowScale = 1f;

				Console.WriteLine($"Desktop resolution: {display.w}x{display.h}");
				if (requestEffectiveWindowSize.Width == 0 && requestEffectiveWindowSize.Height == 0)
				{
					Console.WriteLine("No custom resolution provided, using desktop resolution");
					surfaceSize = windowSize = new Size(display.w, display.h);
				}
				else
					surfaceSize = windowSize = new Size(
						Math.Max(1, (int)(requestEffectiveWindowSize.Width * windowScale)),
						Math.Max(1, (int)(requestEffectiveWindowSize.Height * windowScale)));

				Console.WriteLine($"Using resolution: {windowSize.Width}x{windowSize.Height}");

				var windowFlags = SDL.SDL_WindowFlags.SDL_WINDOW_ALLOW_HIGHDPI;
				if (!UseAngleEgl)
					windowFlags |= SDL.SDL_WindowFlags.SDL_WINDOW_OPENGL;

				// HiDPI doesn't work properly on OSX with (legacy) fullscreen mode
				if (Platform.CurrentPlatform == PlatformType.OSX && windowMode == WindowMode.Fullscreen)
					SDL.SDL_SetHint(SDL.SDL_HINT_VIDEO_HIGHDPI_DISABLED, "1");

				window = SDL.SDL_CreateWindow("OpenRA", SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay), SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay),
					windowSize.Width, windowSize.Height, windowFlags);
				if (window == IntPtr.Zero)
					throw new InvalidOperationException($"Failed to create SDL window: {SDL.SDL_GetError()}");

				if (Platform.CurrentPlatform == PlatformType.Linux)
				{
					// The KDE task switcher limits itself to the 128px icon unless we
					// set an X11 _KDE_NET_WM_DESKTOP_FILE property on the window
					var currentDesktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
					var desktopFilename = Environment.GetEnvironmentVariable("OPENRA_DESKTOP_FILENAME");
					if (desktopFilename != null && currentDesktop == "KDE")
					{
						try
						{
							var info = default(SDL.SDL_SysWMinfo);
							SDL.SDL_VERSION(out info.version);
							if (SDL.SDL_GetWindowWMInfo(Window, ref info) == SDL.SDL_bool.SDL_TRUE &&
								info.subsystem == SDL.SDL_SYSWM_TYPE.SDL_SYSWM_X11 &&
								info.info.x11.display != IntPtr.Zero)
							{
								var d = info.info.x11.display;
								var w = info.info.x11.window;
								var property = XInternAtom(d, "_KDE_NET_WM_DESKTOP_FILE", false);
								var type = XInternAtom(d, "UTF8_STRING", false);

								XChangeProperty(d, w, property, type, 8, IntPtr.Zero, desktopFilename, desktopFilename.Length + 1);
								XFlush(d);
							}
						}
						catch
						{
							Log.Write("debug", "Failed to set _KDE_NET_WM_DESKTOP_FILE");
							Console.WriteLine("Failed to set _KDE_NET_WM_DESKTOP_FILE");
						}
					}
				}

				// Enable high resolution rendering for Retina displays
				if (Platform.CurrentPlatform == PlatformType.OSX)
				{
					// OSX defines the window size in "points", with a device-dependent number of pixels per point.
					// The window scale is simply the ratio of GL pixels / window points.
					SDL.SDL_GL_GetDrawableSize(Window, out var width, out var height);
					surfaceSize = new Size(Math.Max(1, width), Math.Max(1, height));
					windowScale = windowSize.Width > 0 ? surfaceSize.Width * 1f / windowSize.Width : 1f;

					// SDL expects OpenGL Context to be on the main thread on OSX by default.
					// If this hint isn't set, window management calls will deadlock.
					SDL.SDL_SetHint(SDL.SDL_HINT_MAC_OPENGL_ASYNC_DISPATCH, "1");
				}
				else
					windowSize = new Size(Math.Max(1, (int)(surfaceSize.Width / windowScale)), Math.Max(1, (int)(surfaceSize.Height / windowScale)));

				if (Game.Settings.Game.LockMouseWindow)
					GrabWindowMouseFocus();
				else
					ReleaseWindowMouseFocus();

				if (windowMode == WindowMode.Fullscreen)
				{
					// Gnome >= 44 can leave window decorations offsetting fullscreen coordinates unless disabled first.
					if (Platform.CurrentPlatform == PlatformType.Linux)
						SDL.SDL_SetWindowBordered(Window, SDL.SDL_bool.SDL_FALSE);

					SDL.SDL_SetWindowFullscreen(Window, (uint)SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN);

					// Fullscreen mode on OSX will ignore the configured display resolution
					// and instead always picks an arbitrary scaled resolution choice that may
					// not match the window size, leading to graphical and input issues.
					// We work around this by force disabling HiDPI and resetting the window and
					// surface sizes to match the size that is forced by SDL.
					// This is usually not what the player wants, but is the best we can consistently do.
					if (Platform.CurrentPlatform == PlatformType.OSX)
					{
						SDL.SDL_GetWindowSize(Window, out var width, out var height);
						windowSize = surfaceSize = new Size(width, height);
						windowScale = 1;
					}
				}
				else if (windowMode == WindowMode.PseudoFullscreen)
				{
					// Gnome >= 44 does not consider SDL_WINDOW_FULLSCREEN_DESKTOP to be borderless!
					// This must be called before SetWindowFullscreen for the workaround to function.
					if (Platform.CurrentPlatform == PlatformType.Linux)
						SDL.SDL_SetWindowBordered(Window, SDL.SDL_bool.SDL_FALSE);

					SDL.SDL_SetWindowFullscreen(Window, (uint)SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP);
					SDL.SDL_SetHint(SDL.SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");

					if (Platform.CurrentPlatform == PlatformType.OSX)
					{
						// Activating SDL_WINDOW_FULLSCREEN_DESKTOP on a display with a notch will automatically
						// reduce the window height and align the top-left of the window to the safe area.
						//
						// SDL (as of version 2.26) does not contain an API to query the safeAreaInsets before
						// the window is created. We work around this by checking the window height after going
						// fullscreen, and recalculating our sizes to match the new window geometry.
						//
						// This workaround will become redundant once window resizing is implemented.
						SDL.SDL_GetWindowSize(Window, out var width, out var height);
						if (height != windowSize.Height)
						{
							windowSize = new Size(width, height);

							SDL.SDL_GL_GetDrawableSize(Window, out width, out height);
							surfaceSize = new Size(width, height);
							windowScale = width * 1f / windowSize.Width;

							Console.WriteLine($"Using new resolution: {windowSize.Width}x{windowSize.Height}");
						}
					}
				}

				Console.WriteLine($"Using window scale {windowScale:F2}");
			}

			try
			{
				// Run graphics rendering on a dedicated thread.
				// The calling thread will then have more time to process other tasks, since rendering happens in parallel.
				// If the calling thread is the main game thread, this means it can run more logic and render ticks.
				// This is disabled when running in windowed mode on Windows (breaks minimize/restore)
				// and on macOS (moving the window triggers SDL_GL_GetDrawableSize on the main thread, racing the GL thread).
				if ((Platform.CurrentPlatform == PlatformType.Windows || Platform.CurrentPlatform == PlatformType.OSX) && windowMode == WindowMode.Windowed)
				{
					var ctx = new Sdl2GraphicsContext(this);
					ctx.InitializeOpenGL();
					Context = ctx;
				}
				else
					Context = new ThreadedGraphicsContext(new Sdl2GraphicsContext(this), vertexBatchSize, indexBatchSize);

				Context.SetVSyncEnabled(Game.Settings.Graphics.VSync);

				SDL.SDL_SetModState(SDL.SDL_Keymod.KMOD_NONE);
				input = new Sdl2Input();
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		static byte[] ScalePixelData(byte[] data, Size size, float scale, int2 hotspot, out Size scaledSize, out int2 scaledHotspot)
		{
			var scaledWidth = Math.Max(1, (int)Math.Round(size.Width * scale));
			var scaledHeight = Math.Max(1, (int)Math.Round(size.Height * scale));
			scaledSize = new Size(scaledWidth, scaledHeight);
			scaledHotspot = new int2(
				Math.Clamp((int)Math.Round(hotspot.X * scale), 0, scaledWidth - 1),
				Math.Clamp((int)Math.Round(hotspot.Y * scale), 0, scaledHeight - 1));

			var scaledData = new byte[4 * scaledWidth * scaledHeight];
			for (var y = 0; y < scaledHeight; y++)
			{
				var sy = Math.Min(size.Height - 1, (int)(y / scale));
				for (var x = 0; x < scaledWidth; x++)
				{
					var sx = Math.Min(size.Width - 1, (int)(x / scale));
					var src = 4 * (sy * size.Width + sx);
					var dst = 4 * (y * scaledWidth + x);
					scaledData[dst] = data[src];
					scaledData[dst + 1] = data[src + 1];
					scaledData[dst + 2] = data[src + 2];
					scaledData[dst + 3] = data[src + 3];
				}
			}

			return scaledData;
		}

		public IHardwareCursor CreateHardwareCursor(string name, Size size, byte[] data, int2 hotspot, bool pixelDouble)
		{
			VerifyThreadAffinity();
			try
			{
				// Scale hardware cursor on non-OSX according to display DPI scale (OSX scales cursors automatically).
				var scale = 1f;
				if (Platform.CurrentPlatform != PlatformType.OSX && NativeWindowScale > 1.0f)
					scale *= NativeWindowScale;

				// Scale all but the "default" cursor if requested by the player
				if (pixelDouble)
					scale *= 2f;

				if (scale > 1.01f)
					data = ScalePixelData(data, size, scale, hotspot, out size, out hotspot);

				var cursor = new Sdl2HardwareCursor(size, data, hotspot);
				if (cursor.Cursor == IntPtr.Zero)
				{
					cursor.Dispose();
					return null;
				}

				return cursor;
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"Failed to create hardware cursor `{name}` - {ex.Message}");
				Console.WriteLine($"Failed to create hardware cursor `{name}` - {ex.Message}");
				return null;
			}
		}

		public void SetHardwareCursor(IHardwareCursor cursor)
		{
			VerifyThreadAffinity();
			if (cursor is Sdl2HardwareCursor c)
			{
				SDL.SDL_ShowCursor((int)SDL.SDL_bool.SDL_TRUE);
				SDL.SDL_SetCursor(c.Cursor);
			}
			else
				SDL.SDL_ShowCursor((int)SDL.SDL_bool.SDL_FALSE);
		}

		public void SetWindowTitle(string title)
		{
			VerifyThreadAffinity();
			SDL.SDL_SetWindowTitle(window, title);
		}

		public void SetRelativeMouseMode(bool mode)
		{
			VerifyThreadAffinity();
			if (mode)
			{
				if (lockedMousePosition.HasValue)
					return;

				SDL.SDL_GetMouseState(out var x, out var y);
				lockedMousePosition = new int2(x, y);
				relativeMouseModeActive = SDL.SDL_SetRelativeMouseMode(SDL.SDL_bool.SDL_TRUE) == 0;
			}
			else
			{
				if (relativeMouseModeActive)
				{
					SDL.SDL_SetRelativeMouseMode(SDL.SDL_bool.SDL_FALSE);
					relativeMouseModeActive = false;
				}

				if (lockedMousePosition.HasValue)
					SDL.SDL_WarpMouseInWindow(window, lockedMousePosition.Value.X, lockedMousePosition.Value.Y);

				lockedMousePosition = null;
			}
		}

		internal void WindowSizeChanged()
		{
			if (disposed || window == IntPtr.Zero)
				return;

			var flags = (SDL.SDL_WindowFlags)SDL.SDL_GetWindowFlags(window);
			if ((flags & SDL.SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0)
				return;

			if (Context is ThreadedGraphicsContext threadedContext)
				threadedContext.Sync();

			// The ratio between pixels and points can change when moving between displays in OSX
			// We need to recalculate our scale to account for the potential change in the actual rendered area
			if (Platform.CurrentPlatform == PlatformType.OSX)
			{
				SDL.SDL_GetWindowSize(Window, out var winW, out var winH);
				SDL.SDL_GL_GetDrawableSize(Window, out var width, out var height);

				if (width > 0 && height > 0 && winW > 0 && winH > 0)
				{
					var newScale = width * 1f / winW;
					var scaleChanged = Math.Abs(newScale - windowScale) > 0.01f;
					var sizeChanged = width != SurfaceSize.Width || height != SurfaceSize.Height || winW != windowSize.Width || winH != windowSize.Height;
					if (scaleChanged || sizeChanged)
					{
						float oldScale;
						Size oldEffective;
						Size newEffective;
						lock (syncObject)
						{
							oldScale = windowScale;
							oldEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
							windowSize = new Size(winW, winH);
							surfaceSize = new Size(width, height);
							windowScale = newScale;
							newEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
						}

						if (scaleChanged)
							OnWindowScaleChanged(oldScale, oldScale * scaleModifier, windowScale, windowScale * scaleModifier);

						if (oldEffective != newEffective || sizeChanged)
							OnWindowSizeChanged(oldEffective, newEffective);
					}
				}
			}
			else if (Platform.CurrentPlatform == PlatformType.Windows)
			{
				GetDrawableSize(out var width, out var height);
				var displayIndex = SDL.SDL_GetWindowDisplayIndex(Window);
				var newScale = QueryWindowsDisplayScale(displayIndex, windowScale);

				var scaleChanged = Math.Abs(newScale - windowScale) > 0.01f;
				var sizeChanged = width > 0 && height > 0 && (width != SurfaceSize.Width || height != SurfaceSize.Height);
				if (scaleChanged || sizeChanged)
				{
					float oldScale;
					Size oldEffective;
					Size newEffective;
					lock (syncObject)
					{
						oldScale = windowScale;
						oldEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
						if (width > 0 && height > 0)
							surfaceSize = new Size(width, height);
						windowScale = newScale;
						windowSize = new Size(Math.Max(1, (int)(surfaceSize.Width / windowScale)), Math.Max(1, (int)(surfaceSize.Height / windowScale)));
						newEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
					}

					if (scaleChanged)
						OnWindowScaleChanged(oldScale, oldScale * scaleModifier, windowScale, windowScale * scaleModifier);

					if (oldEffective != newEffective || sizeChanged)
						OnWindowSizeChanged(oldEffective, newEffective);
				}
			}
			else
			{
				SDL.SDL_GL_GetDrawableSize(Window, out var width, out var height);
				if (width > 0 && height > 0 && (width != SurfaceSize.Width || height != SurfaceSize.Height))
				{
					Size oldEffective;
					Size newEffective;
					lock (syncObject)
					{
						oldEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
						surfaceSize = new Size(width, height);
						windowSize = new Size(Math.Max(1, (int)(surfaceSize.Width / windowScale)), Math.Max(1, (int)(surfaceSize.Height / windowScale)));
						newEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
					}

					OnWindowSizeChanged(oldEffective, newEffective);
				}
			}
		}

		void GetDrawableSize(out int width, out int height)
		{
			if (UseAngleEgl)
				SDL.SDL_GetWindowSize(Window, out width, out height);
			else
				SDL.SDL_GL_GetDrawableSize(Window, out width, out height);
		}

		static float QueryWindowsDisplayScale(int displayIndex, float fallbackScale)
		{
			var scaleVariable = Environment.GetEnvironmentVariable("OPENRA_DISPLAY_SCALE");
			if (!string.IsNullOrEmpty(scaleVariable) &&
				float.TryParse(scaleVariable, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out var forcedScale) &&
				forcedScale > 0)
				return forcedScale;

			if (displayIndex >= 0 && SDL.SDL_GetDisplayDPI(displayIndex, out var ddpi, out _, out _) == 0 && ddpi > 0)
				return ddpi / 96f;

			return fallbackScale > 0f ? fallbackScale : 1f;
		}

		public bool SetDisplayMode(WindowMode windowMode, Size requestEffectiveWindowSize, int videoDisplay)
		{
			VerifyThreadAffinity();

			if (disposed || window == IntPtr.Zero)
				return false;

			// Ensure any queued render commands finish before mutating the SDL window geometry or mode.
			if (Context is ThreadedGraphicsContext threadedContext)
				threadedContext.Sync();

			var displayCount = DisplayCount;
			if (displayCount > 0)
				videoDisplay = Math.Clamp(videoDisplay, 0, displayCount - 1);
			else
				videoDisplay = 0;

			if (SDL.SDL_GetCurrentDisplayMode(videoDisplay, out var display) != 0 || display.w <= 0 || display.h <= 0)
			{
				display.w = Math.Max(requestEffectiveWindowSize.Width, 1024);
				display.h = Math.Max(requestEffectiveWindowSize.Height, 768);
			}

			var targetScale = Platform.CurrentPlatform == PlatformType.Windows
				? QueryWindowsDisplayScale(videoDisplay, windowScale)
				: windowScale;
			if (targetScale <= 0f)
				targetScale = 1f;

			var currentFlags = (SDL.SDL_WindowFlags)SDL.SDL_GetWindowFlags(window);
			var isCurrentlyFullscreen = (currentFlags & SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP) != 0;
			var currentDisplay = SDL.SDL_GetWindowDisplayIndex(window);
			var displayChanged = currentDisplay >= 0 && currentDisplay != videoDisplay;

			// Leave fullscreen first when transitioning to Windowed, changing fullscreen kind, or moving monitors.
			if (isCurrentlyFullscreen && (windowMode == WindowMode.Windowed || windowMode != currentWindowMode || displayChanged))
			{
				if (SDL.SDL_SetWindowFullscreen(window, 0) != 0)
				{
					Log.Write("graphics", $"Failed to exit fullscreen before display mode change: {SDL.SDL_GetError()}");
					return false;
				}

				SDL.SDL_SetWindowBordered(window, SDL.SDL_bool.SDL_TRUE);
			}

			if (windowMode == WindowMode.Windowed)
			{
				if ((currentFlags & (SDL.SDL_WindowFlags.SDL_WINDOW_MAXIMIZED | SDL.SDL_WindowFlags.SDL_WINDOW_MINIMIZED)) != 0)
					SDL.SDL_RestoreWindow(window);

				SDL.SDL_SetWindowBordered(window, SDL.SDL_bool.SDL_TRUE);

				var reqW = requestEffectiveWindowSize.Width > 0 ? requestEffectiveWindowSize.Width : 1024;
				var reqH = requestEffectiveWindowSize.Height > 0 ? requestEffectiveWindowSize.Height : 768;

				// On macOS, SDL_SetWindowSize takes points; on Windows/Linux it takes native pixels.
				var sdlWidth = Platform.CurrentPlatform == PlatformType.OSX
					? Math.Max(1, reqW)
					: Math.Max(1, (int)(reqW * targetScale));
				var sdlHeight = Platform.CurrentPlatform == PlatformType.OSX
					? Math.Max(1, reqH)
					: Math.Max(1, (int)(reqH * targetScale));

				SDL.SDL_SetWindowSize(window, sdlWidth, sdlHeight);

				if (isCurrentlyFullscreen || displayChanged)
				{
					SDL.SDL_SetWindowPosition(
						window,
						SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay),
						SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay));
				}
			}
			else if (windowMode == WindowMode.PseudoFullscreen)
			{
				if (!isCurrentlyFullscreen || displayChanged)
				{
					SDL.SDL_SetWindowPosition(
						window,
						SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay),
						SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay));
				}

				if (Platform.CurrentPlatform == PlatformType.Linux)
					SDL.SDL_SetWindowBordered(window, SDL.SDL_bool.SDL_FALSE);

				SDL.SDL_SetHint(SDL.SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
				if (SDL.SDL_SetWindowFullscreen(window, (uint)SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP) != 0)
				{
					Log.Write("graphics", $"Failed to enter pseudo-fullscreen: {SDL.SDL_GetError()}");
					SyncActualWindowMode();
					return false;
				}
			}
			else if (windowMode == WindowMode.Fullscreen)
			{
				if (!isCurrentlyFullscreen || displayChanged)
				{
					SDL.SDL_SetWindowPosition(
						window,
						SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay),
						SDL.SDL_WINDOWPOS_CENTERED_DISPLAY(videoDisplay));
				}

				var targetDisplayMode = display;
				if (requestEffectiveWindowSize.Width > 0 && requestEffectiveWindowSize.Height > 0)
				{
					var desired = display;
					desired.w = Platform.CurrentPlatform == PlatformType.OSX
						? requestEffectiveWindowSize.Width
						: Math.Max(1, (int)(requestEffectiveWindowSize.Width * targetScale));
					desired.h = Platform.CurrentPlatform == PlatformType.OSX
						? requestEffectiveWindowSize.Height
						: Math.Max(1, (int)(requestEffectiveWindowSize.Height * targetScale));
					if (SDL.SDL_GetClosestDisplayMode(videoDisplay, ref desired, out var closest) != IntPtr.Zero)
						targetDisplayMode = closest;
				}

				SDL.SDL_SetWindowDisplayMode(window, ref targetDisplayMode);

				if (Platform.CurrentPlatform == PlatformType.Linux)
					SDL.SDL_SetWindowBordered(window, SDL.SDL_bool.SDL_FALSE);

				if (SDL.SDL_SetWindowFullscreen(window, (uint)SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0)
				{
					Log.Write("graphics", $"Failed to enter fullscreen: {SDL.SDL_GetError()}");
					SyncActualWindowMode();
					return false;
				}
			}

			// Re-query the actual resulting surface/window geometry and DPI scale.
			GetDrawableSize(out var actualSurfaceW, out var actualSurfaceH);
			SDL.SDL_GetWindowSize(window, out var actualWinW, out var actualWinH);

			if (actualSurfaceW <= 0 || actualSurfaceH <= 0)
			{
				actualSurfaceW = Math.Max(1, actualWinW);
				actualSurfaceH = Math.Max(1, actualWinH);
			}

			float newScale;
			Size newSurfaceSize;
			Size newWindowSize;
			if (Platform.CurrentPlatform == PlatformType.OSX)
			{
				newSurfaceSize = new Size(actualSurfaceW, actualSurfaceH);
				newWindowSize = new Size(Math.Max(1, actualWinW), Math.Max(1, actualWinH));
				newScale = actualWinW > 0 ? actualSurfaceW * 1f / actualWinW : 1f;
			}
			else
			{
				var actualDisplay = SDL.SDL_GetWindowDisplayIndex(window);
				newScale = Platform.CurrentPlatform == PlatformType.Windows
					? QueryWindowsDisplayScale(actualDisplay >= 0 ? actualDisplay : videoDisplay, targetScale)
					: targetScale;
				if (newScale <= 0f)
					newScale = 1f;

				newSurfaceSize = new Size(actualSurfaceW, actualSurfaceH);
				newWindowSize = new Size(
					Math.Max(1, (int)(newSurfaceSize.Width / newScale)),
					Math.Max(1, (int)(newSurfaceSize.Height / newScale)));
			}

			float oldScale;
			Size oldEffective;
			Size newEffective;
			bool scaleChanged;
			bool sizeChanged;

			lock (syncObject)
			{
				oldScale = windowScale;
				oldEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
				sizeChanged = surfaceSize != newSurfaceSize || windowSize != newWindowSize;
				scaleChanged = Math.Abs(newScale - windowScale) > 0.01f;

				surfaceSize = newSurfaceSize;
				windowSize = newWindowSize;
				windowScale = newScale;
				currentWindowMode = windowMode;
				newEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
			}

			// Re-apply mouse grab state, as SDL fullscreen transitions can release it.
			if (Game.Settings.Game.LockMouseWindow)
				GrabWindowMouseFocus();
			else
				ReleaseWindowMouseFocus();

			if (scaleChanged)
				OnWindowScaleChanged(oldScale, oldScale * scaleModifier, newScale, newScale * scaleModifier);

			if (sizeChanged || oldEffective != newEffective)
				OnWindowSizeChanged(oldEffective, newEffective);

			return true;
		}

		void SyncActualWindowMode()
		{
			var flags = (SDL.SDL_WindowFlags)SDL.SDL_GetWindowFlags(window);
			lock (syncObject)
			{
				if ((flags & SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP) == SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP)
					currentWindowMode = WindowMode.PseudoFullscreen;
				else if ((flags & SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0)
					currentWindowMode = WindowMode.Fullscreen;
				else
					currentWindowMode = WindowMode.Windowed;
			}
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;

			Context?.Dispose();

			if (Window != IntPtr.Zero)
				SDL.SDL_DestroyWindow(Window);

			SDL.SDL_Quit();
		}

		public void GrabWindowMouseFocus()
		{
			VerifyThreadAffinity();
			SDL.SDL_SetWindowGrab(Window, SDL.SDL_bool.SDL_TRUE);
		}

		public void ReleaseWindowMouseFocus()
		{
			VerifyThreadAffinity();
			SDL.SDL_SetWindowGrab(Window, SDL.SDL_bool.SDL_FALSE);
		}

		public void PumpInput(IInputHandler inputHandler)
		{
			VerifyThreadAffinity();
			input.PumpInput(this, inputHandler, lockedMousePosition, relativeMouseModeActive);

			if (lockedMousePosition.HasValue && !relativeMouseModeActive)
				SDL.SDL_WarpMouseInWindow(window, lockedMousePosition.Value.X, lockedMousePosition.Value.Y);
		}

		public string GetClipboardText()
		{
			VerifyThreadAffinity();
			return Sdl2Input.GetClipboardText();
		}

		public bool SetClipboardText(string text)
		{
			VerifyThreadAffinity();
			return Sdl2Input.SetClipboardText(text);
		}

		public bool TryOpenUrl(string url)
		{
			try
			{
				return SDL.SDL_OpenURL(url) == 0;
			}
			catch
			{
				return false;
			}
		}

		static string GetSDLVersion()
		{
			SDL.SDL_GetVersion(out var version);
			return version.major + "." + version.minor + "." + version.patch;
		}

		static void SetSDLAttributes(GLProfile profile)
		{
			SDL.SDL_GL_ResetAttributes();
			SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_DOUBLEBUFFER, 1);
			SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_RED_SIZE, 8);
			SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_GREEN_SIZE, 8);
			SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_BLUE_SIZE, 8);
			SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_ALPHA_SIZE, 0);

			var useAngle = profile == GLProfile.ANGLE ? "1" : "0";
			SDL.SDL_SetHint("SDL_OPENGL_ES_DRIVER", useAngle);

			switch (profile)
			{
				case GLProfile.Modern:
					SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
					SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_CONTEXT_MINOR_VERSION, 2);
					SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL.SDL_GLprofile.SDL_GL_CONTEXT_PROFILE_CORE);
					break;
				case GLProfile.ANGLE:
				case GLProfile.Embedded:
					SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
					SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_CONTEXT_MINOR_VERSION, 0);
					SDL.SDL_GL_SetAttribute(SDL.SDL_GLattr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL.SDL_GLprofile.SDL_GL_CONTEXT_PROFILE_ES);
					break;
			}
		}

		static bool CanCreateGLWindow(GLProfile profile, List<string> errorLog)
		{
			// Implementation inspired by TestIndividualGLVersion from Veldrid

			// Need to create and destroy its own SDL contexts as a workaround for specific buggy drivers
			if (SDL.SDL_Init(SDL.SDL_INIT_VIDEO) != 0)
			{
				// Continue to harvest additional SDL errors below
				errorLog.Add($"{profile}: SDL init failed: {SDL.SDL_GetError()}");
				SDL.SDL_ClearError();
			}

			SetSDLAttributes(profile);

			const SDL.SDL_WindowFlags Flags = SDL.SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL.SDL_WindowFlags.SDL_WINDOW_OPENGL;
			var window = SDL.SDL_CreateWindow("", 0, 0, 1, 1, Flags);
			if (window == IntPtr.Zero || !string.IsNullOrEmpty(SDL.SDL_GetError()))
			{
				errorLog.Add($"{profile}: SDL window creation failed: {SDL.SDL_GetError()}");
				SDL.SDL_ClearError();
				if (window != IntPtr.Zero)
					SDL.SDL_DestroyWindow(window);
				SDL.SDL_Quit();
				return false;
			}

			var context = SDL.SDL_GL_CreateContext(window);
			if (context == IntPtr.Zero || SDL.SDL_GL_MakeCurrent(window, context) < 0)
			{
				errorLog.Add($"{profile}: GL context creation failed: {SDL.SDL_GetError()}");
				SDL.SDL_ClearError();
				if (context != IntPtr.Zero)
					SDL.SDL_GL_DeleteContext(context);
				SDL.SDL_DestroyWindow(window);
				SDL.SDL_Quit();
				return false;
			}

			// Distinguish between ANGLE and native GLES
			var success = true;
			if (profile == GLProfile.ANGLE || profile == GLProfile.Embedded)
			{
				var isAngle = SDL.SDL_GL_ExtensionSupported("GL_ANGLE_texture_usage") == SDL.SDL_bool.SDL_TRUE;
				success = isAngle ^ (profile != GLProfile.ANGLE);
				if (!success)
					errorLog.Add(isAngle ? "GL profile is ANGLE" : "GL profile is Embedded");
			}

			SDL.SDL_GL_DeleteContext(context);
			SDL.SDL_DestroyWindow(window);
			SDL.SDL_Quit();
			return success;
		}

		public void SetScaleModifier(float scale)
		{
			if (scale <= 0f || float.IsNaN(scale) || float.IsInfinity(scale))
				return;

			float oldScaleModifier;
			float currentWindowScale;
			Size oldEffective;
			Size newEffective;
			lock (syncObject)
			{
				oldScaleModifier = scaleModifier;
				oldEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
				scaleModifier = scale;
				currentWindowScale = windowScale;
				newEffective = new Size((int)(windowSize.Width / scaleModifier), (int)(windowSize.Height / scaleModifier));
			}

			OnWindowScaleChanged(currentWindowScale, currentWindowScale * oldScaleModifier, currentWindowScale, currentWindowScale * scale);
			if (oldEffective != newEffective)
				OnWindowSizeChanged(oldEffective, newEffective);
		}
	}
}
