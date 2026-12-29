using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Intents;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace MegaCrit.Sts2.Core.Assets;

/// <summary>
/// This class manages the caching and preloading of assets for the game.
/// </summary>
public static class PreloadManager
{
	public static AssetCache Cache { get; } = new AssetCache();

	/// <summary>
	/// Set this to false to disable preloading of assets. This can speed up iteration times.
	/// Assets will still be unloaded when we think they are out of use.
	/// </summary>
	public static bool Enabled { get; set; } = true;

	/// <summary>
	/// This method loads only the logo animation. The logo animation will be unloaded as soon as LoadMainMenuAssets
	/// is called, which is what we want.
	/// The assets are loaded synchronously.
	/// </summary>
	public static async Task LoadLogoAnimation()
	{
		await (await LoadAssetSets("IntroLogo", AssetSets.IntroLogoAssets)).WaitForCompletion();
	}

	/// <summary>
	/// Loads only the essential assets needed to display the main menu.
	/// Call this while the logo animation is playing for faster main menu display.
	/// </summary>
	public static async Task LoadMainMenuEssentials()
	{
		if (!TestMode.IsOn)
		{
			await (await LoadAssetSets("MainMenuEssentials", AssetSets.MainMenuEssentials)).WaitForCompletion();
		}
	}

	/// <summary>
	/// Loads all common and main menu assets including compendium screens, character select, etc.
	/// Call this in background after main menu is displayed.
	/// </summary>
	public static async Task LoadCommonAndMainMenuAssets()
	{
		Cache.UnloadMissedCacheAssets();
		EnsureAtlasesLoaded();
		await LoadAssetSets("Common", AssetSets.CommonAssets, AssetSets.MainMenuSet);
	}

	/// <summary>
	/// This method is only used when starting the game, it loads the main menu assets. Otherwise, we use the
	/// LoadCommonAndMainMenuAssets method.
	/// </summary>
	public static async Task LoadMainMenuAssets()
	{
		if (!TestMode.IsOn)
		{
			await (await LoadAssetSets("MainMenu", AssetSets.MainMenuSet)).WaitForCompletion();
		}
	}

	public static async Task LoadRunAssets(IEnumerable<CharacterModel> characters)
	{
		if (!TestMode.IsOn)
		{
			List<CharacterModel> list = characters.ToList();
			bool isMultiplayer = RunManager.Instance.NetService.Type.IsMultiplayer();
			EnsureAtlasesLoaded();
			EnsureRunAtlasesLoaded();
			AssetSets.RunSet = new HashSet<string>(GetRunAssetPaths(list, isMultiplayer));
			await (await LoadAssetSets("characters=" + string.Join(',', list.Select((CharacterModel c) => c.Id.Entry)), AssetSets.CommonAssets, AssetSets.RunSet)).WaitForCompletion();
			CollectIfHeapGrew("RunAssets");
		}
	}

	public static async Task LoadActAssets(ActModel act)
	{
		if (!TestMode.IsOn)
		{
			Cache.UnloadMissedCacheAssets();
			EnsureAtlasesLoaded();
			AssetSets.Act = new HashSet<string>(act.AssetPaths);
			await (await LoadAssetSets("Act=" + act.Id.Entry, AssetSets.CommonAssets, AssetSets.RunSet, AssetSets.Act)).WaitForCompletion();
			CollectIfHeapGrew("Act=" + act.Id.Entry);
		}
	}

	public static async Task LoadRoomEventAssets(EventModel eventModel, IRunState runState)
	{
		await LoadRoomAssets("Event Room", eventModel.GetAssetPaths(runState));
	}

	public static async Task LoadRoomCombatAssets(EncounterModel encounter, IRunState runState)
	{
		if (!encounter.HaveMonstersBeenGenerated)
		{
			throw new InvalidOperationException($"Monsters must be generated before preloading combat assets for encounter {encounter.Id}.");
		}
		await LoadRoomAssets("Combat Room", GetCombatAssetPaths(encounter, runState));
	}

	public static async Task LoadRoomTreasureAssets(ActModel actModel)
	{
		List<string> list = new List<string>();
		list.Add(actModel.ChestSpineResourcePath);
		list.AddRange(NTreasureRoom.AssetPaths);
		await LoadRoomAssets("Treasure Room", new _003C_003Ez__ReadOnlyList<string>(list));
	}

