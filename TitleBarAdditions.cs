using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Cairo;
using HarmonyLib;
using Vintagestory.GameContent;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.Client.NoObf;

public class TitleBarAdditions
{
	private class Icon
	{
		public readonly Action OnMouseUp;

		public readonly Rectangled rect = new Rectangled();

		private readonly Action<Context, double, double, double, double, double[]> icon;

		private readonly HoverText tooltip;

		private LoadedTexture hover;

		private LoadedTexture armedTexture;

		private LoadedTexture doneTexture;

		/// <summary>До какого момента (api.ElapsedMilliseconds) показывать зелёную вспышку «готово».</summary>
		private long doneUntil;

		private readonly string normalTooltip;

		/// <summary>Ждёт второго нажатия (как удаление в Autochisel): иконка окрашена, подсказка другая.</summary>
		public bool Armed { get; private set; }

		public Icon(Action<Context, double, double, double, double, double[]> icon, Action onMouseUp, ICoreClientAPI api, string tooltip = null)
		{
			this.icon = icon;
			OnMouseUp = onMouseUp;
			hover = new LoadedTexture(api);
			armedTexture = new LoadedTexture(api);
			doneTexture = new LoadedTexture(api);
			normalTooltip = tooltip;
			if (tooltip != null)
			{
				this.tooltip = new HoverText(api, tooltip);
			}
		}

		public void SetArmed(bool armed, string armedTooltip = null)
		{
			Armed = armed;
			if (tooltip != null)
			{
				tooltip.Text = armed && armedTooltip != null ? armedTooltip : normalTooltip;
			}
		}

		public void FlashDone(ICoreClientAPI api, int durationMs = 400)
		{
			doneUntil = api.ElapsedMilliseconds + durationMs;
		}

		private LoadedTexture StateTexture(ICoreClientAPI api)
		{
			return Armed ? armedTexture : (api.ElapsedMilliseconds < doneUntil ? doneTexture : null);
		}

		public void RenderArmed(ElementBounds bounds, ICoreClientAPI api)
		{
			LoadedTexture tex = StateTexture(api);
			if (tex != null && tex.TextureId != 0)
			{
				api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, bounds.absX + rect.X, bounds.absY + rect.Y, rect.Width, rect.Height, 150f);
			}
		}

		public void Place(ref double x, double y, double size)
		{
			rect.X = x;
			rect.Y = y;
			rect.Width = size;
			rect.Height = size;
			x -= size + GuiElement.scaled(4.0);
		}

		public void Compose(Context ctx)
		{
			Icons.Draw(ctx, icon, rect);
			Icons.MakeTexture(ref hover, Icons.DrawHover, icon, (int)rect.Width);
			Icons.MakeTexture(ref armedTexture, Icons.DrawArmed, icon, (int)rect.Width);
			Icons.MakeTexture(ref doneTexture, Icons.DrawDone, icon, (int)rect.Width);
		}

		public bool Hit(double x, double y, float? deltaTime)
		{
			bool flag = rect.PointInside(x, y);
			if (deltaTime.HasValue)
			{
				tooltip?.Render(flag, deltaTime.Value);
			}
			return flag;
		}

		public void Hover(ElementBounds bounds, ICoreClientAPI api)
		{
			// Цвет состояния (ждёт подтверждения / готово) важнее обычной красной подсветки — иначе
			// под курсором, который как раз стоит на кнопке, его не видно.
			if (StateTexture(api) != null)
			{
				return;
			}
			api.Render.Render2DTexturePremultipliedAlpha(hover.TextureId, bounds.absX + rect.X, bounds.absY + rect.Y, rect.Width, rect.Height, 200f);
		}

