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
using System.Threading;
using Mono.Nat;

namespace OpenRA.Network
{
	public enum NatStatus { Enabled, Disabled, NotSupported }

	public static class Nat
	{
		public static NatStatus Status => NatUtility.IsSearching ? natDevice != null ? NatStatus.Enabled : NatStatus.NotSupported : NatStatus.Disabled;

		static Mapping mapping;
		static INatDevice natDevice;
		static bool initialized;

		public static void Initialize()
		{
			if (initialized)
				return;

			if (Game.Settings.Server.DiscoverNatDevices)
			{
				NatUtility.DeviceFound += DeviceFound;
				NatUtility.StartDiscovery();
			}

			initialized = true;
		}

		static readonly SemaphoreSlim Locker = new(1, 1);

		static async void DeviceFound(object sender, DeviceEventArgs args)
		{
			try
			{
				await Locker.WaitAsync();
				try
				{
					// Only interact with one at a time. Some support both UPnP and NAT-PMP.
					natDevice = args.Device;

					Log.Write("nat", $"Device found: {natDevice.DeviceEndpoint}");
					Log.Write("nat", $"Type: {natDevice.NatProtocol}");
				}
				finally
				{
					Locker.Release();
				}
			}
			catch (Exception e)
			{
				Log.Write("nat", $"NAT discovery callback failed: {e.Message}");
			}
		}

		public static bool TryForwardPort(int listen, int external)
		{
			Locker.Wait();
			try
			{
				if (natDevice == null)
					return false;

				var lifetime = Game.Settings.Server.NatPortMappingLifetime;
				var newMapping = new Mapping(Protocol.Tcp, listen, external, lifetime, "OpenRA");
				try
				{
					natDevice.CreatePortMap(newMapping);
					mapping = newMapping;
				}
				catch (Exception e)
				{
					Log.Write("nat", "Port forwarding failed.");
					Log.Write("nat", e);
					return false;
				}

				return true;
			}
			finally
			{
				Locker.Release();
			}
		}

		public static bool TryRemovePortForward()
		{
			Locker.Wait();
			try
			{
				if (natDevice == null || mapping == null)
					return false;

				try
				{
					natDevice.DeletePortMap(mapping);
					mapping = null;
				}
				catch (Exception e)
				{
					Log.Write("nat", "Port removal failed.");
					Log.Write("nat", e);
					return false;
				}

				return true;
			}
			finally
			{
				Locker.Release();
			}
		}

		public static void Shutdown()
		{
			Locker.Wait();
			try
			{
				if (!initialized)
					return;

				initialized = false;
				NatUtility.DeviceFound -= DeviceFound;
				if (NatUtility.IsSearching)
					NatUtility.StopDiscovery();

				natDevice = null;
				mapping = null;
			}
			finally
			{
				Locker.Release();
			}
		}
	}
}
