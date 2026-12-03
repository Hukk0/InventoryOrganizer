using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

/// <summary>
/// The player's inventory window: each bag's slots (backpack, satchel, glider...) outlined in the bag's own color.
/// With the title bar button on, all bags at once (outer edges + a light tint of their slots); with it off, only
/// the bag whose slot (next to the hotbar) is under the mouse. Drawn the same way as the merged window's outlines.
/// </summary>
[HarmonyPatch]
public static class BagOutlines
{
	private const string ShowAllKey = "inventoryorganizer-bagoutlines-all";

	private static ICoreClientAPI api;

	private static LoadedTexture white;

	// a bag's own color, by its code (working it out samples the textures, so not every frame)
	private static readonly Dictionary<string, int> colors = new Dictionary<string, int>();

	// the bag slots' colors with "different colors side by side" on
	private static int[] distinct;

	private static readonly AccessTools.FieldRef<GuiElementItemSlotGridBase, int> colsRef = AccessTools.FieldRefAccess<GuiElementItemSlotGridBase, int>("cols");

	private static readonly AccessTools.FieldRef<GuiElementItemSlotGridBase, IInventory> inventoryRef = AccessTools.FieldRefAccess<GuiElementItemSlotGridBase, IInventory>("inventory");

	public static void Setup(ICoreClientAPI capi)
	{
		api = capi;
		colors.Clear();
		white?.Dispose();
		white = null;
	}

	public static bool ShowAll => api != null && api.Settings.Bool[ShowAllKey];

