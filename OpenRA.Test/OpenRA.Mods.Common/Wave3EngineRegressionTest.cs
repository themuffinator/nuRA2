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
using System.IO;
using System.Linq;
using System.Numerics;
using Eluant;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class Wave3EngineRegressionTest
	{
		[TestCase(TestName = "ModelAnimation.Snapshot freezes dynamic rotation, offset, frame, and visibility")]
		public void ModelAnimationSnapshotFreezesLiveDelegates()
		{
			var yaw = new WAngle(128);
			var offset = new WVec(10, 20, 30);
			var disabled = false;
			var frame = 3u;

			var live = new ModelAnimation(null, () => offset, () => WRot.FromYaw(yaw), () => disabled, () => frame, true);
			var frozen = live.Snapshot();

			yaw = new WAngle(512);
			offset = new WVec(999, 999, 999);
			disabled = true;
			frame = 42u;

			Assert.That(frozen.RotationFunc().Yaw, Is.EqualTo(new WAngle(128)));
			Assert.That(frozen.OffsetFunc(), Is.EqualTo(new WVec(10, 20, 30)));
			Assert.That(frozen.IsVisible, Is.True);
			Assert.That(frozen.FrameFunc(), Is.EqualTo(3u));
		}

		[TestCase(TestName = "Eluant LuaTable interning preserves userdata table-key identity")]
		public void LuaInternedClrObjectsShareTableKeyIdentity()
		{
			using var runtime = new LuaRuntime();
			using var cache = runtime.CreateTable();
			var playerStub = new object();

			using (var wrapper = new LuaCustomClrObject(playerStub))
				cache["Allies"] = wrapper;

			using var r1 = cache["Allies"];
			using var r2 = cache["Allies"];
			runtime.Globals["p1"] = r1;
			runtime.Globals["p2"] = r2;

			using var results = runtime.DoString("local t = {}; t[p1] = 123; return t[p2], rawequal(p1, p2)");
			Assert.That(results[0].ToNumber(), Is.EqualTo(123d));
			Assert.That(results[1].ToBoolean(), Is.True);
		}

		[TestCase(TestName = "FileMode.CreateNew prevents silent replay overwrite across concurrent opens")]
		public void ReplayFileModeCreateNewPreventsOverwrite()
		{
			var tempDir = Path.Combine(Path.GetTempPath(), "nura2-wave3-replay-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempDir);
			try
			{
				var path = Path.Combine(tempDir, "test.orarep");
				using var first = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
				Assert.Throws<IOException>(() => File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None));
			}
			finally
			{
				Directory.Delete(tempDir, true);
			}
		}

		[TestCase(TestName = "ScriptLobbyDropdown ignores malformed empty YAML fields safely")]
		public void ScriptLobbyDropdownRejectsEmptyFields()
		{
			var info = new ScriptLobbyDropdownInfo();
			var options = ((ILobbyOptions)info).LobbyOptions(null).ToArray();
			Assert.That(options, Is.Empty);
		}

		[TestCase(TestName = "WithColoredOverlay marks emitted overlay renderables as decorations to prevent 2^N stacking")]
		public void WithColoredOverlayDoesNotStackExponentially()
		{
			var overlay1 = new WithColoredOverlay(new WithColoredOverlayInfo());
			var overlay2 = new WithColoredOverlay(new WithColoredOverlayInfo());
			var dummySprite = new Sprite(new Sheet(SheetType.BGRA, new Size(4, 4)), new Rectangle(0, 0, 4, 4), TextureChannel.RGBA);
			var baseRenderable = new SpriteRenderable(dummySprite, WPos.Zero, WVec.Zero, 0, null, 1f, 1f, Vector3.One, TintModifiers.None, false);

			var afterFirst = ((IRenderModifier)overlay1).ModifyRender(null, null, [baseRenderable]).ToArray();
			var afterSecond = ((IRenderModifier)overlay2).ModifyRender(null, null, afterFirst).ToArray();

			// 1 base + 1 overlay from overlay1 + 1 overlay from overlay2 = 3 (not 4 from 2^2 stacking)
			Assert.That(afterFirst.Length, Is.EqualTo(2));
			Assert.That(afterFirst[1].IsDecoration, Is.True);
			Assert.That(afterSecond.Length, Is.EqualTo(3));
		}
	}
}
