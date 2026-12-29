using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

public class MergedInventory : InventoryBase
{
	private class IncludedInventory
	{
		private readonly MergedInventory parent;

		private readonly ICoreClientAPI api;

		private readonly string title;

		private readonly int cols;

		public readonly InventoryBase Inventory;

		public readonly BlockEntity Entity;

		/// <summary>Слот хранилища на земле, если эта часть — сумка на земле; иначе -1 (сундук).</summary>
		public readonly int BagSlot = -1;

		public bool IsBag => BagSlot >= 0;

		/// <summary>Сдвиг номеров пакетов (у сумки на земле — номер слота &lt;&lt; 16, как у её ванильного окна).</summary>
		private int PacketOffset => IsBag ? BagSlot << 16 : 0;

		/// <summary>Значок в списке слева.</summary>
		public readonly ItemStack IconStack;

		public int Start;

		public int Count;

		public int End => Start + Count;

		public BlockPos Position => Entity.Pos;

		/// <summary>
		/// Сундук в чужом привате: сервер его не откроет, поэтому показываем то, что о нём знает клиент,
		/// и блокируем любые действия с ним (иначе предметы «переместятся» только у клиента).
		/// </summary>
		public bool ViewOnly;

		private bool prevTakeLocked;

		private bool prevPutLocked;

		private bool locked;

		public IncludedInventory(MergedInventory parent, BlockEntityOpenableContainer source, ICoreClientAPI api, int start)
		{
			this.parent = parent;
			this.api = api;
			Entity = source;
			Inventory = source.Inventory;
			Start = start;
			Count = Inventory.Count;
			title = source.GetDialogTitle();
			cols = source.FindColumns();
			IconStack = ChestStack(source);
			Attach();
		}

		private IncludedInventory(MergedInventory parent, GuiDialogBlockEntityInventory source, ICoreClientAPI api, int start)
		{
			this.parent = parent;
			this.api = api;
			Inventory = source.Inventory;
			Entity = api.World.BlockAccessor.GetBlockEntity(source.BlockEntityPosition);
			Start = start;
			Count = Inventory.Count;
			title = source.DialogTitle;
			cols = Entity.FindColumns();
			IconStack = ChestStack(Entity);
			Attach();
		}

		/// <summary>Сумка на земле; inv — её инвентарь окна, уже загруженный.</summary>
		public IncludedInventory(MergedInventory parent, BlockEntityGroundStorage be, int slot, InventoryBase inv, ICoreClientAPI api, int start, bool viewOnly)
		{
			this.parent = parent;
			this.api = api;
			Entity = be;
			BagSlot = slot;
			Inventory = inv;
			Start = start;
			Count = Inventory.Count;
			title = GroundBags.Title(GroundBags.Workspace(be, slot));
			cols = 4;
			ItemStack bag = be.Inventory[slot].Itemstack?.Clone();
			if (bag != null)
			{
				bag.StackSize = 1;
			}
			IconStack = bag ?? new ItemStack(be.Block);
			ViewOnly = viewOnly;
			if (ViewOnly)
			{
				Lock();
			}
			else
			{
				// пакеты слотов — так же, как их шлёт ванильное окно сумки (через хранилище со сдвигом)
				int offset = PacketOffset;
				BlockPos pos = be.Pos;
				InventorySync.SetSender(inv, p => api.Network.SendBlockEntityPacketWithOffset(pos.X, pos.InternalY, pos.Z, offset, p));
			}
			Attach();
		}

		public static IncludedInventory FromDialog(MergedInventory parent, GuiDialogBlockEntityInventory source, ICoreClientAPI api, int start)
		{
			if (GroundBags.IsBagInventory(source.Inventory) && api.World.BlockAccessor.GetBlockEntity(source.BlockEntityPosition) is BlockEntityGroundStorage be)
			{
				// окно «только просмотр» остаётся просмотром, обычное — сервер уже открыл
				bool viewOnly = GroundBags.TakeMovedViewOnly(source.Inventory) || GroundBags.NoAccess(api, be.Pos);
				return new IncludedInventory(parent, be, source.packetIdOffset >> 16, source.Inventory, api, start, viewOnly);
			}
			return new IncludedInventory(parent, source, api, start);
		}

