using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

public class Main : ModSystem
{
	private static Harmony harmony;

	private ICoreClientAPI api;

	public override void StartPre(ICoreAPI api)
	{
		(harmony ?? (harmony = new Harmony("inventoryorganizer"))).PatchAll();
		base.StartPre(api);
	}

	public override void Dispose()
	{
		MergedInventory.ResetStatic();
		SlotLocks.Dispose();
		InventoryTweaks.Dispose();
		KeepSlots.Dispose();
		harmony?.UnpatchAll("inventoryorganizer");
	}

	public override void StartClientSide(ICoreClientAPI api)
	{
		this.api = api;
		MergedInventory.ResetStatic();
		Patch_ChestDialog.Setup(api);
		InventorySync.Setup(api);
		Icons.Setup(api);
		SlotLocks.Setup(api);
		SlotTint.Setup(api);
		BagOutlines.Setup(api);
		InventoryTweaks.Setup(api);
		KeepSlots.Setup(api);
		GroundBags.Setup();
		api.Input.RegisterHotKey("inventoryorganizer.openall", Lang.Get("inventoryorganizer:openall"), GlKeys.F);
		api.Input.SetHotKeyHandler("inventoryorganizer.openall", OpenAll);
	}

	public bool OpenAll(KeyCombination _)
	{
		IClientPlayer player = api.World.Player;
		if (player?.Entity == null || player.WorldData.CurrentGameMode == EnumGameMode.Spectator)
		{
			return false;
		}
		// Повторное нажатие закрывает уже открытое объединённое окно и окна сумок на земле.
		GuiDialogMergedInventory opened = api.OpenedGuis.OfType<GuiDialogMergedInventory>().FirstOrDefault();
		List<GuiDialogBlockEntityInventory> openedBags = GroundBags.OpenedDialogs(api);
		if (opened != null || openedBags.Count > 0)
		{
			opened?.TryClose();
			foreach (GuiDialogBlockEntityInventory bagDialog in openedBags)
			{
				bagDialog.TryClose();
			}
			return true;
		}
		// Дальность та же, что проверяет сервер (PickingRange игрока) — одинаково в выживании и креативе.
		float range = player.WorldData.PickingRange + Reach.OpenSlack;
		Vec3d eyePos = Reach.EyePos(player);
		int r = (int)Math.Ceiling(range) + 1;
		BlockPos min = new BlockPos((int)Math.Floor(eyePos.X) - r, (int)Math.Floor(eyePos.Y) - r, (int)Math.Floor(eyePos.Z) - r, player.Entity.Pos.Dimension);
		BlockPos max = new BlockPos((int)Math.Floor(eyePos.X) + r, (int)Math.Floor(eyePos.Y) + r, (int)Math.Floor(eyePos.Z) + r, player.Entity.Pos.Dimension);
		IBlockAccessor accessor = api.World.BlockAccessor;
		List<BlockEntityGenericTypedContainer> chests = new List<BlockEntityGenericTypedContainer>();
		List<(BlockEntityGroundStorage be, int slot, bool viewOnly)> bags = new List<(BlockEntityGroundStorage, int, bool)>();
		bool mounted = GroundBags.Mounted(api);
		accessor.WalkBlocks(min, max, Step);
		// без сундуков, но с сумками — пустое объединённое окно не создаём: его создаст первая сумка
		if (chests.Count > 0 || bags.Count == 0)
		{
			MergedInventory.MergeRange(chests, api);
		}
		// Все сумки — в объединённое окно: без доступа сразу (только просмотр), с доступом — когда
		// сервер ответит на «Ctrl+ПКМ» (ServerPackets.Patch_BagWorkspace).
		if (mounted && bags.Any(x => !GroundBags.NoAccess(api, x.be.Pos)))
		{
			api.TriggerIngameError(this, "inventoryorganizer-bagmounted", Lang.Get("inventoryorganizer:bagmounted"));
		}
		foreach (var (be, slot, viewOnly) in bags)
		{
			if (viewOnly)
			{
				MergedInventory.JoinViewOnlyBag(api, be, slot);
			}
			else
			{
				GroundBags.Open(api, be, slot);
			}
		}
		return true;
		void Step(Block b, int x, int y, int z)
		{
			BlockPos pos = new BlockPos(x, y, z, player.Entity.Pos.Dimension);
			BlockEntity found = accessor.GetBlockEntity(pos);
			if (found is BlockEntityGroundStorage storage)
			{
				// Сумка на земле: сервер откроет её как при Ctrl+ПКМ. В чужом привате или под замком укрепления —
				// как сундук: только просмотр того, что знает клиент, серверу ничего не шлём.
				if (Reach.DistanceTo(api, pos) <= range)
				{
					// верхом — тоже только просмотр (см. GroundBags.Mounted)
					bool viewOnly = mounted || GroundBags.NoAccess(api, pos);
					foreach (int slot in GroundBags.BagSlots(storage, player))
					{
						bags.Add((storage, slot, viewOnly));
					}
				}
				return;
			}
			BlockEntityGenericTypedContainer blockEntity = found as BlockEntityGenericTypedContainer;
			if (blockEntity?.Inventory == null || blockEntity.Inventory.HasOpened(player))
			{
				return;
			}
			// Точно по формуле сервера: от глаз до ближайшей точки selection box блока <= PickingRange (+slack).
			if (Reach.DistanceTo(api, pos) > range)
			{
				return;
			}
			// Сундуки в чужом привате и запертые укреплением тоже добавляем — они откроются в режиме «только просмотр»
			// (см. MergedInventory.IncludedInventory.ViewOnly).
			chests.Add(blockEntity);
		}
	}

	/// <summary>
	/// Chests (typed containers) in reach that aren't open yet and aren't in <paramref name="skip"/>: the chest half of
	/// OpenAll's walk, for the merged window that takes in what comes into reach.
	/// </summary>
	public static List<BlockEntityOpenableContainer> ChestsInReach(ICoreClientAPI api, HashSet<BlockPos> skip)
	{
		List<BlockEntityOpenableContainer> found = new List<BlockEntityOpenableContainer>();
		IClientPlayer player = api.World.Player;
		if (player?.Entity == null || player.WorldData.CurrentGameMode == EnumGameMode.Spectator)
		{
			return found;
		}
		float range = player.WorldData.PickingRange + Reach.OpenSlack;
		Vec3d eyePos = Reach.EyePos(player);
		int r = (int)Math.Ceiling(range) + 1;
		int dim = player.Entity.Pos.Dimension;
		BlockPos min = new BlockPos((int)Math.Floor(eyePos.X) - r, (int)Math.Floor(eyePos.Y) - r, (int)Math.Floor(eyePos.Z) - r, dim);
		BlockPos max = new BlockPos((int)Math.Floor(eyePos.X) + r, (int)Math.Floor(eyePos.Y) + r, (int)Math.Floor(eyePos.Z) + r, dim);
		IBlockAccessor accessor = api.World.BlockAccessor;
		BlockPos pos = new BlockPos(dim);
		accessor.WalkBlocks(min, max, (Block b, int x, int y, int z) =>
		{
			pos.Set(x, y, z);
			if (accessor.GetBlockEntity(pos) is BlockEntityGenericTypedContainer chest && chest.Inventory?.HasOpened(player) == false && !skip.Contains(pos) && Reach.DistanceTo(api, pos) <= range)
			{
				found.Add(chest);
			}
		});
		return found;
	}
}
