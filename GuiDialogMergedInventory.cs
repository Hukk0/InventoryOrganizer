using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

public class GuiDialogMergedInventory : GuiDialogGeneric
{
	private readonly MergedInventory inventory;

	public InventoryBase Inventory => inventory;

	public override bool PrefersUngrabbedMouse => false;

	public override double DrawOrder => 0.21;

	public GuiDialogMergedInventory(string title, MergedInventory inventory, ICoreClientAPI capi)
		: base(title, capi)
	{
		this.inventory = inventory;
		Compose();
	}

	private bool removeQueued;

	public override void OnFinalizeFrame(float dt)
	{
		base.OnFinalizeFrame(dt);
		if (removeQueued || FindUnreachable().Length == 0)
		{
			return;
		}
		removeQueued = true;
		capi.Event.EnqueueMainThreadTask(delegate
		{
			removeQueued = false;
			// пересчитываем прямо перед удалением: список частей мог измениться
			int[] toRemove = FindUnreachable();
			for (int i = 0; i < toRemove.Length; i++)
			{
				inventory.Remove(toRemove[i], reopen: false);
			}
		}, "inventoryorganizer-closechests");
	}

	/// <summary>
	/// Индексы сундуков (по убыванию), которые сервер уже не считает досягаемыми (та же формула,
	/// что на сервере), и тех, открытие которых сервер так и не подтвердил (не прислал содержимое).
	/// Индекс берётся ДО фильтрации — раньше Select((p, i) => i) после Where давал индексы
	/// отфильтрованного списка, и закрывались не те сундуки.
	/// </summary>
	private int[] FindUnreachable()
	{
		return inventory.Parts.Select(((InventoryBase inv, BlockPos pos) part, int i) => (part, i))
			.Where(x => !Reach.InRange(capi, x.part.pos, Reach.ServerSlack) || InventorySync.IsTimedOut(x.part.inv) || inventory.IsGone(x.i))
			.Select(x => x.i)
			.Reverse()
			.ToArray();
	}

	public void Compose()
	{
		double elementToDialogPadding = GuiStyle.ElementToDialogPadding;
		double unscaledSlotPadding = GuiElementItemSlotGridBase.unscaledSlotPadding;
		double iconSize = GuiElementBlockList.IconSize;
		int count = inventory.Count;
		int num = ((count > 81) ? 18 : 9);
		int num2 = (count + num - 1) / num;
		int rows = Math.Min(num2, 9);
		double innerHeight = (double)inventory.PartsCount * 0.8 * iconSize + unscaledSlotPadding;
		ElementBounds outer = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding, unscaledSlotPadding, num, rows);
		ElementBounds inner = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0.0, 0.0, num, num2);
		ScrolledBounds scrolledBounds = new ScrolledBounds(outer, inner, 6.0);
		ScrolledBounds scrolledBounds2 = new ScrolledBounds(unscaledSlotPadding, unscaledSlotPadding, iconSize, innerHeight, scrolledBounds.Height, 0.0);
		ElementBounds bounds = scrolledBounds.Outer.ForkBoundingParent(elementToDialogPadding + scrolledBounds2.Width + 10.0, elementToDialogPadding + 30.0, elementToDialogPadding, elementToDialogPadding).WithFixedAlignmentOffset(0.0, -90.0).WithAlignment(EnumDialogArea.CenterBottom);
		scrolledBounds2.Outer.ForkBoundingParent(elementToDialogPadding, elementToDialogPadding + 30.0).WithParent(bounds);
		GuiComposer guiComposer = (base.SingleComposer = capi.Gui.CreateCompo(inventory.InventoryID, bounds));
		GuiComposer guiComposer3 = guiComposer;
		GuiComposer composer = guiComposer3;
		GuiElementDialogTitleBar guiElementDialogTitleBar = new GuiElementDialogTitleBar(capi, DialogTitle, composer, CloseAction);
		GuiElementHighlightItemSlotGrid guiElementHighlightItemSlotGrid = new GuiElementHighlightItemSlotGrid(capi, inventory, (object p) => InventorySync.SendPacket(capi, p), num, scrolledBounds.Inner, inventory.Boundaries);
		GuiElementBlockList guiElementBlockList = new GuiElementBlockList(capi, scrolledBounds2.Inner, inventory);
		guiElementBlockList.OnBlockHover += guiElementHighlightItemSlotGrid.SetHighlight;
		TitleBarAdditions.For(guiElementDialogTitleBar).Activate(capi, this);
		composer.AddShadedDialogBG(ElementBounds.Fill).AddInteractiveElement(guiElementDialogTitleBar).BeginScroll(scrolledBounds2, "blockscroll")
			.AddInteractiveElement(guiElementBlockList, "blocklist")
			.EndScroll()
			.BeginScroll(scrolledBounds, "scrollbar")
			.AddInteractiveElement(guiElementHighlightItemSlotGrid, "slotgrid")
			.EndScroll()
			.Compose()
			.UnfocusOwnElements();
		scrolledBounds2.SetupScrollbar();
		scrolledBounds.SetupScrollbar();
	}

	public override void OnGuiClosed()
	{
		inventory.Close(capi.World.Player);
		Dispose();
	}

	public override void OnGuiOpened()
	{
		inventory.Open(capi.World.Player);
	}

	private void CloseAction()
	{
		TryClose();
	}
}
