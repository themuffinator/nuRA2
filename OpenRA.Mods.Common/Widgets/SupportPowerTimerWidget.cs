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
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class SupportPowerTimerWidget : Widget
	{
		const float TwoPi = 2f * MathF.PI;
		const float StartAngle = -MathF.PI / 2f;
		const int RingSegments = 40;
		const int IconSegments = 28;
		const float EdgeFeather = 0.75f;

		[FluentReference("player", "support-power", "time")]
		const string Format = "support-power-timer";

		[FluentReference]
		const string ReadyLabelKey = "support-power-timer-ready";

		[FluentReference("player", "support-power")]
		const string ReadyTooltipFormat = "support-power-timer-ready-tooltip";

		[FluentReference("player", "support-power", "time")]
		const string PausedTooltipFormat = "support-power-timer-paused-tooltip";

		public readonly string Font = "Bold";
		public readonly TextAlign Align = TextAlign.Left;
		public readonly TimerOrder Order = TimerOrder.Descending;

		public readonly string CircularFont = "TinyBold";
		public readonly float CircularOuterRadius = 18f;
		public readonly float CircularRingThickness = 4f;
		public readonly int CircularHorizontalSpacing = 12;
		public readonly int CircularVerticalSpacing = 8;
		public readonly float IconCropFraction = 0.72f;
		public readonly float IconVerticalBias = -0.15f;
		public readonly string TooltipContainer = null;
		public readonly string TooltipTemplate = "SIMPLE_TOOLTIP";

		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly ISuperweaponTimerStyleOverride styleOverride;
		readonly IEnumerable<SupportPowerInstance> powers;
		readonly Color bgDark, bgLight;
		readonly Dictionary<(string Image, string Sequence), Sprite> iconCache = [];
		readonly Lazy<TooltipContainerWidget> tooltipContainer;
		readonly Lazy<LabelWidget> missionTextWidget;
		readonly string readyLabel;

		SpriteFont font;
		SpriteFont circularFont;

		(string Text, Color Color)[] texts;
		CircularTimerEntry[] circularEntries = [];
		CircularTimerSlot[] circularSlots = [];
		Rectangle eventBounds = Rectangle.Empty;

		int hoveredIndex = -1;
		int tooltipToken;
		string currentTooltipText = "";

		public override Rectangle EventBounds => eventBounds;
		public int OccupiedTopLeftBottomY { get; private set; }

		public readonly record struct CircularTimerSlot(Vector2 Center, Rectangle HitBounds);

		readonly struct CircularTimerEntry
		{
			public readonly string LabelText;
			public readonly string TooltipText;
			public readonly Color OwnerColor;
			public readonly float Progress;
			public readonly int RemainingSeconds;
			public readonly bool Ready;
			public readonly bool Active;
			public readonly Sprite IconSprite;
			public readonly PaletteReference IconPalette;

			public CircularTimerEntry(
				string labelText,
				string tooltipText,
				Color ownerColor,
				float progress,
				int remainingSeconds,
				bool ready,
				bool active,
				Sprite iconSprite,
				PaletteReference iconPalette)
			{
				LabelText = labelText;
				TooltipText = tooltipText;
				OwnerColor = ownerColor;
				Progress = progress;
				RemainingSeconds = remainingSeconds;
				Ready = ready;
				Active = active;
				IconSprite = iconSprite;
				IconPalette = iconPalette;
			}
		}

		[ObjectCreator.UseCtor]
		public SupportPowerTimerWidget(World world, WorldRenderer worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
			styleOverride = world.WorldActor.TraitOrDefault<ISuperweaponTimerStyleOverride>();

			powers = world.ActorsWithTrait<SupportPowerManager>()
				.Where(p => !p.Actor.IsDead && !p.Actor.Owner.NonCombatant)
				.SelectMany(s => s.Trait.Powers.Values)
				.Where(p => p.Instances.Count > 0 && p.Info.DisplayTimerRelationships != PlayerRelationship.None && !p.Disabled);

			bgDark = ChromeMetrics.Get<Color>("TextContrastColorDark");
			bgLight = ChromeMetrics.Get<Color>("TextContrastColorLight");
			readyLabel = FluentProvider.GetMessage(ReadyLabelKey);

			tooltipContainer = Exts.Lazy(() =>
				string.IsNullOrEmpty(TooltipContainer) ? null : Ui.Root.GetOrNull<TooltipContainerWidget>(TooltipContainer));
			missionTextWidget = Exts.Lazy(() => Ui.Root.GetOrNull<LabelWidget>("MISSION_TEXT"));
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);
			font = Game.Renderer.Fonts[Font];
			circularFont = Game.Renderer.Fonts[CircularFont];
		}

		public static float CalculateProgress(int remainingTicks, int totalTicks, bool ready)
		{
			if (ready)
				return 1f;

			if (totalTicks <= 0)
				return 0f;

			return Math.Clamp(1f - remainingTicks / (float)totalTicks, 0f, 1f);
		}

		public static Color CalculateTimerLabelColor(Color ownerColor, int remainingSeconds, bool ready)
		{
			if (ready)
				return ownerColor;

			var blend = remainingSeconds switch
			{
				< 60 => 0.90f,
				< 120 => 0.60f,
				< 240 => 0.30f,
				_ => 0f
			};

			return blend <= 0f ? Color.White : LerpColor(Color.White, ownerColor, blend);
		}

		public static CircularTimerSlot[] ComputeCircularLayout(
			int count,
			int areaLeft,
			int areaTop,
			int areaWidth,
			float outerRadius,
			int horizontalSpacing,
			int verticalSpacing,
			int labelHeight,
			TextAlign align = TextAlign.Left)
		{
			if (count <= 0)
				return [];

			var radius = Math.Max(6f, outerRadius);
			var diameter = (int)MathF.Ceiling(radius * 2f);
			var itemStrideX = diameter + Math.Max(0, horizontalSpacing);
			var itemHeight = diameter + 2 + Math.Max(0, labelHeight);
			var itemStrideY = itemHeight + Math.Max(0, verticalSpacing);
			var usableWidth = Math.Max(diameter, areaWidth);
			var maxPerRow = Math.Max(1, (usableWidth + Math.Max(0, horizontalSpacing)) / Math.Max(1, itemStrideX));

			var slots = new CircularTimerSlot[count];
			var index = 0;
			for (var row = 0; index < count; row++)
			{
				var rowCount = Math.Min(maxPerRow, count - index);
				var rowWidth = rowCount * diameter + (rowCount - 1) * Math.Max(0, horizontalSpacing);
				var rowStartX = align switch
				{
					TextAlign.Center => areaLeft + (usableWidth - rowWidth) / 2f + radius,
					TextAlign.Right => areaLeft + usableWidth - rowWidth + radius,
					_ => areaLeft + radius
				};
				var centerY = areaTop + row * itemStrideY + radius + 1f;

				for (var col = 0; col < rowCount; col++)
				{
					var centerX = rowStartX + col * itemStrideX;
					var hitRect = new Rectangle(
						(int)MathF.Floor(centerX - radius - 2f),
						(int)MathF.Floor(centerY - radius - 2f),
						diameter + 4,
						itemHeight + 4);
					slots[index++] = new CircularTimerSlot(new Vector2(centerX, centerY), hitRect);
				}
			}

			return slots;
		}

		public static bool ShouldUseCircularStyle(SuperweaponTimerStyle setting, bool isCampaign)
		{
			return setting == SuperweaponTimerStyle.Circular && !isCampaign;
		}

		bool IsCampaignClassicForced =>
			(styleOverride?.ForceClassicSuperweaponTimers ?? false)
			|| world.Map.Visibility == MapVisibility.MissionSelector;

		public bool UseCircularStyle =>
			ShouldUseCircularStyle(Game.Settings?.Game.SuperweaponTimers ?? SuperweaponTimerStyle.Circular, IsCampaignClassicForced);

		public override bool EventBoundsContains(int2 location)
		{
			if (!UseCircularStyle || circularSlots.Length == 0 || !eventBounds.Contains(location))
				return false;

			for (var i = 0; i < circularSlots.Length; i++)
				if (circularSlots[i].HitBounds.Contains(location))
					return true;

			return false;
		}

		public override string GetCursor(int2 pos) => null;

		public override void Tick()
		{
			font ??= Game.Renderer.Fonts[Font];
			circularFont ??= Game.Renderer.Fonts[CircularFont];

			var displayedPowers = powers.Where(p =>
			{
				var owner = p.Instances[0].Self.Owner;
				var viewer = owner.World.RenderPlayer ?? owner.World.LocalPlayer;
				return viewer == null || p.Info.DisplayTimerRelationships.HasRelationship(owner.RelationshipWith(viewer));
			});

			if (UseCircularStyle)
			{
				texts = null;
				UpdateCircularEntries(displayedPowers);
				OccupiedTopLeftBottomY = circularSlots.Length > 0 ? eventBounds.Bottom : 0;
				UpdateTooltip();
				return;
			}

			ClearTooltip();
			circularEntries = [];
			circularSlots = [];
			eventBounds = Rectangle.Empty;

			texts = displayedPowers.Select(p =>
			{
				var self = p.Instances[0].Self;
				var time = WidgetUtils.FormatTime(p.RemainingTicks, false, self.World.Timestep);
				var text = FluentProvider.GetMessage(Format,
					"player", self.Owner.ResolvedPlayerName,
					"support-power", p.Name,
					"time", time);

				var color = !p.Ready || Game.LocalTick % 50 < 25 ? self.OwnerColor() : Color.White;

				return (text, color);
			}).ToArray();

			if (IsCampaignClassicForced || texts.Length == 0 || Order != TimerOrder.Descending)
			{
				OccupiedTopLeftBottomY = 0;
			}
			else
			{
				var lineHeight = font.Measure("0:00").Y + 5;
				OccupiedTopLeftBottomY = RenderBounds.Y + texts.Length * lineHeight;
			}
		}

		void UpdateCircularEntries(IEnumerable<SupportPowerInstance> displayedPowers)
		{
			var ordered = displayedPowers
				.OrderBy(p => p.RemainingTicks)
				.ThenBy(p => p.Info.SupportPowerPaletteOrder)
				.ThenBy(p => p.Instances[0].Self.Owner.InternalName, StringComparer.Ordinal)
				.ThenBy(p => p.Key, StringComparer.Ordinal)
				.ToList();

			if (ordered.Count == 0)
			{
				circularEntries = [];
				circularSlots = [];
				eventBounds = Rectangle.Empty;
				return;
			}

			circularEntries = new CircularTimerEntry[ordered.Count];
			for (var i = 0; i < ordered.Count; i++)
			{
				var p = ordered[i];
				var self = p.Instances[0].Self;
				var ownerName = self.Owner.ResolvedPlayerName;
				var time = WidgetUtils.FormatTime(p.RemainingTicks, false, self.World.Timestep);
				var labelText = p.Ready ? readyLabel : time;
				string tooltipText;
				if (p.Ready)
				{
					tooltipText = FluentProvider.GetMessage(ReadyTooltipFormat,
						"player", ownerName,
						"support-power", p.Name);
				}
				else if (!p.Active)
				{
					tooltipText = FluentProvider.GetMessage(PausedTooltipFormat,
						"player", ownerName,
						"support-power", p.Name,
						"time", time);
				}
				else
				{
					tooltipText = FluentProvider.GetMessage(Format,
						"player", ownerName,
						"support-power", p.Name,
						"time", time);
				}

				var iconSprite = TryGetIconSprite(p.Info);
				var iconPalette = iconSprite != null && worldRenderer != null
					? worldRenderer.Palette(p.Info.IconPalette)
					: null;

				var remainingSeconds = (int)Math.Ceiling(p.RemainingTicks * self.World.Timestep / 1000f);
				circularEntries[i] = new CircularTimerEntry(
					labelText,
					tooltipText,
					self.OwnerColor(),
					CalculateProgress(p.RemainingTicks, p.TotalTicks, p.Ready),
					remainingSeconds,
					p.Ready,
					p.Active,
					iconSprite,
					iconPalette);
			}

			var rb = RenderBounds;
			var areaWidth = rb.Width > 0 ? rb.Width : Math.Max(1, Game.Renderer.Resolution.Width - rb.X * 2);
			var areaTop = rb.Y;
			if (Align == TextAlign.Center)
			{
				var missionText = missionTextWidget.Value;
				if (missionText != null && missionText.IsVisible() && !string.IsNullOrWhiteSpace(missionText.GetText()))
					areaTop = Math.Max(areaTop, missionText.RenderBounds.Bottom + 4);
			}

			var labelHeight = circularFont.Measure("0:00").Y;
			circularSlots = ComputeCircularLayout(
				circularEntries.Length,
				rb.X,
				areaTop,
				areaWidth,
				CircularOuterRadius,
				CircularHorizontalSpacing,
				CircularVerticalSpacing,
				labelHeight,
				Align);

			var union = circularSlots[0].HitBounds;
			for (var i = 1; i < circularSlots.Length; i++)
				union = Rectangle.Union(union, circularSlots[i].HitBounds);

			eventBounds = union;
		}

		Sprite TryGetIconSprite(SupportPowerInfo info)
		{
			if (info == null || string.IsNullOrEmpty(info.IconImage) || string.IsNullOrEmpty(info.Icon))
				return null;

			var key = (info.IconImage, info.Icon);
			if (iconCache.TryGetValue(key, out var cached))
				return cached;

			Sprite sprite = null;
			if (world.Map.Sequences.HasSequence(info.IconImage, info.Icon))
			{
				var anim = new Animation(world, info.IconImage);
				anim.Play(info.Icon);
				sprite = anim.Image;
			}

			iconCache[key] = sprite;
			return sprite;
		}

		void UpdateTooltip()
		{
			var tc = tooltipContainer.Value;
			if (tc == null)
				return;

			if (Ui.MouseOverWidget != this || circularSlots.Length == 0)
			{
				ClearTooltip();
				return;
			}

			var mousePos = Viewport.LastMousePos;
			var hitIndex = -1;
			for (var i = 0; i < circularSlots.Length; i++)
			{
				if (circularSlots[i].HitBounds.Contains(mousePos))
				{
					hitIndex = i;
					break;
				}
			}

			if (hitIndex < 0)
			{
				ClearTooltip();
				return;
			}

			currentTooltipText = circularEntries[hitIndex].TooltipText;
			if (hoveredIndex != hitIndex)
			{
				if (hoveredIndex >= 0)
					tc.RemoveTooltip(tooltipToken);

				hoveredIndex = hitIndex;
				tooltipToken = tc.SetTooltip(TooltipTemplate, new WidgetArgs { { "getText", () => currentTooltipText } });
			}
		}

		void ClearTooltip()
		{
			if (hoveredIndex < 0)
				return;

			tooltipContainer.Value?.RemoveTooltip(tooltipToken);
			hoveredIndex = -1;
			currentTooltipText = "";
		}

		public override void MouseExited()
		{
			ClearTooltip();
		}

		public override void Removed()
		{
			ClearTooltip();
			base.Removed();
		}

		public override void Draw()
		{
			if (!IsVisible())
				return;

			if (UseCircularStyle)
			{
				DrawCircular();
				return;
			}

			if (texts == null || texts.Length == 0)
				return;

			font ??= Game.Renderer.Fonts[Font];

			if (IsCampaignClassicForced)
			{
				// Retail RA2/YR campaign classic superweapon timers: solid black strips bottom-right beside the sidebar
				var colorRenderer = Game.Renderer.RgbaColorRenderer;
				var rb = RenderBounds;
				var rightEdge = rb.Right > 0 ? rb.Right : Game.Renderer.Resolution.Width - 244;
				var bottomY = Game.Renderer.Resolution.Height - 44;

				for (var i = texts.Length - 1; i >= 0; i--)
				{
					var t = texts[i];
					var textSize = font.Measure(t.Text);
					bottomY -= textSize.Y + 4;
					var x = Math.Max(4, rightEdge - textSize.X - 4);
					colorRenderer.FillRect(
						new Vector3(x - 3, bottomY - 1, 0f),
						new Vector3(x + textSize.X + 4, bottomY + textSize.Y + 2, 0f),
						Color.Black);
					font.DrawText(t.Text, new Vector2(x, bottomY), t.Color);
					bottomY -= 2;
				}

				return;
			}

			var y = 0;
			foreach (var t in texts)
			{
				var textSize = font.Measure(t.Text);
				var location = new Vector2(Bounds.X, Bounds.Y + y);

				if (Align == TextAlign.Center)
					location += new Vector2((Bounds.Width - textSize.X) / 2, 0);

				if (Align == TextAlign.Right)
					location += new Vector2(Bounds.Width - textSize.X, 0);

				font.DrawTextWithShadow(t.Text, location, t.Color, bgDark, bgLight, 1);
				y += (font.Measure(t.Text).Y + 5) * (int)Order;
			}
		}

		void DrawCircular()
		{
			if (circularEntries.Length == 0 || circularSlots.Length != circularEntries.Length)
				return;

			circularFont ??= Game.Renderer.Fonts[CircularFont];

			var colorRenderer = Game.Renderer.RgbaColorRenderer;
			var spriteRenderer = Game.Renderer.SpriteRenderer;
			var outerR = Math.Max(6f, CircularOuterRadius);
			var ringThickness = Math.Clamp(CircularRingThickness, 2f, outerR - 3f);
			var innerR = outerR - ringThickness;
			var iconR = innerR - 0.25f;
			var trackInnerR = innerR + 0.55f;
			var pulse = 0.5f + 0.5f * MathF.Sin(Game.LocalTick * 0.18f);
			var backdropColor = Color.FromArgb(185, 8, 10, 14);
			var backdropClear = Color.FromArgb(0, 8, 10, 14);
			var bezelColor = Color.FromArgb(220, 6, 8, 12);
			var bezelClear = Color.FromArgb(0, 6, 8, 12);
			var rimColor = Color.FromArgb(215, 6, 8, 12);
			var rimClear = Color.FromArgb(0, 6, 8, 12);

			// Pass 1: Backdrops and subtle player-colored outer glow edges (single RGBA batch)
			for (var i = 0; i < circularEntries.Length; i++)
			{
				var entry = circularEntries[i];
				var slot = circularSlots[i];
				var center = new Vector3(slot.Center.X, slot.Center.Y, 0f);

				colorRenderer.FillCircle(center, outerR + 0.8f, backdropColor, RingSegments);
				colorRenderer.FillRing(center, outerR + 0.8f, outerR + 2.0f, 0f, TwoPi, backdropColor, backdropClear, RingSegments);

				if (entry.Ready)
				{
					var glowAlpha = (byte)(95 + (int)(90 * pulse));
					var glowColor = Color.FromArgb(glowAlpha, LerpColor(entry.OwnerColor, Color.White, 0.25f));
					colorRenderer.FillRing(center, outerR + 0.4f, outerR + 4.5f, 0f, TwoPi, glowColor, Color.FromArgb(0, glowColor), RingSegments);
				}
				else
				{
					var glowAlpha = entry.Active ? (byte)115 : (byte)80;
					var glowRadius = entry.Active ? outerR + 3.4f : outerR + 2.9f;
					var glowColor = Color.FromArgb(glowAlpha, LerpColor(entry.OwnerColor, Color.White, 0.12f));
					colorRenderer.FillRing(center, outerR + 0.4f, glowRadius, 0f, TwoPi, glowColor, Color.FromArgb(0, glowColor), RingSegments);
				}
			}

			// Pass 2: Circularly masked superweapon icons (single filtered sprite batch)
			Game.Renderer.EnableAntialiasingFilter();
			for (var i = 0; i < circularEntries.Length; i++)
			{
				var entry = circularEntries[i];
				if (entry.IconSprite == null)
					continue;

				var slot = circularSlots[i];
				var spriteCenter = new Vector3(slot.Center.X + 0.5f, slot.Center.Y + 0.5f, 0f);
				var iconTint = !entry.Active && !entry.Ready ? new Vector3(0.55f, 0.55f, 0.6f) : Vector3.One;
				spriteRenderer.DrawCircularSprite(
					entry.IconSprite,
					entry.IconPalette,
					spriteCenter,
					iconR,
					IconSegments,
					1f,
					iconTint,
					IconCropFraction,
					IconVerticalBias);
			}

			Game.Renderer.DisableAntialiasingFilter();

			// Pass 3: Anti-aliased inner bezels, tracks, player-colored progress arcs, and outer rims (single RGBA batch)
			for (var i = 0; i < circularEntries.Length; i++)
			{
				var entry = circularEntries[i];
				var slot = circularSlots[i];
				var center = new Vector3(slot.Center.X, slot.Center.Y, 0f);

				// Softly anti-aliased inner bezel over the icon edge
				colorRenderer.FillRing(center, Math.Max(0f, iconR - 1.1f), innerR, 0f, TwoPi, bezelClear, bezelColor, RingSegments);
				colorRenderer.FillRing(center, innerR, trackInnerR, 0f, TwoPi, bezelColor, RingSegments);

				// Progress track (subtly tinted with player color)
				var trackColor = Color.FromArgb(
					145,
					(byte)(18 + entry.OwnerColor.R / 5),
					(byte)(20 + entry.OwnerColor.G / 5),
					(byte)(24 + entry.OwnerColor.B / 5));
				colorRenderer.FillRing(center, trackInnerR, outerR, 0f, TwoPi, trackColor, RingSegments);

				// Filled progress arc with sub-pixel feathered inner and outer edges
				if (entry.Ready)
				{
					var innerArc = LerpColor(entry.OwnerColor, Color.White, 0.20f + 0.35f * pulse);
					var outerArc = LerpColor(entry.OwnerColor, Color.White, 0.08f + 0.25f * pulse);
					DrawAntialiasedArc(colorRenderer, center, trackInnerR, outerR, StartAngle, TwoPi, innerArc, outerArc);
				}
				else if (entry.Progress > 0f)
				{
					var baseColor = entry.Active
						? entry.OwnerColor
						: LerpColor(entry.OwnerColor, Color.FromArgb(145, 145, 150), 0.45f);
					var innerArc = ScaleColor(baseColor, 0.85f);
					var outerArc = LerpColor(baseColor, Color.White, 0.18f);
					DrawAntialiasedArc(colorRenderer, center, trackInnerR, outerR, StartAngle, entry.Progress * TwoPi, innerArc, outerArc);
				}

				// Anti-aliased outer bezel rim for crisp contrast on any terrain
				colorRenderer.FillRing(center, outerR - 0.3f, outerR + 0.55f, 0f, TwoPi, rimColor, RingSegments);
				colorRenderer.FillRing(center, outerR + 0.55f, outerR + 0.55f + EdgeFeather, 0f, TwoPi, rimColor, rimClear, RingSegments);

				// Player-colored pause symbol (||) over the dimmed icon when paused/low power
				if (!entry.Active && !entry.Ready)
					DrawPauseSymbol(colorRenderer, center, entry.OwnerColor);
			}

			// Pass 4: Countdown labels (single font batch)
			for (var i = 0; i < circularEntries.Length; i++)
			{
				var entry = circularEntries[i];
				var slot = circularSlots[i];
				var textSize = circularFont.Measure(entry.LabelText);
				var textPos = new Vector2(
					MathF.Round(slot.Center.X - textSize.X / 2f),
					MathF.Round(slot.Center.Y + outerR + 2f));

				var labelColor = CalculateTimerLabelColor(entry.OwnerColor, entry.RemainingSeconds, entry.Ready);
				circularFont.DrawTextWithContrast(entry.LabelText, textPos, labelColor, Color.Black, 1);
			}
		}

		static void DrawPauseSymbol(RgbaColorRenderer colorRenderer, in Vector3 center, Color ownerColor)
		{
			const float BarWidth = 3.4f;
			const float HalfHeight = 5.4f;
			const float InnerOffset = 1.7f;
			const float Outline = 1.0f;

			var shadowColor = Color.FromArgb(225, 6, 8, 12);
			var barColor = LerpColor(ownerColor, Color.White, 0.15f);

			var leftOuter = center.X - InnerOffset - BarWidth;
			var leftInner = center.X - InnerOffset;
			var rightInner = center.X + InnerOffset;
			var rightOuter = center.X + InnerOffset + BarWidth;
			var top = center.Y - HalfHeight;
			var bottom = center.Y + HalfHeight;

			colorRenderer.FillRect(
				new Vector3(leftOuter - Outline, top - Outline, center.Z),
				new Vector3(leftInner + Outline, bottom + Outline, center.Z),
				shadowColor);
			colorRenderer.FillRect(
				new Vector3(rightInner - Outline, top - Outline, center.Z),
				new Vector3(rightOuter + Outline, bottom + Outline, center.Z),
				shadowColor);

			colorRenderer.FillRect(
				new Vector3(leftOuter, top, center.Z),
				new Vector3(leftInner, bottom, center.Z),
				barColor);
			colorRenderer.FillRect(
				new Vector3(rightInner, top, center.Z),
				new Vector3(rightOuter, bottom, center.Z),
				barColor);
		}

		static void DrawAntialiasedArc(
			RgbaColorRenderer colorRenderer,
			in Vector3 center,
			float innerRadius,
			float outerRadius,
			float startAngle,
			float sweepAngle,
			Color innerColor,
			Color outerColor)
		{
			var feather = Math.Min(EdgeFeather, (outerRadius - innerRadius) * 0.25f);
			var coreInner = innerRadius + feather;
			var coreOuter = outerRadius - feather;

			colorRenderer.FillRing(center, innerRadius, coreInner, startAngle, sweepAngle, Color.FromArgb(0, innerColor), innerColor, RingSegments);
			colorRenderer.FillRing(center, coreInner, coreOuter, startAngle, sweepAngle, innerColor, outerColor, RingSegments);
			colorRenderer.FillRing(center, coreOuter, outerRadius, startAngle, sweepAngle, outerColor, Color.FromArgb(0, outerColor), RingSegments);
		}

		static Color LerpColor(Color a, Color b, float t)
		{
			t = Math.Clamp(t, 0f, 1f);
			return Color.FromArgb(
				(byte)(a.A + (b.A - a.A) * t),
				(byte)(a.R + (b.R - a.R) * t),
				(byte)(a.G + (b.G - a.G) * t),
				(byte)(a.B + (b.B - a.B) * t));
		}

		static Color ScaleColor(Color c, float factor)
		{
			return Color.FromArgb(
				c.A,
				(byte)Math.Clamp((int)(c.R * factor), 0, 255),
				(byte)Math.Clamp((int)(c.G * factor), 0, 255),
				(byte)Math.Clamp((int)(c.B * factor), 0, 255));
		}

		public enum TimerOrder { Ascending = -1, Descending = 1 }
	}
}
