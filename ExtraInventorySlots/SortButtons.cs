using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraInventorySlots;

/// <summary>
/// Sort by name, weight or type: three small buttons in a row, centred on the player panel's bottom edge. The
/// hotbar (row 0), Better Archery's quiver rows and anything kept outside the grid (BetterEquipSlots' slots) are left
/// where they are. Pressing name or
/// weight again reverses the order.
/// </summary>
internal static class SortButtons
{
	private enum SortMode { None, Name, Weight, Type }

	private const float Size = 28f;
	private const float Gap = 4f;
	// How far below the panel's bottom edge the buttons' centres are, so they sit on its frame
	private const float BelowEdge = 4f;

	private static readonly List<RectTransform> buttons = new List<RectTransform>();
	private static SortMode lastSort;
	private static bool reversed;

	internal static void Create(InventoryGui gui)
	{
		if (gui == null || buttons.Count > 0 && buttons[0] != null && buttons[0].parent == gui.m_player)
		{
			return;
		}
		buttons.Clear();
		if (!gui.m_player || !gui.m_takeAllButton)
		{
			ExtraRows.Log?.LogWarning("The inventory panel is not as expected, not adding the sort buttons.");
			return;
		}
		// Left to right
		CreateButton(gui, "sort_name", SortMode.Name);
		CreateButton(gui, "sort_weight", SortMode.Weight);
		CreateButton(gui, "sort_type", SortMode.Type);
		Place();
		UpdateVisibility();
	}

	internal static void Detach()
	{
		foreach (RectTransform button in buttons)
		{
			if (button)
			{
				UnityEngine.Object.Destroy(button.gameObject);
			}
		}
		buttons.Clear();
	}

