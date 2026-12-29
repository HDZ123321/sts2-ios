using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Settings;

namespace MegaCrit.Sts2.Core.Saves.Managers;

public class PrefsSaveManager
{
	public const string fileName = "prefs.save";

	private const string _mobileLongPressMigrationMarker = "user://mobile_prefs_longpress_fix_v1.txt";

	private readonly ISaveStore _saveStore;

	private readonly MigrationManager _migrationManager;

	private readonly IProfileIdProvider _profileIdProvider;

	public PrefsSave Prefs { get; set; }

	/// <summary>
	/// Whether <see cref="P:MegaCrit.Sts2.Core.Saves.Managers.PrefsSaveManager.Prefs" /> has been read. It is null until <see cref="M:MegaCrit.Sts2.Core.Saves.Managers.PrefsSaveManager.LoadPrefs" /> runs despite
	/// the non-nullable annotation, so early-boot callers have to check this first.
	/// </summary>
	public bool IsLoaded { get; private set; }

	public PrefsSaveManager(ISaveStore saveStore, MigrationManager migrationManager, IProfileIdProvider profileIdProvider)
	{
		_saveStore = saveStore;
		_migrationManager = migrationManager;
		_profileIdProvider = profileIdProvider;
	}

	public static string GetPrefsPath(int profileId, bool? forceModState = null)
	{
		return UserDataPathProvider.GetProfileDir(profileId, forceModState).PathJoin(UserDataPathProvider.SavesDir).PathJoin("prefs.save");
	}

	public void SavePrefs()
	{
		Prefs.SchemaVersion = _migrationManager.GetLatestVersion<PrefsSave>();
		string content = JsonSerializationUtility.ToJson(Prefs);
		_saveStore.WriteFile(GetPrefsPath(_profileIdProvider.CurrentProfileId), content);
	}

	public ReadSaveResult<PrefsSave> LoadPrefs()
	{
		ReadSaveResult<PrefsSave> readSaveResult = _migrationManager.LoadSave<PrefsSave>(GetPrefsPath(_profileIdProvider.CurrentProfileId));
		if (!readSaveResult.Success || readSaveResult.SaveData == null)
		{
			Prefs = _migrationManager.CreateNewSave<PrefsSave>();
			ApplyPlatformDefaults(Prefs);
			SavePrefs();
		}
		else
		{
			Prefs = readSaveResult.SaveData;
			MigrateLegacyMobilePrefsOnce(Prefs);
		}
		IsLoaded = true;
		return readSaveResult;
	}

	/// <summary>
	/// Tunes fresh preference saves for mobile ergonomics: keep End Turn on single-tap response,
	/// enable Fast Mode animations by default, and soften phone screen shake.
	/// </summary>
	private static void ApplyPlatformDefaults(PrefsSave prefs)
	{
		if (MobileDevice.IsTouchOnly)
		{
			prefs.IsLongPressEnabled = false;
			prefs.FastMode = FastModeType.Fast;
			if (MobileDevice.IsPhone)
			{
				prefs.ScreenShakeOptionIndex = 1;
			}
		}
	}

	/// <summary>
	/// Earlier builds mistakenly forced <see cref="P:MegaCrit.Sts2.Core.Saves.PrefsSave.IsLongPressEnabled" />
	/// to true on touch devices, breaking single-tap End Turn. Reset it once so existing installs recover
	/// while still respecting any subsequent manual toggle by the player.
	/// </summary>
	private void MigrateLegacyMobilePrefsOnce(PrefsSave prefs)
	{
		if (!MobileDevice.IsTouchOnly || prefs == null)
		{
			return;
		}
		try
		{
			if (FileAccess.FileExists(_mobileLongPressMigrationMarker))
			{
				return;
			}
			using (FileAccess marker = FileAccess.Open(_mobileLongPressMigrationMarker, FileAccess.ModeFlags.Write))
			{
				marker?.StoreLine("v1");
			}
			if (prefs.IsLongPressEnabled)
			{
				prefs.IsLongPressEnabled = false;
				SavePrefs();
			}
		}
		catch
		{
		}
	}
}
