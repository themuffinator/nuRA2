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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using OpenRA.Server;

namespace OpenRA.Network
{
	public enum ConnectionState
	{
		PreConnecting,
		NotConnected,
		Connecting,
		Connected,
	}

	public interface IConnection : IDisposable
	{
		int LocalClientId { get; }
		void StartGame();
		void Send(int frame, IEnumerable<Order> orders);
		void SendImmediate(IEnumerable<Order> orders);
		void SendSync(int frame, int syncHash, ulong defeatState);
		void Receive(OrderManager orderManager);
	}

	public sealed class EchoConnection : IConnection
	{
		const int LocalClientId = 1;
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = [];
		readonly Queue<(int Frame, OrderPacket Orders)> orders = [];
		readonly Queue<OrderPacket> immediateOrders = [];
		bool disposed;

		int IConnection.LocalClientId => LocalClientId;

		void IConnection.StartGame()
		{
			// Inject an empty frame to fill the gap we are making by projecting forward orders
			orders.Enqueue((0, new OrderPacket([])));
		}

		void IConnection.Send(int frame, IEnumerable<Order> o)
		{
			orders.Enqueue((frame, new OrderPacket(o)));
		}

		void IConnection.SendImmediate(IEnumerable<Order> o)
		{
			immediateOrders.Enqueue(new OrderPacket(o));
		}

		void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
		{
			sync.Enqueue((frame, syncHash, defeatState));
		}

		void IConnection.Receive(OrderManager orderManager)
		{
			while (immediateOrders.TryDequeue(out var i))
			{
				orderManager.ReceiveImmediateOrders(LocalClientId, i);

				// An immediate order may trigger a chain of actions that disposes the OrderManager and connection.
				// Bail out to avoid potential problems from acting on disposed objects.
				if (disposed)
					break;
			}

			// Project orders forward to the next frame
			while (orders.TryDequeue(out var o))
				orderManager.ReceiveOrders(LocalClientId, (o.Frame + 1, o.Orders));

			while (sync.TryDequeue(out var s))
				orderManager.ReceiveSync(s);
		}

		void IDisposable.Dispose()
		{
			disposed = true;
		}
	}

	public sealed class NetworkConnection : IConnection
	{
		public readonly ConnectionTarget Target;
		internal ReplayRecorder Recorder { get; private set; }
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sentSync = [];
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> queuedSyncPackets = [];

		readonly Queue<(int Frame, OrderPacket Orders)> sentOrders = [];
		readonly Queue<OrderPacket> sentImmediateOrders = [];
		readonly ConcurrentQueue<(int FromClient, byte[] Data)> receivedPackets = [];
		readonly Lock tcpLock = new();
		TcpClient tcp;
		volatile ConnectionState connectionState = ConnectionState.Connecting;
		volatile int clientId;
		volatile bool disposed;

		public NetworkConnection(ConnectionTarget target)
		{
			Target = target;
			new Thread(NetworkConnectionConnect)
			{
				Name = $"{GetType().Name} (connect to {target})",
				IsBackground = true
			}.Start();
		}

		public ConnectionState ConnectionState => connectionState;

		public IPEndPoint EndPoint { get; private set; }

		public string ErrorMessage { get; private set; }

