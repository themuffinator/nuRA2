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
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Channels;

namespace OpenRA
{
	public struct ChannelInfo
	{
		public string Filename;
		public bool IsTimestamped;
		public TextWriter Writer;
	}

	readonly record struct ChannelData(string Channel, string Text, ManualResetEventSlim FlushSignal = null);

	public static class Log
	{
		const int CreateLogFileMaxRetryCount = 128;

		static readonly ConcurrentDictionary<string, ChannelInfo> Channels = [];
		static readonly Channel<ChannelData> Channel;
		static readonly ChannelWriter<ChannelData> ChannelWriter;
		static readonly CancellationTokenSource CancellationToken = new();

		static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(5);
		static readonly Timer Timer;
		static readonly Thread Thread;
		static int disposed;

		static Log()
		{
			Channel = System.Threading.Channels.Channel.CreateUnbounded<ChannelData>();
			ChannelWriter = Channel.Writer;

			Thread = new Thread(DoWork)
			{
				Name = "OpenRA Logging Thread",
				IsBackground = true
			};

			Thread.Start(CancellationToken.Token);

			Timer = new Timer(FlushToDisk, CancellationToken.Token, FlushInterval, Timeout.InfiniteTimeSpan);
		}

		static void FlushToDisk(object state)
		{
			if (Volatile.Read(ref disposed) != 0)
				return;

			FlushToDisk();

			var token = (CancellationToken)state;
			if (!token.IsCancellationRequested && Volatile.Read(ref disposed) == 0)
			{
				try
				{
					Timer.Change(FlushInterval, Timeout.InfiniteTimeSpan);
				}
				catch (ObjectDisposedException)
				{
				}
			}
		}

		static void FlushToDisk()
		{
			foreach (var (_, channel) in Channels)
			{
				try
				{
					channel.Writer?.Flush();
				}
				catch (ObjectDisposedException)
				{
				}
			}
		}

		static void DoWork(object obj)
		{
			var token = (CancellationToken)obj;
			var reader = Channel.Reader;

			try
			{
				while (reader.WaitToReadAsync(token).AsTask().GetAwaiter().GetResult())
				{
					while (reader.TryRead(out var item))
						ProcessItem(item);
				}
			}
			catch (OperationCanceledException)
			{
			}

			while (reader.TryRead(out var item))
				ProcessItem(item);

			FlushToDisk();
		}

		static void ProcessItem(ChannelData item)
		{
			if (item.FlushSignal != null)
			{
				FlushToDisk();
				item.FlushSignal.Set();
				return;
			}

			WriteValue(item);
		}

		static bool SupportsTimestampAndConsoleMirror(string channelName)
		{
			return channelName != "exception"
				&& channelName != "perf"
				&& channelName != "traitreport"
				&& channelName != "sync";
		}

		static void WriteValue(ChannelData item)
		{
			if (!Channels.TryGetValue(item.Channel, out var channel))
				return;

			var writer = channel.Writer;
			if (writer == null)
				return;

			try
			{
				var debugSettings = Game.Settings?.Debug;
				var allowEnhancements = SupportsTimestampAndConsoleMirror(item.Channel);
				var useTimestamp = channel.IsTimestamped || (allowEnhancements && (debugSettings?.LogTimestamps ?? false));

				string line;
				if (!useTimestamp)
					line = item.Text;
				else
				{
					var format = Game.Settings?.Server?.TimestampFormat ?? "yyyy-MM-ddTHH:mm:ss";
					var timestamp = DateTime.Now.ToString(format, CultureInfo.CurrentCulture);
					line = $"[{timestamp}] {item.Text}";
				}

				writer.WriteLine(line);

				if (allowEnhancements && (debugSettings?.LogToConsole ?? false))
					Console.WriteLine($"[{item.Channel}] {line}");
			}
			catch (Exception)
			{
			}
		}

		static IEnumerable<string> FilenamesForChannel(string baseFilename)
		{
			var path = Platform.SupportDir + "Logs";
			Directory.CreateDirectory(path);

			for (var i = 0; i < CreateLogFileMaxRetryCount; i++)
				yield return Path.Combine(path, i > 0 ? $"{baseFilename}.{i}" : baseFilename);

			throw new ApplicationException($"Error creating log file \"{baseFilename}\"");
		}

		public static void AddChannel(string channelName, string baseFilename, bool isTimestamped = false)
		{
			if (Channels.ContainsKey(channelName))
				return;

			if (string.IsNullOrEmpty(baseFilename))
			{
				Channels.TryAdd(channelName, default);
				return;
			}

			foreach (var filename in FilenamesForChannel(baseFilename))
			{
				try
				{
					var writer = File.CreateText(filename);
					writer.AutoFlush = false;

					Channels.TryAdd(channelName,
						new ChannelInfo
						{
							Filename = filename,
							IsTimestamped = isTimestamped,
							Writer = TextWriter.Synchronized(writer)
						});

					return;
				}
				catch (IOException) { }
			}
		}

		public static bool IsDisposed => Volatile.Read(ref disposed) != 0;

		public static string GetChannelFilename(string channelName)
		{
			return Channels.TryGetValue(channelName, out var channel) ? channel.Filename : null;
		}

		public static void Flush()
		{
			if (Volatile.Read(ref disposed) != 0)
				return;

			using var signal = new ManualResetEventSlim(false);
			if (!ChannelWriter.TryWrite(new ChannelData(null, null, signal)))
				return;

			signal.Wait(2000);
		}

		public static void Write(string channelName, string value)
		{
			ChannelWriter.TryWrite(new ChannelData(channelName, value));
		}

		public static void Write(string channelName, Exception e)
		{
			ChannelWriter.TryWrite(new ChannelData(channelName, $"{e.Message}{Environment.NewLine}{e.StackTrace}"));
		}

		public static void Dispose()
		{
			if (Interlocked.Exchange(ref disposed, 1) != 0)
				return;

			ChannelWriter.TryComplete();
			CancellationToken.Cancel();
			Timer.Dispose();
			Thread.Join(2000);

			foreach (var (_, channel) in Channels)
				channel.Writer?.Dispose();

			Channels.Clear();
			CancellationToken.Dispose();
		}
	}
}
