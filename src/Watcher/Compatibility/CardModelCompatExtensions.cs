using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace Watcher.Code.Compatibility;

public static class CardModelCompatExtensions
{
	public static CardModel CreateDupeCompat(this CardModel card, Player? newOwner = null)
	{
		return card.CreateDupe(newOwner ?? card.Owner);
	}
}