		private static ItemStack ChestStack(BlockEntity entity)
		{
			ItemStack itemStack = new ItemStack(entity.Block);
			if (entity is BlockEntityGenericTypedContainer typed)
			{
				itemStack.Attributes.SetString("type", typed.type);
			}
			return itemStack;
		}

		/// <summary>Сундук/сумка пропали из мира (сломали, подняли сумку).</summary>
		public bool Gone => api.World.BlockAccessor.GetBlockEntity(Position) != Entity || (IsBag && !GroundBags.HasBag((BlockEntityGroundStorage)Entity, BagSlot));

		private void Lock()
		{
			if (locked)
			{
				return;
			}
			locked = true;
			prevTakeLocked = Inventory.TakeLocked;
			prevPutLocked = Inventory.PutLocked;
			Inventory.TakeLocked = true;
			Inventory.PutLocked = true;
		}

		private void Attach()
		{
			Inventory.SlotModified += SlotModified;
			Inventory.SlotNotified += SlotNotified;
			Inventory.OnInventoryClosed += InventoryClosed;
		}

		public void Detach()
		{
			Inventory.SlotModified -= SlotModified;
			Inventory.SlotNotified -= SlotNotified;
			Inventory.OnInventoryClosed -= InventoryClosed;
			if (locked)
			{
				locked = false;
				Inventory.TakeLocked = prevTakeLocked;
				Inventory.PutLocked = prevPutLocked;
			}
			if (IsBag)
			{
				InventorySync.SetSender(Inventory, null);
			}
			api.World.Player.InventoryManager.CloseInventory(Inventory);
		}

		public int GetSlotId(ItemSlot slot)
		{
			int slotId = Inventory.GetSlotId(slot);
			if (slotId < 0)
			{
				return -1;
			}
			return slotId + Start;
		}

		public void Open()
		{
			IClientPlayer player = api.World.Player;
			if (!IsBag)
			{
				ViewOnly = GroundBags.NoAccess(api, Position);
			}
			if (!Inventory.HasOpened(player))
			{
				player.InventoryManager.OpenInventory(Inventory);
				if (!ViewOnly)
				{
					// сумка: так же, как ванильное окно после ответа сервера (1000 + сдвиг)
					api.Network.SendBlockEntityPacket(Position, 1000 + PacketOffset);
				}
			}
			if (ViewOnly)
			{
				// только просмотр: серверу ничего не шлём (он всё равно откажет), действия блокируем
				Lock();
				return;
			}
			// Данные сундука на клиенте могут быть устаревшими (другой игрок мог его менять),
			// поэтому всегда просим у сервера актуальное содержимое. Ответ заодно подтверждает,
			// что сервер действительно открыл сундук.
			InventorySync.RequestContents(api, Inventory, Position);
		}

		public void Close()
		{
			Detach();
			InventorySync.Forget(Inventory);
			if (!ViewOnly)
			{
				api.Network.SendBlockEntityPacket(Position, 1001 + PacketOffset);
			}
		}

		public int UpdateCount(int start)
		{
			Count = Inventory.Count;
			Start = start;
			return End;
		}

		public void ReopenDialog()
		{
			Detach();
			if (IsBag)
			{
				BlockEntityGroundStorage be = (BlockEntityGroundStorage)Entity;
				if (ViewOnly)
				{
					GroundBags.OpenViewOnly(api, be, BagSlot);
				}
				else
				{
					GroundBags.OpenDialog(api, be, BagSlot, Inventory);
				}
				return;
			}
			GuiDialogBlockEntityInventory guiDialogBlockEntityInventory = new GuiDialogBlockEntityInventory(title, Inventory, Position, cols, api);
			SetEntityDialog(Entity, guiDialogBlockEntityInventory);
			guiDialogBlockEntityInventory.TryOpen();
		}

