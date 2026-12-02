#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class TraitDictionaryTest
	{
		interface ITestTick
		{
			void OnTick();
		}

		sealed class TestTickTrait(Action callback) : ITestTick
		{
			public void OnTick() => callback();
		}

		static Actor CreateStubActor(uint actorId)
		{
			var actor = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
			var actorIdField = typeof(Actor).GetField(nameof(Actor.ActorID), BindingFlags.Instance | BindingFlags.Public);
			Assert.That(actorIdField, Is.Not.Null);
			actorIdField.SetValue(actor, actorId);
			return actor;
		}

		[TestCase(TestName = "TraitDictionary allows appending higher-ActorID traits during ApplyToActorsWithTrait across reallocations")]
		public void AppendingHigherActorIdDuringIterationSucceedsWithoutVisitingNewTraits()
		{
			var dict = new TraitDictionary();
			var visited = new List<uint>();

			var a1 = CreateStubActor(1);
			var a2 = CreateStubActor(2);
			var spawned = false;

			dict.AddTrait(a1, new TestTickTrait(() =>
			{
				visited.Add(1);
				if (spawned)
					return;

				spawned = true;

				// Append enough new actors during iteration to force List<T> backing-array reallocations.
				for (uint id = 3; id <= 32; id++)
				{
					var capturedId = id;
					dict.AddTrait(CreateStubActor(capturedId), new TestTickTrait(() => visited.Add(capturedId)));
				}
			}));
			dict.AddTrait(a2, new TestTickTrait(() => visited.Add(2)));

			Assert.DoesNotThrow(() => dict.ApplyToActorsWithTrait<ITestTick>((_, trait) => trait.OnTick()));
			Assert.That(visited, Is.EqualTo(new uint[] { 1, 2 }));

			// Next iteration should visit all newly appended traits too.
			visited.Clear();
			dict.ApplyToActorsWithTrait<ITestTick>((_, trait) => trait.OnTick());
			Assert.That(visited.Count, Is.EqualTo(32));
			Assert.That(visited[0], Is.EqualTo(1u));
			Assert.That(visited[31], Is.EqualTo(32u));
		}

		[TestCase(TestName = "TraitDictionary throws when inserting out-of-order ActorID or removing actor during iteration")]
		public void OutOfOrderInsertOrRemoveDuringIterationThrows()
		{
			var dict = new TraitDictionary();
			var a10 = CreateStubActor(10);
			var a5 = CreateStubActor(5);

			dict.AddTrait(a10, new TestTickTrait(() =>
			{
				Assert.Throws<InvalidOperationException>(() =>
					dict.AddTrait(a5, new TestTickTrait(() => { })));
				Assert.Throws<InvalidOperationException>(() =>
					dict.RemoveActor(a10));
			}));

			dict.ApplyToActorsWithTrait<ITestTick>((_, trait) => trait.OnTick());
		}

		[TestCase(TestName = "ExceptionHandler writes and flushes exception log immediately and deduplicates repeated reports")]
		public void ExceptionHandlerWritesFlushedLogAndDeduplicates()
		{
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-exhandler-" + Guid.NewGuid().ToString("N"));
			var previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			try
			{
				var marker = "nura2-crash-log-test-" + Guid.NewGuid().ToString("N");
				var ex = new InvalidOperationException(marker);

				ExceptionHandler.HandleFatalError(ex);
				ExceptionHandler.HandleFatalError(ex);

				var logPath = Log.GetChannelFilename("exception");
				Assert.That(logPath, Is.Not.Null.And.Not.Empty);
				Assert.That(File.Exists(logPath), Is.True, "Crash log should exist on disk immediately after HandleFatalError.");

				string content;
				using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
				using (var reader = new StreamReader(fs))
					content = reader.ReadToEnd();

				var firstIndex = content.IndexOf(marker, StringComparison.Ordinal);
				Assert.That(firstIndex, Is.GreaterThanOrEqualTo(0), "Crash log must contain the exception message.");
				Assert.That(content.IndexOf(marker, firstIndex + marker.Length, StringComparison.Ordinal), Is.EqualTo(-1),
					"Duplicate HandleFatalError calls for the same exception instance must be deduplicated.");
			}
			finally
			{
				Platform.SetSupportDirForTests(previousSupportDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}
	}
}
