using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;

/// <summary>
/// Сумки (рюкзаки), поставленные на землю. Ванильно они открываются только через Ctrl+ПКМ:
/// сервер собирает инвентарь сумки лишь в OnContainedInteractStart и проверяет там зажатый Ctrl.
/// Поэтому по F мы делаем ровно то, что делает игра при Ctrl+ПКМ: сообщаем серверу «Ctrl нажат»
/// (тот же пакет, что шлёт клиент при нажатии клавиши), отправляем начало/конец взаимодействия
/// с блоком в точку сумки и возвращаем Ctrl в настоящее состояние. Все проверки (дальность,
/// приват, укрепление) сервер делает сам, как при обычном клике.
///
/// Ответ сервера (пакет 5000 «открыть окно сумки») перехватываем: сумка встаёт в объединённое окно
/// вместе с сундуками (см. MergedInventory.OnBagServerPacket).
/// </summary>
[HarmonyPatch]
public static class GroundBags
{
	/// <summary>Сколько ждать ответа сервера на открытие по F, мс.</summary>
	private const long ExpectTimeout = 5000;

	/// <summary>Наши окна «только просмотр»: сервер про них не знает.</summary>
	private static readonly HashSet<GuiDialogBlockEntityInventory> viewOnly = new HashSet<GuiDialogBlockEntityInventory>();

	/// <summary>Сумки, открытые по F: их ответ сервера сразу идёт в объединённое окно.</summary>
	private static readonly Dictionary<string, long> expected = new Dictionary<string, long>();

	private static InventoryBase movedViewOnly;

	public static void Setup()
	{
		viewOnly.Clear();
		expected.Clear();
		movedViewOnly = null;
	}

	/// <summary>Это окно «только просмотр» только что перенесли в объединённое (и забыть об этом).</summary>
	public static bool TakeMovedViewOnly(InventoryBase inv)
	{
		bool result = inv != null && movedViewOnly == inv;
		movedViewOnly = null;
		return result;
	}

	/// <summary>
	/// Игрок верхом. Тогда сервер пишет Ctrl в управление седла, а не игрока, а сумка проверяет Ctrl
	/// самого игрока — ПКМ без Ctrl подобрал бы сумку. Поэтому верхом открываем только для просмотра.
	/// </summary>
	public static bool Mounted(ICoreClientAPI api)
	{
		return api.World.Player?.Entity?.MountedOn != null;
	}

	private static string Key(BlockPos pos, int slot)
	{
		return pos + "|" + slot;
	}

	/// <summary>Ждали ли мы открытия этой сумки по F (и забыть об этом).</summary>
	public static bool TakeExpected(ICoreClientAPI api, BlockPos pos, int slot)
	{
		string key = Key(pos, slot);
		if (!expected.TryGetValue(key, out long since))
		{
			return false;
		}
		expected.Remove(key);
		return api.InWorldEllapsedMilliseconds - since <= ExpectTimeout;
	}