	public static void Toggle()
	{
		api.Settings.Bool[ShowAllKey] = !ShowAll;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementItemSlotGridBase), "RenderInteractiveElements")]
	public static void Render(GuiElementItemSlotGridBase __instance)
	{
		if (api?.World?.Player == null || __instance is GuiElementHighlightItemSlotGrid)
		{
			return;
		}
		// container colors off: no tint, no colors, only a plain white outline around the bag under the mouse
		bool colors = ContainerColors.Enabled;
		if (!colors)
		{
			SlotTint.Set(__instance, null);
		}
		if (__instance.SlotBounds == null)
		{
			return;
		}
		IInventory backpack = api.World.Player.InventoryManager.GetOwnInventory("backpack");
		if (backpack == null || inventoryRef(__instance) != backpack)
		{
			return;
		}
		int n = Math.Min(__instance.renderedSlots.Count, __instance.SlotBounds.Length);
		int[] owner = new int[n];
		bool any = false;
		int k = 0;
		foreach (KeyValuePair<int, ItemSlot> pair in __instance.renderedSlots)
		{
			if (k >= n)
			{
				break;
			}
			owner[k] = (pair.Value is ItemSlotBagContent content) ? content.BagIndex : -1;
			any |= owner[k] >= 0;
			k++;
		}
		// only the grid of bag contents (the bag slots themselves, by the hotbar, are a grid of the same inventory)
		if (!any)
		{
			SlotTint.Set(__instance, null);
			return;
		}
		int hovered = -1;
		ItemSlot hoveredSlot = api.World.Player.InventoryManager.CurrentHoveredSlot;
		for (int i = 0; i < 4 && i < backpack.Count; i++)
		{
			if (hoveredSlot != null && backpack[i] == hoveredSlot && backpack[i].Itemstack != null)
			{
				hovered = i;
			}
		}
		bool all = colors && ShowAll;
		// the slot tint goes under the items (SlotTint draws it after each slot background, from the next frame on):
		// the hovered bag's slots stay, the others fade
		if (all)
		{
			int[] rgbs = new int[n];
			float[] alphas = new float[n];
			for (int j = 0; j < n; j++)
			{
				if (owner[j] >= 0)
				{
					rgbs[j] = ColorOf(backpack, owner[j]);
					alphas[j] = (hovered >= 0 && owner[j] != hovered) ? 0.12f : 0.3f;
				}
			}
			SlotTint.Set(__instance, j => (j < n && owner[j] >= 0) ? ContainerColors.Tint(rgbs[j], alphas[j]) : null);
		}
		else if (colors)
		{
			SlotTint.Set(__instance, null);
		}
		if (!all && hovered < 0)
		{
			return;
		}
		EnsureWhite();
		// The grid sits in a scrolled clip that cuts off the gaps along its edges, where the outer lines run. So the
		// clip is switched off while drawing and each rectangle is cut to the clip area grown by one gap instead.
		ElementBounds clip = __instance.InsideClipBounds;
		// one pixel more: the clip starts a pixel inside the slots, which would leave the outer lines a pixel thinner
		double gap = GuiElement.scaled(GuiElementItemSlotGridBase.unscaledSlotPadding) + 1.0;
		area = (clip != null)
			? (Math.Round(clip.renderX - gap), Math.Round(clip.renderY - gap), Math.Round(clip.renderX + clip.OuterWidth + gap), Math.Round(clip.renderY + clip.OuterHeight + gap))
			: (double.MinValue, double.MinValue, double.MaxValue, double.MaxValue);
		if (clip == null)
		{
			Draw(__instance, backpack, owner, n, hovered, all, !colors);
			return;
		}
		api.Render.PushScissor(null);
		try
		{
			Draw(__instance, backpack, owner, n, hovered, all, !colors);
		}
		finally
		{
			api.Render.PopScissor();
		}
	}

	// where drawing is allowed (left, top, right, bottom), see Render
	private static (double x0, double y0, double x1, double y1) area;

	private static void Draw(GuiElementItemSlotGridBase __instance, IInventory backpack, int[] owner, int n, int hovered, bool all, bool plain)
	{
		if (plain)
		{
			// the hovered bag alone, as if no other bag were there: its outer edges in white, as thin as the merged
			// window's plain outline
			int[] alone = owner.Select(o => o == hovered ? o : -1).ToArray();
			var ga = new Grid(__instance.SlotBounds[0], (n > 1) ? __instance.SlotBounds[1] : null, Math.Max(1, colsRef(__instance)), alone);
			double w = Math.Min(ga.T, Math.Max(1.0, Math.Round(GuiElement.scaled(2.0))));
			for (int j = 0; j < n; j++)
			{
				if (alone[j] >= 0)
				{
					Edges(ga, j, 0xDDDDDD, 1f, w);
				}
			}
			return;
		}
		var g = new Grid(__instance.SlotBounds[0], (n > 1) ? __instance.SlotBounds[1] : null, Math.Max(1, colsRef(__instance)), owner);
		if (all)
		{
			for (int j = 0; j < n; j++)
			{
				if (owner[j] >= 0 && owner[j] != hovered)
				{
					Edges(g, j, ColorOf(backpack, owner[j]));
				}
			}
		}
		if (hovered >= 0)
		{
			int rgb = ColorOf(backpack, hovered);
			for (int j = 0; j < n; j++)
			{
				if (owner[j] == hovered)
				{
					Thick(g, j, hovered, rgb);
				}
			}
		}
	}

	private static int ColorOf(IInventory backpack, int bag)
	{
		ItemStack stack = (bag < backpack.Count) ? backpack[bag].Itemstack : null;
		if (stack == null)
		{
			return ContainerColors.Default;
		}
		// "different colors side by side": by the bag's slot, so neighbouring bags differ like containers do
		if (InventoryTweaks.Settings?.DistinctColors == true)
		{
			distinct ??= ContainerColors.Spread(4);
			return distinct[bag % distinct.Length];
		}
		string code = stack.Collectible.Code?.ToString() ?? "";
		if (!colors.TryGetValue(code, out int rgb))
		{
			rgb = colors[code] = ContainerColors.ModelColor(api, stack, null);
		}
		return rgb;
	}

	/// <summary>
	/// Outer edges of one slot: lines of one width (<see cref="Grid.T"/>) along the slot's side of the gap, the same
	/// width as the merged window's outlines. A line runs on to the middle of the gap where the next slot carries it
	/// on, across the whole gap where it turns inwards (an inner corner), and stops at the other line at an outer corner.
	/// </summary>
	private static void Edges(Grid g, int j, int rgb, float alpha = 1f, double width = 0.0)
	{
		int r = g.Row(j);
		int c = g.Col(j);
		bool top = g.Owner(r - 1, c) < 0;
		bool bottom = g.Owner(r + 1, c) < 0;
		bool left = g.Owner(r, c - 1) < 0;
		bool right = g.Owner(r, c + 1) < 0;
		double t = width > 0.0 ? width : g.T;
		// where a horizontal line along row line rl (dr: the row on its far side) starts and ends
		double X0(int dr) => left ? g.GX1(c) - t : (g.Owner(r + dr, c - 1) >= 0 ? g.GX0(c) : g.SX(c));
		double X1(int dr) => right ? g.GX0(c + 1) + t : (g.Owner(r + dr, c + 1) >= 0 ? g.GX1(c + 1) : g.SX(c + 1));
		double Y0(int dc) => top ? g.GY1(r) - t : (g.Owner(r - 1, c + dc) >= 0 ? g.GY0(r) : g.SY(r));
		double Y1(int dc) => bottom ? g.GY0(r + 1) + t : (g.Owner(r + 1, c + dc) >= 0 ? g.GY1(r + 1) : g.SY(r + 1));
		if (top)
		{
			Rect(X0(-1), g.GY1(r) - t, X1(-1), g.GY1(r), rgb, alpha);
		}
		if (bottom)
		{
			Rect(X0(1), g.GY0(r + 1), X1(1), g.GY0(r + 1) + t, rgb, alpha);
		}
		if (left)
		{
			Rect(g.GX1(c) - t, Y0(-1), g.GX1(c), Y1(-1), rgb, alpha);
		}
		if (right)
		{
			Rect(g.GX0(c + 1), Y0(1), g.GX0(c + 1) + t, Y1(1), rgb, alpha);
		}
	}

	/// <summary>The hovered bag: the whole gap around each of its slots where the neighbour isn't its own.</summary>
	private static void Thick(Grid g, int j, int bag, int rgb)
	{
		int r = g.Row(j);
		int c = g.Col(j);
		bool top = g.Owner(r - 1, c) != bag;
		bool bottom = g.Owner(r + 1, c) != bag;
		bool left = g.Owner(r, c - 1) != bag;
		bool right = g.Owner(r, c + 1) != bag;
		// the sides between the crossings, then the crossings themselves, so nothing is drawn twice
		if (top)
		{
			Rect(g.GX1(c), g.GY0(r), g.GX0(c + 1), g.GY1(r), rgb, 1f);
		}
		if (bottom)
		{
			Rect(g.GX1(c), g.GY0(r + 1), g.GX0(c + 1), g.GY1(r + 1), rgb, 1f);
		}
		if (left)
		{
			Rect(g.GX0(c), g.GY1(r), g.GX1(c), g.GY0(r + 1), rgb, 1f);
		}
		if (right)
		{
			Rect(g.GX0(c + 1), g.GY1(r), g.GX1(c + 1), g.GY0(r + 1), rgb, 1f);
		}
		// each crossing belongs to the slot to its lower right among the bag's slots around it (drawn once)
		foreach (int dr in new int[2] { 0, 1 })
		{
			foreach (int dc in new int[2] { 0, 1 })
			{
				int cr = r + dr;
				int cc = c + dc;
				bool a = g.Owner(cr - 1, cc - 1) == bag;
				bool b = g.Owner(cr - 1, cc) == bag;
				bool d = g.Owner(cr, cc - 1) == bag;
				bool e = g.Owner(cr, cc) == bag;
				int mine = (a ? 1 : 0) + (b ? 1 : 0) + (d ? 1 : 0) + (e ? 1 : 0);
				if (mine == 4)
				{
					continue;
				}
				// the first of the bag's slots around the crossing (upper left, upper right, lower left, lower right)
				int firstR = a ? cr - 1 : b ? cr - 1 : d ? cr : cr;
				int firstC = a ? cc - 1 : b ? cc : d ? cc - 1 : cc;
				if (firstR == r && firstC == c)
				{
					Rect(g.GX0(cc), g.GY0(cr), g.GX1(cc), g.GY1(cr), rgb, 1f);
				}
			}
		}
	}

	private static void Rect(double x0, double y0, double x1, double y1, int rgb, float alpha, float z = 50f)
	{
		x0 = Math.Max(x0, area.x0);
		y0 = Math.Max(y0, area.y0);
		x1 = Math.Min(x1, area.x1);
		y1 = Math.Min(y1, area.y1);
		if (x1 <= x0 || y1 <= y0)
		{
			return;
		}
		api.Render.Render2DTexturePremultipliedAlpha(white.TextureId, x0, y0, x1 - x0, y1 - y0, z, ContainerColors.Tint(rgb, alpha));
	}

	private static void EnsureWhite()
	{
		if (white == null || white.TextureId == 0)
		{
			white = new LoadedTexture(api);
			Icons.MakeTexture(ref white, ctx =>
			{
				ctx.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
				ctx.Paint();
			}, 4, 4, white: true, sharp: true);
		}
	}

	/// <summary>Slot and gap positions on screen, in whole pixels, from the first slot and the step to the next.</summary>
	private class Grid
	{
		private readonly double x0;

		private readonly double y0;

		private readonly double w;

		private readonly double h;

		private readonly double stepX;

		private readonly double stepY;

		private readonly int cols;

		private readonly int[] owner;

		public Grid(ElementBounds first, ElementBounds second, int cols, int[] owner)
		{
			this.cols = cols;
			this.owner = owner;
			x0 = first.renderX;
			y0 = first.renderY;
			w = first.OuterWidth;
			h = first.OuterHeight;
			double pad = GuiElement.scaled(GuiElementItemSlotGridBase.unscaledSlotPadding);
			stepX = (second != null && cols > 1) ? (second.renderX - first.renderX) : (w + pad);
			if (stepX <= w)
			{
				stepX = w + pad;
			}
			stepY = h + (stepX - w);
			// the outline width: the slot padding in whole pixels (as the merged window draws it), no wider than the gap
			T = Math.Max(1.0, Math.Min(Math.Round(pad), Math.Round(stepX - w)));
		}

		/// <summary>Width of the outline in all-bags mode.</summary>
		public double T { get; }

		public int Row(int j) => j / cols;

		public int Col(int j) => j % cols;

		public int Owner(int j) => (j >= 0 && j < owner.Length) ? owner[j] : -1;

		public int Owner(int r, int c) => (r >= 0 && c >= 0 && c < cols) ? Owner(r * cols + c) : -1;

		public double GX0(int c) => Math.Round(x0 + c * stepX - (stepX - w));

		public double GX1(int c) => Math.Round(x0 + c * stepX);

		public double GY0(int r) => Math.Round(y0 + r * stepY - (stepY - h));

		public double GY1(int r) => Math.Round(y0 + r * stepY);

		public double SX(int c) => GX0(c) + Math.Floor((GX1(c) - GX0(c)) / 2.0);

		public double SY(int r) => GY0(r) + Math.Floor((GY1(r) - GY0(r)) / 2.0);

		public double SlotX0(int j) => GX1(Col(j));

		public double SlotY0(int j) => GY1(Row(j));

		public double SlotX1(int j) => GX0(Col(j) + 1);

		public double SlotY1(int j) => GY0(Row(j) + 1);
	}
}
