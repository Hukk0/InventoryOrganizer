using System;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

public class GuiDialogMergedInventory : GuiDialogGeneric
{
	private readonly MergedInventory inventory;

	public InventoryBase Inventory => inventory;

	public override bool PrefersUngrabbedMouse => false;

	public override double DrawOrder => 0.21;

	/// <summary>
	/// The depth this window takes before the next one is drawn over it: the block list draws a dragged block and the
	/// color strips above its icons (up to 250), past the default 150, which put them over a window opened on top.
	/// </summary>
	public override float ZSize => 300f;

	public GuiDialogMergedInventory(string title, MergedInventory inventory, ICoreClientAPI capi)
		: base(title, capi)
	{
		this.inventory = inventory;
		Compose();
	}

	private bool removeQueued;

	private bool addQueued;

	private float scanTimer;

	/// <summary>Recompose the open merged window (after a settings change that shows differently).</summary>
	public static void RecomposeOpen(ICoreClientAPI api)
	{
		foreach (GuiDialogMergedInventory open in api.OpenedGuis.OfType<GuiDialogMergedInventory>().ToList())
		{
			open.Compose();
		}
	}

	public override void OnFinalizeFrame(float dt)
	{
		base.OnFinalizeFrame(dt);
		// the window opened by F takes in containers that came into reach, every 0.5 s (off by default)
		if (InventoryTweaks.Settings.AutoAddContainers && inventory.Live && !addQueued && (scanTimer += dt) >= 0.5f)
		{
			scanTimer = 0f;
			if (Main.ChestsInReach(capi, inventory.Dismissed).Count > 0)
			{
				addQueued = true;
				capi.Event.EnqueueMainThreadTask(delegate
				{
					addQueued = false;
					// counted again right before: a closed window's AddRange would still open them on the server
					if (IsOpened() && InventoryTweaks.Settings.AutoAddContainers)
					{
						inventory.AddRange(Main.ChestsInReach(capi, inventory.Dismissed));
					}
				}, "inventoryorganizer-addchests");
			}
		}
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

	// Size set by dragging the corner grip, in slots; 0 = not set (default size)
	private const string ColsKey = "inventoryorganizer-cols";

	private const string RowsKey = "inventoryorganizer-rows";

	// Top left (unscaled) after the last resize; both 0 = not set (default place)
	private const string PosXKey = "inventoryorganizer-x";

	private const string PosYKey = "inventoryorganizer-y";

	private const int MinCols = 3;

	// The slot area grows by this much on the right when it needs a scrollbar (see ScrolledBounds)
	private const double ScrollbarWidth = 20.0;

	private const double GripSize = 16.0;

	private static double Step => GuiElementPassiveItemSlot.unscaledSlotSize + GuiElementItemSlotGridBase.unscaledSlotPadding;

	private ElementBounds grip;

	private int shownCols;

	private int shownRows;

	private bool shownScroll;

	// Top left (unscaled) the window keeps once it has been resized, so it grows to the right and down
	private Vec2d anchor;

	// Mouse offset from the window's bottom right corner (screen pixels) while the grip is dragged
	private (double x, double y)? resizing;

	// Where the grip was pressed; a release without moving away from it toggles the fixed size
	private (double x, double y) gripDown;

	private bool gripMoved;

	// Fixed size: the window keeps the height set by the grip even when its slots need fewer rows
	private const string FixedKey = "inventoryorganizer-fixedsize";

	private bool FixedSize
	{
		get => capi.Settings.Bool[FixedKey];
		set => capi.Settings.Bool[FixedKey] = value;
	}

	private HoverText gripTooltip;

	public void Compose()
	{
		double elementToDialogPadding = GuiStyle.ElementToDialogPadding;
		double unscaledSlotPadding = GuiElementItemSlotGridBase.unscaledSlotPadding;
		double iconSize = GuiElementBlockList.IconSize;
		int count = inventory.Count;
		int savedCols = capi.Settings.Int[ColsKey];
		int savedRows = capi.Settings.Int[RowsKey];
		int num = (savedCols > 0) ? GameMath.Clamp(savedCols, MinCols, Math.Max(MinCols, count)) : ((count > 81) ? 18 : 9);
		int num2 = Math.Max(1, (count + num - 1) / num);
		// fixed size (a click on the grip): the saved height even when the slots need fewer rows
		int rows = (savedRows > 0) ? (FixedSize ? savedRows : Math.Min(savedRows, num2)) : Math.Min(num2, 9);
		shownCols = num;
		shownRows = rows;
		shownScroll = num2 > rows;
		// scroll positions survive a recompose (resize, a container added or removed)
		float blockY = SingleComposer?.GetScrollbar("blockscroll")?.CurrentYPosition ?? 0f;
		float slotY = SingleComposer?.GetScrollbar("scrollbar")?.CurrentYPosition ?? 0f;
		double innerHeight = (double)inventory.PartsCount * GuiElementBlockList.RowHeight + unscaledSlotPadding;
		ElementBounds outer = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding, unscaledSlotPadding, num, rows);
		ElementBounds inner = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0.0, 0.0, num, num2);
		ScrolledBounds scrolledBounds = new ScrolledBounds(outer, inner, 6.0);
		ScrolledBounds scrolledBounds2 = new ScrolledBounds(unscaledSlotPadding, unscaledSlotPadding, iconSize, innerHeight, scrolledBounds.Height, 0.0);
		ElementBounds bounds = scrolledBounds.Outer.ForkBoundingParent(elementToDialogPadding + scrolledBounds2.Width + 10.0, elementToDialogPadding + 30.0, elementToDialogPadding, elementToDialogPadding);
		if (anchor == null && (capi.Settings.Int[PosXKey] > 0 || capi.Settings.Int[PosYKey] > 0))
		{
			anchor = new Vec2d(capi.Settings.Int[PosXKey], capi.Settings.Int[PosYKey]);
		}
		if (anchor != null)
		{
			// a saved position from a bigger screen or GUI scale: keep the window on screen
			double screenW = capi.Render.FrameWidth / RuntimeEnv.GUIScale;
			double screenH = capi.Render.FrameHeight / RuntimeEnv.GUIScale;
			double x = Math.Max(0.0, Math.Min(anchor.X, screenW - bounds.fixedWidth));
			double y = Math.Max(0.0, Math.Min(anchor.Y, screenH - bounds.fixedHeight));
			bounds = bounds.WithAlignment(EnumDialogArea.None).WithFixedPosition(x, y);
		}
		else
		{
			bounds = bounds.WithFixedAlignmentOffset(0.0, -90.0).WithAlignment(EnumDialogArea.CenterBottom);
		}
		grip = ElementBounds.Fixed(EnumDialogArea.RightBottom, 0.0, 0.0, GripSize, GripSize).WithParent(bounds);
		scrolledBounds2.Outer.ForkBoundingParent(elementToDialogPadding, elementToDialogPadding + 30.0).WithParent(bounds);
		// The title bar keeps the Movable position under the composer name, so the name must be the same for every
		// merged window (InventoryID is new each time)
		GuiComposer guiComposer = (base.SingleComposer = capi.Gui.CreateCompo("inventoryorganizer-merged", bounds));
		GuiComposer guiComposer3 = guiComposer;
		GuiComposer composer = guiComposer3;
		GuiElementDialogTitleBar guiElementDialogTitleBar = new GuiElementDialogTitleBar(capi, DialogTitle, composer, CloseAction);
		GuiElementHighlightItemSlotGrid guiElementHighlightItemSlotGrid = new GuiElementHighlightItemSlotGrid(capi, inventory, (object p) => InventorySync.SendPacket(capi, p), num, scrolledBounds.Inner, inventory.Boundaries);
		GuiElementBlockList guiElementBlockList = new GuiElementBlockList(capi, scrolledBounds2.Inner, inventory);
		guiElementBlockList.OnBlockHover += guiElementHighlightItemSlotGrid.SetHighlight;
		partIds = inventory.Parts.Select(((InventoryBase inv, BlockPos pos) p) => p.inv.InventoryID).ToList();
		// a container's model color is worked out once per window (not again on every resize step)
		int[] model = inventory.PartIcons.Select(((ItemStack stack, BlockEntity entity) p, int i) => modelColors.TryGetValue(partIds[i], out int known) ? known : (modelColors[partIds[i]] = ContainerColors.ModelColor(capi, p.stack, p.entity))).ToArray();
		ownColors = ContainerColors.Own(capi, partIds, model);
		colors = ContainerColors.For(capi, partIds, ownColors);
		guiElementHighlightItemSlotGrid.Colors = colors;
		guiElementHighlightItemSlotGrid.ShowAll = ContainerColors.ShowAll(capi);
		// no strips with the colors off
		guiElementBlockList.Colors = ContainerColors.Enabled ? colors : null;
		if (!ContainerColors.Enabled)
		{
			colorWheel?.TryClose();
		}
		guiElementBlockList.Visible = scrolledBounds2.Outer;
		// the color strips sit left of the list, in the window frame
		scrolledBounds2.ClipLeft = 18.0;
		blockList = guiElementBlockList;
		TitleBarAdditions.For(guiElementDialogTitleBar).Activate(capi, this);
		composer.AddShadedDialogBG(ElementBounds.Fill).AddInteractiveElement(guiElementDialogTitleBar).BeginScroll(scrolledBounds2, "blockscroll")
			.AddInteractiveElement(guiElementBlockList, "blocklist")
			.EndScroll()
			.BeginScroll(scrolledBounds, "scrollbar")
			.AddInteractiveElement(guiElementHighlightItemSlotGrid, "slotgrid")
			.EndScroll()
			.AddStaticCustomDraw(grip, DrawGrip)
			.Compose()
			.UnfocusOwnElements();
		containerScroll = scrolledBounds2;
		containerScroll.SetupScrollbar(blockY);
		containerScroll.SmoothWheelBy(GuiElementBlockList.RowHeight);
		scrolledBounds.SetupScrollbar(slotY);
		if (composer.GetScrollbar("blockscroll") != null)
		{
			// Only the slot grid drives the list. Moving the list itself never moves the slots.
			scrolledBounds.Scrolled += offset => guiElementHighlightItemSlotGrid.FollowSlots(scrolledBounds2, offset, rows, Step);
			guiElementHighlightItemSlotGrid.HoveredContainer += index =>
				scrolledBounds2.ShowRows(index, index, GuiElementBlockList.RowHeight, center: false);
		}
	}

	// A small triangle in the bottom right corner; gold like the slot lock mark when the size is fixed
	private void DrawGrip(Context ctx, ImageSurface surface, ElementBounds b)
	{
		double inset = GuiElement.scaled(4.0);
		double size = GuiElement.scaled(8.0);
		double x = b.drawX + b.InnerWidth - inset;
		double y = b.drawY + b.InnerHeight - inset;
		ctx.NewPath();
		ctx.MoveTo(x, y - size);
		ctx.LineTo(x, y);
		ctx.LineTo(x - size, y);
		ctx.ClosePath();
		if (FixedSize)
		{
			ctx.SetSourceRGBA(0.98, 0.78, 0.3, 1.0);
		}
		else
		{
			ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.45);
		}
		ctx.Fill();
	}

	private GuiElementBlockList blockList;
	private ScrolledBounds containerScroll;

	public override void OnMouseDown(MouseEvent args)
	{
		// middle button on a container in the list: lock or unlock all of its slots
		int part = (!args.Handled && args.Button == EnumMouseButton.Middle) ? (blockList?.Hovered ?? -1) : -1;
		if (part >= 0 && part < inventory.PartsCount)
		{
			args.Handled = true;
			SlotLocks.ToggleAll(inventory.Parts.ElementAt(part).inv);
			return;
		}
		int strip = (!args.Handled && args.Button == EnumMouseButton.Left) ? (blockList?.StripAt(args.X, args.Y) ?? -1) : -1;
		if (strip >= 0)
		{
			args.Handled = true;
			OpenColorWheel(strip);
			return;
		}
		if (!args.Handled && grip != null && grip.PointInside(args.X, args.Y))
		{
			ElementBounds b = SingleComposer.Bounds;
			anchor = new Vec2d(b.absX / RuntimeEnv.GUIScale, b.absY / RuntimeEnv.GUIScale);
			resizing = (b.absX + b.OuterWidth - args.X, b.absY + b.OuterHeight - args.Y);
			gripDown = (args.X, args.Y);
			gripMoved = false;
			args.Handled = true;
			return;
		}
		base.OnMouseDown(args);
	}

	/// <summary>
	/// The bottom right corner follows the mouse: a column or row is added once a whole slot fits
	/// before the mouse, and removed once it no longer does.
	/// </summary>
	public override void OnMouseMove(MouseEvent args)
	{
		// a mouse-up handled by another dialog never reaches our OnMouseUp
		if (resizing != null && !capi.Input.MouseButton.Left)
		{
			EndResize();
		}
		if (resizing is not var (grabX, grabY))
		{
			base.OnMouseMove(args);
			return;
		}
		args.Handled = true;
		// a few pixels of jitter still count as a click
		if (!gripMoved && Math.Abs(args.X - gripDown.x) + Math.Abs(args.Y - gripDown.y) < GuiElement.scaled(4.0))
		{
			return;
		}
		gripMoved = true;
		float scale = RuntimeEnv.GUIScale;
		ElementBounds b = SingleComposer.Bounds;
		// wanted size, unscaled, kept on screen
		double wantW = Math.Min(args.X + grabX, capi.Render.FrameWidth) - b.absX;
		double wantH = Math.Min(args.Y + grabY, capi.Render.FrameHeight) - b.absY;
		wantW /= scale;
		wantH /= scale;
		// everything that isn't slots: the current size minus the current slots
		double baseW = b.OuterWidth / scale - shownCols * Step - (shownScroll ? ScrollbarWidth : 0.0);
		double baseH = b.OuterHeight / scale - shownRows * Step;
		int count = inventory.Count;
		int rows = Math.Max(1, (int)Math.Floor((wantH - baseH) / Step + 1e-6));
		int cols = MinCols;
		for (int n = Math.Max(MinCols, count); n > MinCols; n--)
		{
			bool scroll = (count + n - 1) / n > rows;
			if (baseW + n * Step + (scroll ? ScrollbarWidth : 0.0) <= wantW + 1e-6)
			{
				cols = n;
				break;
			}
		}
		int shown = FixedSize ? rows : Math.Min(rows, Math.Max(1, (count + cols - 1) / cols));
		if (cols != shownCols || shown != shownRows)
		{
			capi.Settings.Int[ColsKey] = cols;
			capi.Settings.Int[RowsKey] = rows;
			GuiComposer old = SingleComposer;
			Compose();
			old?.Dispose();
		}
	}

	public override void OnMouseUp(MouseEvent args)
	{
		if (resizing != null)
		{
			EndResize();
			args.Handled = true;
			return;
		}
		base.OnMouseUp(args);
	}

	private void EndResize()
	{
		resizing = null;
		if (!gripMoved)
		{
			// a click on the grip: fix the size as it is now, or let it follow the slots again
			FixedSize = !FixedSize;
			capi.Settings.Int[ColsKey] = shownCols;
			capi.Settings.Int[RowsKey] = shownRows;
			GuiComposer old = SingleComposer;
			Compose();
			old?.Dispose();
		}
		ElementBounds b = SingleComposer.Bounds;
		capi.Settings.Int[PosXKey] = Math.Max(1, (int)Math.Round(b.absX / RuntimeEnv.GUIScale));
		capi.Settings.Int[PosYKey] = Math.Max(1, (int)Math.Round(b.absY / RuntimeEnv.GUIScale));
	}

	/// <summary>While the grip is dragged, a frame follows the mouse smoothly; the window snaps to whole slots inside it.</summary>
	public override void OnRenderGUI(float deltaTime)
	{
		containerScroll?.Animate(deltaTime);
		base.OnRenderGUI(deltaTime);
		if (grip != null)
		{
			gripTooltip ??= new HoverText(capi, "");
			gripTooltip.Text = Lang.Get(FixedSize ? "inventoryorganizer:grip-fixed" : "inventoryorganizer:grip");
			gripTooltip.Render(resizing == null && grip.PointInside(capi.Input.MouseX, capi.Input.MouseY), deltaTime);
		}
		if (resizing is not var (grabX, grabY) || !gripMoved)
		{
			return;
		}
		ElementBounds b = SingleComposer.Bounds;
		double right = Math.Min(capi.Input.MouseX + grabX, capi.Render.FrameWidth - 1);
		double bottom = Math.Min(capi.Input.MouseY + grabY, capi.Render.FrameHeight - 1);
		float w = (float)Math.Max(right - b.renderX, GuiElement.scaled(GripSize));
		float h = (float)Math.Max(bottom - b.renderY, GuiElement.scaled(GripSize));
		// a few nested 1 px rectangles make a thicker frame
		int thickness = Math.Max(2, (int)Math.Round(GuiElement.scaled(2.0)));
		for (int k = 0; k < thickness; k++)
		{
			capi.Render.RenderRectangle((float)b.renderX + k, (float)b.renderY + k, 900f, w - 2 * k, h - 2 * k, unchecked((int)0xC0FFFFFF));
		}
	}

	// Containers' InventoryIDs and colors, in the order of the window (the arrays are shared with the elements)
	private System.Collections.Generic.List<string> partIds;

	private readonly System.Collections.Generic.Dictionary<string, int> modelColors = new System.Collections.Generic.Dictionary<string, int>();

	private int[] colors;

	// each container's own color (from its model): the default, and what the reset button goes back to
	private int[] ownColors;

	private GuiDialogColorWheel colorWheel;

	/// <summary>Opens the color wheel for a container, beside the window; changes show at once and are saved on close.</summary>
	private void OpenColorWheel(int index)
	{
		if (index < 0 || index >= partIds.Count)
		{
			return;
		}
		string id = partIds[index];
		colorWheel?.TryClose();
		float scale = RuntimeEnv.GUIScale;
		ElementBounds b = SingleComposer.Bounds;
		double x = b.absX / scale - GuiDialogColorWheel.Width - 8.0;
		if (x < 0.0)
		{
			x = (b.absX + b.OuterWidth) / scale + 8.0;
		}
		double y = Math.Max(0.0, b.absY / scale);
		int own = ownColors[index];
		colorWheel = new GuiDialogColorWheel(capi, colors[index], own, x, y, rgb => ShowColor(id, rgb), rgb =>
		{
			ContainerColors.Set(capi, id, rgb, own);
			ShowColor(id, rgb);
		});
		colorWheel.TryOpen();
	}

	private void ShowColor(string id, int rgb)
	{
		int k = partIds?.IndexOf(id) ?? -1;
		if (k >= 0 && k < colors.Length && colors[k] != rgb)
		{
			colors[k] = rgb;
			// the "all outlines" lines depend on which neighbours share a color
			if (ContainerColors.ShowAll(capi) && SingleComposer?.GetElement("slotgrid") is GuiElementHighlightItemSlotGrid grid)
			{
				grid.ComposeOutlines();
			}
		}
	}

	/// <summary>All outlines at once, or only the hovered container's.</summary>
	public void ToggleOutlines()
	{
		bool all = !ContainerColors.ShowAll(capi);
		ContainerColors.SetShowAll(capi, all);
		if (SingleComposer?.GetElement("slotgrid") is GuiElementHighlightItemSlotGrid grid)
		{
			grid.ShowAll = all;
		}
	}

	public override void OnGuiClosed()
	{
		colorWheel?.TryClose();
		inventory.Close(capi.World.Player);
		gripTooltip?.Dispose();
		gripTooltip = null;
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