		void NetworkConnectionConnect()
		{
			var endpoints = Target.GetConnectEndPoints().ToList();
			if (endpoints.Count == 0 || disposed)
			{
				if (!disposed)
					ErrorMessage = "Failed to resolve address";
				connectionState = ConnectionState.NotConnected;
				return;
			}

			var queue = new BlockingCollection<TcpClient>();
			var remainingAttempts = endpoints.Count;
			var pendingDisposals = endpoints.Count + 1;

			foreach (var endpoint in endpoints)
			{
				new Thread(() =>
				{
					TcpClient client = null;
					try
					{
						client = new TcpClient(endpoint.AddressFamily) { NoDelay = true };
						client.Connect(endpoint.Address, endpoint.Port);

						if (disposed)
						{
							client.Close();
							return;
						}

						try
						{
							queue.Add(client);
							client = null;
						}
						catch (Exception)
						{
							// Another connection was faster or the connection was disposed.
							client?.Close();
						}
					}
					catch (Exception ex)
					{
						client?.Close();
						ErrorMessage = "Failed to connect";
						Log.Write("client", $"Failed to connect to {endpoint}: {ex.Message}");
					}
					finally
					{
						if (Interlocked.Decrement(ref remainingAttempts) == 0)
						{
							try
							{
								queue.CompleteAdding();
							}
							catch (ObjectDisposedException)
							{
							}
						}

						if (Interlocked.Decrement(ref pendingDisposals) == 0)
							queue.Dispose();
					}
				})
				{
					Name = $"{GetType().Name} (connect to {endpoint})",
					IsBackground = true
				}.Start();
			}

			// Wait up to 5s for a successful connection. This should hopefully be enough because such high latency makes the game unplayable anyway.
			TcpClient connected = null;
			try
			{
				queue.TryTake(out connected, 5000);
			}
			catch (InvalidOperationException)
			{
			}

			var startReceive = false;
			if (connected != null)
			{
				lock (tcpLock)
				{
					if (disposed)
						connected.Close();
					else
					{
						tcp = connected;
						EndPoint = (IPEndPoint)tcp.Client.RemoteEndPoint;
						startReceive = true;
					}
				}
			}

			if (startReceive)
			{
				new Thread(NetworkConnectionReceive)
				{
					Name = $"{GetType().Name} (receive from {EndPoint})",
					IsBackground = true
				}.Start();
			}
			else
				connectionState = ConnectionState.NotConnected;

			// Close all unneeded connections in the queue and make sure new ones are closed on the connect thread.
			queue.CompleteAdding();
			foreach (var client in queue)
				client.Close();

			if (Interlocked.Decrement(ref pendingDisposals) == 0)
				queue.Dispose();
		}

		void NetworkConnectionReceive()
		{
			try
			{
				var stream = tcp.GetStream();
				var handshakeProtocol = stream.ReadInt32();

				if (handshakeProtocol != ProtocolVersion.Handshake)
					throw new InvalidOperationException($"Handshake protocol version mismatch. Server={handshakeProtocol} Client={ProtocolVersion.Handshake}");

				clientId = stream.ReadInt32();
				connectionState = ConnectionState.Connected;

				while (!disposed)
				{
					var len = stream.ReadInt32();
					var client = stream.ReadInt32();
					if (len <= 0 || len > Server.Connection.MaxOrderLength)
						throw new InvalidDataException($"Received invalid packet length {len} from client {client}.");

					var buf = stream.ReadBytes(len);
					receivedPackets.Enqueue((client, buf));
				}
			}
			catch (Exception ex)
			{
				if (!disposed)
				{
					ErrorMessage = "Connection failed";
					Log.Write("client", $"Connection to {EndPoint} failed: {ex.Message}");
				}
			}
			finally
			{
				connectionState = ConnectionState.NotConnected;
			}
		}

		int IConnection.LocalClientId => clientId;

		void IConnection.StartGame() { }

		void IConnection.Send(int frame, IEnumerable<Order> orders)
		{
			var o = OrderPacket.Create(orders);
			sentOrders.Enqueue((frame, o));
			Send(o.Serialize(frame));
		}

		void IConnection.SendImmediate(IEnumerable<Order> orders)
		{
			var o = OrderPacket.Create(orders);
			sentImmediateOrders.Enqueue(o);
			Send(o.Serialize(0));
		}

		void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
		{
			// Send sync packets together with the next set of orders.
			// This was originally explained as reducing network bandwidth
			// (TCP overhead?), but the original discussions have been lost to time.
			// Add the sync packets to the send queue before adding them to the local sync queue in the Send() method.
			// Otherwise the client will process the local sync queue before sending the packet.
			queuedSyncPackets.Enqueue((frame, syncHash, defeatState));
		}

		readonly MemoryStream sendBuffer = new();

		void Send(byte[] packet)
		{
			try
			{
				NetworkStream stream;
				lock (tcpLock)
				{
					if (tcp == null || !tcp.Connected)
						return;

					stream = tcp.GetStream();
				}

				sendBuffer.SetLength(0);
				sendBuffer.Write(packet.Length);
				sendBuffer.Write(packet);

				foreach (var s in queuedSyncPackets)
				{
					var q = OrderIO.SerializeSync(s);

					sendBuffer.Write(q.Length);
					sendBuffer.Write(q);

					sentSync.Enqueue(s);
				}

				queuedSyncPackets.Clear();
				sendBuffer.WriteTo(stream);
			}
			catch (SocketException) { /* drop this on the floor; we'll pick up the disconnect from the reader thread */ }
			catch (ObjectDisposedException) { /* ditto */ }
			catch (InvalidOperationException) { /* ditto */ }
			catch (IOException) { /* ditto */ }
		}

