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
using System.Runtime.InteropServices;
using SDL2;

namespace OpenRA.Platforms.Default
{
	sealed class AngleEglContext : IDisposable
	{
		const int EglNone = 0x3038;
		const int EglBlueSize = 0x3022;
		const int EglGreenSize = 0x3023;
		const int EglRedSize = 0x3024;
		const int EglDepthSize = 0x3025;
		const int EglSurfaceType = 0x3033;
		const int EglRenderableType = 0x3040;
		const int EglWindowBit = 0x0004;
		const int EglOpenglEs3Bit = 0x0040;
		const int EglContextClientVersion = 0x3098;
		const int EglOpenglEsApi = 0x30A0;

		const uint EglPlatformAngle = 0x3202;
		const int EglPlatformAngleType = 0x3203;
		const int EglPlatformAngleTypeD3D11 = 0x3208;
		const int EglPlatformAngleD3DLuidHigh = 0x34A0;
		const int EglPlatformAngleD3DLuidLow = 0x34A1;

		[DllImport("user32.dll")]
		static extern IntPtr GetDC(IntPtr hWnd);

		[DllImport("user32.dll")]
		static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

		[DllImport("dwmapi.dll")]
		static extern int DwmFlush();

		[DllImport("dwmapi.dll")]
		static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DwmTimingInfo pTimingInfo);

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		struct UnsignedRatio
		{
			public uint Numerator;
			public uint Denominator;
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		struct DwmTimingInfo
		{
			public uint CbSize;
			public UnsignedRatio RateRefresh;
			public ulong QpcRefreshPeriod;
			public UnsignedRatio RateCompose;
			public ulong QpcVBlank;
			public ulong CRefresh;
			public uint CDxRefresh;
			public ulong QpcCompose;
			public ulong CFrame;
			public uint CDxPresent;
			public ulong CRefreshFrame;
			public ulong CFrameSubmitted;
			public uint CDxPresentSubmitted;
			public ulong CFrameConfirmed;
			public uint CDxPresentConfirmed;
			public ulong CRefreshConfirmed;
			public uint CDxRefreshConfirmed;
			public ulong CFramesLate;
			public uint CFramesOutstanding;
			public ulong CFrameDisplayed;
			public ulong QpcFrameDisplayed;
			public ulong CRefreshFrameDisplayed;
			public ulong CFrameComplete;
			public ulong QpcFrameComplete;
			public ulong CFramePending;
			public ulong QpcFramePending;
			public ulong CFramesDisplayed;
			public ulong CFramesComplete;
			public ulong CFramesPending;
			public ulong CFramesAvailable;
			public ulong CFramesDropped;
			public ulong CFramesMissed;
			public ulong CRefreshNextDisplayed;
			public ulong CRefreshNextPresented;
			public ulong CRefreshesDisplayed;
			public ulong CRefreshesPresented;
			public ulong CRefreshStarted;
			public ulong CPixelsReceived;
			public ulong CPixelsDrawn;
			public ulong CBuffersEmpty;
		}

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern IntPtr eglGetProcAddress([MarshalAs(UnmanagedType.LPStr)] string procname);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglInitialize(IntPtr dpy, out int major, out int minor);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglBindAPI(uint api);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglChooseConfig(IntPtr dpy, int[] attribList, [Out] IntPtr[] configs, int configSize, out int numConfig);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern IntPtr eglCreateWindowSurface(IntPtr dpy, IntPtr config, IntPtr win, int[] attribList);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern IntPtr eglCreateContext(IntPtr dpy, IntPtr config, IntPtr shareContext, int[] attribList);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglMakeCurrent(IntPtr dpy, IntPtr draw, IntPtr read, IntPtr ctx);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglSwapBuffers(IntPtr dpy, IntPtr surface);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglSwapInterval(IntPtr dpy, int interval);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglDestroyContext(IntPtr dpy, IntPtr ctx);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglDestroySurface(IntPtr dpy, IntPtr surface);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern uint eglTerminate(IntPtr dpy);

		[DllImport("libEGL.dll", CallingConvention = CallingConvention.StdCall)]
		static extern int eglGetError();

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		delegate IntPtr EglGetPlatformDisplayExtDelegate(uint platform, IntPtr nativeDisplay, int[] attribList);

		readonly IntPtr hwnd;
		readonly IntPtr hdc;
		readonly IntPtr glesLibrary;
		IntPtr display;
		IntPtr surface;
		IntPtr context;
		int swapInterval;
		ulong lastPresentedQpcVBlank;
		bool hasLastPresentedVBlank;
		bool disposed;

		internal static int DwmTimingInfoSize => Marshal.SizeOf<DwmTimingInfo>();

		internal static int ComputeDwmFlushesNeeded(
			int interval, bool hasLastVBlank, ulong lastQpcVBlank, ulong currentQpcVBlank, ulong qpcRefreshPeriod)
		{
			if (interval <= 0 || !hasLastVBlank)
				return 0;

			// If the DWM VBlank timestamp reset or went backwards, don't force an extra wait.
			if (currentQpcVBlank < lastQpcVBlank)
				return 0;

			ulong elapsedVBlanks;
			if (currentQpcVBlank == lastQpcVBlank)
				elapsedVBlanks = 0;
			else if (qpcRefreshPeriod > 0)
				elapsedVBlanks = Math.Max(1UL, (currentQpcVBlank - lastQpcVBlank + qpcRefreshPeriod / 2) / qpcRefreshPeriod);
			else
				elapsedVBlanks = 1;

			if (elapsedVBlanks >= (ulong)interval)
				return 0;

			return (int)Math.Min((ulong)interval - elapsedVBlanks, 4UL);
		}

		public static bool CanInitialize(DisplayControllerCandidate candidate, List<string> errorLog)
		{
			if (Platform.CurrentPlatform != PlatformType.Windows || candidate == null || !candidate.HasLuid)
				return false;

			var dpy = IntPtr.Zero;
			var ctx = IntPtr.Zero;
			var testGles = IntPtr.Zero;
			try
			{
				if (!NativeLibrary.TryLoad("libGLESv2.dll", out testGles))
				{
					errorLog.Add("ANGLE: libGLESv2.dll could not be loaded.");
					return false;
				}

				var getPlatformDisplay = ResolveGetPlatformDisplayExt();
				if (getPlatformDisplay == null)
				{
					errorLog.Add("ANGLE: eglGetPlatformDisplayEXT is not available.");
					return false;
				}

				dpy = getPlatformDisplay(EglPlatformAngle, IntPtr.Zero, BuildDisplayAttributes(candidate));
				if (dpy == IntPtr.Zero || eglInitialize(dpy, out _, out _) == 0)
				{
					errorLog.Add($"ANGLE: eglInitialize failed for '{candidate.Name}' (error 0x{eglGetError():X}).");
					return false;
				}

				eglBindAPI(EglOpenglEsApi);

				var configs = new IntPtr[1];
				if (eglChooseConfig(dpy, BuildConfigAttributes(), configs, 1, out var numConfig) == 0 || numConfig < 1)
				{
					errorLog.Add($"ANGLE: eglChooseConfig failed for '{candidate.Name}' (error 0x{eglGetError():X}).");
					return false;
				}

				ctx = eglCreateContext(dpy, configs[0], IntPtr.Zero, BuildContextAttributes());
				if (ctx == IntPtr.Zero)
				{
					errorLog.Add($"ANGLE: eglCreateContext failed for '{candidate.Name}' (error 0x{eglGetError():X}).");
					return false;
				}

				return true;
			}
			catch (Exception ex)
			{
				errorLog.Add($"ANGLE: initialization probe failed for '{candidate.Name}': {ex.Message}");
				return false;
			}
			finally
			{
				if (dpy != IntPtr.Zero)
				{
					eglMakeCurrent(dpy, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
					if (ctx != IntPtr.Zero)
						eglDestroyContext(dpy, ctx);
					eglTerminate(dpy);
				}

				if (testGles != IntPtr.Zero)
					NativeLibrary.Free(testGles);
			}
		}

		public AngleEglContext(IntPtr sdlWindow, DisplayControllerCandidate candidate)
		{
			var wmInfo = default(SDL.SDL_SysWMinfo);
			SDL.SDL_VERSION(out wmInfo.version);
			if (SDL.SDL_GetWindowWMInfo(sdlWindow, ref wmInfo) != SDL.SDL_bool.SDL_TRUE)
				throw new InvalidOperationException($"Failed to query Win32 window handle: {SDL.SDL_GetError()}");

			hwnd = wmInfo.info.win.window;
			hdc = GetDC(hwnd);
			if (hdc == IntPtr.Zero)
				throw new InvalidOperationException("Failed to acquire Win32 device context for ANGLE window.");

			try
			{
				var getPlatformDisplay = ResolveGetPlatformDisplayExt()
					?? throw new InvalidOperationException("eglGetPlatformDisplayEXT is not available in libEGL.dll.");

				display = getPlatformDisplay(EglPlatformAngle, hdc, BuildDisplayAttributes(candidate));
				if (display == IntPtr.Zero || eglInitialize(display, out _, out _) == 0)
					throw new InvalidOperationException($"Failed to initialize ANGLE EGL display for '{candidate.Name}' (error 0x{eglGetError():X}).");

				eglBindAPI(EglOpenglEsApi);

				var configs = new IntPtr[1];
				if (eglChooseConfig(display, BuildConfigAttributes(), configs, 1, out var numConfig) == 0 || numConfig < 1)
					throw new InvalidOperationException($"Failed to choose ANGLE EGL config (error 0x{eglGetError():X}).");

				surface = eglCreateWindowSurface(display, configs[0], hwnd, null);
				if (surface == IntPtr.Zero)
					throw new InvalidOperationException($"Failed to create ANGLE EGL window surface (error 0x{eglGetError():X}).");

				context = eglCreateContext(display, configs[0], IntPtr.Zero, BuildContextAttributes());
				if (context == IntPtr.Zero)
					throw new InvalidOperationException($"Failed to create ANGLE EGL context (error 0x{eglGetError():X}).");

				NativeLibrary.TryLoad("libGLESv2.dll", out glesLibrary);
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		public void MakeCurrent()
		{
			if (eglMakeCurrent(display, surface, surface, context) == 0)
				throw new InvalidOperationException($"Can not bind ANGLE EGL context. (Error: 0x{eglGetError():X})");
		}

		public void SwapBuffers()
		{
			eglSwapBuffers(display, surface);

			if (swapInterval <= 0)
			{
				hasLastPresentedVBlank = false;
				return;
			}

			// ANGLE's default D3D11 BitBlt window swapchain often returns immediately from
			// eglSwapBuffers even when eglSwapInterval(1) succeeds (especially on hybrid/Optimus GPUs).
			// Synchronize with DWM VBlank using QpcVBlank (not CRefresh, which Windows 11 DWM increments
			// per query even within the same VBlank) only when the swap did not already cross a VBlank.
			if (!TryGetDwmVBlankTiming(out var currentQpcVBlank, out var qpcRefreshPeriod))
			{
				hasLastPresentedVBlank = false;
				return;
			}

			var flushesNeeded = ComputeDwmFlushesNeeded(
				swapInterval, hasLastPresentedVBlank, lastPresentedQpcVBlank, currentQpcVBlank, qpcRefreshPeriod);
			if (flushesNeeded > 0)
			{
				for (var i = 0; i < flushesNeeded; i++)
				{
					if (DwmFlush() != 0)
					{
						hasLastPresentedVBlank = false;
						return;
					}
				}

				if (TryGetDwmVBlankTiming(out var afterFlushQpcVBlank, out _) && afterFlushQpcVBlank > currentQpcVBlank)
					currentQpcVBlank = afterFlushQpcVBlank;
				else if (qpcRefreshPeriod > 0)
					currentQpcVBlank += qpcRefreshPeriod * (ulong)flushesNeeded;
			}

			lastPresentedQpcVBlank = currentQpcVBlank;
			hasLastPresentedVBlank = true;
		}

		public void SetSwapInterval(int interval)
		{
			swapInterval = Math.Max(0, interval);
			if (swapInterval == 0)
				hasLastPresentedVBlank = false;

			eglSwapInterval(display, swapInterval);
		}

		static bool TryGetDwmVBlankTiming(out ulong qpcVBlank, out ulong qpcRefreshPeriod)
		{
			try
			{
				var info = new DwmTimingInfo { CbSize = (uint)DwmTimingInfoSize };
				if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref info) == 0 && info.QpcVBlank > 0)
				{
					qpcVBlank = info.QpcVBlank;
					qpcRefreshPeriod = info.QpcRefreshPeriod;
					return true;
				}
			}
			catch (DllNotFoundException)
			{
			}
			catch (EntryPointNotFoundException)
			{
			}

			qpcVBlank = 0;
			qpcRefreshPeriod = 0;
			return false;
		}

		public IntPtr GetProcAddress(string name)
		{
			if (glesLibrary != IntPtr.Zero && NativeLibrary.TryGetExport(glesLibrary, name, out var exportPtr))
				return exportPtr;

			return eglGetProcAddress(name);
		}

		public void Dispose()
		{
			ReleaseResources(true);
			GC.SuppressFinalize(this);
		}

		void ReleaseResources(bool disposing)
		{
			if (disposed)
				return;

			disposed = true;

			// Avoid calling thread-affine EGL or Win32 GDI APIs from the GC finalizer thread.
			if (disposing)
			{
				if (display != IntPtr.Zero)
				{
					eglMakeCurrent(display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
					if (context != IntPtr.Zero)
					{
						eglDestroyContext(display, context);
						context = IntPtr.Zero;
					}

					if (surface != IntPtr.Zero)
					{
						eglDestroySurface(display, surface);
						surface = IntPtr.Zero;
					}

					eglTerminate(display);
					display = IntPtr.Zero;
				}

				if (hdc != IntPtr.Zero && hwnd != IntPtr.Zero)
					ReleaseDC(hwnd, hdc);
			}

			if (glesLibrary != IntPtr.Zero)
				NativeLibrary.Free(glesLibrary);
		}

		~AngleEglContext()
		{
			ReleaseResources(false);
		}

		static EglGetPlatformDisplayExtDelegate ResolveGetPlatformDisplayExt()
		{
			var proc = eglGetProcAddress("eglGetPlatformDisplayEXT");
			return proc != IntPtr.Zero
				? Marshal.GetDelegateForFunctionPointer<EglGetPlatformDisplayExtDelegate>(proc)
				: null;
		}

		static int[] BuildDisplayAttributes(DisplayControllerCandidate candidate)
		{
			return
			[
				EglPlatformAngleType, EglPlatformAngleTypeD3D11,
				EglPlatformAngleD3DLuidHigh, candidate.LuidHigh,
				EglPlatformAngleD3DLuidLow, unchecked((int)candidate.LuidLow),
				EglNone
			];
		}

		static int[] BuildConfigAttributes()
		{
			return
			[
				EglSurfaceType, EglWindowBit,
				EglRenderableType, EglOpenglEs3Bit,
				EglRedSize, 8,
				EglGreenSize, 8,
				EglBlueSize, 8,
				EglDepthSize, 16,
				EglNone
			];
		}

		static int[] BuildContextAttributes()
		{
			return
			[
				EglContextClientVersion, 3,
				EglNone
			];
		}
	}
}
