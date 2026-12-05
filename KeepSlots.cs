using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;

/// <summary>
/// Две настройки (по умолчанию выключены):
/// 1. KeepCraftingGrid — сетка крафта как 9 слотов инвентаря.
///    - При закрытии инвентаря вещи остаются в сетке (сервер хранит её содержимое, и после выхода тоже).
///      Ванильный OnGuiClosed переносит и выбрасывает вещи из сетки, только если поле craftingInv не null:
///      прячем его на время вызова, а закрытие сетки (пакет Close, сброс слотов) делаем сами после.
///    - Сервер для игрока свои инвентари считает открытыми всегда, поэтому перекладывать в сетку и из неё можно
///      и при закрытом окне. Сам сервер в сетку ничего не кладёт (её GetBestSuitedSlot пустой), так что всё,
///      что должно попадать в сетку, кладём сами явными перемещениями:
///      Shift+клик и «Забрать всё» из сундука — сначала докладываем существующие стопки в хотбаре/рюкзаке,
///      потом в сетку (сначала к таким же стопкам, потом в пустые слоты, если в хотбаре/рюкзаке их нет), остаток — как обычно;
///      подобранное с земли — сервер присылает «предмет пришёл в слот» (NotifySlot) раньше самого содержимого:
///      если слот был пуст (стопок такого предмета, куда доложить, не было), переносим новую стопку в сетку
///      (к таким же стопкам — всегда, в пустые слоты сетки — только если в хотбаре/рюкзаке пустых не осталось).
///    - Сетка участвует как источник в «Быстро сложить» / «Выложить всё», в пополнении руки и замене инструмента,
///      и как цель в «Пополнить» (QuickStacker, InventoryTweaks берут слоты через GridSlots).
///    - Горячие вещи в сетку не кладём (сервер выбросил бы их). При смерти сетка выпадает, как весь инвентарь.
/// 2. KeepMouseSlot — предмет на курсоре не выпадает, когда закрываются все окна: игра бросает его в сеттере
///    ClientMain.MouseGrabbed (захват мыши без открытых окон). На время этого сеттера убираем стопку из слота мыши
///    (только на клиенте, без пакетов) и возвращаем после, так что бросать нечего. Выброс кликом мимо окон
///    (HudDropItem) работает как раньше. При выходе с сервера игра сама кладёт предмет с курсора в инвентарь.
/// </summary>
[HarmonyPatch]
public static class KeepSlots
{
	private static readonly AccessTools.FieldRef<GuiDialog, ICoreClientAPI> capiRef = AccessTools.FieldRefAccess<GuiDialog, ICoreClientAPI>("capi");

	private static readonly AccessTools.FieldRef<GuiDialogInventory, IInventory> craftingInvRef = AccessTools.FieldRefAccess<GuiDialogInventory, IInventory>("craftingInv");

	private static readonly AccessTools.FieldRef<GuiDialogInventory, GuiComposer> survivalDialogRef = AccessTools.FieldRefAccess<GuiDialogInventory, GuiComposer>("survivalInvDialog");

	private static ICoreClientAPI api;

	private static long tickListener;

	private static readonly List<InventoryBase> watched = new List<InventoryBase>();

	/// <summary>Слоты, о которых сервер сказал «сюда пришёл предмет», пока их содержимое не дошло.</summary>
	private class Pending
	{
		public ItemSlot Slot;
		public long Until;
		public long Changed;
		public CollectibleObject LastCollectible;
		public int LastSize;
		/// <summary>Was there an "arrived here" since our last move out of this slot (only then do we move again).</summary>
		public bool Armed = true;
	}

	private static readonly List<Pending> pending = new List<Pending>();

	public static void Setup(ICoreClientAPI capi)
	{
		api = capi;
		tickListener = capi.Event.RegisterGameTickListener(OnTick, 50);
	}

	public static void Dispose()
	{
		if (api != null && tickListener != 0)
		{
			api.Event.UnregisterGameTickListener(tickListener);
		}
		Unwatch();
		pending.Clear();
		tickListener = 0;
		api = null;
	}

	// ---------- сетка как слоты инвентаря ----------

	/// <summary>Настройка включена и игрок в выживании (в творческом сетки нет).</summary>
	public static bool GridOn(IPlayer player)
	{
		return InventoryTweaks.Settings.KeepCraftingGrid && player?.WorldData?.CurrentGameMode == EnumGameMode.Survival;
	}