		void IConnection.Receive(OrderManager orderManager)
		{
			// Locally generated orders
			while (sentImmediateOrders.TryDequeue(out var i))
			{
				orderManager.ReceiveImmediateOrders(clientId, i);
				Recorder?.Receive(clientId, i.Serialize(0));

				// An immediate order may trigger a chain of actions that disposes the OrderManager and connection.
				// Bail out to avoid potential problems from acting on disposed objects.
				if (disposed)
					return;
			}

			while (sentSync.TryDequeue(out var s))
			{
				orderManager.ReceiveSync(s);
				Recorder?.Receive(clientId, OrderIO.SerializeSync(s));
			}

			// Orders from other players
			while (receivedPackets.TryDequeue(out var p))
			{
				if (OrderIO.TryParseDisconnect(p, out var disconnect))
				{
					orderManager.ReceiveDisconnect(disconnect.ClientId, disconnect.Frame);
					Recorder?.Receive(p.FromClient, p.Data);
				}
				else if (OrderIO.TryParseSync(p.Data, out var sync))
				{
					orderManager.ReceiveSync(sync);
					Recorder?.Receive(p.FromClient, p.Data);
				}
				else if (OrderIO.TryParseTickScale(p, out var scale))
					orderManager.ReceiveTickScale(scale);
				else if (OrderIO.TryParsePingRequest(p, out var timestamp))
				{
					// Note that processing this here, rather than in NetworkConnectionReceive,
					// so that poor world tick performance can be reflected in the latency measurement
					var queueLength = (byte)Math.Min(orderManager.OrderQueueLength, byte.MaxValue);
					Send(OrderIO.SerializePingResponse(timestamp, queueLength));
				}
				else if (OrderIO.TryParseAck(p, out var ackFrame, out var ackCount))
				{
					if (ackCount > sentOrders.Count)
						throw new InvalidOperationException($"Received Ack for {ackCount} > {sentOrders.Count} frames.");

					// The Acknowledgement packet is a placeholder that tells us to process the first packet in our
					// local sent buffer and the frame at which it should be applied. This is an optimization to avoid having
					// to send the (much larger than 5 byte) packet back to us over the network.
					OrderPacket packet;
					if (ackCount != 1)
					{
						var orders = Enumerable.Range(0, ackCount)
							.Select(i => sentOrders.Dequeue().Orders);
						packet = OrderPacket.Combine(orders);
					}
					else
						packet = sentOrders.Dequeue().Orders;

					orderManager.ReceiveOrders(clientId, (ackFrame, packet));
					Recorder?.Receive(clientId, packet.Serialize(ackFrame));
				}
				else if (OrderIO.TryParseOrderPacket(p.Data, out var orders))
				{
					if (orders.Frame == 0)
						orderManager.ReceiveImmediateOrders(p.FromClient, orders.Orders);
					else
						orderManager.ReceiveOrders(p.FromClient, orders);

					Recorder?.Receive(p.FromClient, p.Data);
				}
				else
					throw new InvalidDataException($"Received unknown packet from client {p.FromClient} with length {p.Data.Length}");

				// An immediate order may trigger a chain of actions that disposes the OrderManager and connection.
				// Bail out to avoid potential problems from acting on disposed objects.
				if (disposed)
					return;
			}
		}

		public void StartRecording(Func<string> chooseFilename)
		{
			// If we have a previous recording then save/dispose it and start a new one.
			Recorder?.Dispose();
			Recorder = new ReplayRecorder(chooseFilename);
		}

		void IDisposable.Dispose()
		{
			TcpClient clientToClose;
			lock (tcpLock)
			{
				if (disposed)
					return;

				disposed = true;
				clientToClose = tcp;
			}

			// Closing the stream will cause any reads on the receiving thread to throw.
			// This will mark the connection as no longer connected and the thread will terminate cleanly.
			clientToClose?.Close();

			Recorder?.Dispose();
		}
	}
}
