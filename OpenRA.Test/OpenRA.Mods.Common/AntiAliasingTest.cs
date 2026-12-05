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
using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class AntiAliasingTest
	{
		static string FindRepoRoot()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (Directory.Exists(Path.Combine(dir.FullName, "glsl")) &&
					File.Exists(Path.Combine(dir.FullName, "mods", "common", "chrome", "settings-display.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase(TestName = "AntiAliasing graphic setting defaults to SMAA, clones cleanly, and applies live without restart")]
		public void AntiAliasingDefaultsToSmaaAndAppliesLive()
		{
			var settings = new GraphicSettings();
			Assert.That(settings.AntiAliasing, Is.EqualTo(AntiAliasingMode.SMAA));

			var cloned = settings.Clone();
			Assert.That(cloned.AntiAliasing, Is.EqualTo(AntiAliasingMode.SMAA));

			var supported = new[] { GLProfile.ANGLE, GLProfile.Modern };
			var controllers = new[] { new DisplayController("gpu-0", "GPU", isHighPerformance: true) };

			foreach (var mode in Enum.GetValues<AntiAliasingMode>())
			{
				settings.AntiAliasing = mode;
				Assert.That(
					DisplaySettingsLogic.RequiresRestart(settings, GLProfile.ANGLE, supported, "gpu-0", controllers),
					Is.False,
					$"Changing AntiAliasing to {mode} should not require a restart.");
			}

			Assert.That(AntiAliasingMath.UsesWorldPostProcess(AntiAliasingMode.Off), Is.False);
			Assert.That(AntiAliasingMath.UsesWorldPostProcess(AntiAliasingMode.VoxelSSAA), Is.False);
			Assert.That(AntiAliasingMath.UsesWorldPostProcess(AntiAliasingMode.FXAA), Is.True);
			Assert.That(AntiAliasingMath.UsesWorldPostProcess(AntiAliasingMode.SMAA), Is.True);
		}

		[TestCase(TestName = "SMAA analytical orthogonal coverage matches exact geometry for isometric Z, L, U, and T patterns")]
		public void SmaaOrthoAreaMatchesExactGeometry()
		{
			// Straight edge (open on both ends) and T-junctions yield zero blend
			Assert.That(AntiAliasingMath.ComputeOrthoArea(2, 3, false, false, false, false), Is.EqualTo(Vector2.Zero));
			Assert.That(AntiAliasingMath.ComputeOrthoArea(1, 1, true, true, true, true), Is.EqualTo(Vector2.Zero));

			// Classic RA2 2:1 isometric Z-step (length 2, descending on left, ascending on right)
			var isoLeft = AntiAliasingMath.ComputeOrthoArea(0, 1, upL: false, dnL: true, upR: true, dnR: false);
			var isoRight = AntiAliasingMath.ComputeOrthoArea(1, 0, upL: false, dnL: true, upR: true, dnR: false);
			Assert.That(isoLeft.X, Is.EqualTo(0.25f).Within(1e-5f));
			Assert.That(isoLeft.Y, Is.EqualTo(0f).Within(1e-5f));
			Assert.That(isoRight.X, Is.EqualTo(0f).Within(1e-5f));
			Assert.That(isoRight.Y, Is.EqualTo(0.25f).Within(1e-5f));

			// Reversed 2:1 isometric Z-step
			var revLeft = AntiAliasingMath.ComputeOrthoArea(0, 1, upL: true, dnL: false, upR: false, dnR: true);
			var revRight = AntiAliasingMath.ComputeOrthoArea(1, 0, upL: true, dnL: false, upR: false, dnR: true);
			Assert.That(revLeft.X, Is.EqualTo(0f).Within(1e-5f));
			Assert.That(revLeft.Y, Is.EqualTo(0.25f).Within(1e-5f));
			Assert.That(revRight.X, Is.EqualTo(0.25f).Within(1e-5f));
			Assert.That(revRight.Y, Is.EqualTo(0f).Within(1e-5f));

			// Odd-length Z-step center pixel (L = 3, d1 = 1, d2 = 1 -> crossing at midpoint gives 1/24 on each side)
			var midZ = AntiAliasingMath.ComputeOrthoArea(1, 1, upL: false, dnL: true, upR: true, dnR: false);
			Assert.That(midZ.X, Is.EqualTo(1f / 24f).Within(1e-5f));
			Assert.That(midZ.Y, Is.EqualTo(1f / 24f).Within(1e-5f));

			// L-shape of length 4: integral across all 4 pixels equals triangle area 0.5 * 4 * 0.5 = 1.0
			var lTotal = 0f;
			for (var i = 0; i < 4; i++)
			{
				var a = AntiAliasingMath.ComputeOrthoArea(i, 3 - i, upL: false, dnL: true, upR: false, dnR: false);
				Assert.That(a.Y, Is.EqualTo(0f).Within(1e-5f));
				lTotal += a.X;
			}

			Assert.That(lTotal, Is.EqualTo(1f).Within(1e-5f));

			// Symmetric U-shape of odd length 3: mirrored ends and non-negative midpoint
			var u0 = AntiAliasingMath.ComputeOrthoArea(0, 2, upL: false, dnL: true, upR: false, dnR: true);
			var u1 = AntiAliasingMath.ComputeOrthoArea(1, 1, upL: false, dnL: true, upR: false, dnR: true);
			var u2 = AntiAliasingMath.ComputeOrthoArea(2, 0, upL: false, dnL: true, upR: false, dnR: true);
			Assert.That(u0.X, Is.EqualTo(u2.X).Within(1e-5f));
			Assert.That(u0.Y, Is.EqualTo(0f).Within(1e-5f));
			Assert.That(u1.X, Is.GreaterThan(0f));
			Assert.That(u1.X, Is.LessThan(u0.X));
		}

		[TestCase(TestName = "SMAA diagonal coverage yields symmetric 0.25 on pure 45-degree edges and smooth ramps on tilted slopes")]
		public void SmaaDiagAreaMatchesExactGeometry()
		{
			var pureDiag = AntiAliasingMath.ComputeDiagArea(2, 2, end1Shift: false, end2Shift: false);
			Assert.That(pureDiag.X, Is.EqualTo(0.25f).Within(1e-5f));
			Assert.That(pureDiag.Y, Is.EqualTo(0.25f).Within(1e-5f));

			var bothShift = AntiAliasingMath.ComputeDiagArea(1, 3, end1Shift: true, end2Shift: true);
			Assert.That(bothShift.X, Is.EqualTo(0.25f).Within(1e-5f));
			Assert.That(bothShift.Y, Is.EqualTo(0.25f).Within(1e-5f));

			// Asymmetric tilted diagonal ramps smoothly across the run while conserving 0.5 per pixel
			var start = AntiAliasingMath.ComputeDiagArea(0, 3, end1Shift: true, end2Shift: false);
			var end = AntiAliasingMath.ComputeDiagArea(3, 0, end1Shift: true, end2Shift: false);
			Assert.That(start.X + start.Y, Is.EqualTo(0.5f).Within(1e-5f));
			Assert.That(end.X + end.Y, Is.EqualTo(0.5f).Within(1e-5f));
			Assert.That(start.X, Is.GreaterThan(end.X));
			Assert.That(end.Y, Is.GreaterThan(start.Y));
		}

		[TestCase(TestName = "World-to-screen UV and direct-composite detection handle 1:1, fractional scroll, upscale, and downscale")]
		public void WorldToScreenUvAndDirectCompositeMath()
		{
			// 1:1 native viewport with integer fractional scroll offset (-1, 0) composites directly
			Assert.That(
				AntiAliasingMath.CanDirectCompositeToScreen(new Size(1280, 720), new Size(1280, 720), new Vector2(-1f, 0f)),
				Is.True);

			// Non-integer fractional offset or scaled viewport uses auxiliary AA resolve + composite pass
			Assert.That(
				AntiAliasingMath.CanDirectCompositeToScreen(new Size(1280, 720), new Size(1280, 720), new Vector2(-0.5f, 0f)),
				Is.False);
			Assert.That(
				AntiAliasingMath.CanDirectCompositeToScreen(new Size(1280, 720), new Size(1920, 1080), Vector2.Zero),
				Is.False);
			Assert.That(
				AntiAliasingMath.CanDirectCompositeToScreen(new Size(2560, 1440), new Size(1280, 720), Vector2.Zero),
				Is.False);

			// Verify exact UV mapping for 1280x720 inside 2048x1024 PoT buffer with fractionalOffset = (-1, 0)
			AntiAliasingMath.ComputeWorldToScreenUV(
				new Size(2048, 1024),
				new Size(1280, 720),
				new Vector2(-1f, 0f),
				out var origin,
				out var scale);

			Assert.That(origin.X, Is.EqualTo(1f / 2048f).Within(1e-6f));
			Assert.That(origin.Y, Is.EqualTo(0f).Within(1e-6f));
			Assert.That(scale.X, Is.EqualTo(1280f / 2048f).Within(1e-6f));
			Assert.That(scale.Y, Is.EqualTo(720f / 1024f).Within(1e-6f));

			// Clamp UV stays half-texel inset within the active region
			var clamp = AntiAliasingMath.ComputeActiveClampUV(new Size(2048, 1024), new Size(1281, 721));
			Assert.That(clamp.X, Is.EqualTo(0.5f / 2048f).Within(1e-6f));
			Assert.That(clamp.Y, Is.EqualTo(0.5f / 1024f).Within(1e-6f));
			Assert.That(clamp.Z, Is.EqualTo(1280.5f / 2048f).Within(1e-6f));
			Assert.That(clamp.W, Is.EqualTo(720.5f / 1024f).Within(1e-6f));
		}

		[TestCase(TestName = "2x voxel supersampling resolves factors safely and preserves exact even-dimension geometry")]
		public void VoxelSupersamplingGeometryAndSafetyGuard()
		{
			var tl = new Vector2(-24.3f, -19.7f);
			var br = new Vector2(25.1f, 21.4f);

			Assert.That(ModelRenderer.ResolveVoxelSupersampleFactor(AntiAliasingMode.Off, tl, br, 2048), Is.EqualTo(1));
			Assert.That(ModelRenderer.ResolveVoxelSupersampleFactor(AntiAliasingMode.VoxelSSAA, tl, br, 2048), Is.EqualTo(2));
			Assert.That(ModelRenderer.ResolveVoxelSupersampleFactor(AntiAliasingMode.FXAA, tl, br, 2048), Is.EqualTo(2));
			Assert.That(ModelRenderer.ResolveVoxelSupersampleFactor(AntiAliasingMode.SMAA, tl, br, 2048), Is.EqualTo(2));

			// Oversized model must safely fall back to 1x so it never overflows the 2048 render buffer
			Assert.That(
				ModelRenderer.ResolveVoxelSupersampleFactor(AntiAliasingMode.SMAA, new Vector2(-600, -600), new Vector2(600, 600), 2048),
				Is.EqualTo(1));

			ModelRenderer.CalculateSupersampledSpriteGeometry(tl, br, 1, out var size1, out var offset1);
			ModelRenderer.CalculateSupersampledSpriteGeometry(tl, br, 2, out var size2, out var offset2);

			Assert.That(size1.Width % 2, Is.EqualTo(0));
			Assert.That(size1.Height % 2, Is.EqualTo(0));
			Assert.That(size2.Width, Is.EqualTo(size1.Width * 2));
			Assert.That(size2.Height, Is.EqualTo(size1.Height * 2));
			Assert.That(size2.Width % 4, Is.EqualTo(0));
			Assert.That(size2.Height % 4, Is.EqualTo(0));
			Assert.That(offset2, Is.EqualTo(offset1 * 2));
		}

		[TestCase(TestName = "All anti-aliasing GLSL shaders exist and satisfy dual GLSL 140 / 300 es compatibility contracts")]
		public void AntiAliasingShadersDeclareExpectedContracts()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root.");

			var vertPath = Path.Combine(root, "glsl", "aa_world.vert");
			Assert.That(File.Exists(vertPath), Is.True, $"Missing vertex shader at {vertPath}");
			var vert = File.ReadAllText(vertPath);
			Assert.That(vert, Does.Contain("#version {VERSION}"));
			Assert.That(vert, Does.Contain("in vec2 aVertexPosition;"));
			Assert.That(vert, Does.Contain("out vec2 vTexCoord;"));
			Assert.That(vert, Does.Contain("DestOrigin"));
			Assert.That(vert, Does.Contain("DestScale"));
			Assert.That(vert, Does.Contain("SourceOrigin"));
			Assert.That(vert, Does.Contain("SourceScale"));

			var floatSuffixRegex = new Regex(@"\b\d+\.\d+f\b", RegexOptions.Compiled);
			Assert.That(floatSuffixRegex.IsMatch(vert), Is.False, "aa_world.vert must not use 'f' float literal suffixes.");

			var fragmentShaders = new (string FileName, string[] Tokens)[]
			{
				("aa_smaa_edge.frag", ["SourceTexture", "InvTextureSize", "ClampUV", "LocalContrastAdaptationFactor"]),
				("aa_smaa_weight.frag", ["EdgesTexture", "TextureSize", "ActiveSize", "ComputeOrthoArea", "CalculateDiagWeights"]),
				("aa_smaa_blend.frag", ["SourceTexture", "WeightsTexture", "TextureSize", "InvTextureSize", "ClampUV", "ActiveSize", "OutputEdgeMask"]),
				("aa_fxaa.frag", ["SourceTexture", "InvTextureSize", "ClampUV", "OutputEdgeMask", "SubpixQuality"]),
				("aa_composite.frag", ["SourceTexture", "TextureSize", "ClampUV", "TexelStep"])
			};

			foreach (var (fileName, requiredTokens) in fragmentShaders)
			{
				var path = Path.Combine(root, "glsl", fileName);
				Assert.That(File.Exists(path), Is.True, $"Missing fragment shader at {path}");

				var src = File.ReadAllText(path);
				Assert.That(src, Does.Contain("#version {VERSION}"), $"{fileName} missing #version placeholder");
				Assert.That(src, Does.Contain("precision highp float;"), $"{fileName} missing GLES highp precision");
				Assert.That(src, Does.Contain("in vec2 vTexCoord;"), $"{fileName} must read vTexCoord so vertex uniforms stay active");
				Assert.That(src, Does.Contain("out vec4 fragColor;"), $"{fileName} missing fragColor output");
				Assert.That(floatSuffixRegex.IsMatch(src), Is.False, $"{fileName} must not use 'f' float literal suffixes.");

				foreach (var token in requiredTokens)
					Assert.That(src, Does.Contain(token), $"{fileName} missing expected symbol `{token}`.");
			}
		}

		[TestCase(TestName = "Display settings chrome and Fluent bundles define Anti-Aliasing UI controls and localized labels")]
		public void DisplaySettingsChromeAndFluentDefineAntiAliasing()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root.");

			var displayYaml = File.ReadAllText(Path.Combine(root, "mods", "common", "chrome", "settings-display.yaml"));
			Assert.That(displayYaml, Does.Contain("DropDownButton@ANTIALIASING_DROPDOWN"));
			Assert.That(displayYaml, Does.Contain("Label@ANTIALIASING_DESC"));
			Assert.That(displayYaml, Does.Contain("label-antialiasing-dropdown-container.label"));
			Assert.That(displayYaml, Does.Contain("label-antialiasing-dropdown-container.tooltip"));

			var chromeFtl = File.ReadAllText(Path.Combine(root, "mods", "common", "fluent", "chrome.ftl"));
			Assert.That(chromeFtl, Does.Contain("label-antialiasing-dropdown-container"));

			var commonFtl = File.ReadAllText(Path.Combine(root, "mods", "common", "fluent", "common.ftl"));
			Assert.That(commonFtl, Does.Contain("options-antialiasing"));
			Assert.That(commonFtl, Does.Contain(".voxel-ssaa"));
			Assert.That(commonFtl, Does.Contain(".fxaa"));
			Assert.That(commonFtl, Does.Contain(".smaa"));
			Assert.That(commonFtl, Does.Contain("options-antialiasing-desc"));
		}
	}
}
