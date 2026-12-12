using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

/// <summary>
/// Перенос между окном (сундук или объединённое окно) и хотбаром/рюкзаком игрока, как в Terraria.
/// Для объединённого окна все сундуки считаются одним: брать и класть можно в любой из них.
/// Слоты выбирает сама игра (GetBestSuitedSlot), из нескольких инвентарей берём лучший по весу —
/// поэтому сначала докладываются существующие стопки, потом занимаются пустые слоты.
/// Левая рука и слоты под сумки никогда не участвуют.
///
/// «Быстро сложить» — из инвентаря в окно предметы, которые в окне уже есть; закреплённые слоты не трогает.
/// «Выложить всё» (Shift) — всё из инвентаря в окно, кроме закреплённых слотов.
/// «Пополнить» — из окна доливает неполные стопки игрока (и в закреплённых слотах тоже).
/// «Забрать всё» (Shift) — всё из окна в инвентарь; в пустые закреплённые слоты не кладёт.
/// </summary>
public static class QuickStacker
{
	private static readonly string[] PlayerInventories = { "hotbar", "backpack" };

	/// <param name="done">Вызывается после переноса, только если что-то действительно перенеслось.</param>
	public static void QuickStack(ICoreClientAPI api, InventoryBase inventory, Action done)
	{
		RunSynced(api, inventory, (a, inv) => Deposit(a, inv, all: false), done);
	}

	/// <summary>«Выложить всё»: всё из хотбара и рюкзака, кроме закреплённых слотов.</summary>
	public static void DepositAll(ICoreClientAPI api, InventoryBase inventory, Action done)
	{
		RunSynced(api, inventory, (a, inv) => Deposit(a, inv, all: true), done);
	}

	public static void Restock(ICoreClientAPI api, InventoryBase inventory, Action done)
	{
		RunSynced(api, inventory, Refill, done);
	}

	public static void TakeAll(ICoreClientAPI api, InventoryBase inventory, Action done)
	{
		RunSynced(api, inventory, Withdraw, done);
	}

	private static void RunSynced(ICoreClientAPI api, InventoryBase inventory, System.Func<ICoreClientAPI, InventoryBase, bool> action, Action done)
	{
		// как сортировка: решение зависит от содержимого сундуков, поэтому ждём актуальные данные,
		// а после — запрашиваем их снова, чтобы выровнять всё, что могло разойтись с сервером
		InventorySync.RunWhenSynced(api, inventory, delegate
		{
			bool moved = api.World.Player?.InventoryManager != null && action(api, inventory);
			InventorySync.RequestContents(api, inventory);
			if (moved)
			{
				done();
			}
		});
	}

	/// <summary>Сундуки окна. Для класть — без PutLocked, для брать — без TakeLocked (чужой приват и т.п.).</summary>
	private static List<InventoryBase> Containers(ICoreClientAPI api, InventoryBase inventory, bool put)
	{
		return InventorySync.Containers(api, inventory)
			.Select(c => c.inv)
			.Where(inv => inv != null && !(put ? inv.PutLocked : inv.TakeLocked))
			.ToList();
	}

	/// <summary>Слоты хотбара и рюкзака без левой руки и слотов под сумки (и сетка крафта, если она — слоты инвентаря).</summary>
	private static List<ItemSlot> PlayerSlots(IPlayer player)
	{
		IPlayerInventoryManager manager = player.InventoryManager;
		List<ItemSlot> list = new List<ItemSlot>();
		foreach (string name in PlayerInventories)
		{
			if (manager.GetOwnInventory(name) is InventoryBase inv)
			{
				foreach (ItemSlot slot in inv)
				{
					if (slot != null && !(slot is ItemSlotOffhand) && !(slot is ItemSlotBackpack))
					{
						list.Add(slot);
					}
				}
			}
		}
		// with "keep items in the crafting grid": its 9 slots count as inventory too
		list.AddRange(KeepSlots.GridSlots(player));
		return list;
	}

	private static bool Deposit(ICoreClientAPI api, InventoryBase inventory, bool all)
	{
		IPlayerInventoryManager manager = api.World.Player.InventoryManager;
		List<InventoryBase> targets = Containers(api, inventory, put: true);
		if (targets.Count == 0)
		{
			return false;
		}
		HashSet<AssetLocation> codes = new HashSet<AssetLocation>();
		foreach (InventoryBase inv in targets)
		{
			foreach (ItemSlot slot in inv)
			{
				if (slot?.Itemstack?.Collectible?.Code != null)
				{
					codes.Add(slot.Itemstack.Collectible.Code);
				}
			}
		}
		if (!all && codes.Count == 0)
		{
			return false;
		}
		bool moved = false;
		// a container's empty locked slots stay empty, except for an item that container already holds (its locked
		// stacks may always be topped up)
		List<ItemSlot> lockedEmpty = targets.SelectMany(inv => inv).Where(s => s != null && s.Empty && SlotLocks.IsLocked(s)).ToList();
		List<ItemSlot> Skip(ItemStack stack) => lockedEmpty.Where(s => !s.Inventory.Any(o => o != null && !o.Empty && o.Itemstack.Equals(api.World, stack, GlobalConstants.IgnoredStackAttributes))).ToList();
		foreach (ItemSlot slot in PlayerSlots(api.World.Player))
		{
			if (slot.Itemstack?.Collectible?.Code != null && !SlotLocks.IsLocked(slot) && (all || codes.Contains(slot.Itemstack.Collectible.Code)))
			{
				int before = slot.StackSize;
				Transfer(api, slot, targets, Skip(slot.Itemstack));
				moved |= slot.StackSize != before;
			}
		}
		return moved;
	}

