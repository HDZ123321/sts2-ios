using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using Watcher.Code.Core;
using Watcher.Code.Stances;

namespace Watcher.Code.Events;

public class WatcherSubscriber
{
	public static void Subscribe()
	{
		ModHelper.SubscribeForCombatStateHooks("Watcher", CollectModels2);
	}

	private static IEnumerable<AbstractModel> CollectModels2(CombatState combatState)
	{
		WatcherModel? watcherModel = ModelDb.GetByIdOrNull<WatcherModel>(ModelDb.GetId<WatcherModel>());
		if (watcherModel != null)
		{
			yield return watcherModel;
		}
		foreach (Player player in combatState.Players)
		{
			WatcherStanceModel stance = WatcherModel.GetStanceModel(player);
			if (!(stance is NoStance))
			{
				yield return stance;
			}
		}
	}
}
