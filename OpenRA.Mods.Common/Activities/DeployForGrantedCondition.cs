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
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Activities
{
	public class DeployForGrantedCondition : Activity
	{
		readonly GrantConditionOnDeploy deploy;
		readonly bool canTurn;
		readonly bool moving;
		bool deployQueued;
		bool takeOffAfterUndeploy;

		public DeployForGrantedCondition(Actor self, GrantConditionOnDeploy deploy, bool moving = false)
		{
			this.deploy = deploy;
			this.moving = moving;
			canTurn = self.Info.HasTraitInfo<IFacingInfo>();
		}

		protected override void OnFirstRun(Actor self)
		{
			if (deploy.IsTraitDisabled || deploy.IsTraitPaused || deploy.DeployState != DeployState.Undeployed || moving)
				return;

			if (deploy.Info.LandBeforeDeploy)
			{
				var aircraft = self.TraitOrDefault<Aircraft>();
				if (aircraft != null && self.World.Map.DistanceAboveTerrain(self.CenterPosition) > aircraft.LandAltitude)
				{
					if (deploy.IsValidTerrain(self.Location))
						QueueChild(new Land(self, Target.FromCell(self.World, self.Location), aircraft.Info.LandRange, deploy.Info.Facing));

					return;
				}
			}

			// Turn to the required facing.
			if (deploy.Info.Facing.HasValue && canTurn && deploy.IsValidTerrain(self.Location))
				QueueChild(new Turn(self, deploy.Info.Facing.Value));
		}

		public override bool Tick(Actor self)
		{
			if (deployQueued)
			{
				if (takeOffAfterUndeploy && !IsCanceling && deploy.DeployState == DeployState.Undeployed)
				{
					takeOffAfterUndeploy = false;
					var aircraft = self.TraitOrDefault<Aircraft>();
					if (aircraft != null && self.World.Map.DistanceAboveTerrain(self.CenterPosition) < aircraft.Info.CruiseAltitude)
					{
						QueueChild(new TakeOff(self));
						return false;
					}
				}

				return true;
			}

			if (IsCanceling || deploy.IsTraitDisabled || deploy.IsTraitPaused || (deploy.DeployState != DeployState.Deployed && moving))
				return true;

			if (deploy.Info.LandBeforeDeploy && deploy.DeployState == DeployState.Undeployed)
			{
				var aircraft = self.TraitOrDefault<Aircraft>();
				if (aircraft != null && self.World.Map.DistanceAboveTerrain(self.CenterPosition) > aircraft.LandAltitude)
					return true;
			}

			takeOffAfterUndeploy = deploy.Info.LandBeforeDeploy && deploy.DeployState == DeployState.Deployed
				&& self.TraitOrDefault<Aircraft>() != null;
			deployQueued = true;
			QueueChild(new DeployInner(deploy));
			return !takeOffAfterUndeploy;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (NextActivity != null)
				foreach (var n in NextActivity.TargetLineNodes(self))
					yield return n;
		}
	}

	public class DeployInner : Activity
	{
		readonly GrantConditionOnDeploy deployment;
		bool initiated;

		public DeployInner(GrantConditionOnDeploy deployment)
		{
			this.deployment = deployment;

			// Once deployment animation starts, the animation must finish.
			IsInterruptible = false;
		}

		public override bool Tick(Actor self)
		{
			// Wait for deployment
			if (deployment.DeployState == DeployState.Deploying || deployment.DeployState == DeployState.Undeploying)
				return false;

			if (initiated || deployment.IsTraitDisabled || deployment.IsTraitPaused)
				return true;

			if (deployment.DeployState == DeployState.Undeployed)
				deployment.Deploy();
			else
				deployment.Undeploy();

			initiated = true;
			return false;
		}
	}
}
