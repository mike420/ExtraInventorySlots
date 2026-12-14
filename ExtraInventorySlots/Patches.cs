using HarmonyLib;

namespace ExtraInventorySlots;

[HarmonyPatch]
internal static class Patches
{
	// Every player inventory starts 8 x 4 (Humanoid): it gets the extra rows straight away, before the save is loaded
	[HarmonyPatch(typeof(Player), nameof(Player.Awake))]
	[HarmonyPostfix]
	private static void PlayerAwake(Player __instance)
	{
		ExtraRows.Register(__instance);
		ExtraRows.Apply(__instance);
	}

	// The game sets the player's height itself (on spawn, when rows are bought from the trader, the inventorysize
	// command): the extra rows stay on top of it. Raising the height first also keeps the game's DropInvalidItems,
	// which runs right after, from dropping what is in the extra rows.
	[HarmonyPatch(typeof(Inventory), nameof(Inventory.SetHeight))]
	[HarmonyPrefix]
	private static void SetHeight(Inventory __instance, ref int height)
	{
		height = ExtraRows.AdjustHeight(__instance, height);
	}

	// The game's rows ("invrows") are only known once the save is loaded, and are not applied until the player spawns.
	// Applied here so the inventory has its full height straight away: first, before other mods look at the loaded
	// items (BetterEquipSlots moves anything outside the grid)
	[HarmonyPatch(typeof(Player), nameof(Player.Load))]
	[HarmonyPostfix]
	[HarmonyPriority(Priority.First)]
	private static void Load(Player __instance)
	{
		ExtraRows.ApplyIfPlayer(__instance);
	}

	// Player.SetInventorySize sets the game's rows through SetHeight, which can miss the prefix above: once another mod
	// patches SetInventorySize (Better Archery does), the copy Harmony builds of it may set the height directly. The
	// extra rows are put back straight after, whatever set the height
	[HarmonyPatch(typeof(Player), nameof(Player.SetInventorySize))]
	[HarmonyPostfix]
	private static void SetInventorySize(Player __instance)
	{
		ExtraRows.ApplyIfPlayer(__instance);
	}

	// And before anything is dropped for being outside the inventory: SetInventorySize does that before it returns.
	// First, so other mods that replace the drop (BetterEquipSlots) see the right height
	[HarmonyPatch(typeof(Humanoid), nameof(Humanoid.DropInvalidItems))]
	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	private static void DropInvalidItems(Humanoid __instance)
	{
		ExtraRows.ApplyIfPlayer(__instance);
	}

	// The inventory and chest panels can be dragged around
	[HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Awake))]
	[HarmonyPostfix]
	private static void InventoryGuiAwake(InventoryGui __instance)
	{
		DraggablePanels.Attach(__instance);
		SortButtons.Create(__instance);
	}

	// The panel's frame follows the rows the inventory has, whatever set them
	[HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.UpdateInventory))]
	[HarmonyPostfix]
	private static void UpdateInventory(InventoryGui __instance, Player player)
	{
		ExtraRows.FitPanel(__instance, player?.m_inventory);
		SortButtons.UpdateVisibility();
	}
}