	// A copy of the chest's Take All button, so it has the game's frame, with an icon in place of its label
	private static void CreateButton(InventoryGui gui, string image, SortMode mode)
	{
		GameObject button = UnityEngine.Object.Instantiate(gui.m_takeAllButton.gameObject, gui.m_player, worldPositionStays: false);
		button.name = "ExtraInventorySlots_" + image;
		button.SetActive(true);
		// A copied gamepad hint would answer the Take All button's gamepad input
		foreach (UIGamePad gamePad in button.GetComponentsInChildren<UIGamePad>(includeInactive: true))
		{
			if (gamePad.m_hint)
			{
				UnityEngine.Object.DestroyImmediate(gamePad.m_hint);
			}
			UnityEngine.Object.DestroyImmediate(gamePad);
		}
		Button component = button.GetComponent<Button>();
		component.onClick = new Button.ButtonClickedEvent();
		component.onClick.AddListener(() => Sort(mode));
		component.navigation = new Navigation { mode = Navigation.Mode.None };
		buttons.Add((RectTransform)button.transform);

		TMP_Text label = button.GetComponentInChildren<TMP_Text>(includeInactive: true);
		Color tint = label ? label.color : Color.white;
		if (label)
		{
			label.gameObject.SetActive(false);
		}
		Sprite sprite = LoadSprite(image);
		if (!sprite)
		{
			return;
		}
		RectTransform icon = new GameObject("Icon", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
		icon.SetParent(button.transform, worldPositionStays: false);
		icon.anchorMin = new Vector2(0.14f, 0.14f);
		icon.anchorMax = new Vector2(0.86f, 0.86f);
		icon.offsetMin = Vector2.zero;
		icon.offsetMax = Vector2.zero;
		Image iconImage = icon.GetComponent<Image>();
		iconImage.sprite = sprite;
		iconImage.color = tint;
		iconImage.preserveAspect = true;
		iconImage.raycastTarget = false;
	}

	private static Sprite LoadSprite(string name)
	{
		using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExtraInventorySlots.Images." + name + ".png");
		if (stream == null)
		{
			ExtraRows.Log?.LogWarning("The image " + name + " is missing from the mod.");
			return null;
		}
		byte[] bytes = new byte[stream.Length];
		stream.Read(bytes, 0, bytes.Length);
		Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
		// Found at runtime, as this project cannot compile against Unity's image module
		AccessTools.Method(AccessTools.TypeByName("UnityEngine.ImageConversion"), "LoadImage", new[] { typeof(Texture2D), typeof(byte[]) }).Invoke(null, new object[] { texture, bytes });
		return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
	}

	// In a row on the panel's bottom edge: anchored there, so they follow it as the rows change and need placing once
	private static void Place()
	{
		float first = -(buttons.Count - 1) * (Size + Gap) / 2f;
		for (int i = 0; i < buttons.Count; i++)
		{
			RectTransform button = buttons[i];
			button.anchorMin = new Vector2(0.5f, 0f);
			button.anchorMax = new Vector2(0.5f, 0f);
			button.pivot = new Vector2(0.5f, 0.5f);
			button.sizeDelta = new Vector2(Size, Size);
			button.anchoredPosition = new Vector2(first + i * (Size + Gap), -BelowEdge);
		}
	}

	// Each frame the inventory is open, so turning the setting on or off shows at once
	internal static void UpdateVisibility()
	{
		bool show = MainConfig.sortButtons.Value;
		foreach (RectTransform button in buttons)
		{
			if (button && button.gameObject.activeSelf != show)
			{
				button.gameObject.SetActive(show);
			}
		}
	}

	private static bool IsSorted(ItemDrop.ItemData item, Inventory inventory)
	{
		Vector2i pos = item.m_gridPos;
		return pos.y >= 1 && pos.y < inventory.GetHeight() - BetterArcheryCompat.ReservedRows && pos.x >= 0 && pos.x < inventory.GetWidth();
	}

	private static void Sort(SortMode mode)
	{
		InventoryGui gui = InventoryGui.instance;
		Player player = Player.m_localPlayer;
		// An open split dialog holds on to the stack it splits, which merging could empty
		if (!gui || !player || player.IsTeleporting() || player.IsDead() || gui.m_splitItem != null)
		{
			return;
		}
		gui.SetupDragItem(null, null, 1);
		reversed = mode == lastSort && mode != SortMode.Type && !reversed;
		lastSort = mode;
		Inventory inventory = player.GetInventory();
		List<ItemDrop.ItemData> items = inventory.m_inventory.Where(item => IsSorted(item, inventory)).ToList();
		MergeStacks(inventory, items);
		int width = inventory.GetWidth();
		int index = 0;
		foreach (ItemDrop.ItemData item in Sorted(items, mode).ToList())
		{
			item.m_gridPos = new Vector2i(index % width, 1 + index / width);
			index++;
		}
		inventory.Changed();
		gui.m_moveItemEffects.Create(gui.transform.position, Quaternion.identity);
	}

	// Part stacks are topped up from later ones. An equipped stack (arrows) is never the one emptied
	private static void MergeStacks(Inventory inventory, List<ItemDrop.ItemData> items)
	{
		for (int i = items.Count - 1; i > 0; i--)
		{
			ItemDrop.ItemData item = items[i];
			if (item.m_equipped || item.m_shared.m_maxStackSize <= 1)
			{
				continue;
			}
			for (int j = 0; j < i && item.m_stack > 0; j++)
			{
				ItemDrop.ItemData target = items[j];
				if (!CanMerge(target, item))
				{
					continue;
				}
				int moved = Mathf.Min(item.m_shared.m_maxStackSize - target.m_stack, item.m_stack);
				target.m_stack += moved;
				item.m_stack -= moved;
				// As the game does when it stacks items
				target.m_cheated |= item.m_cheated;
			}
			if (item.m_stack <= 0)
			{
				inventory.m_inventory.Remove(item);
				items.RemoveAt(i);
			}
		}
	}

	private static bool CanMerge(ItemDrop.ItemData target, ItemDrop.ItemData item)
	{
		return target.m_shared.m_name == item.m_shared.m_name
			&& target.m_stack < item.m_shared.m_maxStackSize
			&& target.m_quality == item.m_quality
			&& target.m_variant == item.m_variant
			&& target.m_crafterID == item.m_crafterID
			&& target.m_worldLevel == item.m_worldLevel
			&& (target.m_customData?.Count ?? 0) == 0
			&& (item.m_customData?.Count ?? 0) == 0;
	}

	private static string LocalName(ItemDrop.ItemData item)
	{
		return Localization.instance.Localize(item.m_shared.m_name);
	}

	private static IEnumerable<ItemDrop.ItemData> Sorted(IEnumerable<ItemDrop.ItemData> items, SortMode mode)
	{
		StringComparer names = StringComparer.CurrentCultureIgnoreCase;
		switch (mode)
		{
			case SortMode.Name:
				return reversed ? items.OrderByDescending(LocalName, names) : items.OrderBy(LocalName, names);
			case SortMode.Weight:
				return (reversed ? items.OrderBy(item => item.GetWeight()) : items.OrderByDescending(item => item.GetWeight())).ThenBy(LocalName, names);
			default:
				return items.OrderBy(Group).ThenBy(item => (int)item.m_shared.m_itemType).ThenBy(LocalName, names);
		}
	}

	private static int Group(ItemDrop.ItemData item)
	{
		switch (item.m_shared.m_itemType)
		{
			case ItemDrop.ItemData.ItemType.OneHandedWeapon:
			case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
			case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
			case ItemDrop.ItemData.ItemType.Bow:
			case ItemDrop.ItemData.ItemType.Attach_Atgeir:
			case ItemDrop.ItemData.ItemType.Torch:
				return 0;
			case ItemDrop.ItemData.ItemType.Shield:
				return 1;
			case ItemDrop.ItemData.ItemType.Helmet:
			case ItemDrop.ItemData.ItemType.Chest:
			case ItemDrop.ItemData.ItemType.Legs:
			case ItemDrop.ItemData.ItemType.Hands:
			case ItemDrop.ItemData.ItemType.Shoulder:
			case ItemDrop.ItemData.ItemType.Utility:
			case ItemDrop.ItemData.ItemType.Trinket:
				return 2;
			case ItemDrop.ItemData.ItemType.Ammo:
			case ItemDrop.ItemData.ItemType.AmmoNonEquipable:
				return 3;
			case ItemDrop.ItemData.ItemType.Tool:
				return 4;
			case ItemDrop.ItemData.ItemType.Consumable:
				return 5;
			case ItemDrop.ItemData.ItemType.Material:
				return 6;
			case ItemDrop.ItemData.ItemType.Trophy:
				return 7;
			case ItemDrop.ItemData.ItemType.Fish:
				return 8;
			default:
				return 9;
		}
	}

	// Each time the inventory opens, the first press sorts the normal way round
	[HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Show))]
	private static class ResetOnOpenPatch
	{
		private static void Postfix()
		{
			lastSort = SortMode.None;
			reversed = false;
		}
	}
}
