using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

/// <summary>
/// The mod's settings, opened from the window menu (☰) of the player inventory and of the merged window: the same
/// switches as in inventoryorganizer.json, saved on every change.
/// </summary>
public class GuiDialogOrganizerSettings : GuiDialog
{
	private const string MenuValue = "inventoryorganizer-settings";

	private static readonly AccessTools.FieldRef<GuiElementDialogTitleBar, GuiElementListMenu> ListMenuRef = AccessTools.FieldRefAccess<GuiElementDialogTitleBar, GuiElementListMenu>("listMenu");

	private static readonly AccessTools.FieldRef<GuiElementListMenu, SelectionChangedDelegate> OnSelectionChangedRef = AccessTools.FieldRefAccess<GuiElementListMenu, SelectionChangedDelegate>("onSelectionChanged");

	private static GuiDialogOrganizerSettings instance;

	private class Row
	{
		public string Key;

		public Func<bool> Get;

		public Action<bool> Set;
	}

	public override string ToggleKeyCombinationCode => null;

	public override double DrawOrder => 0.22;

	private GuiDialogOrganizerSettings(ICoreClientAPI capi, ElementBounds opener)
		: base(capi)
	{
		Compose(opener);
	}

	/// <summary>Adds "Inventory Organizer settings" to this title bar's window menu (under Fixed / Movable).</summary>
	public static void AddMenuEntry(GuiElementDialogTitleBar bar, ICoreClientAPI api)
	{
		try
		{
			GuiElementListMenu menu = ListMenuRef(bar);
			if (menu == null || menu.Values.Contains(MenuValue))
			{
				return;
			}
			menu.Values = menu.Values.Append(MenuValue).ToArray();
			menu.Names = menu.Names.Append(Lang.Get("inventoryorganizer:settings")).ToArray();
			SelectionChangedDelegate original = OnSelectionChangedRef(menu);
			OnSelectionChangedRef(menu) = delegate(string value, bool selected)
			{
				if (value != MenuValue)
				{
					original?.Invoke(value, selected);
					return;
				}
				// the menu shows the window's place mode as selected: keep it
				menu.SetSelectedIndex(bar.Movable ? 1 : 0);
				api.Event.EnqueueMainThreadTask(() => Open(api, bar.Bounds), MenuValue);
			};
		}
		catch (Exception e)
		{
			api.Logger.Warning("[inventoryorganizer] Could not add the settings menu entry: " + e.Message);
		}
	}

	/// <param name="opener">The title bar of the window it was opened from: it opens beside that window where there is room.</param>
	public static void Open(ICoreClientAPI api, ElementBounds opener = null)
	{
		if (instance != null && instance.IsOpened())
		{
			instance.TryClose();
			return;
		}
		instance = new GuiDialogOrganizerSettings(api, opener);
		instance.TryOpen();
	}

	/// <summary>
	/// Where to open (unscaled, from the top left), right of the window, else left of it, at its
	/// top; the first of those that is on screen and covers no other open window, else the first on screen, else null
	/// (centered).
	/// </summary>
	private (double x, double y)? Place(ElementBounds opener, double width, double height)
	{
		if (opener == null || opener.absX == 0.0 && opener.absY == 0.0 && opener.OuterWidth == 0.0)
		{
			return null;
		}
		double scale = RuntimeEnv.GUIScale;
		double screenW = capi.Render.FrameWidth / scale;
		double screenH = capi.Render.FrameHeight / scale;
		double left = opener.absX / scale;
		double right = (opener.absX + opener.OuterWidth) / scale;
		double y = Math.Clamp(opener.absY / scale, 0.0, Math.Max(0.0, screenH - height));
		List<(double x, double y)> spots = new List<(double, double)>
		{
			(right + 8.0, y),
			(left - width - 8.0, y),
		};
		List<ElementBounds> others = new List<ElementBounds>();
		foreach (GuiDialog dialog in capi.Gui.OpenedGuis)
		{
			if (dialog == this || dialog.DialogType != EnumDialogType.Dialog)
			{
				continue;
			}
			foreach (KeyValuePair<string, GuiComposer> composer in dialog.Composers)
			{
				if (composer.Value?.Bounds != null)
				{
					others.Add(composer.Value.Bounds);
				}
			}
		}
		bool OnScreen((double x, double y) p) => p.x >= 0.0 && p.x + width <= screenW;
		bool Free((double x, double y) p) => !others.Any(b =>
			p.x * scale < b.absX + b.OuterWidth && (p.x + width) * scale > b.absX &&
			p.y * scale < b.absY + b.OuterHeight && (p.y + height) * scale > b.absY);
		foreach ((double x, double y) p in spots)
		{
			if (OnScreen(p) && Free(p))
			{
				return p;
			}
		}
		foreach ((double x, double y) p in spots)
		{
			if (OnScreen(p))
			{
				return p;
			}
		}
		return null;
	}

