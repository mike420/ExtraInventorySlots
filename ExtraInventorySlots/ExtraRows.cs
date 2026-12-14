using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using UnityEngine;

namespace ExtraInventorySlots;

/// <summary>
/// The player inventory is made taller by <see cref="MainConfig.extraRows"/>. The game keeps its own row count (4, more
/// once bought from the trader) in the player's "invrows" key; the extra rows are only ever added on top of it and never
/// written into that key, so removing the mod gives the game's own size back.
/// </summary>
internal static class ExtraRows
{
	internal const int MaxExtraRows = 5;

	// The game clamps its own row count to 0-9 (Player.SetInventorySize)
	private const int MaxVanillaRows = 9;

	private const int DefaultRows = 4;

	private const string RowsKey = "invrows";

	internal static ManualLogSource Log;

	internal static bool Active;

	// Player inventories (the only ones that get the extra rows); set while this mod sets a height itself
	private static readonly ConditionalWeakTable<Inventory, Player> PlayerInventories = new ConditionalWeakTable<Inventory, Player>();

	// The height each player inventory's items were last laid out for. A height set without this mod's adjustment
	// leaves the items where they were, so this, not the inventory's height, says where the quiver row and the extra
	// rows are
	private static readonly ConditionalWeakTable<Inventory, StrongBox<int>> LayoutHeights = new ConditionalWeakTable<Inventory, StrongBox<int>>();

	private static bool settingHeight;

	internal static int Extra => Active ? Mathf.Clamp(MainConfig.extraRows.Value, 0, MaxExtraRows) : 0;

	internal static void Register(Player player)
	{
		Inventory inventory = player?.m_inventory;
		if (inventory != null && !PlayerInventories.TryGetValue(inventory, out _))
		{
			PlayerInventories.Add(inventory, player);
		}
	}

	internal static bool IsPlayerInventory(Inventory inventory)
	{
		return inventory != null && PlayerInventories.TryGetValue(inventory, out _);
	}

	/// <summary>The height the game itself gives this player: 4, or what was bought from the trader.</summary>
	internal static int VanillaRows(Player player)
	{
		if (player != null && player.TryGetUniqueKeyValue(RowsKey, out string value) && int.TryParse(value, out int rows))
		{
			return Mathf.Clamp(rows, 0, MaxVanillaRows);
		}
		return DefaultRows;
	}

	/// <summary>Inventory.SetHeight on a player inventory: the game's rows plus the extra ones.</summary>
	internal static int AdjustHeight(Inventory inventory, int height)
	{
		if (settingHeight || !IsPlayerInventory(inventory))
		{
			return height;
		}
		height += Extra;
		SetLayoutHeight(inventory, height);
		return height;
	}

	private static void SetLayoutHeight(Inventory inventory, int height)
	{
		LayoutHeights.GetValue(inventory, _ => new StrongBox<int>()).Value = height;
	}

	private static int LayoutHeight(Inventory inventory)
	{
		return LayoutHeights.TryGetValue(inventory, out StrongBox<int> height) ? height.Value : inventory.m_height;
	}

	/// <summary>
	/// Sets the player's inventory to the game's rows plus the extra ones, plus Better Archery's quiver rows below them.
	/// Called whenever the height may have been set without the extra rows, before anything acts on it.
	/// </summary>
	internal static void Apply(Player player)
	{
		Inventory inventory = player?.m_inventory;
		if (inventory == null)
		{
			return;
		}
		int reserved = BetterArcheryCompat.ReservedRows;
		int height = inventory.m_height;
		int oldHeight = LayoutHeight(inventory);
		int newHeight = VanillaRows(player) + Extra + reserved;
		if (newHeight != height || newHeight != oldHeight)
		{
			// The quiver is always the last row, so its arrows move with it
			List<ItemDrop.ItemData> quiver = new List<ItemDrop.ItemData>();
			if (reserved > 0 && newHeight != oldHeight)
			{
				quiver.AddRange(inventory.m_inventory.Where(item => item.m_gridPos.y == oldHeight - 1));
			}
			settingHeight = true;
			try
			{
				inventory.SetHeight(newHeight);
			}
			finally
			{
				settingHeight = false;
			}
			SetLayoutHeight(inventory, newHeight);
			if (newHeight != oldHeight)
			{
				MoveOutOfRows(player, inventory, newHeight - reserved, oldHeight, quiver);
				foreach (ItemDrop.ItemData item in quiver)
				{
					item.m_gridPos = new Vector2i(item.m_gridPos.x, newHeight - 1);
				}
			}
			inventory.Changed();
			Log?.LogInfo($"Player inventory: {height} -> {newHeight} rows (game {VanillaRows(player)}, extra {Extra}, Better Archery {reserved}).");
		}
		BetterArcheryCompat.SetQuiverRow(player);
	}

