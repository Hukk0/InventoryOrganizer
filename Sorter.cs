using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

public static class Sorter
{
	private class Comparer : IComparer<int>
	{
		private readonly IList<ItemSlot> slots;

		private readonly IComparer<ItemStack> comparer;

		public Comparer(IList<ItemSlot> slots, IComparer<ItemStack> comparer)
		{
			this.slots = slots;
			this.comparer = comparer;
		}

		public int Compare(int x, int y)
		{
			return comparer.Compare(slots[x].Itemstack, slots[y].Itemstack);
		}
	}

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

	public static void Sort(this IInventory inventory, IComparer<ItemStack> comparer, ICoreClientAPI api, bool merge = true)
	{
		List<ItemSlot> slots = SortableSlots(inventory);
		int count = slots.Count;
		int[] array = Enumerable.Range(0, count).ToArray();
		int[] array2 = array.ToArray();
		int[] array3 = array.Order(new Comparer(slots, comparer)).ToArray();
		IClientPlayer player = api.World.Player;
		IPlayerInventoryManager manager = player.InventoryManager;
		for (int i = 0; i < count; i++)
		{
			int num = array3[i];
			int num2 = array[num];
			if (num2 == i)
			{
				continue;
			}
			ItemSlot itemSlot = slots[i];
			ItemSlot itemSlot2 = slots[num2];
			bool done;
			if (itemSlot.Empty)
			{
				done = itemSlot2.Empty || MoveAll(itemSlot2, itemSlot);
			}
			else if (itemSlot2.Empty)
			{
				done = MoveAll(itemSlot, itemSlot2);
			}
			else
			{
				done = Flip(itemSlot2, itemSlot);
			}
			if (!done)
			{
				// Игра отказала (слот не принимает этот предмет и т.п.) — та же проверка, что на сервере.
				// Раскладку не меняем: предметы остались на местах, дальше считаем от настоящего состояния.
				continue;
			}
			ref int reference = ref array2[i];
			ref int reference2 = ref array2[num2];
			int num3 = array2[num2];
			int num4 = array2[i];
			reference = num3;
			reference2 = num4;
			array[array2[i]] = i;
			array[array2[num2]] = num2;
		}
		if (!merge)
		{
			return;
		}
		bool flag = false;
		int num5 = 0;
		int num6 = 1;
		while (num5 < count - 1 && num6 < count)
		{
			ItemSlot itemSlot3 = slots[num5];
			ItemSlot itemSlot4 = slots[num6];
			if (flag && itemSlot3.CanTakeFrom(itemSlot4))
			{
				flag = Move(itemSlot4, itemSlot3);
				if (itemSlot4.Empty)
				{
					num6++;
				}
				continue;
			}
			flag = true;
			num5++;
			if (num5 >= num6)
			{
				num6 = num5 + 1;
			}
		}
		bool Flip(ItemSlot a, ItemSlot b)
		{
			if (!a.TryFlipWith(b))
			{
				return false;
			}
			SendPacket(a.Inventory.InvNetworkUtil.GetFlipSlotsPacket(b.Inventory, SlotId(b), SlotId(a)));
			return true;
		}
		// Перенос в пустой слот считается успешным, только если стак ушёл целиком —
		// частичный перенос раскладка перестановок описать не может.
		bool MoveAll(ItemSlot from, ItemSlot to)
		{
			Move(from, to);
			return from.Empty;
		}
		bool Move(ItemSlot itemSlot5, ItemSlot to)
		{
			int stackSize = itemSlot5.StackSize;
			int remainingSlotSpace = itemSlot5.GetRemainingSlotSpace(to.Itemstack);
			ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, remainingSlotSpace)
			{
				ActingPlayer = player
			};
			SendPacket(manager.TryTransferTo(itemSlot5, to, ref op));
			return stackSize != itemSlot5.StackSize;
		}
		void SendPacket(object obj)
		{
			// через блок-сущность сундука, как ванильный диалог: сервер проверит дальность и при отказе пришлёт откат
			InventorySync.SendPacket(api, obj);
		}
		static int SlotId(ItemSlot slot)
		{
			return slot.Inventory.GetSlotId(slot);
		}
	}
}
