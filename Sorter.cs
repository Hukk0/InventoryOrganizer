using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

public static class Sorter
{
	/// <summary>
	/// Слоты, которые участвуют в сортировке. Слоты заблокированных инвентарей (сундуки «только просмотр»
	/// в чужом привате, сундуки только-на-выдачу) пропускаем: сервер такие перемещения не выполнит,
	/// и у клиента остались бы фейковые предметы.
	/// </summary>
	private static List<ItemSlot> SortableSlots(IInventory inventory)
	{
		List<ItemSlot> list = new List<ItemSlot>();
		for (int i = 0; i < inventory.Count; i++)
		{
			ItemSlot slot = inventory[i];
			// слоты под сумки (первые слоты рюкзака) принимают только сумки — их не сортируем
			// закреплённые слоты (Alt+клик) сортировка рюкзака не двигает
			if (slot != null && !(slot is ItemSlotBackpack) && !SlotLocks.IsLocked(slot) && !(slot.Inventory is InventoryBase inv && (inv.TakeLocked || inv.PutLocked)))
			{
				list.Add(slot);
			}
		}
		return list;
	}

	/// <summary>
	/// Особый слот: берёт только свои вещи (сумка для руды, колчан). Такие заполняем первыми — подходящими предметами,
	/// чтобы обычные слоты остались остальному.
	/// </summary>
	private static bool Special(ItemSlot slot)
	{
		return (slot.StorageType & EnumItemStorageFlags.General) == 0 || !slot.CanStoreTags.IsEmpty;
	}

	/// <summary>
	/// Вид слота: у слотов с одинаковым ключом проверка CanHold заведомо одинакова (чтобы не спрашивать каждый слот о
	/// каждом предмете). Незнакомые типы слотов (моды) считаем каждый отдельно.
	/// </summary>
	private static object Kind(ItemSlot slot, int index)
	{
		System.Type type = slot.GetType();
		if (type != typeof(ItemSlot) && type != typeof(ItemSlotSurvival) && type != typeof(ItemSlotUniversal) && type != typeof(ItemSlotBagContent))
		{
			return index;
		}
		return (slot.Inventory, type, slot.StorageType, slot.MaxSlotStackSize, (slot as ItemSlotBagContent)?.BagIndex ?? (slot.CanStoreTags.IsEmpty ? -1 : 1000 + index));
	}

	/// <summary>
	/// Объединяет неполные стопки, потом раскладывает предметы по порядку. Что какой слот примет, узнаём заранее
	/// (CanHold) и строим план, который выполним целиком (SortPlan), а не пробуем и оставляем на месте при отказе.
	/// </summary>
	/// <returns>Изменилось ли что-нибудь.</returns>
	public static bool Sort(this IInventory inventory, IComparer<ItemStack> comparer, ICoreClientAPI api)
	{
		List<ItemSlot> slots = SortableSlots(inventory);
		IClientPlayer player = api.World.Player;
		bool changed = false;
		if (player?.InventoryManager == null || slots.Count < 2)
		{
			return false;
		}
		int[] slotOrder = Enumerable.Range(0, slots.Count).OrderBy(i => Special(slots[i]) ? 0 : 1).ToArray();
		Merge();
		int[] start = Enumerable.Range(0, slots.Count).Where(i => !slots[i].Empty).ToArray();
		ItemSlot[] holders = start.Select(i => slots[i]).ToArray();
		// виды слотов и что каждый принимает
		Dictionary<object, int> kinds = new Dictionary<object, int>();
		List<ItemSlot> samples = new List<ItemSlot>();
		int[] classOf = new int[slots.Count];
		for (int i = 0; i < slots.Count; i++)
		{
			object kind = Kind(slots[i], i);
			if (!kinds.TryGetValue(kind, out int known))
			{
				known = kinds[kind] = samples.Count;
				samples.Add(slots[i]);
			}
			classOf[i] = known;
		}
		bool[][] accepts = holders.Select((h, i) => samples.Select((s, k) => classOf[start[i]] == k || (h.StackSize <= s.MaxSlotStackSize && s.CanHold(h))).ToArray()).ToArray();
		// одинаковые предметы — в том порядке, в каком занимаем слоты, чтобы не менять их местами впустую
		int[] order = Enumerable.Range(0, start.Length).OrderBy(i => holders[i].Itemstack, comparer).ThenBy(i => System.Array.IndexOf(slotOrder, start[i])).ToArray();
		int[] target = SortPlan.Build(order, start, classOf, accepts, slotOrder);
		SortPlan.Run(target, start, slotOrder, (item, slot) => accepts[item][classOf[slot]], Swap);
		return changed;

		// доливаем в том же порядке, в каком потом занимаем слоты: иначе стопки пришлось бы менять местами обратно
		void Merge()
		{
			for (int i = 0; i < slots.Count; i++)
			{
				ItemSlot into = slots[slotOrder[i]];
				for (int j = i + 1; j < slots.Count && !into.Empty; j++)
				{
					ItemSlot from = slots[slotOrder[j]];
					if (!from.Empty && from.Itemstack.Collectible == into.Itemstack.Collectible && into.CanTakeFrom(from))
					{
						Move(from, into);
					}
				}
			}
		}

		bool Swap(int a, int b)
		{
			ItemSlot from = slots[a];
			ItemSlot to = slots[b];
			if (to.Empty)
			{
				Move(from, to);
				return from.Empty;
			}
			if (!from.TryFlipWith(to))
			{
				return false;
			}
			changed = true;
			// через блок-сущность сундука, как ванильный диалог: сервер проверит дальность и при отказе пришлёт откат
			InventorySync.SendPacket(api, from.Inventory.InvNetworkUtil.GetFlipSlotsPacket(to.Inventory, to.Inventory.GetSlotId(to), from.Inventory.GetSlotId(from)));
			return true;
		}

		void Move(ItemSlot from, ItemSlot to)
		{
			ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, from.StackSize)
			{
				ActingPlayer = player
			};
			int before = from.StackSize;
			InventorySync.SendPacket(api, player.InventoryManager.TryTransferTo(from, to, ref op));
			changed |= from.StackSize != before;
		}
	}
}