	private List<(string header, Row[] rows)> Sections()
	{
		InventoryTweaks.Config c = InventoryTweaks.Settings;
		return new List<(string, Row[])>
		{
			("settings-tweaks", new[]
			{
				new Row { Key = "refillhand", Get = () => c.RefillHand, Set = v => c.RefillHand = v },
				new Row { Key = "keephandfull", Get = () => c.KeepHandFull, Set = v => c.KeepHandFull = v },
				new Row { Key = "replacetools", Get = () => c.ReplaceBrokenTools, Set = v => c.ReplaceBrokenTools = v },
				new Row { Key = "ctrlclick", Get = () => c.CtrlClickMoveAll, Set = v => c.CtrlClickMoveAll = v },
				new Row { Key = "shiftwheel", Get = () => c.ShiftWheelMoveOne, Set = v => c.ShiftWheelMoveOne = v },
				new Row { Key = "shiftstorage", Get = () => c.ShiftClickStorageTakesMatching, Set = v => c.ShiftClickStorageTakesMatching = v },
				new Row { Key = "keepcraftinggrid", Get = () => c.KeepCraftingGrid, Set = v => c.KeepCraftingGrid = v },
				new Row { Key = "keepmouse", Get = () => c.KeepMouseSlot, Set = v => c.KeepMouseSlot = v },
			}),
			("settings-merged", new[]
			{
				new Row { Key = "mergebydefault", Get = () => c.MergeByDefault, Set = v => c.MergeByDefault = v },
				new Row { Key = "autoadd", Get = () => c.AutoAddContainers, Set = v => c.AutoAddContainers = v },
			}),
			("settings-colors", new[]
			{
				new Row { Key = "colors", Get = () => c.Colors, Set = v =>
				{
					c.Colors = v;
					GuiDialogMergedInventory.RecomposeOpen(capi);
					RecomposeInventory();
				} },
				new Row { Key = "distinctcolors", Get = () => c.DistinctColors, Set = v =>
				{
					c.DistinctColors = v;
					GuiDialogMergedInventory.RecomposeOpen(capi);
				} },
			}),
		};
	}

	/// <summary>The open player inventory again, so its title bar gets or loses the outline icon.</summary>
	private void RecomposeInventory()
	{
		foreach (GuiDialog dialog in capi.Gui.OpenedGuis)
		{
			if (dialog.GetType().Name == "GuiDialogInventory")
			{
				try
				{
					AccessTools.Method(dialog.GetType(), "ComposeGui", new[] { typeof(bool) })?.Invoke(dialog, new object[] { false });
				}
				catch (Exception e)
				{
					capi.Logger.Warning("[inventoryorganizer] Could not recompose the inventory: " + e.Message);
				}
			}
		}
	}

