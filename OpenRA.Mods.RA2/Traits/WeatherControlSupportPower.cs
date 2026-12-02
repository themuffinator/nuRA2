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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Effects;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	public class WeatherControlSupportPowerInfo : SupportPowerInfo, IRulesetLoaded
	{
		[WeaponReference]
		[FieldLoader.Require]
		[Desc("What weapon will attack the target in range?")]
		public readonly string Weapon = null;

		[Desc("Corresponds to `Type` from `WeatherEffectPaletteEffect` on the world actor.")]
		public readonly string PaletteEffectType = null;

		[Desc("Delay in ticks after activation before lightning strikes start (retail RA2 LightningDeferment = 250).")]
		public readonly int Deferment = 250;

		[Desc("Active duration during the time clouds can spawn.")]
		public readonly int Duration = 180;

		[Desc("Delay between direct hits.")]
		public readonly int HitDelay = 10;

		[Desc("Delay between random cloud spawning.")]
		public readonly int ScatterDelay = 5;

		[Desc("Amount of random clouds spawned.")]
		public readonly int ScatterCount = 1;

		[Desc("Spawn offset interval for the clouds relative to the target in X direction.")]
		public readonly int2 OffsetsX = new(-5120, 5120);

		[Desc("Spawn offset interval for the clouds relative to the target in Y direction.")]
		public readonly int2 OffsetsY = new(-5120, 5120);

		public override object Create(ActorInitializer init)
		{
			return new WeatherControlSupportPower(init.Self, this);
		}

		public WeaponInfo WeaponInfo { get; private set; }

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			var weaponToLower = (Weapon ?? string.Empty).ToLowerInvariant();
			if (!rules.Weapons.TryGetValue(weaponToLower, out var weapon))
				throw new YamlException($"Weapons Ruleset does not contain an entry '{weaponToLower}'");

			if (OffsetsX.X > OffsetsX.Y)
				throw new YamlException($"WeatherControlSupportPower OffsetsX minimum ({OffsetsX.X}) cannot exceed maximum ({OffsetsX.Y}).");

			if (OffsetsY.X > OffsetsY.Y)
				throw new YamlException($"WeatherControlSupportPower OffsetsY minimum ({OffsetsY.X}) cannot exceed maximum ({OffsetsY.Y}).");

			WeaponInfo = weapon;

			base.RulesetLoaded(rules, ai);
		}
	}

	public class WeatherControlSupportPower : SupportPower
	{
		readonly WeatherControlSupportPowerInfo info;
		WeatherControlStormEffect activeStorm;

		public bool IsStormActive => activeStorm != null && activeStorm.IsActive;

		public WeatherControlSupportPower(Actor self, WeatherControlSupportPowerInfo info)
			: base(self, info)
		{
			this.info = info;
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			if (order.Target.Type == TargetType.Invalid)
				return;

			base.Activate(self, order, manager);

			var targetPos = order.Target.CenterPosition;
			var owner = self.Owner;

			self.World.AddFrameEndTask(w =>
			{
				PlayLaunchSounds();

				var storm = new WeatherControlStormEffect(self, owner, info, targetPos);
				activeStorm = storm;
				w.Add(storm);

				if (!string.IsNullOrEmpty(info.PaletteEffectType))
				{
					var paletteDuration = info.Deferment + info.Duration + 60;
					var paletteEffects = w.WorldActor.TraitsImplementing<WeatherPaletteEffect>().Where(p => p.Info.Type == info.PaletteEffectType);
					foreach (var paletteEffect in paletteEffects)
						paletteEffect.Enable(paletteDuration);
				}
			});
		}

		sealed class WeatherControlStormEffect : IEffect, ISync
		{
			readonly Actor sourceActor;
			readonly Player owner;
			readonly WeatherControlSupportPowerInfo info;
			readonly WeatherPaletteEffect[] paletteEffects;

			[VerifySync]
			readonly WPos targetPos;

			[VerifySync]
			int deferment;

			[VerifySync]
			int hitDelay;

			[VerifySync]
			int scatterDelay;

			[VerifySync]
			int duration;

			public bool IsActive { get; private set; } = true;

			public WeatherControlStormEffect(Actor sourceActor, Player owner, WeatherControlSupportPowerInfo info, WPos targetPos)
			{
				this.sourceActor = sourceActor;
				this.owner = owner;
				this.info = info;
				this.targetPos = targetPos;
				deferment = info.Deferment;
				duration = info.Duration;
				paletteEffects = !string.IsNullOrEmpty(info.PaletteEffectType)
					? sourceActor.World.WorldActor.TraitsImplementing<WeatherPaletteEffect>()
						.Where(p => p.Info.Type == info.PaletteEffectType).ToArray()
					: [];
			}

			WVec RandomOffset(World world)
			{
				var x = world.SharedRandom.Next(info.OffsetsX.X, info.OffsetsX.Y);
				var y = world.SharedRandom.Next(info.OffsetsY.X, info.OffsetsY.Y);
				return new WVec(x, y, 0);
			}

			void Strike(WPos pos)
			{
				var actor = sourceActor != null && !sourceActor.Disposed && sourceActor.Owner == owner ? sourceActor : owner.PlayerActor;
				var target = Target.FromPos(pos);
				var warheadArgs = new WarheadArgs
				{
					Weapon = info.WeaponInfo,
					Source = pos,
					SourceActor = actor,
					WeaponTarget = target,
					ImpactPosition = pos
				};

				info.WeaponInfo.Impact(target, warheadArgs);
			}

			public void Tick(World world)
			{
				if (!IsActive)
					return;

				if (deferment > 0)
				{
					deferment--;
					return;
				}

				if (--duration < 0)
				{
					IsActive = false;
					world.AddFrameEndTask(w => w.Remove(this));
					return;
				}

				var struck = false;
				if (--hitDelay < 0)
				{
					hitDelay = info.HitDelay;
					struck = true;
					Strike(targetPos);
				}

				if (--scatterDelay < 0)
				{
					scatterDelay = info.ScatterDelay;
					struck = true;

					for (var i = 0; i < info.ScatterCount; i++)
					{
						var strikePos = targetPos + RandomOffset(world);
						var strikeCell = world.Map.CellContaining(strikePos);
						if (!world.Map.Contains(strikeCell))
							strikePos = world.Map.CenterOfCell(world.Map.Clamp(strikeCell));

						Strike(strikePos);
					}
				}

				if (struck && paletteEffects.Length > 0)
				{
					for (var i = 0; i < paletteEffects.Length; i++)
						paletteEffects[i].Flash(3);
				}
			}

			public IEnumerable<IRenderable> Render(WorldRenderer wr)
			{
				yield break;
			}
		}
	}
}
