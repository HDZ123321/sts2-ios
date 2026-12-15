using MegaCrit.Sts2.Core.Saves;

namespace Watcher.Code.Compatibility;

public static class SaveManagerCompat
{
	public static bool ArePrefsLoaded(this SaveManager saveManager)
	{
		return saveManager.PrefsSave != null;
	}
}
