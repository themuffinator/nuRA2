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

using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	// Allows third party mods to detect whether an actor was created by PlaceBuilding.
	public class PlaceBuildingInit : RuntimeFlagInit { }

	[TraitLocation(SystemActors.Player)]
	[Desc("Allows the player to execute build orders.", " Attach this to the player actor.")]
	public class PlaceBuildingInfo : TraitInfo
	{
		[Desc("Play NewOptionsNotification this many ticks after building placement.")]
		public readonly int NewOptionsNotificationDelay = 10;

		[NotificationReference("Speech")]
		[Desc("Speech notification to play after building placement if new construction options are available.")]
		public readonly string NewOptionsNotification = null;

		[FluentReference(optional: true)]
		[Desc("Text notification to display after building placement if new construction options are available.")]
		public readonly string NewOptionsTextNotification = null;

		[NotificationReference("Speech")]
		[Desc("Speech notification to play if building placement is not possible.")]
		public readonly string CannotPlaceNotification = null;

		[FluentReference(optional: true)]
		[Desc("Text notification to display if building placement is not possible.")]
		public readonly string CannotPlaceTextNotification = null;

		[Desc("Hotkey to toggle between PlaceBuildingVariants when placing a structure.")]
		public readonly HotkeyReference ToggleVariantKey = new();

		public override object Create(ActorInitializer init) { return new PlaceBuilding(this); }
	}

	public class PlaceBuilding : IResolveOrder, ITick
	{
		readonly PlaceBuildingInfo info;
		bool triggerNotification;
		int tick;

		public PlaceBuilding(PlaceBuildingInfo info)
		{
			this.info = info;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			var os = order.OrderString;
			if (os != "PlaceBuilding" &&
				os != "LineBuild" &&
				os != "PlacePlug")
				return;

			self.World.AddFrameEndTask(w =>
			{
				if (order.Target.Type == TargetType.Invalid)
					return;

				var prevItems = GetNumBuildables(self.Owner);
				var targetActor = w.GetActorById(order.ExtraData);
				var targetLocation = w.Map.CellContaining(order.Target.CenterPosition);

				if (targetActor == null || targetActor.IsDead || targetActor.Owner != self.Owner)
					return;

				if (string.IsNullOrEmpty(order.TargetString) || !self.World.Map.Rules.Actors.TryGetValue(order.TargetString, out var actorInfo))
					return;

				var queue = targetActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.CanBuild(actorInfo) && q.AllQueued().Any(i => i.Done && i.Item == order.TargetString));

				if (queue == null)
					return;

				// Find the ProductionItem associated with the building that we are trying to place
				var item = queue.AllQueued().FirstOrDefault(i => i.Done && i.Item == order.TargetString);

				if (item == null)
					return;

				// Override with the alternate actor
				if (order.ExtraLocation.X > 0)
				{
					var variant = actorInfo.TraitInfos<PlaceBuildingVariantsInfo>()
						.SelectMany(p => p.Actors)
						.Skip(order.ExtraLocation.X - 1)
						.FirstOrDefault();

					if (variant != null && self.World.Map.Rules.Actors.TryGetValue(variant, out var variantInfo))
						actorInfo = variantInfo;
				}

				var producer = queue.MostLikelyProducer();
				var faction = producer.Trait?.Faction ?? self.Owner.Faction.InternalName;
				var buildingInfo = actorInfo.TraitInfoOrDefault<BuildingInfo>();
				if (buildingInfo == null)
					return;

				var buildableInfo = actorInfo.TraitInfoOrDefault<BuildableInfo>();
				if (buildableInfo != null && buildableInfo.ForceFaction != null)
					faction = buildableInfo.ForceFaction;

				var replaceableTypes = actorInfo.TraitInfos<ReplacementInfo>()
					.SelectMany(r => r.ReplaceableTypes)
					.ToHashSet();

				System.Collections.Generic.List<Actor> RemoveReplaceablesIfInRange()
				{
					if (replaceableTypes.Count == 0)
						return null;

					System.Collections.Generic.List<Actor> removed = null;
					foreach (var t in buildingInfo.Tiles(targetLocation))
					{
						foreach (var a in self.World.ActorMap.GetActorsAt(t))
						{
							if (a.TraitsImplementing<Replaceable>().Any(r => !r.IsTraitDisabled && r.Info.Types.Overlaps(replaceableTypes)))
							{
								removed ??= [];
								if (!removed.Contains(a))
									removed.Add(a);
							}
						}
					}

					if (removed != null)
						foreach (var a in removed)
							self.World.Remove(a);

					return removed;
				}

				void RestoreReplaceables(System.Collections.Generic.List<Actor> removed)
				{
					if (removed == null)
						return;

					foreach (var a in removed)
						if (!a.Disposed && !a.IsInWorld)
							self.World.Add(a);
				}

				void NotifyCannotPlace()
				{
					var notification = queue.Info.CannotPlaceAudio ?? info.CannotPlaceNotification;
					Game.Sound.PlayNotification(self.World.Map.Rules, order.Player, "Speech", notification, order.Player.Faction.InternalName);
					TextNotificationsManager.AddTransientLine(order.Player, info.CannotPlaceTextNotification);
				}

				if (os == "LineBuild")
				{
					var lineBuildInfo = actorInfo.TraitInfoOrDefault<LineBuildInfo>();
					if (lineBuildInfo == null)
						return;

					if (!buildingInfo.IsCloseEnoughToBase(self.World, order.Player, actorInfo, targetLocation))
					{
						NotifyCannotPlace();
						return;
					}

					var removedReplaceables = RemoveReplaceablesIfInRange();

					if (!self.World.CanPlaceBuilding(targetLocation, actorInfo, buildingInfo, null))
					{
						RestoreReplaceables(removedReplaceables);
						NotifyCannotPlace();
						return;
					}

					// Build the parent actor first
					var placed = w.CreateActor(actorInfo.Name,
					[
						new LocationInit(targetLocation),
						new OwnerInit(order.Player),
						new FactionInit(faction),
						new PlaceBuildingInit()
					]);

					foreach (var s in buildingInfo.BuildSounds)
						Game.Sound.PlayToPlayer(SoundType.World, order.Player, s, placed.CenterPosition);

					if (producer.Actor != null)
						foreach (var nbp in producer.Actor.TraitsImplementing<INotifyBuildingPlaced>())
							nbp.BuildingPlaced(producer.Actor, placed);

					foreach (var nbp in self.TraitsImplementing<INotifyBuildingPlaced>())
						nbp.BuildingPlaced(self, placed);

					// Build the connection segments
					var segmentType = lineBuildInfo.SegmentType;
					if (string.IsNullOrEmpty(segmentType))
						segmentType = actorInfo.Name;

					foreach (var t in BuildingUtils.GetLineBuildCells(w, targetLocation, actorInfo, buildingInfo, order.Player))
					{
						if (t.Cell == targetLocation)
							continue;

						var segmentInfo = self.World.Map.Rules.Actors[segmentType];
						var segmentBuildingInfo = segmentInfo.TraitInfo<BuildingInfo>();
						if (!self.World.IsCellBuildable(t.Cell, segmentInfo, segmentBuildingInfo)
							|| !segmentBuildingInfo.IsCloseEnoughToBase(self.World, order.Player, segmentInfo, t.Cell))
							continue;

						var replaceableSegments = segmentInfo.TraitInfos<ReplacementInfo>()
							.SelectMany(r => r.ReplaceableTypes)
							.ToHashSet();

						if (replaceableSegments.Count > 0)
						{
							System.Collections.Generic.List<Actor> toRemove = null;
							foreach (var a in self.World.ActorMap.GetActorsAt(t.Cell))
							{
								if (a.TraitsImplementing<Replaceable>().Any(r => !r.IsTraitDisabled && r.Info.Types.Overlaps(replaceableSegments)))
								{
									toRemove ??= [];
									toRemove.Add(a);
								}
							}

							if (toRemove != null)
								foreach (var a in toRemove)
									self.World.Remove(a);
						}

						var segment = w.CreateActor(segmentType,
						[
							new LocationInit(t.Cell),
							new OwnerInit(order.Player),
							new FactionInit(faction),
							new LineBuildDirectionInit(t.Cell.X == targetLocation.X ? LineBuildDirection.Y : LineBuildDirection.X),
							new LineBuildParentInit([t.Actor, placed]),
							new PlaceBuildingInit()
						]);

						if (producer.Actor != null)
							foreach (var nbp in producer.Actor.TraitsImplementing<INotifyBuildingPlaced>())
								nbp.BuildingPlaced(producer.Actor, segment);

						foreach (var nbp in self.TraitsImplementing<INotifyBuildingPlaced>())
							nbp.BuildingPlaced(self, segment);
					}
				}
				else if (os == "PlacePlug")
				{
					var plugInfo = actorInfo.TraitInfoOrDefault<PlugInfo>();
					if (plugInfo == null)
						return;

					var plugged = false;
					foreach (var a in self.World.ActorMap.GetActorsAt(targetLocation))
					{
						if (a.Owner != order.Player)
							continue;

						var pluggables = a.TraitsImplementing<Pluggable>()
							.Where(p => p.AcceptsPlug(plugInfo.Type))
							.ToList();

						var pluggable = pluggables.FirstOrDefault(p => a.Location + p.Info.Offset == targetLocation)
							?? pluggables.FirstOrDefault();

						if (pluggable == null)
							continue;

						pluggable.EnablePlug(a, plugInfo.Type);
						plugged = true;
						foreach (var s in buildingInfo.BuildSounds)
							Game.Sound.PlayToPlayer(SoundType.World, order.Player, s, a.CenterPosition);

						break;
					}

					if (!plugged)
					{
						NotifyCannotPlace();
						return;
					}
				}
				else
				{
					if (!buildingInfo.IsCloseEnoughToBase(self.World, order.Player, actorInfo, targetLocation))
					{
						NotifyCannotPlace();
						return;
					}

					var removedReplaceables = RemoveReplaceablesIfInRange();

					if (!self.World.CanPlaceBuilding(targetLocation, actorInfo, buildingInfo, null))
					{
						RestoreReplaceables(removedReplaceables);
						NotifyCannotPlace();
						return;
					}

					var building = w.CreateActor(actorInfo.Name,
					[
						new LocationInit(targetLocation),
						new OwnerInit(order.Player),
						new FactionInit(faction),
						new PlaceBuildingInit()
					]);

					foreach (var s in buildingInfo.BuildSounds)
						Game.Sound.PlayToPlayer(SoundType.World, order.Player, s, building.CenterPosition);

					if (producer.Actor != null)
						foreach (var nbp in producer.Actor.TraitsImplementing<INotifyBuildingPlaced>())
							nbp.BuildingPlaced(producer.Actor, building);

					foreach (var nbp in self.TraitsImplementing<INotifyBuildingPlaced>())
						nbp.BuildingPlaced(self, building);
				}

				queue.EndProduction(item);

				// FindBaseProvider may return null if the build anywhere cheat is active
				// BuildingInfo.IsCloseEnoughToBase has already verified that this is a valid build location
				if (buildingInfo.RequiresBaseProvider)
					buildingInfo.FindBaseProvider(w, self.Owner, targetLocation)?.BeginCooldown();

				if (GetNumBuildables(self.Owner) > prevItems)
					triggerNotification = true;
			});
		}

		void ITick.Tick(Actor self)
		{
			if (!triggerNotification)
				return;

			if (tick++ >= info.NewOptionsNotificationDelay)
				PlayNotification(self);
		}

		void PlayNotification(Actor self)
		{
			Game.Sound.PlayNotification(self.World.Map.Rules, self.Owner, "Speech", info.NewOptionsNotification, self.Owner.Faction.InternalName);
			TextNotificationsManager.AddTransientLine(self.Owner, info.NewOptionsTextNotification);

			triggerNotification = false;
			tick = 0;
		}

		static int GetNumBuildables(Player p)
		{
			// This only matters for local players.
			if (p != p.World.LocalPlayer)
				return 0;

			return p.World.ActorsWithTrait<ProductionQueue>()
				.Where(a => a.Actor.Owner == p)
				.SelectMany(a => a.Trait.BuildableItems()).Distinct().Count();
		}
	}
}