		private void SlotModified(int slotId)
		{
			ItemSlot slot = Inventory[slotId];
			// игра бросает исключение, если слот не из этого инвентаря (сундук уже убрали из окна)
			if (slot != null && parent.GetSlotId(slot) >= 0)
			{
				parent.DidModifyItemSlot(slot);
			}
		}

		private void SlotNotified(int slotId)
		{
			parent.PerformNotifySlot(slotId);
		}

		private void InventoryClosed(IPlayer player)
		{
			if (player == api.World.Player)
			{
				parent.Remove(this);
			}
		}
	}

	private static int lastID;

	private static long lastPacketTime;

	private static int lastPacketId;

	private static MergedInventory current;

	private static GuiDialogMergedInventory dialog;

	private readonly ICoreClientAPI api;

	private readonly List<IncludedInventory> parts;

	private int count;

	/// <summary>Opened by F: takes in containers that come into reach (when that setting is on).</summary>
	public bool Live;

	/// <summary>Containers the player took out of this window while in reach: not taken in again.</summary>
	public readonly HashSet<BlockPos> Dismissed = new HashSet<BlockPos>();

	public override ItemSlot this[int slotId]
	{
		get
		{
			return Find(ref slotId)?.Inventory[slotId];
		}
		set
		{
		}
	}

	public IEnumerable<(InventoryBase inv, BlockPos pos)> Parts => parts.Select((IncludedInventory x) => (x.Inventory, x.Position)).ToList();

	/// <summary>Значки частей для списка слева: блок сундука или сама сумка.</summary>
	public IEnumerable<(ItemStack stack, BlockEntity entity)> PartIcons => parts.Select((IncludedInventory x) => (x.IconStack, x.Entity)).ToList();

	public int[] Boundaries => parts.Select((IncludedInventory x) => x.Start).ToArray();

	public override bool TakeLocked => false;

	public override bool PutLocked => false;

	public override int Count => count;

	public int PartsCount => parts.Count;

	public override bool IsDirty => parts.Any((IncludedInventory x) => x.Inventory.DirtySlots.Count > 0);

	public static void MergeFromDialog(GuiDialogBlockEntityInventory source, ICoreClientAPI api)
	{
		DropStaleState(api);
		if (current == null)
		{
			current = new MergedInventory(api);
		}
		current.AddFromDialog(source);
	}

	public static void MergeRange(IEnumerable<BlockEntityOpenableContainer> containers, ICoreClientAPI api)
	{
		DropStaleState(api);
		if (current != null)
		{
			current.Close(api.World.Player);
		}
		current = new MergedInventory(api);
		current.Live = true;
		current.AddRange(containers);
	}

	private static void UpdateDialog(ICoreClientAPI api)
	{
		if (dialog == null)
		{
			dialog = new GuiDialogMergedInventory(Lang.Get("inventoryorganizer:title"), current, api);
			dialog.TryOpen();
		}
		else
		{
			dialog.Compose();
		}
	}

	/// <summary>
	/// Сброс статического состояния. При выходе из мира (отключение сервером, обрыв связи) игра
	/// только уничтожает окна, не вызывая OnGuiClosed, поэтому Close() не срабатывает и здесь
	/// остаются инвентарь и окно прошлой сессии. Без сброса после повторного входа мод перехватывал
	/// пакет открытия сундука и «добавлял» его в мёртвое окно — сундук по ПКМ не открывался.
	/// </summary>
	public static void ResetStatic()
	{
		current = null;
		dialog = null;
		lastPacketTime = 0L;
		lastPacketId = 0;
	}

	/// <summary>
	/// Если объединённого окна на экране уже нет, сохранённое состояние устарело.
	/// Та же сессия (тот же api) — закрываем сундуки как обычно, иначе они остались бы «открытыми»
	/// без окна (призрачными). Другая сессия — просто забываем: того мира уже нет, закрывать нечего.
	/// </summary>
	private static void DropStaleState(ICoreClientAPI liveApi)
	{
		if (current == null || (dialog != null && dialog.IsOpened()))
		{
			return;
		}
		if (liveApi != null && current.api == liveApi && liveApi.World?.Player != null)
		{
			current.Close(liveApi.World.Player);
		}
		ResetStatic();
	}