	/// <summary>
	/// Закрытие окна сумки. Ванильное (сдвиг пакета != 0) не вызывает базовый OnGuiClosed, поэтому
	/// обычная блокировка закрытия инвентаря (перенос окна в объединённое) на него не действует —
	/// делаем её здесь. А окно «только просмотр» серверу ничего не шлёт: сервер его и не открывал.
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiDialogBlockEntityInventory), nameof(GuiDialogBlockEntityInventory.OnGuiClosed))]
	public static bool BagDialog_OnGuiClosed(GuiDialogBlockEntityInventory __instance, ICoreClientAPI ___capi, GuiDialog.EnumPosFlag ___screenPos)
	{
		bool keepInventory = __instance.packetIdOffset != 0 && !Patch_ChestDialog.AllowCloseInventory;
		bool ours = viewOnly.Contains(__instance);
		if (!keepInventory && !ours)
		{
			return true;
		}
		if (ours && !keepInventory && __instance.Inventory != null)
		{
			___capi.World.Player.InventoryManager.CloseInventory(__instance.Inventory);
		}
		if (!keepInventory)
		{
			___capi.Gui.PlaySound(__instance.CloseSound);
		}
		__instance.FreePos("smallblockgui", ___screenPos);
		return false;
	}

	// ответ сервера на открытие сумки перехватывает ServerPackets.Patch_BagWorkspace (1.22 и 1.23)

	/// <summary>
	/// Сервер не даст открыть: чужой приват или блок заперт укреплением. Тогда показываем только то,
	/// что клиент и так знает о содержимом, без возможности его трогать.
	/// </summary>
	public static bool NoAccess(ICoreClientAPI api, BlockPos pos)
	{
		IClientPlayer player = api.World.Player;
		if (api.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.Use) != EnumWorldAccessResponse.Granted)
		{
			return true;
		}
		ModSystemBlockReinforcement reinforcement = api.ModLoader.GetModSystem<ModSystemBlockReinforcement>();
		return reinforcement != null && reinforcement.IsLockedForInteract(pos, player);
	}

	/// <summary>Инвентарь окна сумки на земле (BlockEntityContainedBagWorkspace.wrapperInv).</summary>
	public static bool IsBagInventory(IInventory inv)
	{
		return inv?.ClassName == "blockcontainedbaginv";
	}

	/// <summary>Открытые сейчас окна сумок на земле.</summary>
	public static List<GuiDialogBlockEntityInventory> OpenedDialogs(ICoreClientAPI api)
	{
		return api.OpenedGuis.OfType<GuiDialogBlockEntityInventory>().Where(d => IsBagInventory(d.Inventory)).ToList();
	}

	public static BlockEntityContainedBagWorkspace Workspace(BlockEntityGroundStorage be, int slot)
	{
		BlockEntityContainedBagWorkspace[] all = be?.GetBehavior<BEBehaviorContainedBagInventory>()?.BagInventories;
		return all != null && slot >= 0 && slot < all.Length ? all[slot] : null;
	}

	public static InventoryBase WrapperInventory(BlockEntityContainedBagWorkspace workspace)
	{
		return workspace == null ? null : Traverse.Create(workspace).Field("wrapperInv").GetValue() as InventoryBase;
	}

	/// <summary>В слоте лежит сумка, которую можно открыть на земле.</summary>
	public static bool HasBag(BlockEntityGroundStorage be, int slot)
	{
		if (be == null || slot < 0 || slot >= be.Inventory.Count || Workspace(be, slot) == null)
		{
			return false;
		}
		CollectibleObject coll = be.Inventory[slot].Itemstack?.Collectible;
		return coll?.GetBehavior<CollectibleBehaviorGroundStoredHeldBag>() != null && coll.GetCollectibleInterface<IHeldBag>() != null;
	}

	/// <summary>Подготовить на клиенте инвентарь окна сумки из самого предмета (как делает ванильный Ctrl+ПКМ).</summary>
	public static InventoryBase LoadInventory(BlockEntityGroundStorage be, int slot)
	{
		BlockEntityContainedBagWorkspace workspace = Workspace(be, slot);
		ItemSlot bagSlot = be.Inventory[slot];
		if (workspace == null || !workspace.TryLoadBagInv(bagSlot, bagSlot.Itemstack?.Collectible.GetBehavior<CollectibleBehaviorGroundStoredHeldBag>()))
		{
			return null;
		}
		return WrapperInventory(workspace);
	}

	private static SoundAttributes Sound(Traverse ws, string field)
	{
		return ws.Field(field).GetValue() is SoundAttributes s ? s : new SoundAttributes();
	}

	public static string Title(BlockEntityContainedBagWorkspace workspace)
	{
		string code = Traverse.Create(workspace).Field("dialogTitleLangCode").GetValue() as string;
		return Lang.Get(string.IsNullOrEmpty(code) ? "backpackcontents" : code);
	}

	/// <summary>Слоты хранилища на земле с сумками, которые ещё не открыты.</summary>
	public static IEnumerable<int> BagSlots(BlockEntityGroundStorage be, IPlayer player)
	{
		for (int i = 0; i < (be?.Inventory.Count ?? 0); i++)
		{
			if (!HasBag(be, i))
			{
				continue;
			}
			BlockEntityContainedBagWorkspace workspace = Workspace(be, i);
			// окно этой сумки уже открыто (отдельное или в объединённом) — повторное «открытие» его бы закрыло
			if (Traverse.Create(workspace).Field("invDialog").GetValue() != null || (WrapperInventory(workspace)?.HasOpened(player) ?? false))
			{
				continue;
			}
			yield return i;
		}
	}

	/// <summary>Открыть сумку в слоте slotId так же, как это делает Ctrl+ПКМ; ответ сервера уйдёт в объединённое окно.</summary>
	public static void Open(ICoreClientAPI api, BlockEntityGroundStorage be, int slotId)
	{
		IClientPlayer player = api.World.Player;
		// верхом сервер не увидит Ctrl, и ПКМ подобрал бы сумку — никогда не шлём
		if (Mounted(api))
		{
			return;
		}
		// клиентская половина ванильного OnContainedInteractStart: подготовить инвентарь окна,
		// иначе пришедший от сервера пакет открытия некуда будет загрузить
		if (LoadInventory(be, slotId) == null)
		{
			return;
		}
		expected[Key(be.Pos, slotId)] = api.InWorldEllapsedMilliseconds;
		BlockSelection sel = new BlockSelection
		{
			Position = be.Pos.Copy(),
			Face = BlockFacing.UP,
			HitPosition = HitFor(be, slotId),
			SelectionBoxIndex = 0
		};
		bool ctrlHeld = api.InWorldControls()?.CtrlKey ?? false;
		SetServerCtrl(api, true);
		SendBlockUse(api, player, sel, EnumHandInteractNw.StartBlockUse);
		SendBlockUse(api, player, sel, EnumHandInteractNw.StopBlockUse);
		SetServerCtrl(api, ctrlHeld);
	}

	/// <summary>Отдельное ванильное окно сумки, которую сервер уже открыл (отсоединение от объединённого окна).</summary>
	public static void OpenDialog(ICoreClientAPI api, BlockEntityGroundStorage be, int slotId, InventoryBase inv)
	{
		BlockEntityContainedBagWorkspace workspace = Workspace(be, slotId);
		Traverse ws = Traverse.Create(workspace);
		GuiDialogBlockEntityInventory dlg = new GuiDialogBlockEntityInventory(Title(workspace), inv, be.Pos, slotId << 16, 4, api)
		{
			OpenSound = Sound(ws, "OpenSound"),
			CloseSound = Sound(ws, "CloseSound")
		};
		ws.Field("invDialog").SetValue(dlg);
		dlg.OnClosed += () =>
		{
			if (ws.Field("invDialog").GetValue() == dlg)
			{
				ws.Field("invDialog").SetValue(null);
			}
			dlg.Dispose();
		};
		dlg.TryOpen();
	}

	/// <summary>
	/// Нет доступа (чужой приват, укрепление): как с сундуками — показываем содержимое, которое
	/// знает клиент (оно хранится в самом предмете-сумке), без возможности что-то взять или положить.
	/// Серверу ничего не отправляется.
	/// </summary>
	public static void OpenViewOnly(ICoreClientAPI api, BlockEntityGroundStorage be, int slotId)
	{
		InventoryBase inv = LoadInventory(be, slotId);
		BlockEntityContainedBagWorkspace workspace = Workspace(be, slotId);
		if (inv == null)
		{
			return;
		}
		Traverse ws = Traverse.Create(workspace);
		bool prevTake = inv.TakeLocked;
		bool prevPut = inv.PutLocked;
		inv.TakeLocked = true;
		inv.PutLocked = true;
		GuiDialogBlockEntityInventory dlg = new GuiDialogBlockEntityInventory(Title(workspace), inv, be.Pos, slotId << 16, 4, api)
		{
			OpenSound = Sound(ws, "OpenSound"),
			CloseSound = Sound(ws, "CloseSound")
		};
		viewOnly.Add(dlg);
		// окно числится за сумкой, как ванильное: повторное F его закроет, а пропажа сумки — уберёт
		ws.Field("invDialog").SetValue(dlg);
		dlg.OnClosed += () =>
		{
			viewOnly.Remove(dlg);
			// окно переносят в объединённое — там сумка тоже должна остаться просмотром
			if (!Patch_ChestDialog.AllowCloseInventory)
			{
				movedViewOnly = inv;
			}
			inv.TakeLocked = prevTake;
			inv.PutLocked = prevPut;
			if (ws.Field("invDialog").GetValue() == dlg)
			{
				ws.Field("invDialog").SetValue(null);
			}
			dlg.Dispose();
		};
		if (!dlg.TryOpen())
		{
			viewOnly.Remove(dlg);
			ws.Field("invDialog").SetValue(null);
			inv.TakeLocked = prevTake;
			inv.PutLocked = prevPut;
		}
	}

	/// <summary>Точка попадания внутри блока, которая приходится на нужный слот (раскладка хранилища бывает разной).</summary>
	private static Vec3d HitFor(BlockEntityGroundStorage be, int slotId)
	{
		double[] coords = { 0.5, 0.25, 0.75 };
		foreach (double x in coords)
		{
			foreach (double z in coords)
			{
				Vec3d hit = new Vec3d(x, 0.1, z);
				ItemSlot at = be.GetSlotAt(new BlockSelection { Position = be.Pos, HitPosition = hit, Face = BlockFacing.UP });
				if (at != null && be.Inventory.GetSlotId(at) == slotId)
				{
					return hit;
				}
			}
		}
		return new Vec3d(0.5, 0.1, 0.5);
	}

	/// <summary>Тот же пакет, что шлёт SystemPlayerControl при нажатии/отпускании клавиши Ctrl.</summary>
	private static void SetServerCtrl(ICoreClientAPI api, bool down)
	{
		api.Network.SendPacketClient(new Packet_Client
		{
			Id = 21,
			MoveKeyChange = new Packet_MoveKeyChange
			{
				Down = down ? 1 : 0,
				Key = (int)EnumEntityAction.CtrlKey
			}
		});
	}

	/// <summary>Как ClientMain.SendHandInteraction для правой кнопки по блоку.</summary>
	private static void SendBlockUse(ICoreClientAPI api, IClientPlayer player, BlockSelection sel, EnumHandInteractNw state)
	{
		api.Network.SendPacketClient(new Packet_Client
		{
			Id = 25,
			HandInteraction = new Packet_ClientHandInteraction
			{
				SlotId = player.InventoryManager.ActiveHotbarSlotNumber,
				MouseButton = (int)EnumMouseButton.Right,
				X = sel.Position.X,
				Y = sel.Position.InternalY,
				Z = sel.Position.Z,
				HitX = CollectibleNet.SerializeDoublePrecise(sel.HitPosition.X),
				HitY = CollectibleNet.SerializeDoublePrecise(sel.HitPosition.Y),
				HitZ = CollectibleNet.SerializeDoublePrecise(sel.HitPosition.Z),
				OnBlockFace = sel.Face.Index,
				SelectionBoxIndex = sel.SelectionBoxIndex,
				EnumHandInteract = (int)state,
				UsingCount = 0,
				UseType = (int)EnumHandInteract.BlockInteract,
				CancelReason = (int)EnumItemUseCancelReason.ReleasedMouse,
				FirstEvent = state == EnumHandInteractNw.StartBlockUse ? 1 : 0
			}
		});
	}
}
