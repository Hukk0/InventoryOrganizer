using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

/// <summary>
/// Удобства инвентаря (идеи из Xandus Inventory Tweaks), всё на клиенте:
/// 1. Рука пополняется: кончилась стопка в выбранном слоте хотбара (поставил последний блок, посадил
///    последнее семя, съел, бросил) — туда встаёт такой же предмет из рюкзака/хотбара.
/// 2. Сломался инструмент в руке — встаёт такой же по типу (кирка → кирка), лучше того же вида.
///    Оба пункта не завязаны на конкретные блоки/предметы: следим за самим слотом, поэтому работает с любыми модами.
/// 3. Ctrl+клик по слоту — перенести все стопки этого предмета (как Shift+клик, но сразу все).
/// 4. Shift+колёсико над слотом — по одной штуке: вверх — отдать, вниз — забрать такой же.
/// 5. Shift+ПКМ по ящику, куче или хранилищу на земле — если в руке не то, что там лежит, сначала берём
///    в руку подходящий предмет из инвентаря, чтобы игра сразу его доложила.
/// Закреплённые слоты (SlotLocks) не служат источником, а закреплённую руку п.5 не подменяет.
/// </summary>
[HarmonyPatch]
public static class InventoryTweaks
{
	public class Config
	{
		public bool RefillHand = true;

		/// <summary>Keep the stack in hand full: top it up from the backpack whenever it is short, also after a drop.</summary>
		public bool KeepHandFull = false;

		public bool ReplaceBrokenTools = true;

		public bool CtrlClickMoveAll = true;

		public bool ShiftWheelMoveOne = true;

		public bool ShiftClickStorageTakesMatching = true;

		public bool MergeByDefault = false;

		/// <summary>The window opened by F takes in containers that come into reach.</summary>
		public bool AutoAddContainers = false;

		/// <summary>Containers without a picked color: different palette colors side by side, not their model's.</summary>
		public bool DistinctColors = false;

		/// <summary>Container colors: the outline icon, the color strips in the merged list and the outlines and slot tint
		/// on hovering a bag or a container. Off: none of them.</summary>
		public bool Colors = true;

		/// <summary>Items stay in the crafting grid when the inventory closes (KeepSlots).</summary>
		public bool KeepCraftingGrid = false;

		/// <summary>The item on the mouse cursor is not dropped when all windows close (KeepSlots).</summary>
		public bool KeepMouseSlot = false;
	}

	public const string FileName = "inventoryorganizer.json";

	private static ICoreClientAPI api;

	private static Config config = new Config();

	/// <summary>The settings in inventoryorganizer.json (the settings window changes them, then calls SaveSettings).</summary>
	public static Config Settings => config;

	public static void SaveSettings()
	{
		try
		{
			api?.StoreModConfig(config, FileName);
		}
		catch (Exception e)
		{
			api?.Logger.Warning("[inventoryorganizer] Could not save " + FileName + ": " + e.Message);
		}
	}

	private static long tickListener;

	// что лежало в выбранном слоте хотбара на прошлом тике
	private static ItemSlot lastSlot;

	private static CollectibleObject lastCollectible;

	// игрок сам выбросил предмет из этого слота (Q) — не пополнять
	private static ItemSlot droppedFrom;

	public static void Setup(ICoreClientAPI capi)
	{
		api = capi;
		lastSlot = null;
		lastCollectible = null;
		droppedFrom = null;
		displaced.Clear();
		try
		{
			config = capi.LoadModConfig<Config>(FileName) ?? capi.LoadModConfig<Config>("chestorganizerreborn.json") ?? new Config();
			capi.StoreModConfig(config, FileName);
		}
		catch (Exception e)
		{
			config = new Config();
			capi.Logger.Warning("[inventoryorganizer] Could not load " + FileName + ": " + e.Message);
		}
		tickListener = capi.Event.RegisterGameTickListener(OnTick, 100);
	}

	public static void Dispose()
	{
		if (api != null && tickListener != 0)
		{
			api.Event.UnregisterGameTickListener(tickListener);
		}
		tickListener = 0;
		api = null;
		lastSlot = null;
		lastCollectible = null;
		droppedFrom = null;
	}

	private static bool Survival(IPlayer player)
	{
		return player?.WorldData?.CurrentGameMode == EnumGameMode.Survival;
	}