	public static bool OnServerPacket(BlockEntityOpenableContainer container, int id, byte[] data)
	{
		DropStaleState(container.Api as ICoreClientAPI);
		ICoreClientAPI coreClientAPI = container.Api as ICoreClientAPI;
		// клик в мире — модификаторы по настройкам управления игрока, как у самой игры
		EntityControls controls = coreClientAPI?.InWorldControls();
		bool modifier = controls != null && (controls.ShiftKey || controls.CtrlKey);
		if (current != null)
		{
			return !modifier && current.HandleServerPacket(container, id, data);
		}

		// Only opening the first container changes. Once merged, modifiers always open separately.
		if (id is not (1000 or 5000) || modifier == InventoryTweaks.Settings.MergeByDefault)
		{
			return false;
		}
		current = new MergedInventory(coreClientAPI);
		if (!current.HandleServerPacket(container, id, data))
		{
			current = null;
			return false;
		}
		UpdateDialog(coreClientAPI);
		return true;
	}

	/// <summary>
	/// Сервер открыл сумку на земле (пакет 5000). В объединённое окно она идёт, если её открыли по F,
	/// если объединённое окно уже открыто (как сундук по ПКМ), или по Ctrl+Shift+ПКМ, когда окна нет.
	/// Ctrl+Shift+ПКМ при открытом объединённом окне — отдельное ванильное окно (как сундук с модификатором).
	/// true — пакет обработан, ванильное окно не создаём.
	/// </summary>
	public static bool OnBagServerPacket(ICoreClientAPI api, BlockEntityGroundStorage be, int slot, InventoryBase inv, byte[] data)
	{
		DropStaleState(api);
		bool fromF = GroundBags.TakeExpected(api, be.Pos, slot);
		bool shift = api.InWorldControls()?.ShiftKey ?? false;
		if (!fromF && (current != null) == shift)
		{
			return false;
		}
		if (current != null)
		{
			int index = current.Find(inv);
			if (index >= 0)
			{
				// повторное открытие уже добавленной сумки — как у ванильного окна, закрыть её
				current.Remove(index, reopen: false);
				return true;
			}
		}
		try
		{
			TreeAttribute tree = ServerPackets.OpenPacketTree(data);
			if (tree != null)
			{
				inv.FromTreeAttributes(tree);
				inv.ResolveBlocksOrItems();
			}
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[InventoryOrganizer] Could not apply bag contents from server: {0}", ex.Message);
		}
		current ??= new MergedInventory(api);
		current.AddBag(be, slot, inv, viewOnly: false);
		return true;
	}

	/// <summary>Сумка на земле без доступа — только просмотр в объединённом окне, серверу ничего не шлём.</summary>
	public static void JoinViewOnlyBag(ICoreClientAPI api, BlockEntityGroundStorage be, int slot)
	{
		InventoryBase inv = GroundBags.LoadInventory(be, slot);
		if (inv == null)
		{
			return;
		}
		DropStaleState(api);
		current ??= new MergedInventory(api);
		current.AddBag(be, slot, inv, viewOnly: true);
	}

	private void AddBag(BlockEntityGroundStorage be, int slot, InventoryBase inv, bool viewOnly)
	{
		int before = parts.Count;
		if (inv == null || Find(inv) >= 0)
		{
			return;
		}
		AddPart(new IncludedInventory(this, be, slot, inv, api, count, viewOnly), open: true);
		if (parts.Count != before)
		{
			UpdateDialog(api);
		}
	}

	public bool IsGone(int index)
	{
		return index >= 0 && index < parts.Count && parts[index].Gone;
	}