	private void Compose(ElementBounds opener)
	{
		List<(string header, Row[] rows)> sections = Sections();
		CairoFont label = CairoFont.WhiteSmallText();
		CairoFont header = CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold);
		header.Color[3] = 0.6;
		const double SwitchSize = 21.0;
		const double HeaderHeight = 28.0;
		// little room above the first header and below the last row (the game's dialog padding is 20 all around)
		const double PadV = 6.0;
		const double Gap = 15.0;
		double labelWidth = sections.SelectMany(s => s.rows).Max(r => label.GetTextExtents(Lang.Get("inventoryorganizer:setting-" + r.Key)).Width) / RuntimeEnv.GUIScale + 10.0;
		double headerWidth = sections.Max(s => header.GetTextExtents(Lang.Get("inventoryorganizer:" + s.header)).Width) / RuntimeEnv.GUIScale + 10.0;
		double width = Math.Max(labelWidth + Gap + SwitchSize, headerWidth);
		const double MinRowHeight = 30.0;
		// Keep the original window height, with the last visible row fully inside the clip.
		double chrome = GuiStyle.TitleBarHeight + 2.0 * PadV;
		double target = (opener?.ParentBounds?.OuterHeight ?? 0.0) / RuntimeEnv.GUIScale;
		double viewHeight = Math.Clamp(target > 0 ? target - chrome : double.MaxValue, 376.0, 420.0);
		viewHeight = Math.Min(viewHeight, Math.Max(MinRowHeight, capi.Render.FrameHeight / RuntimeEnv.GUIScale - chrome));
		// Headings and switches share a row pitch so both scroll stops show whole rows.
		int visibleRows = Math.Clamp((int)(viewHeight / MinRowHeight), 1, 12);
		double rowHeight = viewHeight / visibleRows;
		double switchInset = (rowHeight - SwitchSize) / 2.0;
		// Trim the empty space before and after the visible rows equally.
		ElementBounds view = ElementBounds.Fixed(0, GuiStyle.TitleBarHeight + switchInset, width, viewHeight - 2.0 * switchInset);
		ElementBounds content = ElementBounds.Fixed(0, 0, width, view.fixedHeight);
		ElementBounds scroll = ElementStdBounds.VerticalScrollbar(view);
		// The visible thumb sits inside the scrollbar's own padding. Match it on the text side.
		double pad = GuiStyle.ElementToDialogPadding - scroll.fixedPaddingX;
		view.fixedX = scroll.fixedPaddingX;
		scroll.fixedOffsetX = view.fixedX + width + 10.0;
		ElementBounds bg = ElementBounds.Fill.WithFixedPadding(pad, PadV);
		bg.horizontalSizing = ElementSizing.FitToChildren;
		bg.verticalSizing = ElementSizing.Fixed;
		bg.fixedHeight = GuiStyle.TitleBarHeight + viewHeight;
		double outerWidth = scroll.fixedOffsetX + scroll.fixedWidth + 2.0 * (scroll.fixedPaddingX + pad);
		double outerHeight = chrome + viewHeight;
		(double x, double y)? spot = Place(opener, outerWidth, outerHeight);
		ElementBounds dialog = spot is (double sx, double sy)
			? ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.LeftTop).WithFixedAlignmentOffset(sx, sy)
			: ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
		// opens beside its window every time: a place the game kept from "Movable" would win over it
		capi.Gui.SetDialogPosition("inventoryorganizer-settings", null);
		GuiComposer composer = capi.Gui.CreateCompo("inventoryorganizer-settings", dialog)
			.AddShadedDialogBG(bg)
			.AddDialogTitleBar(Lang.Get("inventoryorganizer:settings-title"), () => TryClose())
			.BeginChildElements(bg);
		var list = new GuiElementContainer(capi, content) { unscaledCellSpacing = 0 };
		composer.AddVerticalScrollbar(offset =>
		{
			content.fixedY = -offset;
			content.CalcWorldBounds();
		}, scroll, "scroll")
			.BeginClip(view)
			.AddInteractiveElement(list);
		double y = -switchInset;
		foreach ((string h, Row[] rows) in sections)
		{
			double headerY = y + (rowHeight - HeaderHeight) / 2.0 + 2.0;
			list.Add(new GuiElementStaticText(capi, Lang.Get("inventoryorganizer:" + h), header.Orientation, ElementBounds.Fixed(0.0, headerY, width, HeaderHeight), header));
			y += rowHeight;
			foreach (Row row in rows)
			{
				ElementBounds text = ElementBounds.Fixed(0.0, y + switchInset, labelWidth, SwitchSize);
				list.Add(new GuiElementStaticText(capi, Lang.Get("inventoryorganizer:setting-" + row.Key), label.Orientation, text, label));
				string hoverKey = "inventoryorganizer:setting-" + row.Key + "-hover";
				if (Lang.HasTranslation(hoverKey, findWildcarded: false, logErrors: false))
				{
					list.Add(new GuiElementHoverText(capi, Lang.Get(hoverKey), CairoFont.WhiteSmallText(), 300, text.FlatCopy()));
				}
				Row r = row;
				var toggle = new GuiElementSwitch(capi, on =>
				{
					r.Set(on);
					InventoryTweaks.SaveSettings();
				}, ElementBounds.Fixed(width - SwitchSize, y + switchInset, SwitchSize, SwitchSize), SwitchSize);
				toggle.SetValue(row.Get());
				list.Add(toggle);
				y += rowHeight;
			}
		}
		SingleComposer = composer.EndClip().EndChildElements().Compose();
		SingleComposer.GetScrollbar("scroll").SetHeights((float)view.fixedHeight, (float)(y - switchInset));
	}

	public override void OnGuiClosed()
	{
		base.OnGuiClosed();
		if (instance == this)
		{
			instance = null;
		}
	}
}
