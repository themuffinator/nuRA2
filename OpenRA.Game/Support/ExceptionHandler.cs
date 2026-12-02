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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace OpenRA
{
	public static class ExceptionHandler
	{
		static readonly Lock ReportLock = new();
		static Exception lastHandledException;

		public static void HandleFatalError(Exception ex)
		{
			if (ex == null)
				return;

			lock (ReportLock)
			{
				if (ReferenceEquals(lastHandledException, ex))
					return;

				lastHandledException = ex;
			}

			var exceptionName = "exception-" + DateTime.UtcNow.ToString("yyyy-MM-ddTHHmmssZ", CultureInfo.InvariantCulture) + ".log";
			var header = BuildHeader();
			var rpt = BuildExceptionReport(ex).ToString();
			string logPath;

			if (!Log.IsDisposed)
			{
				Log.AddChannel("exception", exceptionName);
				logPath = Log.GetChannelFilename("exception");

				if (header.Length > 0)
					Log.Write("exception", header.TrimEnd());

				Log.Write("exception", rpt);
				Log.Flush();
			}
			else
			{
				try
				{
					var logsDir = Path.Combine(Platform.SupportDir, "Logs");
					Directory.CreateDirectory(logsDir);
					logPath = Path.Combine(logsDir, exceptionName);
					File.WriteAllText(logPath, header + rpt);
				}
				catch
				{
					logPath = null;
				}
			}

			if (!string.IsNullOrEmpty(logPath))
				Console.Error.WriteLine($"Crash log written to: {logPath}");

			Console.Error.WriteLine(rpt);
		}

		static string BuildHeader()
		{
			var sb = new StringBuilder();

			if (Game.EngineVersion != null)
				sb.AppendLine(CultureInfo.InvariantCulture, $"OpenRA engine version {Game.EngineVersion}");

			if (Game.ModData != null)
			{
				var manifest = Game.ModData.Manifest;
				sb.AppendLine(CultureInfo.InvariantCulture, $"{manifest.Id} mod version {manifest.Metadata.Version}");
			}

			var world = Game.OrderManager?.World;
			if (world?.Map != null)
			{
				var map = world.Map;
				sb.AppendLine(CultureInfo.InvariantCulture, $"on map {map.Uid} ({map.Title} by {map.Author}) at tick {world.WorldTick}.");
			}

			sb.AppendLine(CultureInfo.InvariantCulture, $"Date: {DateTime.UtcNow:u}");
			sb.AppendLine(CultureInfo.InvariantCulture, $"Operating System: {Platform.CurrentPlatform} ({Platform.CurrentArchitecture}, {Environment.OSVersion})");
			sb.AppendLine(CultureInfo.InvariantCulture, $"Runtime Version: {Platform.RuntimeVersion}");
			sb.AppendLine(
				"Installed Language: " +
				$"{CultureInfo.InstalledUICulture.TwoLetterISOLanguageName} (Installed) " +
				$"{CultureInfo.CurrentCulture.TwoLetterISOLanguageName} (Current) " +
				$"{CultureInfo.CurrentUICulture.TwoLetterISOLanguageName} (Current UI)");

			return sb.ToString();
		}

		static StringBuilder BuildExceptionReport(Exception ex)
		{
			return BuildExceptionReport(ex, new StringBuilder(), 0);
		}

		static StringBuilder AppendIndentedLine(this StringBuilder sb, int indent, string message)
		{
			return sb.Append(' ', indent * 2).Append(message).AppendLine();
		}

		static StringBuilder BuildExceptionReport(Exception ex, StringBuilder sb, int indent)
		{
			if (ex == null)
				return sb;

			sb.AppendIndentedLine(indent, $"Exception of type `{ex.GetType().FullName}`: {ex.Message}");

			if (ex is TypeLoadException tle)
			{
				sb.AppendIndentedLine(indent, $"TypeName=`{tle.TypeName}`");
			}
			else if (ex is OutOfMemoryException)
			{
				var gcMemoryBeforeCollect = GC.GetTotalMemory(false);
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();
				sb.AppendIndentedLine(indent, $"GC Memory (post-collect)={GC.GetTotalMemory(false):N0}");
				sb.AppendIndentedLine(indent, $"GC Memory (pre-collect)={gcMemoryBeforeCollect:N0}");

				using (var p = Process.GetCurrentProcess())
				{
					sb.AppendIndentedLine(indent, $"Working Set={p.WorkingSet64:N0}");
					sb.AppendIndentedLine(indent, $"Private Memory={p.PrivateMemorySize64:N0}");
					sb.AppendIndentedLine(indent, $"Virtual Memory={p.VirtualMemorySize64:N0}");
				}
			}
			else
			{
				// TODO: more exception types
			}

			if (ex.InnerException != null)
			{
				sb.AppendIndentedLine(indent, "Inner");
				BuildExceptionReport(ex.InnerException, sb, indent + 1);
			}

			sb.AppendIndentedLine(indent, ex.StackTrace);

			return sb;
		}
	}
}