	public MergedInventory(ICoreClientAPI api)
		: base("mergedinventory", $"{++lastID}", api)
	{
		parts = new List<IncludedInventory>();
		count = 0;
		this.api = api;
	}

	public void AddFromDialog(GuiDialogBlockEntityInventory source)
	{
		// часть подписывается на события инвентаря при создании: вторую на тот же сундук не создаём
		if (Find(source.Inventory) < 0)
		{
			AddPart(IncludedInventory.FromDialog(this, source, api, count), open: false);
		}
		UpdateDialog(api);
	}

	public void Add(BlockEntityOpenableContainer container)
	{
		if (container.Inventory != null && Find(container.Inventory) < 0)
		{
			AddPart(new IncludedInventory(this, container, api, count), open: true);
		}
		UpdateDialog(api);
	}

	public void AddRange(IEnumerable<BlockEntityOpenableContainer> containers)
	{
		int num = count;
		foreach (BlockEntityOpenableContainer container in containers)
		{
			if (container.Inventory != null && Find(container.Inventory) < 0)
			{
				AddPart(new IncludedInventory(this, container, api, count), open: true);
			}
		}
		if (count != num)
		{
			UpdateDialog(api);
		}
	}

	private void AddPart(IncludedInventory part, bool open)
	{
		if (Find(part.Inventory) < 0)
		{
			parts.Add(part);
			count += part.Count;
			if (open)
			{
				part.Open();
			}
		}
	}

	public void Remove(int index, bool reopen)
	{
		IncludedInventory includedInventory = parts[index];
		Dismiss(includedInventory);
		parts.RemoveAt(index);
		UpdateParts();
		if (reopen)
		{
			includedInventory.ReopenDialog();
		}
		else
		{
			includedInventory.Close();
		}
	}

	private void Remove(IncludedInventory removed)
	{
		Dismiss(removed);
		parts.Remove(removed);
		UpdateParts();
		removed.Detach();
	}

	/// <summary>A removal in reach (close, detach, timeout) keeps the container out of what comes into reach; leaving reach doesn't.</summary>
	private void Dismiss(IncludedInventory part)
	{
		if (!part.IsBag && Reach.InRange(api, part.Position, Reach.ServerSlack))
		{
			Dismissed.Add(part.Position.Copy());
		}
	}

	private void UpdateParts()
	{
		if (parts.Count == 0)
		{
			dialog?.TryClose();
			api.World.Player.InventoryManager.CloseInventory(this);
		}
		else
		{
			UpdateCount();
			dialog?.Compose();
		}
	}

	private bool HandleServerPacket(BlockEntityOpenableContainer container, int id, byte[] data)
	{
		if (container.Inventory == null)
		{
			return false;
		}
		long inWorldEllapsedMilliseconds = api.InWorldEllapsedMilliseconds;
		if (inWorldEllapsedMilliseconds - lastPacketTime < 10 && id == lastPacketId)
		{
			return true;
		}
		lastPacketTime = inWorldEllapsedMilliseconds;
		lastPacketId = id;
		if (id == 5000)
		{
			id = (container.Inventory.HasOpened(api.World.Player) ? 1001 : 1000);
			if (id == 1000)
			{
				ApplyOpenPacket(container, data);
			}
		}
		bool flag;
		switch (id)
		{
		case 1000:
			Add(container);
			flag = true;
			break;
		case 1001:
			flag = CloseIfPresent(container.Inventory);
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			lastPacketTime = 0L;
		}
		return flag;
	}

	/// <summary>
	/// Пакет 5000 (сервер открыл сундук по ПКМ) несёт актуальное содержимое сундука.
	/// Ванильный обработчик мы пропускаем, поэтому применяем его сами — иначе в окне
	/// окажется устаревшая клиентская копия.
	/// </summary>
	private void ApplyOpenPacket(BlockEntityOpenableContainer container, byte[] data)
	{
		if (data == null || data.Length == 0)
		{
			return;
		}
		try
		{
			TreeAttribute tree = ServerPackets.OpenPacketTree(data);
			if (tree != null)
			{
				container.Inventory.FromTreeAttributes(tree);
				container.Inventory.ResolveBlocksOrItems();
			}
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[InventoryOrganizer] Could not apply container contents from server: {0}", ex.Message);
		}
	}