	private static bool Withdraw(ICoreClientAPI api, InventoryBase inventory)
	{
		IPlayerInventoryManager manager = api.World.Player.InventoryManager;
		List<InventoryBase> targets = PlayerInventories
			.Select(name => manager.GetOwnInventory(name) as InventoryBase)
			.Where(inv => inv != null)
			.ToList();
		// GetBestSuitedSlot иначе мог бы выбрать левую руку, слот под сумку или пустой закреплённый слот
		List<ItemSlot> skip = new List<ItemSlot>();
		foreach (InventoryBase inv in targets)
		{
			foreach (ItemSlot slot in inv)
			{
				if (slot == null)
				{
					continue;
				}
				if (slot is ItemSlotOffhand || slot is ItemSlotBackpack || (slot.Empty && SlotLocks.IsLocked(slot)))
				{
					skip.Add(slot);
				}
			}
		}
		bool moved = false;
		foreach (InventoryBase chest in Containers(api, inventory, put: false))
		{
			foreach (ItemSlot slot in chest.ToList())
			{
				if (slot != null && !slot.Empty && !SlotLocks.IsLocked(slot))
				{
					int before = slot.StackSize;
					KeepSlots.GiveWithGrid(api.World.Player, slot);
					Transfer(api, slot, targets, new List<ItemSlot>(skip));
					moved |= slot.StackSize != before;
				}
			}
		}
		return moved;
	}

	private static bool Refill(ICoreClientAPI api, InventoryBase inventory)
	{
		IPlayer player = api.World.Player;
		IPlayerInventoryManager manager = player.InventoryManager;
		List<ItemSlot> sources = Containers(api, inventory, put: false)
			.SelectMany(inv => inv)
			.Where(slot => slot != null && !SlotLocks.IsLocked(slot))
			.ToList();
		bool moved = false;
		foreach (ItemSlot target in PlayerSlots(api.World.Player))
		{
			foreach (ItemSlot source in sources)
			{
				int space = Space(target);
				if (space <= 0)
				{
					break;
				}
				if (source.Empty || !target.CanTakeFrom(source))
				{
					continue;
				}
				moved |= Move(api, player, source, target, space);
			}
		}
		return moved;
	}

	/// <summary>Сколько ещё влезет в непустой слот (для пустого — 0: пополняем только стопки).</summary>
	private static int Space(ItemSlot slot)
	{
		if (slot.Itemstack?.Collectible == null)
		{
			return 0;
		}
		return Math.Min(slot.MaxSlotStackSize, slot.Itemstack.Collectible.MaxStackSize) - slot.StackSize;
	}

	/// <summary>Переносит стопку из source в лучшие по мнению игры слоты targets, пока есть куда.</summary>
	private static void Transfer(ICoreClientAPI api, ItemSlot source, List<InventoryBase> targets, List<ItemSlot> skip)
	{
		IPlayer player = api.World.Player;
		for (int guard = 0; !source.Empty && guard < 1000; guard++)
		{
			ItemSlot best = null;
			float bestWeight = 0f;
			foreach (InventoryBase inv in targets)
			{
				WeightedSlot ws = inv.GetBestSuitedSlot(source, null, skip);
				if (ws?.slot != null && (best == null || ws.weight > bestWeight))
				{
					best = ws.slot;
					bestWeight = ws.weight;
				}
			}
			if (best == null)
			{
				return;
			}
			if (!Move(api, player, source, best, source.StackSize))
			{
				// игра отказала положить сюда — больше этот слот не предлагаем
				skip.Add(best);
			}
		}
	}

	private static bool Move(ICoreClientAPI api, IPlayer player, ItemSlot source, ItemSlot target, int quantity)
	{
		if (!KeepSlots.Alive(source) || !KeepSlots.Alive(target))
		{
			return false;
		}
		int before = source.StackSize;
		ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, quantity)
		{
			ActingPlayer = player
		};
		object packet = player.InventoryManager.TryTransferTo(source, target, ref op);
		if (packet != null)
		{
			InventorySync.SendPacket(api, packet);
		}
		return source.Empty || source.StackSize != before;
	}
}
