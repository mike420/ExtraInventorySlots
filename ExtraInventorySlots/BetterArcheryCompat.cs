using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;

namespace ExtraInventorySlots;

/// <summary>
/// Better Archery's quiver adds two rows below the player's: a hidden spacer row, then the quiver itself in the last
/// row. Both are kept at the bottom, under the extra rows, and Better Archery is told where the quiver now is: it keeps
/// that as a row number of its own (QuiverRowIndex), and works out the spacer and the normal rows from it.
/// Read by reflection, so nothing changes without Better Archery installed.
/// </summary>
internal static class BetterArcheryCompat
{
	internal const string Guid = "ishid4.mods.betterarchery";

	// The spacer and the quiver
	private const int QuiverRows = 2;

	private static bool resolved;

	private static FieldInfo quiverEnabled;

	private static FieldInfo quiverRowIndex;

	private static PropertyInfo expansionModPresent;

	private static void Resolve()
	{
		if (resolved)
		{
			return;
		}
		resolved = true;
		if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || info.Instance == null)
		{
			return;
		}
		System.Type plugin = info.Instance.GetType();
		quiverEnabled = AccessTools.Field(plugin, "ConfigQuiverEnabled");
		quiverRowIndex = AccessTools.Field(plugin, "QuiverRowIndex");
		expansionModPresent = AccessTools.Property(plugin, "isInventoryExpansionModPresent");
		if (quiverEnabled == null || quiverRowIndex == null || quiverRowIndex.FieldType != typeof(int) || expansionModPresent == null)
		{
			ExtraRows.Log?.LogWarning("Better Archery is not as expected, its quiver rows may overlap the extra rows.");
			quiverRowIndex = null;
		}
	}

	/// <summary>Whether Better Archery has added its quiver rows to the player inventory.</summary>
	internal static bool QuiverActive
	{
		get
		{
			Resolve();
			if (quiverRowIndex == null)
			{
				return false;
			}
			// Better Archery leaves the inventory alone when another inventory mod is there, as it does when its quiver is off
			return quiverEnabled.GetValue(null) is ConfigEntry<bool> enabled && enabled.Value && !(expansionModPresent.GetValue(null) is true);
		}
	}

	/// <summary>Rows at the bottom of the player inventory that are Better Archery's: never shown, sorted or filled.</summary>
	internal static int ReservedRows => QuiverActive ? QuiverRows : 0;

	/// <summary>Points Better Archery at the local player's last row, where the quiver is kept.</summary>
	internal static void SetQuiverRow(Player player)
	{
		if (player != null && player == Player.m_localPlayer && player.m_inventory != null && QuiverActive)
		{
			quiverRowIndex.SetValue(null, player.m_inventory.GetHeight() - 1);
		}
	}

	// Better Archery sizes the inventory to the game's rows plus its two, which this mod adds the extra rows to, and then
	// takes the quiver to be at the height it asked for. It repairs the spacer row straight after, so the height and the
	// quiver row are corrected first: otherwise it would empty one of the extra rows on every spawn
	[HarmonyPatch]
	private static class RecoverHiddenRowItemsPatch
	{
		private static MethodBase TargetMethod()
		{
			return Chainloader.PluginInfos.ContainsKey(Guid) ? AccessTools.Method(AccessTools.TypeByName("BetterArchery.QuiverInventoryRepair"), "RecoverHiddenRowItems") : null;
		}

		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static void Prefix(Player player)
		{
			ExtraRows.ApplyIfPlayer(player);
			SetQuiverRow(player);
		}
	}
}