	/// <summary>9 слотов сетки (без слота результата); пусто, если настройка выключена.</summary>
	public static IEnumerable<ItemSlot> GridSlots(IPlayer player)
	{
		if (!GridOn(player) || !(player.InventoryManager?.GetOwnInventory("craftinggrid") is InventoryBase grid))
		{
			return Enumerable.Empty<ItemSlot>();
		}
		return grid.Take(grid.Count - 1).Where(s => s != null);
	}

	private static bool TooHot(ItemStack stack)
	{
		if (stack?.Collectible == null || stack.Collectible.Attributes?.IsTrue("allowHotCrafting") == true)
		{
			return false;
		}
		return stack.Collectible.GetTemperature(api.World, stack) > GlobalConstants.TooHotToTouchTemperature;
	}

	/// <summary>Слоты хотбара и рюкзака без левой руки и слотов под сумки.</summary>
	private static IEnumerable<ItemSlot> OwnSlots(IPlayer player)
	{
		foreach (string name in new[] { "hotbar", "backpack" })
		{
			if (player.InventoryManager.GetOwnInventory(name) is InventoryBase inv)
			{
				foreach (ItemSlot slot in inv)
				{
					if (slot != null && !(slot is ItemSlotOffhand) && !(slot is ItemSlotBackpack))
					{
						yield return slot;
					}
				}
			}
		}
	}