	public static async Task LoadRoomMerchantAssets()
	{
		await LoadRoomAssets("Standard Merchant Room", NStandardMerchantRoom.AssetPaths);
	}

	public static async Task LoadRoomBlitzMerchantAssets(BackgroundAssets backgroundAssets, IEnumerable<BlitzMerchantEntry> entries)
	{
		List<string> list = new List<string>();
		list.AddRange(NBlitzMerchantRoom.AssetPaths);
		list.AddRange(backgroundAssets.AssetPaths);
		list.AddRange(entries.Select((BlitzMerchantEntry e) => e.IconPath));
		list.AddRange(entries.Select((BlitzMerchantEntry e) => e.SmallIconPath));
		await LoadRoomAssets("Blitz Merchant Room", new _003C_003Ez__ReadOnlyList<string>(list));
	}

	public static async Task LoadRoomRestSite(ActModel actModel, IEnumerable<RestSiteOption> restSiteOptions)
	{
		List<string> list = new List<string>();
		list.Add(actModel.RestSiteBackgroundPath);
		list.AddRange(restSiteOptions.SelectMany((RestSiteOption s) => s.AssetPaths));
		await LoadRoomAssets("RestSite Room", new _003C_003Ez__ReadOnlyList<string>(list));
	}

	private static async Task LoadRoomAssets(string roomName, IEnumerable<string> additionalAssets)
	{
		if (TestMode.IsOn)
		{
			return;
		}
		HashSet<string> hashSet = new HashSet<string>();
		foreach (string additionalAsset in additionalAssets)
		{
			hashSet.Add(additionalAsset);
		}
		HashSet<string> hashSet2 = hashSet;
		await (await LoadAssetSets(roomName, AssetSets.CommonAssets, AssetSets.RunSet, AssetSets.Act, hashSet2)).WaitForCompletion();
		CollectIfHeapGrew(roomName);
	}

	/// <summary>
	/// This method is the magic for preloading assets. It unloads assets that are no longer needed and loads assets
	/// that are needed.
	/// It does this through a basic set subtraction algorithm to determine what assets are not needed and can be
	/// unloaded and what assets are needed and not yet loaded (this avoids loading assets that already exist in memory).
	/// </summary>
	private static async Task<AssetLoadingSession> LoadAssetSets(string name, params IEnumerable<string>[] assetSets)
	{
		HashSet<string> hashSet = new HashSet<string>();
		foreach (string item in assetSets.SelectMany((IEnumerable<string> set) => set))
		{
			hashSet.Add(item);
		}
		HashSet<string> hashSet2 = hashSet;
		IReadOnlySet<string> loadedCacheAssets = Cache.GetLoadedCacheAssets();
		IEnumerable<string> assetsToUnloadSet = loadedCacheAssets.Except(hashSet2);
		IEnumerable<string> needLoaded = hashSet2.Except(loadedCacheAssets);
		Cache.UnloadAssets(assetsToUnloadSet);
		await Task.Yield();
		if (!Enabled)
		{
			return AssetLoadingSession.Empty();
		}
		return LoadAssets(needLoaded, name);
	}

	/// <summary>
	/// Loads every atlas on the main thread before a threaded preload session starts.
	/// Sprite .tres paths (and scenes that reference them) otherwise lazy-load their atlas through
	/// AtlasResourceLoader on Godot's loader threads, where the nested synchronous loads can
	/// deadlock the threaded loader. The main menu flow gets this ordering from
	/// OneTimeInitialization.ExecuteDeferred; flows that skip the menu (scene bootstrapper) do not.
	/// </summary>
	private static void EnsureAtlasesLoaded()
	{
		if (Enabled && !TestMode.IsOn)
		{
			AtlasManager.LoadAllAtlases();
		}
	}

	/// <summary>
	/// Desktop defers the run-only atlases, so the first run scene pulls them in here. On mobile
	/// <see cref="M:MegaCrit.Sts2.Core.Assets.AtlasManager.LoadAllAtlases" /> already loaded them, and this is
	/// a dictionary lookup per name.
	/// </summary>
	private static void EnsureRunAtlasesLoaded()
	{
		if (TestMode.IsOn)
		{
			return;
		}
		long runAtlasStart = Perf.ElapsedMs;
		AtlasManager.LoadRunAtlases();
		if (Perf.Enabled)
		{
			Log.Info($"[Perf] run atlases: {Perf.ElapsedMs - runAtlasStart}ms", 3);
		}
	}

