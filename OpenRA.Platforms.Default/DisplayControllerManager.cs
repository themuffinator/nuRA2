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
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace OpenRA.Platforms.Default
{
	public sealed class DisplayControllerCandidate
	{
		public readonly string Name;
		public readonly uint VendorId;
		public readonly uint DeviceId;
		public readonly ulong DedicatedVideoMemory;
		public readonly int LuidHigh;
		public readonly uint LuidLow;
		public readonly bool HasLuid;
		public readonly string PciSlot;
		public readonly bool IsBootDevice;

		public DisplayControllerCandidate(
			string name,
			uint vendorId = 0,
			uint deviceId = 0,
			ulong dedicatedVideoMemory = 0,
			int luidHigh = 0,
			uint luidLow = 0,
			bool hasLuid = false,
			string pciSlot = null,
			bool isBootDevice = false)
		{
			Name = name;
			VendorId = vendorId;
			DeviceId = deviceId;
			DedicatedVideoMemory = dedicatedVideoMemory;
			LuidHigh = luidHigh;
			LuidLow = luidLow;
			HasLuid = hasLuid;
			PciSlot = pciSlot;
			IsBootDevice = isBootDevice;
		}
	}

	public sealed class DisplayControllerInfo
	{
		public readonly DisplayController Descriptor;
		public readonly DisplayControllerCandidate Candidate;

		public DisplayControllerInfo(DisplayController descriptor, DisplayControllerCandidate candidate)
		{
			Descriptor = descriptor;
			Candidate = candidate;
		}
	}

	public static class DisplayControllerManager
	{
		const uint DxgiAdapterFlagSoftware = 2;
		const int DxgiGpuPreferenceHighPerformance = 2;
		const uint VendorNvidia = 0x10DE;
		const uint VendorAmd = 0x1002;
		const uint VendorIntel = 0x8086;

		static readonly Guid IidDxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
		static readonly Guid IidDxgiFactory6 = new("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
		static readonly Guid IidDxgiAdapter1 = new("29038f61-3839-4626-91fd-086879011a05");

		[StructLayout(LayoutKind.Sequential)]
		struct Luid
		{
			public uint LowPart;
			public int HighPart;
		}

		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		struct DxgiAdapterDesc1
		{
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
			public string Description;
			public uint VendorId;
			public uint DeviceId;
			public uint SubSysId;
			public uint Revision;
			public nuint DedicatedVideoMemory;
			public nuint DedicatedSystemMemory;
			public nuint SharedSystemMemory;
			public Luid AdapterLuid;
			public uint Flags;
		}

		[DllImport("dxgi.dll")]
		static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		delegate int EnumAdapterByGpuPreferenceDelegate(IntPtr factory, uint adapter, int gpuPreference, ref Guid riid, out IntPtr ppvAdapter);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		delegate int EnumAdapters1Delegate(IntPtr factory, uint adapter, out IntPtr ppAdapter);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		delegate int GetDesc1Delegate(IntPtr adapter, out DxgiAdapterDesc1 pDesc);

		public static DisplayControllerInfo[] EnumerateControllers()
		{
			try
			{
				return Platform.CurrentPlatform switch
				{
					PlatformType.Windows => EnumerateWindowsControllers(),
					PlatformType.Linux => EnumerateLinuxControllers(),
					PlatformType.OSX => EnumerateMacOsControllers(),
					_ => []
				};
			}
			catch (Exception ex)
			{
				Log.Write("graphics", $"Failed to enumerate display controllers: {ex.Message}");
				return [];
			}
		}

		public static DisplayControllerInfo[] BuildOrderedControllers(
			IEnumerable<DisplayControllerCandidate> candidates,
			bool preserveOrder)
		{
			var list = candidates
				.Where(c => !string.IsNullOrWhiteSpace(c.Name))
				.ToList();

			if (list.Count == 0)
				return [];

			if (!preserveOrder)
			{
				list = list
					.OrderByDescending(c => c.DedicatedVideoMemory)
					.ThenByDescending(c => GetDiscreteVendorScore(c.VendorId, c.IsBootDevice))
					.ToList();
			}

			var nameCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			var result = new DisplayControllerInfo[list.Count];
			for (var i = 0; i < list.Count; i++)
			{
				var candidate = list[i];
				var trimmedName = candidate.Name.Trim();
				nameCounts.TryGetValue(trimmedName, out var seenCount);
				seenCount++;
				nameCounts[trimmedName] = seenCount;

				var uniqueName = seenCount == 1 ? trimmedName : $"{trimmedName} #{seenCount}";
				var descriptor = new DisplayController(uniqueName, uniqueName, isHighPerformance: i == 0);
				result[i] = new DisplayControllerInfo(descriptor, candidate);
			}

			return result;
		}

		public static DisplayControllerInfo ResolveSelection(
			DisplayControllerInfo[] controllers,
			string requestedController)
		{
			if (controllers == null || controllers.Length == 0)
				return null;

			if (!string.IsNullOrWhiteSpace(requestedController))
			{
				var requested = requestedController.Trim();
				var exact = controllers.FirstOrDefault(c =>
					string.Equals(c.Descriptor.Id, requested, StringComparison.OrdinalIgnoreCase) ||
					string.Equals(c.Descriptor.Name, requested, StringComparison.OrdinalIgnoreCase));
				if (exact != null)
					return exact;

				Log.Write("graphics", $"Requested display controller '{requested}' was not found; falling back to high-performance device.");
			}

			return controllers.FirstOrDefault(c => c.Descriptor.IsHighPerformance) ?? controllers[0];
		}

		public static void ApplyLinuxEnvironmentSelection(DisplayControllerInfo selected)
		{
			if (Platform.CurrentPlatform != PlatformType.Linux || selected == null)
				return;

			var candidate = selected.Candidate;
			if (candidate.IsBootDevice)
			{
				Environment.SetEnvironmentVariable("DRI_PRIME", "0");
				Environment.SetEnvironmentVariable("__NV_PRIME_RENDER_OFFLOAD", null);
				Environment.SetEnvironmentVariable("__GLX_VENDOR_LIBRARY_NAME", null);
				return;
			}

			if (candidate.VendorId == VendorNvidia)
			{
				Environment.SetEnvironmentVariable("DRI_PRIME", null);
				Environment.SetEnvironmentVariable("__NV_PRIME_RENDER_OFFLOAD", "1");
				Environment.SetEnvironmentVariable("__GLX_VENDOR_LIBRARY_NAME", "nvidia");
				return;
			}

			Environment.SetEnvironmentVariable("__NV_PRIME_RENDER_OFFLOAD", null);
			Environment.SetEnvironmentVariable("__GLX_VENDOR_LIBRARY_NAME", null);
			if (!string.IsNullOrEmpty(candidate.PciSlot))
			{
				var primeTarget = "pci-" + candidate.PciSlot.Replace(':', '_').Replace('.', '_');
				Environment.SetEnvironmentVariable("DRI_PRIME", primeTarget);
			}
			else
				Environment.SetEnvironmentVariable("DRI_PRIME", "1");
		}

		static int GetDiscreteVendorScore(uint vendorId, bool isBootDevice)
		{
			var score = vendorId switch
			{
				VendorNvidia => 3,
				VendorAmd => 2,
				VendorIntel => 1,
				_ => 0
			};

			if (!isBootDevice && (vendorId == VendorNvidia || vendorId == VendorAmd))
				score += 2;

			return score;
		}

		static DisplayControllerInfo[] EnumerateWindowsControllers()
		{
			var iidFactory6 = IidDxgiFactory6;
			var hr = CreateDXGIFactory1(ref iidFactory6, out var factoryPtr);
			if (hr >= 0 && factoryPtr != IntPtr.Zero)
			{
				try
				{
					var candidates = EnumerateDxgiFactory6Adapters(factoryPtr);
					if (candidates.Count > 0)
						return BuildOrderedControllers(candidates, preserveOrder: true);
				}
				finally
				{
					Marshal.Release(factoryPtr);
				}
			}

			var iidFactory1 = IidDxgiFactory1;
			hr = CreateDXGIFactory1(ref iidFactory1, out factoryPtr);
			if (hr >= 0 && factoryPtr != IntPtr.Zero)
			{
				try
				{
					var candidates = EnumerateDxgiFactory1Adapters(factoryPtr);
					if (candidates.Count > 0)
						return BuildOrderedControllers(candidates, preserveOrder: false);
				}
				finally
				{
					Marshal.Release(factoryPtr);
				}
			}

			return [];
		}

		static List<DisplayControllerCandidate> EnumerateDxgiFactory6Adapters(IntPtr factoryPtr)
		{
			var candidates = new List<DisplayControllerCandidate>();
			var vtable = Marshal.ReadIntPtr(factoryPtr);
			var enumPtr = Marshal.ReadIntPtr(vtable, 29 * IntPtr.Size);
			var enumAdapter = Marshal.GetDelegateForFunctionPointer<EnumAdapterByGpuPreferenceDelegate>(enumPtr);

			var iidAdapter1 = IidDxgiAdapter1;
			for (uint i = 0; ; i++)
			{
				var hr = enumAdapter(factoryPtr, i, DxgiGpuPreferenceHighPerformance, ref iidAdapter1, out var adapterPtr);
				if (hr < 0 || adapterPtr == IntPtr.Zero)
					break;

				try
				{
					var candidate = ReadDxgiAdapterCandidate(adapterPtr);
					if (candidate != null)
						candidates.Add(candidate);
				}
				finally
				{
					Marshal.Release(adapterPtr);
				}
			}

			return candidates;
		}

		static List<DisplayControllerCandidate> EnumerateDxgiFactory1Adapters(IntPtr factoryPtr)
		{
			var candidates = new List<DisplayControllerCandidate>();
			var vtable = Marshal.ReadIntPtr(factoryPtr);
			var enumPtr = Marshal.ReadIntPtr(vtable, 12 * IntPtr.Size);
			var enumAdapter = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(enumPtr);

			for (uint i = 0; ; i++)
			{
				var hr = enumAdapter(factoryPtr, i, out var adapterPtr);
				if (hr < 0 || adapterPtr == IntPtr.Zero)
					break;

				try
				{
					var candidate = ReadDxgiAdapterCandidate(adapterPtr);
					if (candidate != null)
						candidates.Add(candidate);
				}
				finally
				{
					Marshal.Release(adapterPtr);
				}
			}

			return candidates;
		}

		static DisplayControllerCandidate ReadDxgiAdapterCandidate(IntPtr adapterPtr)
		{
			var vtable = Marshal.ReadIntPtr(adapterPtr);
			var getDescPtr = Marshal.ReadIntPtr(vtable, 10 * IntPtr.Size);
			var getDesc = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(getDescPtr);
			if (getDesc(adapterPtr, out var desc) < 0)
				return null;

			if ((desc.Flags & DxgiAdapterFlagSoftware) != 0)
				return null;

			if (string.IsNullOrWhiteSpace(desc.Description))
				return null;

			return new DisplayControllerCandidate(
				desc.Description.Trim(),
				desc.VendorId,
				desc.DeviceId,
				desc.DedicatedVideoMemory,
				desc.AdapterLuid.HighPart,
				desc.AdapterLuid.LowPart,
				hasLuid: true);
		}

		static DisplayControllerInfo[] EnumerateLinuxControllers()
		{
			const string DrmPath = "/sys/class/drm";
			if (!Directory.Exists(DrmPath))
				return [];

			var candidates = new List<DisplayControllerCandidate>();
			foreach (var cardDir in Directory.EnumerateDirectories(DrmPath, "card*"))
			{
				var cardName = Path.GetFileName(cardDir);
				if (cardName.Contains('-'))
					continue;

				var deviceDir = Path.Combine(cardDir, "device");
				var vendorPath = Path.Combine(deviceDir, "vendor");
				var devicePath = Path.Combine(deviceDir, "device");
				if (!File.Exists(vendorPath) || !File.Exists(devicePath))
					continue;

				var vendorId = ParseHexFile(vendorPath);
				var deviceId = ParseHexFile(devicePath);
				var bootVga = TryReadText(Path.Combine(deviceDir, "boot_vga")) == "1";
				var vram = ParseUlongFile(Path.Combine(deviceDir, "mem_info_vram_total"));

				string pciSlot = null;
				try
				{
					var target = Directory.ResolveLinkTarget(deviceDir, true);
					if (target != null)
						pciSlot = Path.GetFileName(target.FullName);
				}
				catch { }

				var name = QueryLinuxDeviceName(pciSlot, vendorId, deviceId);
				candidates.Add(new DisplayControllerCandidate(
					name,
					vendorId,
					deviceId,
					vram,
					pciSlot: pciSlot,
					isBootDevice: bootVga));
			}

			return BuildOrderedControllers(candidates, preserveOrder: false);
		}

		static string TryReadProcessOutput(string fileName, string[] args, int timeoutMs = 1000)
		{
			try
			{
				var psi = new ProcessStartInfo(fileName)
				{
					UseShellExecute = false,
					RedirectStandardOutput = true
				};
				foreach (var arg in args)
					psi.ArgumentList.Add(arg);

				using var process = Process.Start(psi);
				if (process == null)
					return null;

				var readTask = process.StandardOutput.ReadToEndAsync();
				if (!readTask.Wait(timeoutMs))
				{
					try
					{
						process.Kill(true);
					}
					catch { }

					return null;
				}

				process.WaitForExit(200);
				return readTask.Result;
			}
			catch
			{
				return null;
			}
		}

		static string QueryLinuxDeviceName(string pciSlot, uint vendorId, uint deviceId)
		{
			if (!string.IsNullOrEmpty(pciSlot))
			{
				var output = TryReadProcessOutput("lspci", ["-s", pciSlot]);
				if (!string.IsNullOrWhiteSpace(output))
				{
					var nl = output.IndexOfAny(['\r', '\n']);
					var line = nl >= 0 ? output[..nl] : output;
					var colonIdx = line.IndexOf(": ", StringComparison.Ordinal);
					if (colonIdx >= 0 && colonIdx + 2 < line.Length)
						return line[(colonIdx + 2)..].Trim();
				}
			}

			var vendorName = vendorId switch
			{
				VendorNvidia => "NVIDIA",
				VendorAmd => "AMD",
				VendorIntel => "Intel",
				_ => $"GPU 0x{vendorId:X4}"
			};

			return $"{vendorName} (0x{deviceId:X4})";
		}

		static DisplayControllerInfo[] EnumerateMacOsControllers()
		{
			var candidates = new List<DisplayControllerCandidate>();
			var output = TryReadProcessOutput("system_profiler", ["SPDisplaysDataType"], 2000);
			if (!string.IsNullOrWhiteSpace(output))
			{
				using var reader = new StringReader(output);
				string line;
				while ((line = reader.ReadLine()) != null)
				{
					var trimmed = line.Trim();
					if (trimmed.StartsWith("Chipset Model:", StringComparison.Ordinal))
					{
						var name = trimmed["Chipset Model:".Length..].Trim();
						if (!string.IsNullOrEmpty(name))
							candidates.Add(new DisplayControllerCandidate(name));
					}
				}
			}

			return BuildOrderedControllers(candidates, preserveOrder: true);
		}

		static uint ParseHexFile(string path)
		{
			var text = TryReadText(path);
			if (string.IsNullOrEmpty(text))
				return 0;

			if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
				text = text[2..];

			return uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var val) ? val : 0;
		}

		static ulong ParseUlongFile(string path)
		{
			var text = TryReadText(path);
			return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) ? val : 0;
		}

		static string TryReadText(string path)
		{
			try
			{
				return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
			}
			catch
			{
				return null;
			}
		}
	}
}
