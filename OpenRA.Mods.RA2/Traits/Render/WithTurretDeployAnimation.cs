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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	public class WithTurretDeployAnimationInfo : ConditionalTraitInfo, Requires<WithSpriteTurretInfo>, IRulesetLoaded
	{
		[Desc("Turret name")]
		public readonly string Turret = "primary";

		[SequenceReference]
		public readonly string DeploySequence = "deploy";

		[SequenceReference]
		public readonly string UndeploySequence = "undeploy";

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			if (!ai.TraitInfos<WithSpriteTurretInfo>().Any(st => st.Turret == Turret))
				throw new YamlException($"Actor '{ai.Name}' has WithTurretDeployAnimation referencing unknown turret '{Turret}'.");
		}

		public override object Create(ActorInitializer init)
		{
			return new WithTurretDeployAnimation(init.Self, this);
		}
	}

	public class WithTurretDeployAnimation : ConditionalTrait<WithTurretDeployAnimationInfo>, INotifyDeployTriggered
	{
		readonly WithSpriteTurret wst;

		INotifyDeployComplete[] notifiers;

		public WithTurretDeployAnimation(Actor self, WithTurretDeployAnimationInfo info)
			: base(info)
		{
			wst = self.TraitsImplementing<WithSpriteTurret>()
				.First(st => st.Info.Turret == info.Turret);
		}

		protected override void Created(Actor self)
		{
			notifiers = self.TraitsImplementing<INotifyDeployComplete>().ToArray();
			base.Created(self);
		}

		void INotifyDeployTriggered.Deploy(Actor self, bool skipMakeAnim)
		{
			if (IsTraitDisabled)
				return;

			if (skipMakeAnim || string.IsNullOrEmpty(Info.DeploySequence))
			{
				foreach (var n in notifiers)
					n.FinishedDeploy(self);
				return;
			}

			wst.PlayCustomAnimation(self, Info.DeploySequence, () =>
			{
				if (self.IsDead || self.Disposed || IsTraitDisabled)
					return;

				foreach (var n in notifiers)
					n.FinishedDeploy(self);
			});
		}

		void INotifyDeployTriggered.Undeploy(Actor self, bool skipMakeAnim)
		{
			if (IsTraitDisabled)
				return;

			if (skipMakeAnim || string.IsNullOrEmpty(Info.UndeploySequence))
			{
				foreach (var n in notifiers)
					n.FinishedUndeploy(self);
				return;
			}

			wst.PlayCustomAnimation(self, Info.UndeploySequence, () =>
			{
				if (self.IsDead || self.Disposed || IsTraitDisabled)
					return;

				foreach (var n in notifiers)
					n.FinishedUndeploy(self);
			});
		}
	}
}