	private const long _gcGrowthThresholdBytes = 8L * 1024L * 1024L;

	private static long _heapAtLastCollect;

	/// <summary>
	/// Collects only when the managed heap has grown enough to be worth the pause. The room
	/// transition used to pay a full blocking GC every time, which on a phone is a visible
	/// hitch in the frame that swaps the map for the room.
	/// </summary>
	private static void CollectIfHeapGrew(string roomName)
	{
		long totalMemory = GC.GetTotalMemory(forceFullCollection: false);
		long num = totalMemory - _heapAtLastCollect;
		if (num < _gcGrowthThresholdBytes)
		{
			if (Perf.Enabled)
			{
				Log.Info($"[Perf] room gc after '{roomName}': skipped, heap grew {num / 1024}KB", 3);
			}
			return;
		}
		long collectStart = Perf.ElapsedMs;
		if (Godot.OS.HasFeature("mobile"))
		{
			GC.Collect(2, GCCollectionMode.Forced, blocking: false);
			// Background GC has not reclaimed memory yet at this instant, so recording totalMemory
			// directly would inflate _heapAtLastCollect to the pre-GC peak and suppress future GCs.
			// Track the lower of the current reading and the prior baseline + half the threshold.
			long postRequest = GC.GetTotalMemory(forceFullCollection: false);
			_heapAtLastCollect = Math.Min(postRequest, _heapAtLastCollect + (_gcGrowthThresholdBytes / 2));
		}
		else
		{
			GC.Collect();
			_heapAtLastCollect = GC.GetTotalMemory(forceFullCollection: false);
		}
		if (Perf.Enabled)
		{
			Log.Info($"[Perf] room gc after '{roomName}': {Perf.ElapsedMs - collectStart}ms, heap was {totalMemory / 1048576}MB", 3);
		}
	}

	private static AssetLoadingSession LoadAssets(IEnumerable<string> assetPaths, string name)
	{
		AssetLoadingSession assetLoadingSession = Cache.CreateSession(name, assetPaths);
		TaskHelper.RunSafely(NAssetLoader.Instance.LoadInTheBackground(assetLoadingSession));
		return assetLoadingSession;
	}

	private static IEnumerable<string> GetRunAssetPaths(IEnumerable<CharacterModel> characters, bool isMultiplayer)
	{
		IEnumerable<CharacterModel> source = characters.ToList();
		IEnumerable<CardPoolModel> allSharedCardPools = ModelDb.AllSharedCardPools;
		IEnumerable<CardModel> source2 = allSharedCardPools.SelectMany((CardPoolModel pool) => pool.AllCards);
		if (!isMultiplayer)
		{
			source2 = source2.Where((CardModel card) => card.MultiplayerConstraint != CardMultiplayerConstraint.MultiplayerOnly);
		}
		return new IEnumerable<string>[11]
		{
			source2.SelectMany((CardModel card) => card.RunAssetPaths),
			source.SelectMany((CharacterModel c) => c.CardPool.AllCards.SelectMany((CardModel card) => card.RunAssetPaths)),
			source.SelectMany((CharacterModel c) => c.AssetPaths),
			NCard.AssetPaths,
			NMapRoom.AssetPaths,
			NChooseACardSelectionScreen.AssetPaths,
			NGameOverScreen.AssetPaths,
			NRelicInventoryHolder.AssetPaths,
			from e in ModelDb.DebugEnchantments
				select e.IconPath into p
				where p != EnchantmentModel.MissingIconPath
				select p,
			ModelDb.AllCardPools.Select((CardPoolModel p) => p.EnergyIconPath),
			IntentAnimData.AssetPaths
		}.SelectMany((IEnumerable<string> s) => s);
	}

	private static IEnumerable<string> GetCombatAssetPaths(EncounterModel encounter, IRunState runState)
	{
		if (TestMode.IsOn)
		{
			return Array.Empty<string>();
		}
		return new IEnumerable<string>[2]
		{
			NCombatRoom.AssetPaths,
			encounter.GetAssetPaths(runState)
		}.SelectMany((IEnumerable<string> s) => s);
	}
}