	/// <summary><see cref="Apply"/>, for a player whose inventory gets the extra rows.</summary>
	internal static void ApplyIfPlayer(Humanoid humanoid)
	{
		if (humanoid is Player player && IsPlayerInventory(player.m_inventory))
		{
			Apply(player);
		}
	}

	internal static void ApplyToLocalPlayer()
	{
		if (Player.m_localPlayer != null)
		{
			Apply(Player.m_localPlayer);
		}
	}

	/// <summary>
	/// Items left in rows that are no longer for items (removed, or now Better Archery's), apart from the quiver's: into a
	/// free cell, or dropped at the player's feet. Only those rows are looked at, so items other mods keep below the grid
	/// (BetterEquipSlots' slots, from row 20) are left alone.
	/// </summary>
	private static void MoveOutOfRows(Player player, Inventory inventory, int usableRows, int oldHeight, List<ItemDrop.ItemData> keep)
	{
		List<ItemDrop.ItemData> stranded = new List<ItemDrop.ItemData>();
		foreach (ItemDrop.ItemData item in inventory.m_inventory)
		{
			if (item.m_gridPos.y >= usableRows && item.m_gridPos.y < oldHeight && item.m_gridPos.x >= 0 && item.m_gridPos.x < inventory.m_width && !keep.Contains(item))
			{
				stranded.Add(item);
			}
		}
		int dropped = 0;
		foreach (ItemDrop.ItemData item in stranded)
		{
			Vector2i free = FindEmptySlot(inventory, usableRows, inventory.TopFirst(item));
			if (free.x >= 0)
			{
				item.m_gridPos = free;
			}
			else if (player.DropItem(inventory, item, item.m_stack))
			{
				dropped++;
			}
		}
		if (dropped > 0)
		{
			Log?.LogInfo($"Inventory made smaller: {dropped} item(s) that did not fit were dropped.");
		}
	}

	// As the game's own, but only in the rows for items: the game's would also fill Better Archery's rows
	private static Vector2i FindEmptySlot(Inventory inventory, int rows, bool topFirst)
	{
		for (int i = 0; i < rows; i++)
		{
			int y = topFirst ? i : rows - 1 - i;
			for (int x = 0; x < inventory.m_width; x++)
			{
				if (inventory.GetItemAt(x, y) == null)
				{
					return new Vector2i(x, y);
				}
			}
		}
		return new Vector2i(-1, -1);
	}

	/// <summary>Grows the inventory panel's frame to the rows the player inventory has now, less Better Archery's hidden ones.</summary>
	internal static void FitPanel(InventoryGui gui, Inventory inventory)
	{
		if (gui == null || inventory == null || gui.m_player == null || gui.m_invGridHeight <= 0f)
		{
			return;
		}
		float height = gui.m_playerHeight + (inventory.m_height - BetterArcheryCompat.ReservedRows - DefaultRows) * gui.m_invGridHeight;
		Vector2 size = gui.m_player.sizeDelta;
		if (!Mathf.Approximately(size.y, height))
		{
			gui.m_player.sizeDelta = new Vector2(size.x, height);
			Log?.LogInfo($"Inventory panel fitted to {inventory.m_height - BetterArcheryCompat.ReservedRows} of {inventory.m_height} rows.");
		}
	}
}
