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

	private GuiDialogOrganizerSettings(ICoreClientAPI capi)
		: base(capi)
	{
		Compose();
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
				api.Event.EnqueueMainThreadTask(() => Open(api), MenuValue);
			};
		}
		catch (Exception e)
		{
			api.Logger.Warning("[inventoryorganizer] Could not add the settings menu entry: " + e.Message);
		}
	}

	public static void Open(ICoreClientAPI api)
	{
		if (instance != null && instance.IsOpened())
		{
			instance.TryClose();
			return;
		}
		instance = new GuiDialogOrganizerSettings(api);
		instance.TryOpen();
	}

	private List<(string header, Row[] rows)> Sections()
	{
		InventoryTweaks.Config c = InventoryTweaks.Settings;
		return new List<(string, Row[])>
		{
			("settings-tweaks", new[]
			{
				new Row { Key = "refillhand", Get = () => c.RefillHand, Set = v => c.RefillHand = v },
				new Row { Key = "replacetools", Get = () => c.ReplaceBrokenTools, Set = v => c.ReplaceBrokenTools = v },
				new Row { Key = "ctrlclick", Get = () => c.CtrlClickMoveAll, Set = v => c.CtrlClickMoveAll = v },
				new Row { Key = "shiftwheel", Get = () => c.ShiftWheelMoveOne, Set = v => c.ShiftWheelMoveOne = v },
				new Row { Key = "shiftstorage", Get = () => c.ShiftClickStorageTakesMatching, Set = v => c.ShiftClickStorageTakesMatching = v },
			}),
			("settings-merged", new[]
			{
				new Row { Key = "autoadd", Get = () => c.AutoAddContainers, Set = v => c.AutoAddContainers = v },
				new Row { Key = "distinctcolors", Get = () => c.DistinctColors, Set = v =>
				{
					c.DistinctColors = v;
					GuiDialogMergedInventory.RecomposeOpen(capi);
				} },
			}),
		};
	}

	private void Compose()
	{
		List<(string header, Row[] rows)> sections = Sections();
		CairoFont label = CairoFont.WhiteSmallText();
		CairoFont header = CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold);
		header.Color[3] = 0.6;
		const double SwitchSize = 26.0;
		const double RowHeight = 32.0;
		const double Gap = 15.0;
		double labelWidth = sections.SelectMany(s => s.rows).Max(r => label.GetTextExtents(Lang.Get("inventoryorganizer:setting-" + r.Key)).Width) / RuntimeEnv.GUIScale + 10.0;
		double headerWidth = sections.Max(s => header.GetTextExtents(Lang.Get("inventoryorganizer:" + s.header)).Width) / RuntimeEnv.GUIScale + 10.0;
		double width = Math.Max(labelWidth + Gap + SwitchSize, headerWidth);
		ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
		bg.BothSizing = ElementSizing.FitToChildren;
		ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
		GuiComposer composer = capi.Gui.CreateCompo("inventoryorganizer-settings", dialog)
			.AddShadedDialogBG(bg)
			.AddDialogTitleBar(Lang.Get("inventoryorganizer:settings-title"), () => TryClose())
			.BeginChildElements(bg);
		double y = GuiStyle.TitleBarHeight;
		List<(string key, bool value)> values = new List<(string, bool)>();
		foreach ((string h, Row[] rows) in sections)
		{
			composer.AddStaticText(Lang.Get("inventoryorganizer:" + h), header, ElementBounds.Fixed(0.0, y + 6.0, width, 30.0));
			y += 36.0;
			foreach (Row row in rows)
			{
				ElementBounds text = ElementBounds.Fixed(0.0, y + 4.0, labelWidth, 26.0);
				composer.AddStaticText(Lang.Get("inventoryorganizer:setting-" + row.Key), label, text);
				string hoverKey = "inventoryorganizer:setting-" + row.Key + "-hover";
				if (Lang.HasTranslation(hoverKey, findWildcarded: false, logErrors: false))
				{
					composer.AddHoverText(Lang.Get(hoverKey), CairoFont.WhiteSmallText(), 300, text.FlatCopy());
				}
				Row r = row;
				composer.AddSwitch(on =>
				{
					r.Set(on);
					InventoryTweaks.SaveSettings();
				}, ElementBounds.Fixed(width - SwitchSize, y, SwitchSize + 4.0, SwitchSize + 4.0), row.Key, SwitchSize);
				values.Add((row.Key, row.Get()));
				y += RowHeight;
			}
			y += 6.0;
		}
		SingleComposer = composer.EndChildElements().Compose();
		foreach ((string key, bool value) in values)
		{
			SingleComposer.GetSwitch(key).SetValue(value);
		}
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