		public void Dispose()
		{
			hover.Dispose();
			armedTexture.Dispose();
			doneTexture.Dispose();
			tooltip?.Dispose();
		}
	}

	private class Search
	{
		private readonly GuiDialog dialog;

		private readonly InventoryBase inventory;

		private readonly ICoreClientAPI api;

		private GuiElementTextInput textField;

		private LoadedTexture textStatic;

		private bool visible;

		/// <summary>Поле открывается поверх кнопок справа от лупы (очень узкое окно).</summary>
		private bool coverIcons;

		private Icon findIcon;

		/// <summary>Кнопка сейчас закрыта полем поиска: не нажимается и не подсвечивается.</summary>
		public bool Covers(Icon icon)
		{
			return visible && coverIcons && icon != findIcon;
		}

		private readonly Dictionary<int, string> dummyDict = new Dictionary<int, string>();

		public Search(GuiDialog dialog, InventoryBase inventory, ICoreClientAPI api)
		{
			this.dialog = dialog;
			this.inventory = inventory;
			this.api = api;
			textStatic = new LoadedTexture(api);
		}

		public void TextChanged(string text)
		{
			for (int i = dummyDict.Count; i < inventory.Count; i++)
			{
				dummyDict[i] = null;
			}
			GuiComposer composer = dialog.SingleComposer ?? dialog.Composers["maininventory"];
			// у окна животного сетка называется "slots"
			GuiElementItemSlotGridBase guiElementItemSlotGridBase = (composer?.GetElement("slotgrid") ?? composer?.GetElement("slots")) as GuiElementItemSlotGridBase;
			if (text != null && text.Length > 0)
			{
				guiElementItemSlotGridBase?.FilterItemsBySearchText(text ?? "", null, dummyDict);
			}
			else
			{
				(guiElementItemSlotGridBase as GuiElementItemSlotGrid)?.DetermineAvailableSlots();
				(guiElementItemSlotGridBase as GuiElementItemSlotGridExcl)?.ComposeElements(null, null);
			}
			(guiElementItemSlotGridBase as GuiElementHighlightItemSlotGrid)?.ComposeOutlines();
		}

		/// <param name="titleWidth">Ширина видимого заголовка без учёта масштаба интерфейса (0 — заголовка нет).</param>
		/// <param name="rightLimit">Левый край кнопки меню: правее поле не заходит.</param>
		public void Compose(ElementBounds parent, ImageSurface parentSurface, Icon find, double titleWidth, double rightLimit)
		{
			float gUIScale = RuntimeEnv.GUIScale;
			double num = find.rect.Height / (double)gUIScale;
			double num2 = Math.Round(1.4 * num);
			double num3 = 4.0 * num2;
			double num4 = find.rect.X / (double)gUIScale - num3 - 3.0;
			double num5 = find.rect.Y / (double)gUIScale - (num2 - num) / 2.0 + 1.0;
			double right = num4 + num3;
			double titleX = GuiStyle.ElementToDialogPadding;
			// край рамки слотов: игра рисует её на 2 экранных пикселя левее отступа окна (и заголовка)
			double frameX = Math.Round(titleX * gUIScale - 2.0, MidpointRounding.AwayFromZero) / gUIScale;
			// поле задевает заголовок — закрываем его целиком, чтобы слева не торчали обрезанные буквы
			if (titleWidth > 0.0 && titleX + titleWidth > num4)
			{
				num4 = Math.Min(num4, frameX);
			}
			// но не левее рамки слотов
			num4 = Math.Max(num4, frameX);
			// слева от лупы мало места (2–3 столбца) — открываем справа от неё, поверх остальных кнопок
			coverIcons = right - num4 < 0.8 * num3;
			if (coverIcons)
			{
				num4 = (find.rect.X + find.rect.Width) / (double)gUIScale + 3.0;
				right = rightLimit / (double)gUIScale - 3.0;
			}
			findIcon = find;
			num3 = Math.Max(num2, Math.Ceiling(right - num4));
			ElementBounds elementBounds = ElementBounds.Fixed(0.0, 0.0, num3, num2).WithParent(parent);
			textField = new GuiElementTextInput(api, elementBounds, TextChanged, CairoFont.WhiteSmallText());
			textField.SetMaxLines(1);
			// картинка поля — сразу в экранных пикселях: текстовое поле само рисует себя с учётом масштаба
			Icons.MakeContext((int)Math.Ceiling(num3 * gUIScale), (int)Math.Ceiling(num2 * gUIScale), out Context context, out ImageSurface surface);
			SurfacePattern pattern = new SurfacePattern(parentSurface);
			Matrix matrix = pattern.Matrix;
			matrix.Translate(num4 * gUIScale, num5 * gUIScale);
			pattern.Matrix = matrix;
			context.SetSource(pattern);
			context.Paint();
			surface.BlurFull(1.7 * gUIScale);
			pattern.Dispose();
			textField.ComposeElements(context, surface);
			api.Gui.LoadOrUpdateCairoTexture(surface, linearMag: true, ref textStatic);
			elementBounds.fixedX = num4;
			elementBounds.fixedY = num5;
			textField.ComposeElements(context, surface);
			surface.Dispose();
			context.Dispose();
		}

		public void Toggle()
		{
			if (textField == null)
			{
				return;
			}
			visible = !visible;
			if (visible)
			{
				textField.OnFocusGained();
				return;
			}
			ClearText(textField);
			textField.OnFocusGained();
		}

		// SetValue(string, bool) returns void in 1.22 and bool in 1.23: a direct call compiled against one
		// version is a missing method in the other, so it is called by name
		private static readonly System.Reflection.MethodInfo setValue = AccessTools.Method(typeof(GuiElementEditableTextBase), "SetValue", new[] { typeof(string), typeof(bool) });

		private static void ClearText(GuiElementEditableTextBase field)
		{
			setValue?.Invoke(field, new object[] { "", true });
		}

		public void OnMouseUp(MouseEvent args)
		{
			if (visible)
			{
				textField.OnMouseUp(api, args);
			}
		}

		public void OnMouseDown(MouseEvent args)
		{
			if (visible)
			{
				textField.OnMouseDown(api, args);
				if (textField.IsPositionInside(args.X, args.Y))
				{
					textField.OnFocusGained();
				}
				else
				{
					textField.OnFocusLost();
				}
			}
		}

		public void OnMouseMove(MouseEvent args)
		{
			if (visible)
			{
				textField.OnMouseMove(api, args);
			}
		}

		public void OnKeyDown(KeyEvent args)
		{
			if (visible)
			{
				textField.OnKeyDown(api, args);
			}
		}

		public void OnKeyPress(KeyEvent args)
		{
			if (visible)
			{
				textField.OnKeyPress(api, args);
			}
		}

		public void Render(float deltaTime)
		{
			if (visible)
			{
				ElementBounds bounds = textField.Bounds;
				api.Render.Render2DTexturePremultipliedAlpha(textStatic.TextureId, bounds.renderX, bounds.renderY, bounds.OuterWidth, bounds.OuterHeight);
				textField.RenderInteractiveElements(deltaTime);
			}
		}

		public void Dispose()
		{
			textStatic.Dispose();
			// окно могли закрыть раньше, чем шапку нарисовали
			textField?.Dispose();
		}
	}

	private static readonly ConditionalWeakTable<GuiElementDialogTitleBar, TitleBarAdditions> table = new ConditionalWeakTable<GuiElementDialogTitleBar, TitleBarAdditions>();

	private readonly GuiElementDialogTitleBar bar;

	private List<Icon> icons;

	private Search search;

	private ICoreClientAPI api;

	private InventoryBase inventory;

	private GuiDialogBlockEntityInventory dialog;

	/// <summary>Инвентарь, для которого мы зарегистрировали свой способ отправки пакетов (снять при закрытии).</summary>
	private InventoryBase customSender;

	private Icon sortIcon;

	private Icon quickStackIcon;

	private Icon restockIcon;

	public static TitleBarAdditions For(GuiElementDialogTitleBar titleBar)
	{
		return table.GetValue(titleBar, (GuiElementDialogTitleBar x) => new TitleBarAdditions(x));
	}

	public TitleBarAdditions(GuiElementDialogTitleBar bar)
	{
		this.bar = bar;
	}

	public void Activate(ICoreClientAPI api, GuiDialog dialog)
	{
		if (dialog is GuiDialogBlockEntityInventory guiDialogBlockEntityInventory)
		{
			if (guiDialogBlockEntityInventory.Inventory == null)
			{
				// дубликат уже открытого окна
				return;
			}
			this.dialog = guiDialogBlockEntityInventory;
			Activate(api, guiDialogBlockEntityInventory.Inventory, dialog);
			AddTransferIcons();
			// окно «только просмотр» (сумка на земле в чужом привате): только поиск
			if (inventory.TakeLocked && inventory.PutLocked)
			{
				return;
			}
			// объединять можно сундуки и сумки на земле
			bool chest = InventorySync.ContainerPos(api, guiDialogBlockEntityInventory.Inventory) != null;
			if (chest || GroundBags.IsBagInventory(guiDialogBlockEntityInventory.Inventory))
			{
				icons.Insert(0, new Icon(Icons.Merge, Merge, api, Lang.Get("inventoryorganizer:merge")));
			}
			if (!chest)
			{
				GuiDialogBlockEntityInventory d = guiDialogBlockEntityInventory;
				customSender = inventory;
				InventorySync.SetSender(inventory, p => api.Network.SendBlockEntityPacketWithOffset(d.BlockEntityPosition.X, d.BlockEntityPosition.InternalY, d.BlockEntityPosition.Z, d.packetIdOffset, p));
			}
		}
		else if (dialog is GuiDialogCreatureContents creature && Traverse.Create(dialog).Field("inv").GetValue() is InventoryBase creatureInv)
		{
			Activate(api, creatureInv, dialog);
			customSender = creatureInv;
			InventorySync.SetSender(creatureInv, p =>
			{
				if (Traverse.Create(creature).Field("owningEntity").GetValue() is Vintagestory.API.Common.Entities.Entity owner)
				{
					api.Network.SendEntityPacketWithOffset(owner.EntityId, creature.packetIdOffset, p);
				}
			});
			AddTransferIcons();
		}
		else if (dialog is GuiDialogInventory && api.World.Player.InventoryManager.GetOwnInventory("backpack") is InventoryBase inventoryBase)
		{
			Activate(api, inventoryBase, dialog);
			// leftmost, before the search: each bag's slots in the bag's color
			if (ContainerColors.Enabled)
			{
				icons.Insert(icons.Count - 1, new Icon(Icons.Outlines, BagOutlines.Toggle, api, Lang.Get("inventoryorganizer:bag-outlines")));
			}
			GuiDialogOrganizerSettings.AddMenuEntry(bar, api);
		}
	}

	/// <summary>
	/// «Сюда» и «туда» (на экране слева направо: поиск, сортировка, сюда, туда). Только то, что это окно
	/// позволяет: туша животного — только брать (PutLocked), поэтому там нет «туда» и сортировки.
	/// </summary>
	private void AddTransferIcons()
	{
		bool canPut = !inventory.PutLocked;
		bool canTake = !inventory.TakeLocked;
		if (!canPut || !canTake)
		{
			icons.Remove(sortIcon);
		}
		// список идёт справа налево от меню: в итоге [туда, сюда, сортировка, поиск]
		if (canTake)
		{
			icons.Insert(0, restockIcon = new Icon(Icons.Restock, Restock, api, Lang.Get("inventoryorganizer:restock")));
		}
		if (canPut)
		{
			icons.Insert(0, quickStackIcon = new Icon(Icons.QuickStack, QuickStack, api, Lang.Get("inventoryorganizer:quickstack")));
		}
	}

	public void Activate(ICoreClientAPI api, GuiDialogMergedInventory dialog)
	{
		Activate(api, dialog.Inventory, dialog);
		// Как в сундуке: поиск, сортировка, сюда, туда, отсоединить все (слева направо).
		icons.Insert(0, new Icon(Icons.Split, DetachAll, api, Lang.Get("inventoryorganizer:detachall")));
		icons.Insert(1, quickStackIcon = new Icon(Icons.QuickStack, QuickStack, api, Lang.Get("inventoryorganizer:quickstack")));
		icons.Insert(2, restockIcon = new Icon(Icons.Restock, Restock, api, Lang.Get("inventoryorganizer:restock")));
		// leftmost, before the search: how the window shows things, not an action on items
		if (ContainerColors.Enabled)
		{
			icons.Insert(icons.Count - 1, new Icon(Icons.Outlines, dialog.ToggleOutlines, api, Lang.Get("inventoryorganizer:outlines")));
		}
		GuiDialogOrganizerSettings.AddMenuEntry(bar, api);
	}

	public void Activate(ICoreClientAPI api, InventoryBase inventory, GuiDialog dialog)
	{
		this.api = api;
		this.inventory = inventory;
		search = new Search(dialog, inventory, api);
		sortIcon = new Icon(Icons.Sort, Sort, api, Lang.Get("inventoryorganizer:sort"));
		icons = new List<Icon>
		{
			sortIcon,
			new Icon(Icons.Find, Find, api, Lang.Get("inventoryorganizer:find"))
		};
	}

	private void Merge()
	{
		if (api.ModifierDown(Modifier.Shift))
		{
			api.OpenedGuis.OfType<GuiDialogBlockEntityInventory>().ToList().Foreach(MoveToMerged);
		}
		else
		{
			MoveToMerged(dialog);
		}
	}

	private void DetachAll()
	{
		(inventory as MergedInventory)?.Split();
	}

	private void Sort()
	{
		// Обычное нажатие — по коду, Shift — по названию, Ctrl — по типу. Сортирует сразу, без подтверждения.
		Comparer comparer = api.ModifierDown(Modifier.Control) ? Comparer.TypeName
			: api.ModifierDown(Modifier.Shift) ? Comparer.Name
			: Comparer.Code;
		SortNow(inventory, comparer);
	}

	private void SortNow(InventoryBase inv, Comparer comparer)
	{
		// Сортировка вычисляется на клиенте по его копии содержимого и отправляется серверу как серия
		// перемещений. Если копия устарела (другой игрок менял сундук), сервер выполнит перемещения над
		// другими предметами, а у клиента останутся «фейковые» стаки. Поэтому:
		// 1) ждём, пока придёт актуальное содержимое (если запрос ещё в пути);
		// 2) после сортировки запрашиваем полное содержимое ещё раз — оно гарантированно
		//    перезапишет всё, что у клиента разошлось с сервером.
		InventorySync.RunWhenSynced(api, inv, delegate
		{
			// зелёная вспышка — только если что-то действительно переставили
			bool changed = inv.Sort(comparer, api);
			InventorySync.RequestContents(api, inv);
			if (changed)
			{
				sortIcon.FlashDone(api);
			}
		});
	}

	private void QuickStack()
	{
		if (api.ModifierDown(Modifier.Shift))
		{
			QuickStacker.DepositAll(api, inventory, () => quickStackIcon?.FlashDone(api));
		}
		else
		{
			QuickStacker.QuickStack(api, inventory, () => quickStackIcon?.FlashDone(api));
		}
	}

	private void Restock()
	{
		if (api.ModifierDown(Modifier.Shift))
		{
			QuickStacker.TakeAll(api, inventory, () => restockIcon?.FlashDone(api));
		}
		else
		{
			QuickStacker.Restock(api, inventory, () => restockIcon?.FlashDone(api));
		}
	}

	private void Find()
	{
		search.Toggle();
	}

	private void MoveToMerged(GuiDialogBlockEntityInventory dialog)
	{
		// дубликат уже открытого окна или сундук, который только что сломали: объединять нечего
		if (dialog?.Inventory == null || dialog.BlockEntityPosition == null || api.World.BlockAccessor.GetBlockEntity(dialog.BlockEntityPosition) == null)
		{
			return;
		}
		if (Patch_ChestDialog.BlockCloseInventory(dialog.TryClose))
		{
			MergedInventory.MergeFromDialog(dialog, api);
		}
	}

	private string fullTitle;

	/// <summary>Ширина показанного (возможно, укороченного) заголовка без учёта масштаба интерфейса.</summary>
	private double titleWidth;

	/// <summary>
	/// Укорачивает заголовок, если он залезает на наши иконки (узкие окна: сосуд, корзина и т.п.).
	/// Раскладка — та же, что в Compose, только посчитанная заранее: menuIconRect игра задаёт позже.
	/// </summary>
	public void FitTitle(Context ctx, ref string text)
	{
		if (api == null || icons == null || icons.Count == 0 || text == null)
		{
			return;
		}
		fullTitle ??= text;
		bar.Bounds.CalcWorldBounds();
		double menuX = bar.Bounds.OuterWidth - GuiElement.scaled(GuiElementDialogTitleBar.unscaledCloseIconSize)
			- GuiElement.scaled(GuiElementDialogTitleBar.unscaledCloseIconSize + 2) - GuiElement.scaled(20.0);
		double icon = Math.Round(0.8 * GuiElement.scaled(GuiElementDialogTitleBar.unscaledCloseIconSize));
		double leftmost = menuX - icon - GuiElement.scaled(8.0) - (icons.Count - 1) * (icon + GuiElement.scaled(8.0));
		double available = leftmost - GuiElement.scaled(GuiStyle.ElementToDialogPadding) - GuiElement.scaled(4.0);
		bar.Font.SetupContext(ctx);
		string title = fullTitle;
		if (bar.Font.GetTextExtents(title).Width > available)
		{
			string cut = title.TrimEnd();
			while (cut.Length > 0 && bar.Font.GetTextExtents(cut + "…").Width > available)
			{
				cut = cut.Substring(0, cut.Length - 1).TrimEnd();
			}
			title = cut.Length > 0 ? cut + "…" : "";
		}
		text = title;
		titleWidth = title.Length == 0 ? 0.0 : bar.Font.GetTextExtents(title).Width / RuntimeEnv.GUIScale;
	}

	public void Compose(Context ctx, ImageSurface surface, Rectangled menuIconRect)
	{
		if (api == null)
		{
			return;
		}
		double num = Math.Round(0.8 * GuiElement.scaled(GuiElementDialogTitleBar.unscaledCloseIconSize));
		double x = menuIconRect.X - num - GuiElement.scaled(8.0);
		double y = menuIconRect.Y + (menuIconRect.Height + 1.0 - num) / 2.0;
		num += GuiElement.scaled(4.0);
		foreach (Icon icon in icons)
		{
			icon.Place(ref x, y, num);
			icon.Compose(ctx);
		}
		Search search = this.search;
		ElementBounds bounds = bar.Bounds;
		List<Icon> list = icons;
		search.Compose(bounds, surface, list[list.Count - 1], titleWidth, menuIconRect.X);
	}

	public void Dispose()
	{
		if (api == null)
		{
			return;
		}
		foreach (Icon icon in icons)
		{
			icon.Dispose();
		}
		search.Dispose();
		if (customSender != null)
		{
			InventorySync.SetSender(customSender, null);
			customSender = null;
		}
	}

	public void Render(float deltaTime)
	{
		if (api != null)
		{
			ElementBounds bounds = bar.Bounds;
			foreach (Icon icon in icons)
			{
				if (!search.Covers(icon))
				{
					icon.RenderArmed(bounds, api);
				}
			}
			CheckMouseHit(delegate(Icon icon)
			{
				icon.Hover(bounds, api);
			}, deltaTime);
			search.Render(deltaTime);
		}
	}

	public void OnMouseUp(MouseEvent args)
	{
		if (api != null)
		{
			if (CheckMouseHit(delegate(Icon icon)
			{
				icon.OnMouseUp();
			}))
			{
				args.Handled = true;
			}
			search.OnMouseUp(args);
		}
	}

	public void OnMouseDown(MouseEvent args)
	{
		if (api != null)
		{
			search.OnMouseDown(args);
		}
	}

	public void OnMouseMove(MouseEvent args)
	{
		if (api != null)
		{
			search.OnMouseMove(args);
		}
	}

	public void OnKeyDown(KeyEvent args)
	{
		if (api != null)
		{
			search.OnKeyDown(args);
		}
	}

	public void OnKeyPress(KeyEvent args)
	{
		if (api != null)
		{
			search.OnKeyPress(args);
		}
	}

	private bool CheckMouseHit(Action<Icon> onHit, float? deltaTime = null)
	{
		ElementBounds bounds = bar.Bounds;
		double x = (double)api.Input.MouseX - bounds.absX;
		double y = (double)api.Input.MouseY - bounds.absY;
		foreach (Icon icon in icons)
		{
			// закрытая полем кнопка: мышь «вне её», чтобы и подсказка погасла
			bool covered = search.Covers(icon);
			if (icon.Hit(covered ? -10000.0 : x, y, deltaTime))
			{
				onHit(icon);
				return true;
			}
		}
		return false;
	}
}