	private bool CloseIfPresent(InventoryBase inventory)
	{
		int num = Find(inventory);
		bool flag = num >= 0;
		if (flag)
		{
			Remove(num, reopen: false);
		}
		return flag;
	}

	public void Reorder(int from, int to)
	{
		IncludedInventory value = parts[from];
		if (to > from)
		{
			for (int i = from; i < to; i++)
			{
				parts[i] = parts[i + 1];
			}
		}
		else
		{
			for (int num = from; num > to; num--)
			{
				parts[num] = parts[num - 1];
			}
		}
		parts[to] = value;
		UpdateCount();
		UpdateDialog(api);
	}

	private void UpdateCount()
	{
		count = 0;
		foreach (IncludedInventory part in parts)
		{
			count = part.UpdateCount(count);
		}
	}

	private int Find(InventoryBase inventory)
	{
		for (int i = 0; i < parts.Count; i++)
		{
			if (parts[i].Inventory == inventory)
			{
				return i;
			}
		}
		return -1;
	}

	private IncludedInventory Find(ref int slotId)
	{
		int num = 0;
		int num2 = parts.Count - 1;
		while (num <= num2)
		{
			int num3 = (num + num2) / 2;
			IncludedInventory includedInventory = parts[num3];
			if (slotId < includedInventory.Start)
			{
				num2 = num3 - 1;
				continue;
			}
			if (slotId >= includedInventory.End)
			{
				num = num3 + 1;
				continue;
			}
			slotId -= includedInventory.Start;
			return includedInventory;
		}
		return null;
	}

	public override int GetSlotId(ItemSlot slot)
	{
		return (from x in parts
			select x.GetSlotId(slot) into x
			where x >= 0
			select x).Append(-1).First();
	}

	public override object ActivateSlot(int slotId, ItemSlot sourceSlot, ref ItemStackMoveOperation op)
	{
		// Ctrl+клик — все стопки предмета из всех сундуков окна, а не только из того, где кликнули
		ItemSlot clicked = this[slotId];
		if (clicked?.Itemstack?.Collectible != null && !clicked.Itemstack.Collectible.IsLiquid() && InventoryTweaks.WantsMoveAll(this, sourceSlot, op))
		{
			InventoryTweaks.MoveAllOfKind(parts.Where(p => !p.ViewOnly && !p.Inventory.TakeLocked).SelectMany(p => p.Inventory), clicked, op.ActingPlayer ?? (Api as ICoreClientAPI)?.World.Player);
			return null;
		}
		IncludedInventory part = Find(ref slotId);
		if (part == null || part.ViewOnly)
		{
			return null;
		}
		return part.Inventory.ActivateSlot(slotId, sourceSlot, ref op);
	}

	public override void MarkSlotDirty(int slotId)
	{
		base.MarkSlotDirty(slotId);
		Find(ref slotId)?.Inventory.MarkSlotDirty(slotId);
	}

	public void Split()
	{
		parts.ForEach(delegate(IncludedInventory x)
		{
			Dismiss(x);
			x.ReopenDialog();
		});
		parts.Clear();
		UpdateParts();
	}

	public override object Close(IPlayer player)
	{
		current = null;
		dialog = null;
		parts.ForEach(delegate(IncludedInventory x)
		{
			x.Close();
		});
		base.Close(player);
		return null;
	}

	public override void FromTreeAttributes(ITreeAttribute tree)
	{
	}

	public override void ToTreeAttributes(ITreeAttribute tree)
	{
	}

	private static void SetEntityDialog(BlockEntity entity, GuiDialogBlockEntity dialog)
	{
		if (entity is BlockEntityOpenableContainer root)
		{
			Traverse.Create(root).Field<GuiDialogBlockEntity>("invDialog").Value = dialog;
		}
	}
}