	private static bool ShiftHeld()
	{
		bool[] keys = api.Input.KeyboardKeyStateRaw ?? api.Input.KeyboardKeyState;
		return keys[(int)GlKeys.ShiftLeft] || keys[(int)GlKeys.ShiftRight];
	}

	/// <summary>Слоты хотбара и рюкзака без левой руки и слотов под сумки.</summary>
	private static IEnumerable<ItemSlot> PlayerSlots(IPlayer player, string name)
	{
		if (!(player.InventoryManager.GetOwnInventory(name) is InventoryBase inv))
		{
			yield break;
		}
		foreach (ItemSlot slot in inv)
		{
			if (slot != null && !(slot is ItemSlotOffhand) && !(slot is ItemSlotBackpack))
			{
				yield return slot;
			}
		}
	}

	/// <summary>Сначала рюкзак (запасы), потом хотбар.</summary>
	private static IEnumerable<ItemSlot> SourceSlots(IPlayer player, ItemSlot except)
	{
		return PlayerSlots(player, "backpack").Concat(PlayerSlots(player, "hotbar")).Concat(KeepSlots.GridSlots(player))
			.Where(s => s != except && !s.Empty && !SlotLocks.IsLocked(s));
	}

	private static bool Move(IPlayer player, ItemSlot source, ItemSlot target, int quantity)
	{
		ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, quantity)
		{
			ActingPlayer = player
		};
		object packet = player.InventoryManager.TryTransferTo(source, target, ref op);
		if (packet == null)
		{
			return false;
		}
		InventorySync.SendPacket(api, packet);
		return true;
	}

	// ---------- 1, 2: рука ----------

	/// <summary>Вызывается из SlotLocks.Patch_DropItem, когда выброс разрешён.</summary>
	public static void NoteDrop(ItemSlot slot)
	{
		droppedFrom = slot;
	}

	private static void OnTick(float dt)
	{
		IPlayer player = api?.World?.Player;
		ItemSlot slot = player?.InventoryManager?.ActiveHotbarSlot;
		if (slot == null || slot is ItemSlotOffhand || !Survival(player))
		{
			lastSlot = null;
			lastCollectible = null;
			displaced.Clear();
			return;
		}
		ReturnToHand(player);
		if (!slot.Empty)
		{
			lastSlot = slot;
			lastCollectible = slot.Itemstack.Collectible;
			droppedFrom = null;
			TopUp(player, slot);
			return;
		}
		CollectibleObject was = slot == lastSlot ? lastCollectible : null;
		bool dropped = droppedFrom == slot;
		lastSlot = slot;
		lastCollectible = null;
		droppedFrom = null;
		// Стопка кончилась прямо в руке: в мире (мышь захвачена, окна инвентаря закрыты) и не выброшена
		// (выброшенную возвращает только «держать стопку полной»).
		// Если игрок сам переложил предмет мышкой — окно было открыто, мышь не захвачена («держать полной» при
		// открытых окнах ждёт, только пока на курсоре что-то есть).
		if (was == null || (dropped && !config.KeepHandFull) || (!api.Input.MouseGrabbed && (!config.KeepHandFull || Carrying(player))))
		{
			return;
		}
		ItemSlot source = was.Tool.HasValue ? FindTool(player, slot, was) : FindSame(player, slot, was);
		if (source != null)
		{
			Move(player, source, slot, source.StackSize);
		}
	}

	/// <summary>
	/// «Держать стопку полной»: неполная стопка в руке добирается такими же предметами — после броска, выброса,
	/// постройки, чего угодно. Сначала из хотбара, потом из рюкзака, потом из открытых сундуков. Работает и при
	/// открытых окнах; ждёт, только пока игрок держит предмет на курсоре (что-то
	/// перекладывает).
	/// </summary>
	private static void TopUp(IPlayer player, ItemSlot hand)
	{
		if (!config.KeepHandFull || Carrying(player))
		{
			return;
		}
		ItemStack stack = hand.Itemstack;
		if (stack?.Collectible == null)
		{
			return;
		}
		int missing = stack.Collectible.MaxStackSize - stack.StackSize;
		if (missing <= 0)
		{
			return;
		}
		ItemSlot source = Smallest(HandSources(player, hand).Where(s => s.Itemstack.Collectible == stack.Collectible
			&& stack.Equals(api.World, s.Itemstack, GlobalConstants.IgnoredStackAttributes)));
		if (source != null)
		{
			Move(player, source, hand, Math.Min(missing, source.StackSize));
		}
	}

	private static ItemSlot FindSame(IPlayer player, ItemSlot hand, CollectibleObject collectible)
	{
		if (!config.RefillHand && !config.KeepHandFull)
		{
			return null;
		}
		return Smallest((config.KeepHandFull ? HandSources(player, hand) : OwnHandSources(player, hand)).Where(s => s.Itemstack.Collectible == collectible));
	}

	/// <summary>
	/// Самая маленькая стопка из первого по очереди места, где такие есть (хотбар, рюкзак, сетка крафта): остатки
	/// заканчиваются первыми и освобождают слоты.
	/// </summary>
	private static ItemSlot Smallest(IEnumerable<ItemSlot> sources)
	{
		return sources.GroupBy(s => s.Inventory).FirstOrDefault()?.OrderBy(s => s.StackSize).First();
	}

	/// <summary>Игрок держит предмет на курсоре мыши (перекладывает что-то в окне).</summary>
	private static bool Carrying(IPlayer player)
	{
		return player.InventoryManager.MouseItemSlot?.Empty == false;
	}

	/// <summary>Для «держать полной»: другие слоты хотбара, потом рюкзак, потом открытые сундуки (кроме запертых); закреплённые слоты не трогаем.</summary>
	private static IEnumerable<ItemSlot> HandSources(IPlayer player, ItemSlot hand)
	{
		return OwnHandSources(player, hand).Concat(ChestSources(player, hand));
	}

	/// <summary>Откуда пополнять руку и брать замену инструменту: другие слоты хотбара, потом рюкзак, потом сетка крафта.</summary>
	private static IEnumerable<ItemSlot> OwnHandSources(IPlayer player, ItemSlot hand)
	{
		return PlayerSlots(player, "hotbar").Concat(PlayerSlots(player, "backpack")).Concat(KeepSlots.GridSlots(player))
			.Where(s => s != hand && !s.Empty && !SlotLocks.IsLocked(s));
	}

	private static IEnumerable<ItemSlot> ChestSources(IPlayer player, ItemSlot hand)
	{
		return player.InventoryManager.OpenedInventories
			.Where(inv => !(inv is InventoryBasePlayer) && !(inv is MergedInventory) && !inv.TakeLocked)
			.SelectMany(inv => inv)
			.Where(s => s != null && s != hand && !s.Empty && !SlotLocks.IsLocked(s));
	}

	/// <summary>Тот же инструмент, иначе того же класса (медная кирка → железная), иначе любой того же типа.</summary>
	private static ItemSlot FindTool(IPlayer player, ItemSlot hand, CollectibleObject tool)
	{
		if (!config.ReplaceBrokenTools)
		{
			return null;
		}
		List<ItemSlot> same = OwnHandSources(player, hand).Where(s => s.Itemstack.Collectible?.Tool == tool.Tool).ToList();
		return same.FirstOrDefault(s => s.Itemstack.Collectible == tool)
			?? same.FirstOrDefault(s => s.Itemstack.Collectible.GetType() == tool.GetType())
			?? same.FirstOrDefault();
	}

	// ---------- 3: Ctrl+клик ----------

	[HarmonyPrefix]
	[HarmonyPatch(typeof(InventoryBase), nameof(InventoryBase.ActivateSlot))]
	public static bool ActivateSlotPrefix(InventoryBase __instance, int slotId, ItemSlot sourceSlot, ref ItemStackMoveOperation op, ref object __result)
	{
		if (!WantsMoveAll(__instance, sourceSlot, op))
		{
			return true;
		}
		ItemSlot clicked = __instance[slotId];
		if (clicked?.Itemstack?.Collectible == null || clicked.Itemstack.Collectible.IsLiquid())
		{
			return true;
		}
		MoveAllOfKind(__instance, clicked, op.ActingPlayer ?? api.World.Player);
		__result = null;
		return false;
	}

	/// <summary>Ctrl+ЛКМ с пустой мышью на клиенте, в выживании.</summary>
	public static bool WantsMoveAll(InventoryBase inventory, ItemSlot mouseSlot, ItemStackMoveOperation op)
	{
		return api != null && config.CtrlClickMoveAll && inventory?.Api is ICoreClientAPI
			&& op.CtrlDown && !op.ShiftDown && op.MouseButton == EnumMouseButton.Left
			&& (mouseSlot == null || mouseSlot.Empty) && Survival(api.World.Player);
	}

	/// <summary>Все стопки того же предмета из этих слотов — туда же, куда их отправил бы Shift+клик.</summary>
	public static void MoveAllOfKind(IEnumerable<ItemSlot> slots, ItemSlot clicked, IPlayer player)
	{
		CollectibleObject collectible = clicked.Itemstack.Collectible;
		foreach (ItemSlot slot in slots.ToList())
		{
			// перенос самой сумки пересоздаёт слоты рюкзака: старые объекты слотов пропускаем
			if (slot?.Itemstack?.Collectible != collectible || (slot != clicked && SlotLocks.IsLocked(slot)) || !KeepSlots.Alive(slot))
			{
				continue;
			}
			// from a chest: the crafting grid takes items too, when it is used as inventory
			if (!(slot.Inventory is InventoryBasePlayer))
			{
				KeepSlots.GiveWithGrid(player, slot);
				if (slot.Empty)
				{
					continue;
				}
			}
			ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, EnumModifierKey.SHIFT, EnumMergePriority.AutoMerge, slot.StackSize)
			{
				ActingPlayer = player
			};
			object[] packets = player.InventoryManager.TryTransferAway(slot, ref op, onlyPlayerInventory: false);
			if (packets == null)
			{
				continue;
			}
			foreach (object packet in packets)
			{
				InventorySync.SendPacket(api, packet);
			}
		}
	}

	// ---------- 4: Shift+колёсико ----------

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementItemSlotGridBase), nameof(GuiElementItemSlotGridBase.OnMouseWheel))]
	public static void MouseWheelPostfix(GuiElementItemSlotGridBase __instance, IInventory ___inventory, Action<object> ___SendPacketHandler, ICoreClientAPI api, MouseWheelEventArgs args)
	{
		if (InventoryTweaks.api == null || !config.ShiftWheelMoveOne || args.IsHandled || !ShiftHeld() || !__instance.KeyboardControlEnabled
			|| !__instance.IsPositionInside(api.Input.MouseX, api.Input.MouseY) || __instance.SlotBounds == null || !Survival(api.World.Player))
		{
			return;
		}
		for (int i = 0; i < __instance.SlotBounds.Length && i < __instance.renderedSlots.Count; i++)
		{
			if (!__instance.SlotBounds[i].PointInside(api.Input.MouseX, api.Input.MouseY))
			{
				continue;
			}
			ItemSlot slot = ___inventory[__instance.renderedSlots.GetKeyAtIndex(i)];
			if (slot?.Itemstack != null)
			{
				object packet = args.delta > 0 ? PushOne(api.World.Player, slot) : PullOne(api.World.Player, slot);
				if (packet != null)
				{
					if (___SendPacketHandler != null)
					{
						___SendPacketHandler(packet);
					}
					else
					{
						InventorySync.SendPacket(api, packet);
					}
				}
			}
			args.SetHandled();
			return;
		}
	}

	/// <summary>
	/// Хотбар сам забирает колёсико над собой (HudHotbar.OnMouseWheel листает активный слот и не пускает
	/// его до слотов). С Shift над слотом хотбара вместо этого отдаём / забираем одну штуку.
	/// </summary>
	[HarmonyPatch]
	public static class Patch_HotbarWheel
	{
		private static readonly System.Reflection.FieldInfo gridField = AccessTools.Field("Vintagestory.Client.NoObf.HudHotbar:hotbarSlotGrid");

		public static System.Reflection.MethodBase TargetMethod()
		{
			return AccessTools.Method("Vintagestory.Client.NoObf.HudHotbar:OnMouseWheel", new[] { typeof(MouseWheelEventArgs) });
		}

		public static bool Prefix(object __instance, MouseWheelEventArgs args)
		{
			if (api == null || !config.ShiftWheelMoveOne || api.Input.MouseGrabbed || !ShiftHeld() || !Survival(api.World.Player)
				|| !(gridField?.GetValue(__instance) is GuiElementItemSlotGridBase grid) || grid.SlotBounds == null
				|| !grid.IsPositionInside(api.Input.MouseX, api.Input.MouseY))
			{
				return true;
			}
			IInventory hotbar = api.World.Player.InventoryManager.GetOwnInventory("hotbar");
			for (int i = 0; i < grid.SlotBounds.Length && i < grid.renderedSlots.Count; i++)
			{
				if (!grid.SlotBounds[i].PointInside(api.Input.MouseX, api.Input.MouseY))
				{
					continue;
				}
				ItemSlot slot = hotbar?[grid.renderedSlots.GetKeyAtIndex(i)];
				if (slot?.Itemstack != null)
				{
					object packet = args.delta > 0 ? PushOne(api.World.Player, slot) : PullOne(api.World.Player, slot);
					if (packet != null)
					{
						InventorySync.SendPacket(api, packet);
					}
				}
				break;
			}
			args.SetHandled();
			return false;
		}
	}

	/// <summary>Одну штуку туда, куда её отправил бы Shift+клик.</summary>
	private static object PushOne(IPlayer player, ItemSlot source)
	{
		ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, 1)
		{
			ActingPlayer = player
		};
		// пустые закреплённые слоты не занимаем
		List<ItemSlot> skip = PlayerSlots(player, "hotbar").Concat(PlayerSlots(player, "backpack"))
			.Where(s => s.Empty && SlotLocks.IsLocked(s)).ToList();
		ItemSlot target = player.InventoryManager.GetBestSuitedSlot(source, onlyPlayerInventory: false, op, skip);
		return target == null ? null : player.InventoryManager.TryTransferTo(source, target, ref op);
	}

	/// <summary>
	/// Одну штуку такого же предмета (закреплённые слоты не трогаем):
	/// в слот хотбара — из других слотов хотбара, потом из рюкзака, потом из открытых сундуков;
	/// в свой остальной слот (рюкзак) — из рюкзака, потом хотбара, потом сундуков;
	/// в слот сундука — из своего инвентаря.
	/// </summary>
	private static object PullOne(IPlayer player, ItemSlot target)
	{
		CollectibleObject collectible = target.Itemstack.Collectible;
		IEnumerable<ItemSlot> sources;
		if (target.Inventory is InventoryBasePlayer)
		{
			IEnumerable<ItemSlot> chests = player.InventoryManager.OpenedInventories
				.Where(inv => !(inv is InventoryBasePlayer) && !inv.TakeLocked)
				.SelectMany(inv => inv);
			IEnumerable<ItemSlot> backpack = PlayerSlots(player, "backpack").Where(s => s != target && !s.Empty && !SlotLocks.IsLocked(s));
			IEnumerable<ItemSlot> hotbar = PlayerSlots(player, "hotbar").Where(s => s != target && !s.Empty && !SlotLocks.IsLocked(s));
			IEnumerable<ItemSlot> grid = KeepSlots.GridSlots(player).Where(s => s != target && !s.Empty);
			sources = target.Inventory == player.InventoryManager.GetOwnInventory("hotbar")
				? hotbar.Concat(backpack).Concat(grid).Concat(chests)
				: backpack.Concat(hotbar).Concat(grid).Concat(chests);
		}
		else
		{
			sources = SourceSlots(player, target);
		}
		ItemSlot source = sources.FirstOrDefault(s => s != null && s != target && s.Itemstack?.Collectible == collectible);
		if (source == null)
		{
			return null;
		}
		ItemStackMoveOperation op = new ItemStackMoveOperation(api.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, 1)
		{
			ActingPlayer = player
		};
		return player.InventoryManager.TryTransferTo(source, target, ref op);
	}

	// ---------- 5: Shift+ПКМ по хранилищам ----------

	[HarmonyPrefix]
	[HarmonyPatch(typeof(BlockEntityCrate), nameof(BlockEntityCrate.OnBlockInteractStart))]
	public static void CratePrefix(BlockEntityCrate __instance, IPlayer byPlayer)
	{
		TakeMatching(__instance.Api, __instance.Inventory, byPlayer);
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(BlockEntityItemPile), nameof(BlockEntityItemPile.OnPlayerInteract))]
	public static void ItemPilePrefix(BlockEntityItemPile __instance, IPlayer byPlayer)
	{
		TakeMatching(__instance.Api, __instance.inventory, byPlayer);
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(BlockEntityGroundStorage), nameof(BlockEntityGroundStorage.OnPlayerInteractStart))]
	public static void GroundStoragePrefix(BlockEntityGroundStorage __instance, IPlayer player)
	{
		ItemStack held = player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
		// сухой травой поджигают кучу топлива — это не доклад
		if (held?.Item is ItemDryGrass && __instance.Inventory?[0]?.Itemstack?.Item?.CombustibleProps?.SmeltingType == EnumSmeltType.Fire)
		{
			return;
		}
		// с предметом, который сам кладётся на землю, игра сделает свою кучу — не мешаем
		if (held?.Collectible != null && held.Collectible.HasBehavior<CollectibleBehaviorGroundStorable>())
		{
			return;
		}
		TakeMatching(__instance.Api, __instance.Inventory, player);
	}

	private static void TakeMatching(ICoreAPI side, InventoryBase storage, IPlayer player)
	{
		if (api == null || !config.ShiftClickStorageTakesMatching || side?.Side != EnumAppSide.Client || storage == null
			|| player != api.World.Player || player.Entity?.Controls.ShiftKey != true || !Survival(player))
		{
			return;
		}
		ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;
		if (hand == null || SlotLocks.IsLocked(hand))
		{
			return;
		}
		HashSet<CollectibleObject> stored = new HashSet<CollectibleObject>();
		foreach (ItemSlot slot in storage)
		{
			if (slot?.Itemstack?.Collectible != null)
			{
				stored.Add(slot.Itemstack.Collectible);
			}
		}
		if (stored.Count == 0 || (hand.Itemstack != null && stored.Contains(hand.Itemstack.Collectible)))
		{
			return;
		}
		// с хотбара — раньше, чем из рюкзака; из рюкзака — самую маленькую стопку
		ItemSlot best = PlayerSlots(player, "hotbar").Where(s => s != hand && !s.Empty && !SlotLocks.IsLocked(s) && stored.Contains(s.Itemstack.Collectible)).FirstOrDefault()
			?? PlayerSlots(player, "backpack").Where(s => !s.Empty && !SlotLocks.IsLocked(s) && stored.Contains(s.Itemstack.Collectible)).OrderBy(s => s.StackSize).FirstOrDefault()
			?? KeepSlots.GridSlots(player).Where(s => !s.Empty && stored.Contains(s.Itemstack.Collectible)).OrderBy(s => s.StackSize).FirstOrDefault();
		if (best == null || !(best.Inventory is InventoryBase inv))
		{
			return;
		}
		int id = inv.GetSlotId(best);
		CollectibleObject held = hand.Itemstack?.Collectible;
		CollectibleObject taken = best.Itemstack.Collectible;
		object packet = id < 0 ? null : inv.TryFlipItems(id, hand);
		if (packet == null)
		{
			return;
		}
		InventorySync.SendPacket(api, packet);
		KeepSlots.Forget(inv, id);
		if (held != null && hand.Inventory is InventoryBase handInv)
		{
			displaced.Add(new Displaced { HandInv = handInv, HandId = handInv.GetSlotId(hand), Inv = inv, Id = id, Count = inv.Count, Held = held, Taken = taken });
		}
	}

	/// <summary>Предмет, который TakeMatching убрал из руки, чтобы взять подходящий к хранилищу.</summary>
	private class Displaced
	{
		public InventoryBase HandInv;
		public int HandId;
		// где он теперь лежит (номер, а не слот: слоты рюкзаков игра пересоздаёт)
		public InventoryBase Inv;
		public int Id;
		public int Count;
		public CollectibleObject Held;
		public CollectibleObject Taken;
	}

	private static readonly List<Displaced> displaced = new List<Displaced>();

	/// <summary>
	/// Shift отпущен — докладывать закончили: возвращаем в руку то, что там было, а остаток стопки — на её место.
	/// Если игрок за это время сам что-то переложил, ничего не трогаем.
	/// </summary>
	private static void ReturnToHand(IPlayer player)
	{
		if (displaced.Count == 0 || player.Entity?.Controls.ShiftKey == true || Carrying(player))
		{
			return;
		}
		for (int i = displaced.Count - 1; i >= 0; i--)
		{
			Displaced d = displaced[i];
			ItemSlot hand = d.HandInv[d.HandId];
			ItemSlot place = d.Inv.Count == d.Count ? d.Inv[d.Id] : null;
			if (hand == null || place?.Itemstack?.Collectible != d.Held || SlotLocks.IsLocked(hand)
				|| (!hand.Empty && hand.Itemstack.Collectible != d.Taken))
			{
				continue;
			}
			object packet = d.Inv.TryFlipItems(d.Id, hand);
			if (packet != null)
			{
				InventorySync.SendPacket(api, packet);
			}
		}
		displaced.Clear();
	}
}
