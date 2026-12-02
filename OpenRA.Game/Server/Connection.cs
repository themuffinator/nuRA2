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
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace OpenRA.Server
{
	public sealed class Connection : IDisposable
	{
		public const int MaxOrderLength = 1048576;

		// Cap ping history at 15 seconds as a balance between expiring stale state and having enough data for decent statistics
		const int MaxPingSamples = 15;
		const int MaxSendQueueSize = 4096;
		const int BlockingSendTimeoutMs = 10000;

		public readonly int PlayerIndex;
		public readonly string AuthToken;
		public readonly EndPoint EndPoint;
		public readonly Stopwatch ConnectionTimer = Stopwatch.StartNew();

		public long TimeSinceLastResponse => Game.RunTime - Volatile.Read(ref lastReceivedTime);

		public bool TimeoutMessageShown;
		public bool Validated;
		public bool HandshakeReceived;
		public int LastOrdersFrame;

		long lastReceivedTime = Game.RunTime;

		readonly Socket socket;
		readonly BlockingCollection<byte[]> sendQueue = new(MaxSendQueueSize);
		readonly Queue<int> pingHistory = [];

		public Connection(Server server, Socket socket, string authToken)
		{
			PlayerIndex = server.ChooseFreePlayerIndex();
			AuthToken = authToken;
			this.socket = socket;
			EndPoint = socket.RemoteEndPoint;

			new Thread(SendReceiveLoop)
			{
				Name = $"Client communication ({EndPoint})",
				IsBackground = true
			}.Start((server, socket));
		}

		static byte[] CreatePingFrame(long timestamp)
		{
			var frame = new byte[21];
			BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), 13);
			BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), 0);
			BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), 0);
			frame[12] = (byte)OrderType.Ping;
			BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(13, 8), timestamp);
			return frame;
		}

		void SendReceiveLoop(object s)
		{
			var (server, socket) = ((Server, Socket))s;
			socket.Blocking = false;
			socket.NoDelay = true;
			socket.SendTimeout = BlockingSendTimeoutMs;

			var receiveBuffer = new byte[1024];
			var readBuffer = new byte[4096];
			var readStart = 0;
			var readEnd = 0;
			var state = ReceiveState.Header;
			var expectLength = 8;
			var frame = 0;
			var lastPingSent = Stopwatch.StartNew();
			var sentPingTimestamps = new Queue<long>();
			var outstandingPingTimestamps = new HashSet<long>();

			try
			{
				while (true)
				{
					// Poll immediately if outbound packets are queued; otherwise wait briefly for inbound data.
					var pollTimeoutMicros = sendQueue.Count > 0 ? 0 : 5000;
					if (socket.Poll(pollTimeoutMicros, SelectMode.SelectRead))
					{
						var read = socket.Receive(receiveBuffer);
						if (read == 0)
						{
							// Empty packet signals that the client has been dropped
							return;
						}

						if (read > 0)
						{
							var buffered = readEnd - readStart;
							if (readEnd + read > readBuffer.Length)
							{
								if (buffered + read <= readBuffer.Length)
								{
									if (buffered > 0)
										Buffer.BlockCopy(readBuffer, readStart, readBuffer, 0, buffered);
									readStart = 0;
									readEnd = buffered;
								}
								else
								{
									var newSize = Math.Max(readBuffer.Length * 2, buffered + read);
									var nextBuffer = new byte[newSize];
									if (buffered > 0)
										Buffer.BlockCopy(readBuffer, readStart, nextBuffer, 0, buffered);
									readBuffer = nextBuffer;
									readStart = 0;
									readEnd = buffered;
								}
							}

							Buffer.BlockCopy(receiveBuffer, 0, readBuffer, readEnd, read);
							readEnd += read;
							Volatile.Write(ref lastReceivedTime, Game.RunTime);
							TimeoutMessageShown = false;
						}

						while (readEnd - readStart >= expectLength)
						{
							var offset = readStart;
							readStart += expectLength;

							switch (state)
							{
								case ReceiveState.Header:
								{
									var rawLength = BitConverter.ToInt32(readBuffer, offset);
									frame = BitConverter.ToInt32(readBuffer, offset + 4);
									state = ReceiveState.Data;

									if (rawLength < 4 || (server.IsMultiplayer && rawLength - 4 > MaxOrderLength))
									{
										Log.Write("server", $"Closing socket connection to {EndPoint} because of excessive order length: {rawLength}");
										return;
									}

									expectLength = rawLength - 4;
									break;
								}

								case ReceiveState.Data:
								{
									// Ping packets are sent and processed internally within this thread to reduce
									// server-introduced latencies from polling loops
									if (expectLength == 10 && readBuffer[offset] == (byte)OrderType.Ping)
									{
										var timestamp = BitConverter.ToInt64(readBuffer, offset + 1);
										if (outstandingPingTimestamps.Remove(timestamp))
										{
											var latency = Game.RunTime - timestamp;
											if (latency >= 0 && latency <= int.MaxValue)
											{
												if (pingHistory.Count == MaxPingSamples)
													pingHistory.Dequeue();

												pingHistory.Enqueue((int)latency);
												server.OnConnectionPing(this, pingHistory.ToArray(), readBuffer[offset + 9]);
											}
										}
									}
									else
									{
										var bytes = new byte[expectLength];
										if (expectLength > 0)
											Buffer.BlockCopy(readBuffer, offset, bytes, 0, expectLength);
										server.OnConnectionPacket(this, frame, bytes);
									}

									expectLength = 8;
									state = ReceiveState.Header;

									break;
								}
							}
						}

						if (readStart == readEnd)
							readStart = readEnd = 0;
					}

					// Client has been dropped by the server
					if (sendQueue.IsCompleted)
						return;

					// Regularly check player ping
					if (lastPingSent.ElapsedMilliseconds > 1000)
					{
						var timestamp = Game.RunTime;
						if (TrySendData(CreatePingFrame(timestamp)))
						{
							if (sentPingTimestamps.Count == MaxPingSamples)
								outstandingPingTimestamps.Remove(sentPingTimestamps.Dequeue());

							sentPingTimestamps.Enqueue(timestamp);
							outstandingPingTimestamps.Add(timestamp);
							lastPingSent.Restart();
						}
					}

					// Send all data immediately, we will block again on read
					while (sendQueue.TryTake(out var data, 0))
					{
						var start = 0;
						var length = data.Length;

						// Non-blocking sends are free to send only part of the data
						while (start < length)
						{
							var sent = socket.Send(data, start, length - start, SocketFlags.None, out var error);
							if (error == SocketError.WouldBlock)
							{
								Log.Write("server", $"Non-blocking send of {length - start} bytes failed. Falling back to blocking send.");
								socket.Blocking = true;
								sent = socket.Send(data, start, length - start, SocketFlags.None);
								socket.Blocking = false;
							}
							else if (error != SocketError.Success)
								throw new SocketException((int)error);

							if (sent <= 0)
								throw new SocketException((int)SocketError.ConnectionReset);

							start += sent;
						}
					}
				}
			}
			catch (SocketException e)
			{
				Log.Write("server", $"Closing socket connection to {EndPoint} because of socket error: {e}");
			}
			finally
			{
				server.OnConnectionDisconnect(this);
				socket.Dispose();
			}
		}

		public bool TrySendData(byte[] data)
		{
			if (sendQueue.IsAddingCompleted)
				return false;

			try
			{
				return sendQueue.TryAdd(data);
			}
			catch (InvalidOperationException)
			{
				// Occurs if the collection is marked completed for adding by another thread.
				return false;
			}
		}

		public void Dispose()
		{
			// Tell the sendReceiveThread that the socket should be closed
			sendQueue.CompleteAdding();
			try
			{
				socket.Shutdown(SocketShutdown.Both);
			}
			catch (Exception)
			{
			}
		}
	}

	public enum ReceiveState { Header, Data }
}