	private static bool Move(IPlayer player, ItemSlot source, ItemSlot target, int quantity)
	{
		if (source.Empty || quantity <= 0 || !target.CanTakeFrom(source))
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

	/// <summary>
	/// В сетку: сначала к таким же стопкам, потом (кроме mergeOnly) в пустые слоты —
	/// но в пустые только когда в хотбаре и рюкзаке пустых слотов не осталось (onlyWhenFull, сетка — запасной карман).
	/// </summary>
	private static void IntoGrid(IPlayer player, ItemSlot source, bool mergeOnly, bool onlyWhenFull = true)
	{
		if (source.Empty || TooHot(source.Itemstack))
		{
			return;
		}
		List<ItemSlot> grid = GridSlots(player).ToList();
		foreach (ItemSlot slot in grid.Where(s => !s.Empty))
		{
			if (source.Empty)
			{
				return;
			}
			Move(player, source, slot, source.StackSize);
		}
		if (mergeOnly || source.Empty || (onlyWhenFull && OwnSlots(player).Any(s => s.Empty && s != source && s.CanHold(source))))
		{
			return;
		}
		foreach (ItemSlot slot in grid.Where(s => s.Empty))
		{
			if (source.Empty)
			{
				return;
			}
			Move(player, source, slot, source.StackSize);
		}
	}

	/// <summary>
	/// Из чужого инвентаря (сундук) игроку: докладываем существующие стопки в хотбаре и рюкзаке, потом сетка.
	/// Что останется — вызывающий кладёт как обычно.
	/// </summary>
	public static void GiveWithGrid(IPlayer player, ItemSlot source)
	{
		if (!GridOn(player) || source.Empty)
		{
			return;
		}
		foreach (ItemSlot slot in OwnSlots(player).Where(s => !s.Empty).ToList())
		{
			if (source.Empty)
			{
				return;
			}
			Move(player, source, slot, source.StackSize);
		}
		IntoGrid(player, source, mergeOnly: false);
	}

	/// <summary>
	/// Shift+клик с сеткой как слотами инвентаря:
	/// по слоту сундука — см. GiveWithGrid;
	/// по слоту хотбара, когда игра положила бы в свой же инвентарь (рюкзак), а не в открытый сундук, —
	/// сначала к таким же стопкам в сетке, потом как в игре (в рюкзак), а если рюкзак полон — в пустые слоты сетки
	/// (пустые слоты хотбара тут не в счёт: игра с хотбара в хотбар не кладёт).
	/// По слоту сундука остаток — туда же, куда положила бы игра.
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(InventoryBase), nameof(InventoryBase.ActivateSlot))]
	public static bool ShiftClickPrefix(InventoryBase __instance, int slotId, ItemSlot sourceSlot, ref ItemStackMoveOperation op, ref object __result)
	{
		if (api == null || !op.ShiftDown || op.MouseButton != EnumMouseButton.Left || !(__instance.Api is ICoreClientAPI)
			|| __instance is MergedInventory)
		{
			return true;
		}
		IPlayer player = api.World.Player;
		ItemSlot clicked = __instance[slotId];
		if (!GridOn(player) || clicked?.Itemstack == null || !clicked.CanTake() || SlotLocks.IsLocked(clicked)
			|| clicked.Itemstack.Collectible.IsLiquid() || !(player.InventoryManager.MouseItemSlot?.Empty ?? true))
		{
			return true;
		}
		if (__instance is InventoryBasePlayer)
		{
			if (__instance != player.InventoryManager.GetOwnInventory("hotbar") || clicked is ItemSlotOffhand)
			{
				return true;
			}
			// с хотбара в открытый сундук — как обычно
			ItemSlot target = player.InventoryManager.GetBestSuitedSlot(clicked, onlyPlayerInventory: false);
			if (target != null && !(target.Inventory is InventoryBasePlayer))
			{
				return true;
			}
			IntoGrid(player, clicked, mergeOnly: true);
			TransferAway(player, clicked);
			IntoGrid(player, clicked, mergeOnly: false, onlyWhenFull: false);
			__result = null;
			return false;
		}
		GiveWithGrid(player, clicked);
		TransferAway(player, clicked);
		__result = null;
		return false;
	}

	/// <summary>Остаток — туда, куда Shift+клик положила бы игра.</summary>
	private static void TransferAway(IPlayer player, ItemSlot clicked)
	{
		if (clicked.Empty)
		{
			return;
		}
		ItemStackMoveOperation rest = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, EnumModifierKey.SHIFT, EnumMergePriority.AutoMerge, clicked.StackSize)
		{
			ActingPlayer = player
		};
		object[] packets = player.InventoryManager.TryTransferAway(clicked, ref rest, onlyPlayerInventory: false);
		if (packets != null)
		{
			foreach (object packet in packets)
			{
				InventorySync.SendPacket(api, packet);
			}
		}
	}

	// ---------- подобранное — в сетку ----------

	private static void Unwatch()
	{
		foreach (InventoryBase inv in watched)
		{
			inv.SlotNotified -= watchers[inv];
		}
		watched.Clear();
		watchers.Clear();
	}

	private static readonly Dictionary<InventoryBase, System.Action<int>> watchers = new Dictionary<InventoryBase, System.Action<int>>();

	/// <summary>Подписка на NotifySlot хотбара и рюкзака (инвентари могут смениться при перезаходе).</summary>
	private static void Watch(IPlayer player)
	{
		InventoryBase[] now = new[] { "hotbar", "backpack" }
			.Select(n => player?.InventoryManager?.GetOwnInventory(n) as InventoryBase)
			.Where(i => i != null)
			.ToArray();
		if (now.Length == watched.Count && now.All(watched.Contains))
		{
			return;
		}
		Unwatch();
		foreach (InventoryBase inv in now)
		{
			System.Action<int> handler = id => OnNotified(inv, id);
			inv.SlotNotified += handler;
			watchers[inv] = handler;
			watched.Add(inv);
		}
	}

	private static void OnNotified(InventoryBase inv, int slotId)
	{
		ItemSlot slot = inv[slotId];
		if (slot == null || slot is ItemSlotOffhand || slot is ItemSlotBackpack || !GridOn(api.World.Player))
		{
			return;
		}
		long now = api.World.ElapsedMilliseconds;
		lastNotify = now;
		Pending known = pending.FirstOrDefault(p => p.Slot == slot);
		if (known != null)
		{
			// ещё кусок в тот же слот, пока мы его ждём или только что перенесли — ждём дальше
			known.Until = now + WatchMs;
			known.Armed = true;
			return;
		}
		// сервер шлёт «пришло сюда» раньше содержимого: слот ещё пуст — значит, игра заняла пустой слот
		// (доложить было некуда) — эту стопку и переносим в сетку, когда она дойдёт
		// в руку (активный слот хотбара) — пусть остаётся в руке
		if (slot.Empty && slot != api.World.Player.InventoryManager.ActiveHotbarSlot)
		{
			pending.Add(new Pending { Slot = slot, Until = now + WatchMs, Changed = now });
		}
	}

	/// <summary>Сколько после последнего «пришло сюда» следим за слотом.</summary>
	private const long WatchMs = 3000;

	/// <summary>
	/// Переносим, только когда подбор утих: ни новых «пришло сюда», ни изменений в слоте столько миллисекунд.
	/// Стопка с земли часто приходит по кускам (несколько предметов на земле, частичный подбор) — иначе мы
	/// переносили бы каждый кусок отдельно (слот мигает) или отправляли перенос, пока сервер ещё докладывает
	/// (часть оставалась бы в слоте).
	/// </summary>
	private const long QuietMs = 350;

	private static long lastNotify;

	private static void OnTick(float dt)
	{
		IPlayer player = api?.World?.Player;
		if (player?.InventoryManager == null)
		{
			return;
		}
		Watch(player);
		if (pending.Count == 0)
		{
			return;
		}
		long now = api.World.ElapsedMilliseconds;
		foreach (Pending p in pending.ToList())
		{
			ItemStack stack = p.Slot.Itemstack;
			if (stack?.Collectible != p.LastCollectible || (stack?.StackSize ?? 0) != p.LastSize)
			{
				p.LastCollectible = stack?.Collectible;
				p.LastSize = stack?.StackSize ?? 0;
				p.Changed = now;
			}
			if (now > p.Until || !GridOn(player))
			{
				pending.Remove(p);
				continue;
			}
			if (stack == null || !p.Armed || now - p.Changed < QuietMs || now - lastNotify < QuietMs || !player.InventoryManager.MouseItemSlot.Empty)
			{
				continue;
			}
			// закреплённый слот и предмет в руке (активный слот хотбара) не трогаем
			// закреплённый слот и предмет в руке (активный слот хотбара) не трогаем
			if (SlotLocks.IsLocked(p.Slot) || p.Slot == player.InventoryManager.ActiveHotbarSlot)
			{
				pending.Remove(p);
				continue;
			}
			p.Armed = false;
			IntoGrid(player, p.Slot, mergeOnly: false);
			if (!p.Slot.Empty)
			{
				// в сетке нет места — остаётся в инвентаре
				pending.Remove(p);
			}
			// иначе следим ещё немного: если сервер успел доложить в слот, пока шёл наш перенос, остаток придёт сюда же
		}
	}

	// ---------- закрытие инвентаря ----------

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiDialogInventory), nameof(GuiDialogInventory.OnGuiClosed))]
	public static void InventoryClosedPrefix(GuiDialogInventory __instance, out IInventory __state)
	{
		__state = null;
		if (!InventoryTweaks.Settings.KeepCraftingGrid)
		{
			return;
		}
		ICoreClientAPI capi = capiRef(__instance);
		IPlayer player = capi?.World?.Player;
		if (player == null || player.WorldData.CurrentGameMode == EnumGameMode.Creative)
		{
			return;
		}
		__state = craftingInvRef(__instance);
		craftingInvRef(__instance) = null;
	}

	[HarmonyFinalizer]
	[HarmonyPatch(typeof(GuiDialogInventory), nameof(GuiDialogInventory.OnGuiClosed))]
	public static void InventoryClosedFinalizer(GuiDialogInventory __instance, IInventory __state)
	{
		if (__state == null)
		{
			return;
		}
		craftingInvRef(__instance) = __state;
		ICoreClientAPI capi = capiRef(__instance);
		capi.Network.SendPacketClient(__state.Close(capi.World.Player));
		GuiComposer composer = survivalDialogRef(__instance);
		composer?.GetSlotGrid("craftinggrid")?.OnGuiClosed(capi);
		composer?.GetSlotGrid("outputslot")?.OnGuiClosed(capi);
	}

	// ---------- слот мыши ----------

	[HarmonyPatch(typeof(ClientMain), nameof(ClientMain.MouseGrabbed), MethodType.Setter)]
	public static class Patch_MouseGrabbed
	{
		public static void Prefix(ClientMain __instance, bool value, out ItemStack __state)
		{
			__state = null;
			if (!value || !InventoryTweaks.Settings.KeepMouseSlot)
			{
				return;
			}
			ItemSlot slot = ((IClientWorldAccessor)__instance).Player?.InventoryManager?.MouseItemSlot;
			if (slot?.Itemstack == null)
			{
				return;
			}
			__state = slot.Itemstack;
			slot.Itemstack = null;
		}

		public static System.Exception Finalizer(ClientMain __instance, ItemStack __state, System.Exception __exception)
		{
			if (__state != null)
			{
				ItemSlot slot = ((IClientWorldAccessor)__instance).Player?.InventoryManager?.MouseItemSlot;
				if (slot != null && slot.Itemstack == null)
				{
					slot.Itemstack = __state;
				}
			}
			return __exception;
		}
	}
}
