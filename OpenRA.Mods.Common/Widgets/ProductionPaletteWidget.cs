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
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Lint;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class ProductionIcon
	{
		public ActorInfo Actor;
		public string Name;
		public HotkeyReference Hotkey;
		public Sprite Sprite;
		public PaletteReference Palette;
		public PaletteReference IconClockPalette;
		public PaletteReference IconDarkenPalette;
		public Vector2 Pos;
		public List<ProductionItem> Queued;
		public ProductionQueue ProductionQueue;
	}

	public class ProductionPaletteWidget : Widget
	{
		public enum ReadyTextStyleOptions { Solid, AlternatingColor, Blinking }
		public readonly ReadyTextStyleOptions ReadyTextStyle = ReadyTextStyleOptions.AlternatingColor;
		public readonly Color TextColor = Color.White;
		public readonly Color ReadyTextAltColor = Color.Gold;
		public readonly int Columns = 3;
		public readonly int2 IconSize = new(64, 48);
		public readonly int2 IconMargin = int2.Zero;
		public readonly int2 IconSpriteOffset = int2.Zero;

		public readonly Vector2 QueuedOffset = new(4, 2);

		public readonly Vector2 BulkOffset = new(4, 2);
		public readonly TextAlign QueuedTextAlign = TextAlign.Left;

		public readonly string ClickSound = ChromeMetrics.Get<string>("ClickSound");
		public readonly string ClickDisabledSound = ChromeMetrics.Get<string>("ClickDisabledSound");
		public readonly string TooltipContainer;
		public readonly string TooltipTemplate = "PRODUCTION_TOOLTIP";
		public readonly string SupportPowerQueue = null;
		public readonly string SupportPowerTooltipTemplate = "SUPPORT_POWER_TOOLTIP";

		// Note: LinterHotkeyNames assumes that these are disabled by default
		public readonly string HotkeyPrefix = null;
		public readonly int HotkeyCount = 0;
		public readonly string SupportPowerHotkeyPrefix = null;
		public readonly int SupportPowerHotkeyCount = 0;
		public readonly HotkeyReference SelectProductionBuildingHotkey = new();

		public readonly string ClockAnimation = "clock";
		public readonly string ClockSequence = "idle";
		public readonly string ClockPalette = "chrome";

		public readonly string NotBuildableAnimation = "clock";
		public readonly string NotBuildableSequence = "idle";
		public readonly string NotBuildablePalette = "chrome";

		public readonly string OverlayFont = "TinyBold";
		public readonly string SymbolsFont = "Symbols";

		public readonly bool DrawTime = true;

		[FluentReference]
		public string ReadyText = "";

		[FluentReference]
		public string HoldText = "";

		public readonly string InfiniteSymbol = "\u221E";

		public int DisplayedIconCount { get; private set; }
		public int TotalIconCount { get; private set; }
		public event Action<int, int> OnIconCountChanged = (a, b) => { };

		public ProductionIcon TooltipIcon { get; private set; }
		public Func<ProductionIcon> GetTooltipIcon;
		public SupportPowersWidget.SupportPowerIcon TooltipSupportPowerIcon { get; private set; }
		public Func<SupportPowersWidget.SupportPowerIcon> GetTooltipSupportPowerIcon;
		public readonly World World;
		readonly ModData modData;
		readonly OrderManager orderManager;
		readonly SupportPowerManager supportPowerManager;

		public int MinimumRows = 4;
		public int MaximumRows = int.MaxValue;

		public int IconRowOffset = 0;
		public int MaxIconRowOffset = int.MaxValue;

		enum ActiveTooltipKind { None, Production, SupportPower }

		readonly Lazy<TooltipContainerWidget> tooltipContainer;
		ProductionQueue currentQueue;
		HotkeyReference[] hotkeys;
		HotkeyReference[] supportPowerHotkeys = [];
		ActiveTooltipKind activeTooltipKind = ActiveTooltipKind.None;

		public ProductionQueue CurrentQueue
		{
			get => currentQueue;
			set
			{
				if (currentQueue != value)
					IconRowOffset = 0;

				currentQueue = value;
				if (currentQueue != null)
					UpdateCachedProductionIconOverlays();

				RefreshIcons();
			}
		}

		public bool ShowsSupportPowersForGroup(string productionGroup)
		{
			return !string.IsNullOrEmpty(SupportPowerQueue)
				&& string.Equals(productionGroup, SupportPowerQueue, StringComparison.Ordinal);
		}

		public bool ShowsSupportPowersForQueue(ProductionQueue queue)
		{
			if (string.IsNullOrEmpty(SupportPowerQueue) || queue == null)
				return false;

			return string.Equals(queue.Info.Group ?? queue.Info.Type, SupportPowerQueue, StringComparison.Ordinal)
				|| string.Equals(queue.Info.Type, SupportPowerQueue, StringComparison.Ordinal);
		}

		public bool ShowingSupportPowers => ShowsSupportPowersForQueue(CurrentQueue);

		public bool HasActiveSupportPowers()
		{
			if (supportPowerManager == null || string.IsNullOrEmpty(SupportPowerQueue))
				return false;

			foreach (var power in supportPowerManager.Powers.Values)
				if (!power.Disabled && power.Info != null)
					return true;

			return false;
		}

		public bool HasReadySupportPowers()
		{
			if (supportPowerManager == null || string.IsNullOrEmpty(SupportPowerQueue))
				return false;

			foreach (var power in supportPowerManager.Powers.Values)
				if (!power.Disabled && power.Ready)
					return true;

			return false;
		}

		public override Rectangle EventBounds => eventBounds;
		readonly Dictionary<Rectangle, ProductionIcon> icons = [];
		readonly Dictionary<Rectangle, SupportPowersWidget.SupportPowerIcon> supportPowerIcons = [];
		readonly List<SupportPowersWidget.SupportPowerIcon> allSupportPowerIcons = [];
		readonly List<SupportPowerInstance> orderedSupportPowers = [];
		readonly Dictionary<(ActorInfo Actor, string Faction), Sprite> iconSpriteCache = [];
		readonly Dictionary<(string Image, string Sequence), Sprite> supportPowerSpriteCache = [];
		readonly Dictionary<string, List<ProductionItem>> queuedByItem = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> buildableNames = new(StringComparer.OrdinalIgnoreCase);
		Animation cantBuild;
		Animation clock;
		Rectangle eventBounds = Rectangle.Empty;

		readonly WorldRenderer worldRenderer;

		SpriteFont overlayFont, symbolFont;
		Vector2 iconOffset, holdOffset, readyOffset, timeOffset, infiniteOffset;
		int cachedTimestep = -1;
		PaletteReference clockPaletteReference, notBuildablePaletteReference;

		Player cachedQueueOwner;
		IProductionIconOverlay[] pios;
		readonly IProductionIconFlashProvider[] worldFlashProviders;
		IProductionIconFlashProvider[] playerFlashProviders;

		[CustomLintableHotkeyNames]
		public static IEnumerable<string> LinterHotkeyNames(MiniYamlNode widgetNode, Action<string> emitError)
		{
			var keys = new List<string>();
			CollectHotkeyNames(widgetNode, "HotkeyPrefix", "HotkeyCount", emitError, keys);
			CollectHotkeyNames(widgetNode, "SupportPowerHotkeyPrefix", "SupportPowerHotkeyCount", emitError, keys);
			return keys;
		}

		static void CollectHotkeyNames(MiniYamlNode widgetNode, string prefixKey, string countKey, Action<string> emitError, List<string> keys)
		{
			var prefix = "";
			var prefixNode = widgetNode.Value.NodeWithKeyOrDefault(prefixKey);
			if (prefixNode != null)
				prefix = prefixNode.Value.Value;

			var count = 0;
			var countNode = widgetNode.Value.NodeWithKeyOrDefault(countKey);
			if (countNode != null)
				count = FieldLoader.GetValue<int>(countKey, countNode.Value.Value);

			if (count == 0)
				return;

			if (string.IsNullOrEmpty(prefix))
			{
				emitError($"{widgetNode.Location} must define {prefixKey} if {countKey} > 0.");
				return;
			}

			for (var i = 0; i < count; i++)
				keys.Add(prefix + (i + 1).ToStringInvariant("D2"));
		}

		[ObjectCreator.UseCtor]
		public ProductionPaletteWidget(ModData modData, OrderManager orderManager, World world, WorldRenderer worldRenderer)
		{
			this.modData = modData;
			this.orderManager = orderManager;
			World = world;
			this.worldRenderer = worldRenderer;
			GetTooltipIcon = () => TooltipIcon;
			GetTooltipSupportPowerIcon = () => TooltipSupportPowerIcon;
			supportPowerManager = world.LocalPlayer?.PlayerActor.TraitOrDefault<SupportPowerManager>();
			worldFlashProviders = world.WorldActor.TraitsImplementing<IProductionIconFlashProvider>().ToArray();
			tooltipContainer = Exts.Lazy(() =>
				Ui.Root.Get<TooltipContainerWidget>(TooltipContainer));
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);

			clock = new Animation(World, ClockAnimation);
			cantBuild = new Animation(World, NotBuildableAnimation);
			cantBuild.PlayFetchIndex(NotBuildableSequence, () => 0);
			hotkeys = Exts.MakeArray(HotkeyCount,
				i => modData.Hotkeys[HotkeyPrefix + (i + 1).ToStringInvariant("D2")]);
			supportPowerHotkeys = Exts.MakeArray(SupportPowerHotkeyCount,
				i => modData.Hotkeys[SupportPowerHotkeyPrefix + (i + 1).ToStringInvariant("D2")]);

			overlayFont = Game.Renderer.Fonts[OverlayFont];
			Game.Renderer.Fonts.TryGetValue(SymbolsFont, out symbolFont);

			iconOffset = 0.5f * IconSize.ToVector2() + IconSpriteOffset.ToVector2();
			HoldText = FluentProvider.GetMessage(HoldText);
			holdOffset = iconOffset - overlayFont.Measure(HoldText).ToVector2() / 2;
			ReadyText = FluentProvider.GetMessage(ReadyText);
			readyOffset = iconOffset - overlayFont.Measure(ReadyText).ToVector2() / 2;
			clockPaletteReference = worldRenderer.Palette(ClockPalette);
			notBuildablePaletteReference = worldRenderer.Palette(NotBuildablePalette);

			if (ChromeMetrics.TryGet("InfiniteOffset", out infiniteOffset))
				infiniteOffset += QueuedOffset;
			else
				infiniteOffset = QueuedOffset;
		}

		public void ScrollDown()
		{
			if (CanScrollDown)
				IconRowOffset++;
		}

		public bool CanScrollDown
		{
			get
			{
				var totalRows = (TotalIconCount + Columns - 1) / Columns;

				return IconRowOffset < totalRows - MaxIconRowOffset;
			}
		}

		public void ScrollUp()
		{
			if (CanScrollUp)
				IconRowOffset--;
		}

		public bool CanScrollUp => IconRowOffset > 0;

		public void ScrollToTop()
		{
			IconRowOffset = 0;
		}

		public IEnumerable<ActorInfo> AllBuildables
		{
			get
			{
				if (CurrentQueue == null)
					return [];

				return CurrentQueue.AllItems().OrderBy(a => a.TraitInfo<BuildableInfo>().BuildPaletteOrder);
			}
		}

		void RefreshAllSupportPowers()
		{
			orderedSupportPowers.Clear();
			allSupportPowerIcons.Clear();

			if (supportPowerManager == null || string.IsNullOrEmpty(SupportPowerQueue))
				return;

			foreach (var p in supportPowerManager.Powers.Values)
				if (!p.Disabled && p.Info != null)
					orderedSupportPowers.Add(p);

			orderedSupportPowers.Sort((a, b) =>
			{
				var order = a.Info.SupportPowerPaletteOrder.CompareTo(b.Info.SupportPowerPaletteOrder);
				return order != 0 ? order : string.CompareOrdinal(a.Key, b.Key);
			});

			for (var i = 0; i < orderedSupportPowers.Count; i++)
			{
				var p = orderedSupportPowers[i];
				var spriteKey = (p.Info.IconImage, p.Info.Icon);
				if (!supportPowerSpriteCache.TryGetValue(spriteKey, out var sprite))
				{
					var anim = new Animation(World, p.Info.IconImage);
					anim.Play(p.Info.Icon);
					sprite = anim.Image;
					supportPowerSpriteCache.Add(spriteKey, sprite);
				}

				allSupportPowerIcons.Add(new SupportPowersWidget.SupportPowerIcon
				{
					Power = p,
					Sprite = sprite,
					Palette = worldRenderer.Palette(p.Info.IconPalette),
					IconClockPalette = clockPaletteReference,
					Hotkey = i < supportPowerHotkeys.Length ? supportPowerHotkeys[i] : null,
				});
			}
		}

		void ClickSupportPower(SupportPowersWidget.SupportPowerIcon clicked)
		{
			if (supportPowerManager == null || clicked?.Power?.Info == null)
				return;

			if (!clicked.Power.Active)
			{
				Game.Sound.PlayToPlayer(SoundType.UI, supportPowerManager.Self.Owner, clicked.Power.Info.InsufficientPowerSound);
				Game.Sound.PlayNotification(supportPowerManager.Self.World.Map.Rules, supportPowerManager.Self.Owner, "Speech",
					clicked.Power.Info.InsufficientPowerSpeechNotification, supportPowerManager.Self.Owner.Faction.InternalName);

				TextNotificationsManager.AddTransientLine(supportPowerManager.Self.Owner, clicked.Power.Info.InsufficientPowerTextNotification);
			}
			else if (!clicked.Power.Ready)
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickDisabledSound, null);
			else
			{
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				clicked.Power.Target();
			}
		}

		void UpdateTooltip(ProductionIcon prodIcon, SupportPowersWidget.SupportPowerIcon powerIcon)
		{
			TooltipIcon = prodIcon;
			TooltipSupportPowerIcon = powerIcon;

			if (TooltipContainer == null)
				return;

			var desiredKind = powerIcon != null
				? ActiveTooltipKind.SupportPower
				: prodIcon != null
					? ActiveTooltipKind.Production
					: ActiveTooltipKind.None;

			if (desiredKind == activeTooltipKind)
				return;

			activeTooltipKind = desiredKind;
			if (desiredKind == ActiveTooltipKind.SupportPower)
				tooltipContainer.Value.SetTooltip(SupportPowerTooltipTemplate,
					new WidgetArgs() { { "world", World }, { "player", World.LocalPlayer }, { "getTooltipIcon", GetTooltipSupportPowerIcon } });
			else if (desiredKind == ActiveTooltipKind.Production)
				tooltipContainer.Value.SetTooltip(TooltipTemplate,
					new WidgetArgs() { { "player", World.LocalPlayer }, { "getTooltipIcon", GetTooltipIcon }, { "world", World } });
			else
				tooltipContainer.Value.RemoveTooltip();
		}

		public override void Tick()
		{
			RefreshAllSupportPowers();

			if (CurrentQueue != null && !CurrentQueue.Actor.IsInWorld)
				CurrentQueue = null;

			if (CurrentQueue != null)
			{
				var buildableCount = CurrentQueue.MostLikelyProducer().Trait != null ? CurrentQueue.AllItems().Count() : 0;
				var supportPowerCount = ShowingSupportPowers ? allSupportPowerIcons.Count : 0;
				TotalIconCount = supportPowerCount + buildableCount;
			}
			else
				TotalIconCount = 0;

			var totalRows = (TotalIconCount + Columns - 1) / Columns;
			var maxOffset = Math.Max(0, totalRows - MaxIconRowOffset);
			if (IconRowOffset > maxOffset)
				IconRowOffset = maxOffset;

			if (CurrentQueue != null)
			{
				if (CurrentQueue.Actor.Owner != cachedQueueOwner)
					UpdateCachedProductionIconOverlays();

				RefreshIcons();
			}
			else if (DisplayedIconCount != 0 || icons.Count > 0 || supportPowerIcons.Count > 0)
			{
				icons.Clear();
				supportPowerIcons.Clear();
				eventBounds = Rectangle.Empty;
				var oldIconCount = DisplayedIconCount;
				DisplayedIconCount = 0;
				if (oldIconCount != 0)
					OnIconCountChanged(oldIconCount, 0);
			}
		}

		public override void MouseEntered()
		{
			activeTooltipKind = ActiveTooltipKind.None;
			var pos = Viewport.LastMousePos;
			var icon = icons.Where(i => i.Key.Contains(pos))
				.Select(i => i.Value).FirstOrDefault();
			var powerIcon = icon == null
				? supportPowerIcons.Where(i => i.Key.Contains(pos))
					.Select(i => i.Value).FirstOrDefault()
				: null;

			UpdateTooltip(icon, powerIcon);
		}

		public override void MouseExited()
		{
			TooltipIcon = null;
			TooltipSupportPowerIcon = null;
			activeTooltipKind = ActiveTooltipKind.None;
			if (TooltipContainer != null)
				tooltipContainer.Value.RemoveTooltip();
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			var icon = icons.Where(i => i.Key.Contains(mi.Location))
				.Select(i => i.Value).FirstOrDefault();
			var powerIcon = icon == null
				? supportPowerIcons.Where(i => i.Key.Contains(mi.Location))
					.Select(i => i.Value).FirstOrDefault()
				: null;

			if (mi.Event == MouseInputEvent.Move)
				UpdateTooltip(icon, powerIcon);

			if (mi.Event == MouseInputEvent.Scroll)
			{
				if (mi.Delta.Y < 0 && CanScrollDown)
				{
					ScrollDown();
					Ui.ResetTooltips();
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				}
				else if (mi.Delta.Y > 0 && CanScrollUp)
				{
					ScrollUp();
					Ui.ResetTooltips();
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				}
			}

			if (icon == null && powerIcon == null)
				return false;

			// Eat mouse-up events
			if (mi.Event != MouseInputEvent.Down)
				return true;

			if (powerIcon != null)
			{
				if (mi.Button == MouseButton.Left)
					ClickSupportPower(powerIcon);

				return true;
			}

			return HandleEvent(icon, mi.Button, mi.Modifiers);
		}

		protected bool PickUpCompletedBuildingIcon(ProductionItem item)
		{
			if (item == null)
				return false;

			var actor = World.Map.Rules.Actors[item.Item];

			if (item.Done && actor.HasTraitInfo<BuildingInfo>())
			{
				World.OrderGenerator = new PlaceBuildingOrderGenerator(CurrentQueue, item.Item, worldRenderer);
				return true;
			}

			return false;
		}

		public void PickUpCompletedBuilding()
		{
			if (CurrentQueue != null)
				PickUpCompletedBuildingIcon(CurrentQueue.CurrentItem());
		}

		bool HandleLeftClick(ProductionItem item, ProductionIcon icon, int handleCount, Modifiers modifiers)
		{
			if (PickUpCompletedBuildingIcon(item))
			{
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				return true;
			}

			if (item != null && item.Paused)
			{
				// Resume a paused item
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", CurrentQueue.Info.QueuedAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, CurrentQueue.Info.QueuedTextNotification);

				World.IssueOrder(Order.PauseProduction(CurrentQueue.Actor, icon.Name, false));
				return true;
			}

			var buildable = CurrentQueue.BuildableItems().FirstOrDefault(a => a.Name == icon.Name);

			if (buildable != null)
			{
				if (CurrentQueue.Info.PayUpFront &&
					currentQueue.GetProductionCost(buildable) > CurrentQueue.Actor.Owner.PlayerActor.Trait<PlayerResources>().GetCashAndResources())
					return false;

				// Queue a new item
				var canQueue = CurrentQueue.CanQueue(buildable, out var notification, out var textNotification);

				if (canQueue)
				{
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);

					if (!CurrentQueue.AllQueued().Any())
					{
						Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", notification, World.LocalPlayer.Faction.InternalName);
						TextNotificationsManager.AddTransientLine(World.LocalPlayer, textNotification);
					}

					var queued = !modifiers.HasModifier(Modifiers.Ctrl);
					World.IssueOrder(Order.StartProduction(CurrentQueue.Actor, icon.Name, handleCount, queued));
					return true;
				}

				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", notification, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, textNotification);
			}
			else if (icon.Actor.TraitInfoOrDefault<BuildableInfo>()?.LimitToRearmActorPads == true
				&& CurrentQueue.CanBuild(icon.Actor))
			{
				CurrentQueue.CanQueue(icon.Actor, out var notification, out var textNotification);
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", notification, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, textNotification);
			}

			return false;
		}

		bool HandleRightClick(ProductionItem item, ProductionIcon icon, int handleCount, Modifiers modifiers)
		{
			if (CurrentQueue is BulkProductionQueue bulkProductionQueue && !bulkProductionQueue.HasDeliveryStarted())
			{
				var readyActors = bulkProductionQueue.GetActorsReadyForDelivery();
				if (readyActors.Any(a => a.Actor.Name == icon.Name))
				{
					World.IssueOrder(
						new Order("ReturnOrder", CurrentQueue.Actor, false)
						{
							ExtraData = (uint)handleCount,
							TargetString = icon.Name
						});
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
					return true;
				}
				else
					return false;
			}

			var targetItem = icon.Queued.LastOrDefault() ?? item;
			if (targetItem == null)
				return false;

			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);

			var forceCancel = modifiers.HasModifier(Modifiers.Ctrl) || modifiers.HasModifier(Modifiers.Shift);
			if (CurrentQueue.Info.DisallowPaused || forceCancel || targetItem.Paused || targetItem.Done
				|| targetItem.TotalCost == targetItem.RemainingCost || !targetItem.Started)
			{
				// Instantly cancel queued items from the back of the queue, finished/paused items,
				// batch/all cancels, or queues that don't support pausing
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", CurrentQueue.Info.CancelledAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, CurrentQueue.Info.CancelledTextNotification);

				World.IssueOrder(Order.CancelProduction(CurrentQueue.Actor, icon.Name, handleCount));
			}
			else
			{
				// Pause an active in-progress item
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", CurrentQueue.Info.OnHoldAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, CurrentQueue.Info.OnHoldTextNotification);

				World.IssueOrder(Order.PauseProduction(CurrentQueue.Actor, icon.Name, true));
			}

			return true;
		}

		bool HandleMiddleClick(ProductionItem item, ProductionIcon icon, int handleCount)
		{
			if (item != null)
			{
				// Directly cancel, skipping "on-hold"
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", CurrentQueue.Info.CancelledAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, CurrentQueue.Info.CancelledTextNotification);

				World.IssueOrder(Order.CancelProduction(CurrentQueue.Actor, icon.Name, handleCount));
				return true;
			}

			return false;
		}

		bool HandleEvent(ProductionIcon icon, MouseButton btn, Modifiers modifiers)
		{
			var startCount = modifiers.HasModifier(Modifiers.Shift) ? 5 : 1;
			var cancelCount = modifiers.HasModifier(Modifiers.Ctrl) ? icon.Queued.Count : startCount;
			var item = icon.Queued.FirstOrDefault();
			var handled = btn == MouseButton.Left ? HandleLeftClick(item, icon, startCount, modifiers)
				: btn == MouseButton.Right ? HandleRightClick(item, icon, cancelCount, modifiers)
				: btn == MouseButton.Middle && HandleMiddleClick(item, icon, cancelCount);

			if (!handled)
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickDisabledSound, null);

			return true;
		}

		public override bool HandleKeyPress(KeyInput e)
		{
			if (e.Event == KeyInputEvent.Down && allSupportPowerIcons.Count > 0)
			{
				var powerIcon = allSupportPowerIcons.FirstOrDefault(i => i.Hotkey != null && i.Hotkey.IsActivatedBy(e));
				if (powerIcon != null)
				{
					ClickSupportPower(powerIcon);
					return true;
				}
			}

			if (e.Event == KeyInputEvent.Up || CurrentQueue == null)
				return false;

			if (SelectProductionBuildingHotkey.IsActivatedBy(e))
				return SelectProductionBuilding();

			var batchModifiers = e.Modifiers.HasModifier(Modifiers.Shift) ? Modifiers.Shift : Modifiers.None;

			// HACK: enable production if the shift key is pressed
			e.Modifiers &= ~Modifiers.Shift;
			var toBuild = icons.Values.FirstOrDefault(i => i.Hotkey != null && i.Hotkey.IsActivatedBy(e));
			return toBuild != null && HandleEvent(toBuild, MouseButton.Left, batchModifiers);
		}

		bool SelectProductionBuilding()
		{
			var viewport = worldRenderer.Viewport;
			var selection = World.Selection;

			if (CurrentQueue == null)
				return true;

			var facility = CurrentQueue.MostLikelyProducer().Actor;

			if (facility == null || facility.OccupiesSpace == null)
				return true;

			if (selection.Actors.Count == 1 && selection.Contains(facility))
				viewport.Center(selection.Actors);
			else
				selection.Combine(World, [facility], false, true);

			Game.Sound.PlayNotification(World.Map.Rules, null, "Sounds", ClickSound, null);
			return true;
		}

		void UpdateCachedProductionIconOverlays()
		{
			cachedQueueOwner = CurrentQueue.Actor.Owner;
			pios = cachedQueueOwner.PlayerActor.TraitsImplementing<IProductionIconOverlay>().ToArray();
			playerFlashProviders = cachedQueueOwner.PlayerActor.TraitsImplementing<IProductionIconFlashProvider>().ToArray();
		}

		bool IsProductionIconFlashing(string actorType)
		{
			if (string.IsNullOrEmpty(actorType))
				return false;

			for (var i = 0; i < worldFlashProviders.Length; i++)
				if (worldFlashProviders[i].IsProductionIconFlashing(actorType))
					return true;

			if (playerFlashProviders != null)
			{
				for (var i = 0; i < playerFlashProviders.Length; i++)
					if (playerFlashProviders[i].IsProductionIconFlashing(actorType))
						return true;
			}

			return false;
		}

		public void RefreshIcons()
		{
			icons.Clear();
			supportPowerIcons.Clear();

			var showSupportPowers = ShowingSupportPowers;
			if (showSupportPowers)
				RefreshAllSupportPowers();

			var supportPowerCount = showSupportPowers ? allSupportPowerIcons.Count : 0;
			var producer = CurrentQueue != null ? CurrentQueue.MostLikelyProducer() : default;
			var hasProducer = CurrentQueue != null && producer.Trait != null;
			if (CurrentQueue == null || (!hasProducer && supportPowerCount == 0))
			{
				eventBounds = Rectangle.Empty;
				TooltipIcon = null;
				TooltipSupportPowerIcon = null;

				if (DisplayedIconCount != 0)
				{
					OnIconCountChanged(DisplayedIconCount, 0);
					DisplayedIconCount = 0;
				}

				return;
			}

			var oldIconCount = DisplayedIconCount;
			DisplayedIconCount = 0;

			var rb = RenderBounds;
			var startIndex = IconRowOffset * Columns;
			var maxVisible = MaxIconRowOffset * Columns;

			if (supportPowerCount > 0 && startIndex < supportPowerCount)
			{
				var powerEnd = Math.Min(supportPowerCount, startIndex + maxVisible);
				for (var i = startIndex; i < powerEnd; i++)
				{
					var x = DisplayedIconCount % Columns;
					var y = DisplayedIconCount / Columns;
					var rect = new Rectangle(rb.X + x * (IconSize.X + IconMargin.X), rb.Y + y * (IconSize.Y + IconMargin.Y), IconSize.X, IconSize.Y);

					var powerIcon = allSupportPowerIcons[i];
					powerIcon.Pos = rect.Location.ToVector2();
					supportPowerIcons.Add(rect, powerIcon);
					DisplayedIconCount++;
				}
			}

			if (hasProducer && DisplayedIconCount < maxVisible)
			{
				queuedByItem.Clear();
				foreach (var q in currentQueue.AllQueued())
				{
					if (!queuedByItem.TryGetValue(q.Item, out var list))
					{
						list = [];
						queuedByItem.Add(q.Item, list);
					}

					list.Add(q);
				}

				var defaultFaction = producer.Trait.Faction;
				var owner = producer.Actor.Owner;
				var ownerFaction = owner.Faction.InternalName;
				var isSharedQueue = CurrentQueue is ClassicProductionQueue;
				var playerProducers = isSharedQueue
					? World.ActorsWithTrait<Production>()
						.Where(x => x.Actor.Owner == owner && !x.Trait.IsTraitDisabled)
						.OrderBy(x => x.Trait.IsTraitPaused)
						.ThenByDescending(x => x.Actor.IsPrimaryBuilding())
						.ThenByDescending(x => x.Trait.Faction == ownerFaction)
						.ThenByDescending(x => x.Actor.ActorID)
						.ToArray()
					: null;

				var buildableSkip = Math.Max(0, startIndex - supportPowerCount);
				var buildableTake = maxVisible - DisplayedIconCount;
				foreach (var item in AllBuildables.Skip(buildableSkip).Take(buildableTake))
				{
					var x = DisplayedIconCount % Columns;
					var y = DisplayedIconCount / Columns;
					var rect = new Rectangle(rb.X + x * (IconSize.X + IconMargin.X), rb.Y + y * (IconSize.Y + IconMargin.Y), IconSize.X, IconSize.Y);

					var bi = item.TraitInfo<BuildableInfo>();
					var producerFaction = defaultFaction;
					if (playerProducers != null)
					{
						var productionType = bi.BuildAtProductionType ?? CurrentQueue.Info.Type;
						for (var p = 0; p < playerProducers.Length; p++)
						{
							if (playerProducers[p].Trait.Info.Produces.Contains(productionType))
							{
								producerFaction = playerProducers[p].Trait.Faction;
								break;
							}
						}
					}

					var itemFaction = BuildableInfo.GetInitialFaction(item, producerFaction);
					var spriteKey = (item, itemFaction);
					if (!iconSpriteCache.TryGetValue(spriteKey, out var sprite))
					{
						var rsi = item.TraitInfo<RenderSpritesInfo>();
						var icon = new Animation(World, rsi.GetImage(item, itemFaction));
						icon.Play(bi.Icon);
						sprite = icon.Image;
						iconSpriteCache.Add(spriteKey, sprite);
					}

					var palette = bi.IconPaletteIsPlayerPalette ? bi.IconPalette + producer.Actor.Owner.InternalName : bi.IconPalette;

					var pi = new ProductionIcon()
					{
						Actor = item,
						Name = item.Name,
						Hotkey = DisplayedIconCount < HotkeyCount ? hotkeys[DisplayedIconCount] : null,
						Sprite = sprite,
						Palette = worldRenderer.Palette(palette),
						IconClockPalette = clockPaletteReference,
						IconDarkenPalette = notBuildablePaletteReference,
						Pos = rect.Location.ToVector2(),
						Queued = queuedByItem.TryGetValue(item.Name, out var queuedList) ? queuedList : [],
						ProductionQueue = currentQueue
					};

					icons.Add(rect, pi);
					DisplayedIconCount++;
				}
			}

			if (icons.Count > 0 && supportPowerIcons.Count > 0)
				eventBounds = icons.Keys.Concat(supportPowerIcons.Keys).Union();
			else if (icons.Count > 0)
				eventBounds = icons.Keys.Union();
			else if (supportPowerIcons.Count > 0)
				eventBounds = supportPowerIcons.Keys.Union();
			else
				eventBounds = Rectangle.Empty;

			if (TooltipSupportPowerIcon != null && !supportPowerIcons.Values.Any(p => p.Power == TooltipSupportPowerIcon.Power))
				TooltipSupportPowerIcon = null;

			if (TooltipIcon != null && !icons.Values.Any(i => i.Actor == TooltipIcon.Actor))
				TooltipIcon = null;

			if (oldIconCount != DisplayedIconCount)
				OnIconCountChanged(oldIconCount, DisplayedIconCount);
		}

		public override void Draw()
		{
			if (cachedTimestep != World.Timestep)
			{
				cachedTimestep = World.Timestep;
				timeOffset = iconOffset - overlayFont.Measure(WidgetUtils.FormatTime(0, cachedTimestep)).ToVector2() / 2;
			}

			if (CurrentQueue == null)
				return;

			buildableNames.Clear();
			if (icons.Count > 0)
				foreach (var buildable in CurrentQueue.BuildableItems())
					buildableNames.Add(buildable.Name);

			// Icons
			Game.Renderer.EnableAntialiasingFilter();
			foreach (var p in supportPowerIcons.Values)
			{
				WidgetUtils.DrawSpriteCentered(p.Sprite, p.Palette, p.Pos + iconOffset);

				// Charge progress
				var sp = p.Power;
				clock.PlayFetchIndex(ClockSequence,
					() => sp.TotalTicks == 0 ? clock.CurrentSequence.Length - 1 : (sp.TotalTicks - sp.RemainingTicks)
					* (clock.CurrentSequence.Length - 1) / sp.TotalTicks);

				clock.Tick();
				WidgetUtils.DrawSpriteCentered(clock.Image, p.IconClockPalette, p.Pos + iconOffset);
			}

			foreach (var icon in icons.Values)
			{
				WidgetUtils.DrawSpriteCentered(icon.Sprite, icon.Palette, icon.Pos + iconOffset);

				// Draw the ProductionIconOverlay's sprites
				if (pios != null)
				{
					for (var i = 0; i < pios.Length; i++)
					{
						var pio = pios[i];
						if (pio.IsOverlayActive(icon.Actor))
							WidgetUtils.DrawSpriteCentered(pio.Sprite, worldRenderer.Palette(pio.Palette), icon.Pos + iconOffset + pio.Offset(IconSize.ToVector2()));
					}
				}

				// Build progress
				if (icon.Queued.Count > 0)
				{
					var first = icon.Queued[0];
					clock.PlayFetchIndex(ClockSequence,
						() => (first.TotalTime - first.RemainingTime)
							* (clock.CurrentSequence.Length - 1) / Math.Max(1, first.TotalTime));
					clock.Tick();

					WidgetUtils.DrawSpriteCentered(clock.Image, icon.IconClockPalette, icon.Pos + iconOffset);
				}
				else if (!buildableNames.Contains(icon.Name))
					WidgetUtils.DrawSpriteCentered(cantBuild.Image, icon.IconDarkenPalette, icon.Pos + iconOffset);
			}

			Game.Renderer.DisableAntialiasingFilter();

			// Campaign / scripted sidebar cameo flash highlight (~6.25 Hz bright white pulse matching retail FlasherClass)
			if (orderManager.LocalFrameNumber * worldRenderer.World.Timestep / 160 % 2 == 0)
			{
				foreach (var kv in icons)
				{
					if (!IsProductionIconFlashing(kv.Value.Name))
						continue;

					var rect = kv.Key;
					var tl = new Vector3(rect.Left, rect.Top, 0);
					var br = new Vector3(rect.Right, rect.Bottom, 0);
					Game.Renderer.RgbaColorRenderer.FillRect(tl, br, Color.FromArgb(145, 255, 255, 255));
					Game.Renderer.RgbaColorRenderer.DrawRect(tl, br, 2f, Color.White);
				}
			}

			// Overlays
			foreach (var p in supportPowerIcons.Values)
			{
				var customText = p.Power.IconOverlayTextOverride();
				if (customText != null)
				{
					var customOffset = iconOffset - overlayFont.Measure(customText).ToVector2() / 2;
					overlayFont.DrawTextWithContrast(customText,
						p.Pos + customOffset,
						TextColor, Color.Black, 1);
				}
				else if (p.Power.Ready)
				{
					if (ReadyTextStyle == ReadyTextStyleOptions.Solid || orderManager.LocalFrameNumber * worldRenderer.World.Timestep / 360 % 2 == 0)
						overlayFont.DrawTextWithContrast(ReadyText, p.Pos + readyOffset, TextColor, Color.Black, 1);
					else if (ReadyTextStyle == ReadyTextStyleOptions.AlternatingColor)
						overlayFont.DrawTextWithContrast(ReadyText, p.Pos + readyOffset, ReadyTextAltColor, Color.Black, 1);
				}
				else if (!p.Power.Active)
					overlayFont.DrawTextWithContrast(HoldText,
						p.Pos + holdOffset,
						TextColor, Color.Black, 1);
				else
					overlayFont.DrawTextWithContrast(WidgetUtils.FormatTime(p.Power.RemainingTicks, World.Timestep),
						p.Pos + timeOffset,
						TextColor, Color.Black, 1);
			}

			foreach (var icon in icons.Values)
			{
				var total = icon.Queued.Count;
				if (total > 0)
				{
					var first = icon.Queued[0];
					var waiting = !CurrentQueue.IsProducing(first) && !first.Done;
					if (first.Done)
					{
						if (CurrentQueue is not BulkProductionQueue)
						{
							if (icon.Actor.HasTraitInfo<BuildingInfo>())
							{
								if (ReadyTextStyle == ReadyTextStyleOptions.Solid || orderManager.LocalFrameNumber * worldRenderer.World.Timestep / 360 % 2 == 0)
									overlayFont.DrawTextWithContrast(ReadyText, icon.Pos + readyOffset, TextColor, Color.Black, 1);
								else if (ReadyTextStyle == ReadyTextStyleOptions.AlternatingColor)
									overlayFont.DrawTextWithContrast(ReadyText, icon.Pos + readyOffset, ReadyTextAltColor, Color.Black, 1);
							}
							else
							{
								overlayFont.DrawTextWithContrast(HoldText,
									icon.Pos + holdOffset,
									TextColor, Color.Black, 1);
							}
						}
					}
					else if (first.Paused)
						overlayFont.DrawTextWithContrast(HoldText,
							icon.Pos + holdOffset,
							TextColor, Color.Black, 1);
					else if (!waiting && DrawTime)
						overlayFont.DrawTextWithContrast(WidgetUtils.FormatTime(first.Queue.RemainingTimeActual(first), World.Timestep),
							icon.Pos + timeOffset,
							TextColor, Color.Black, 1);

					if (first.Infinite && symbolFont != null)
						symbolFont.DrawTextWithContrast(InfiniteSymbol,
							icon.Pos + infiniteOffset,
							TextColor, Color.Black, 1);
					else if (total > 1 || waiting)
					{
						var pos = QueuedOffset;
						if (QueuedTextAlign != TextAlign.Left)
						{
							var size = overlayFont.Measure(total.ToString(NumberFormatInfo.CurrentInfo));

							pos = QueuedTextAlign == TextAlign.Center ?
								new Vector2(QueuedOffset.X - size.X / 2, QueuedOffset.Y) :
								new Vector2(QueuedOffset.X - size.X, QueuedOffset.Y);
						}

						overlayFont.DrawTextWithContrast(total.ToString(NumberFormatInfo.CurrentInfo),
							icon.Pos + pos,
							TextColor, Color.Black, 1);
					}
				}

				if (ProductionQueue.TryGetRearmPadUsage(CurrentQueue.Actor.Owner, icon.Actor, out var ownedPads, out _, out var totalPads)
					&& totalPads > 0)
				{
					var padText = $"{ownedPads.ToString(NumberFormatInfo.CurrentInfo)}/{totalPads.ToString(NumberFormatInfo.CurrentInfo)}";
					var padSize = overlayFont.Measure(padText);
					var padColor = ownedPads >= totalPads ? ReadyTextAltColor : TextColor;
					overlayFont.DrawTextWithContrast(padText,
						icon.Pos + new Vector2(IconSize.X - 3 - padSize.X, QueuedOffset.Y),
						padColor, Color.Black, 1);
				}

				if (CurrentQueue is BulkProductionQueue bulkProductionQueue)
				{
					var readyActors = bulkProductionQueue.GetActorsReadyForDelivery().
						Count(a => a.Actor.Name == icon.Name);
					overlayFont.DrawTextWithContrast(readyActors.ToString(NumberFormatInfo.CurrentInfo),
						icon.Pos + BulkOffset, TextColor, Color.Black, 1);
				}
			}
		}

		public override string GetCursor(int2 pos)
		{
			var icon = icons.Where(i => i.Key.Contains(pos))
				.Select(i => i.Value).FirstOrDefault();

			if (icon != null)
				return base.GetCursor(pos);

			var powerIcon = supportPowerIcons.Where(i => i.Key.Contains(pos))
				.Select(i => i.Value).FirstOrDefault();

			return powerIcon != null ? base.GetCursor(pos) : null;
		}
	}
}
