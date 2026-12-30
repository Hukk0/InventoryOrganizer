using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

public class GuiElementBlockList : GuiElement
{
	private struct HoverIcon(ICoreClientAPI capi, string tooltip)
	{
		private readonly ICoreClientAPI api = capi;

		private bool tooltipRendered = false;

		public Rectangled Rect = null;

		public LoadedTexture Icon = new LoadedTexture(capi);

		public LoadedTexture Hover = new LoadedTexture(capi);

		public readonly HoverText Tooltip = new HoverText(capi, tooltip);

		public void EnsureTooltipRendered(float deltaTime)
		{
			if (!tooltipRendered)
			{
				Tooltip.Render(inside: false, deltaTime);
			}
			tooltipRendered = false;
		}

		public void Render(double x, double y, float deltaTime)
		{
			RenderTexture(Icon, x, y);
			if (Rect.PointInside((double)api.Input.MouseX - x, (double)api.Input.MouseY - y))
			{
				RenderTexture(Hover, x, y);
				Tooltip.Render(inside: true, deltaTime);
				tooltipRendered = true;
			}
		}

		public void DisposeTextures()
		{
			Icon.Dispose();
			Hover.Dispose();
		}

		private readonly void RenderTexture(LoadedTexture texture, double x, double y)
		{
			api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, x + Rect.X, y + Rect.Y, Rect.Width, Rect.Height, 200f);
		}
	}

	public static double RowHeight => 0.8 * IconSize;

	public static readonly double IconSize = 1.6 * GuiElementPassiveItemSlot.unscaledSlotSize;

	public static readonly double DragDistance = 6.0;

	public static readonly double DragWidthPct = 0.9;

	private readonly List<(ItemStack stack, BlockEntity entity)> blocks;

	private readonly MergedInventory inventory;

	private readonly DummySlot dummySlot = new DummySlot();

	private readonly Rectangled boundsRect = new Rectangled();

	private readonly BlockHighlight highlight;

	private HoverIcon close;

	private HoverIcon split;

	private Rectangled dragRect;

	private LoadedTexture dragLine;

	private int hoveredIndex = -1;

	/// <summary>The container under the mouse (as of the last frame), -1 if none.</summary>
	public int Hovered => hoveredIndex;

	private int dragFrom = -1;

	private int dragTo = -1;

	private double mouseDownX = -1.0;

	private double mouseDownY = -1.0;

	private float deltaTime;

	public event Action<int> OnBlockHover;

	/// <summary>Color per container (RGB), shown as a strip on the left of its icon.</summary>
	public int[] Colors;

	private LoadedTexture strip;

	private readonly HoverText stripTooltip;

	private bool stripHovered;

	/// <summary>Per container: the middle of its model on the icon (see IconMiddle), where its strip is centered.</summary>
	private readonly double[] middles;

	public GuiElementBlockList(ICoreClientAPI capi, ElementBounds bounds, MergedInventory inventory)
		: base(capi, bounds)
	{
		blocks = inventory.PartIcons.ToList();
		middles = blocks.Select(b => IconMiddle(capi, b.stack, b.entity)).ToArray();
		close = new HoverIcon(capi, Lang.Get("inventoryorganizer:close"));
		split = new HoverIcon(capi, Lang.Get("inventoryorganizer:detach"));
		strip = new LoadedTexture(capi);
		stripTooltip = new HoverText(capi, Lang.Get("inventoryorganizer:color"));
		dragLine = new LoadedTexture(capi);
		highlight = new BlockHighlight(capi);
		this.inventory = inventory;
	}

	public override void ComposeElements(Context unusedCtx, ImageSurface unusedSurface)
	{
		DisposeTextures();
		double num = GuiElement.scaled(IconSize);
		int num2 = (int)Math.Round(num / 8.0 + 4.0);
		double num3 = GuiElement.scaled(2.0);
		close.Rect = new Rectangled(num - (double)num2 - num3, num3, num2, num2);
		Icons.MakeTexture(ref close.Icon, Icons.Draw, Icons.Cross, num2, white: false);
		Icons.MakeTexture(ref close.Hover, Icons.DrawCloseHover, Icons.Cross, num2, white: false);
		split.Rect = new Rectangled(close.Rect.X - (double)num2 - num3, num3, num2, num2);
		Icons.MakeTexture(ref split.Icon, Icons.Draw, Icons.Split, num2, white: false);
		Icons.MakeTexture(ref split.Hover, Icons.DrawHover, Icons.Split, num2, white: false);
		double num4 = Bounds.OuterWidth * DragWidthPct;
		double num5 = Bounds.OuterWidth * (1.0 - DragWidthPct) / 2.0;
		dragRect = new Rectangled(num5 - 2.0, -0.05 * num4 - 2.0, num4 + 4.0, 0.1 * num4 + 4.0);
		Icons.MakeTexture(ref dragLine, Icons.Draw, Icons.Divider, (int)dragRect.Width, (int)dragRect.Height, white: false);
		// a rounded white bar with a dark edge, tinted with the container's color when rendered
		int stripW = (int)Math.Ceiling(GuiElement.scaled(StripWidth + 2.0));
		int stripH = (int)Math.Ceiling(0.8 * num * StripHeightPct + GuiElement.scaled(2.0));
		Icons.MakeTexture(ref strip, delegate(Context ctx)
		{
			double edge = GuiElement.scaled(1.0);
			GuiElement.RoundRectangle(ctx, edge, edge, stripW - 2.0 * edge, stripH - 2.0 * edge, (stripW - 2.0 * edge) / 2.0);
			ctx.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
			ctx.FillPreserve();
			ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.5);
			ctx.LineWidth = edge;
			ctx.Stroke();
		}, stripW, stripH);
	}

	/// <summary>
	/// Where the middle of a container's model shows on its icon, down from the icon's center, in icon sizes: the
	/// height of its selection box put through the icon's transform (as the game draws it). A low chest (golden,
	/// owl) sits below the center, as the game turns every chest about the same point.
	/// </summary>
	public static double IconMiddle(ICoreClientAPI capi, ItemStack stack, BlockEntity entity)
	{
		try
		{
			ModelTransform t = stack?.Collectible?.GuiTransform;
			Cuboidf[] boxes = null;
			try
			{
				boxes = entity?.Block?.GetSelectionBoxes(capi.World.BlockAccessor, entity.Pos);
			}
			catch (Exception)
			{
			}
			if (boxes == null || boxes.Length == 0)
			{
				boxes = stack?.Block?.SelectionBoxes;
			}
			if (t == null || boxes == null || boxes.Length == 0)
			{
				return 0.0;
			}
			float x1 = boxes.Min(b => b.X1), y1 = boxes.Min(b => b.Y1), z1 = boxes.Min(b => b.Z1);
			float x2 = boxes.Max(b => b.X2), y2 = boxes.Max(b => b.Y2), z2 = boxes.Max(b => b.Z2);
			Matrixf m = new Matrixf();
			m.Scale(t.ScaleXYZ.X, t.ScaleXYZ.Y, t.ScaleXYZ.Z);
			m.RotateXDeg(t.Rotation.X);
			m.RotateYDeg(t.Rotation.Y);
			m.RotateZDeg(t.Rotation.Z);
			m.Translate(-t.Origin.X, -t.Origin.Y, -t.Origin.Z);
			double top = double.MinValue, bottom = double.MaxValue;
			foreach (float x in new[] { x1, x2 })
			{
				foreach (float y in new[] { y1, y2 })
				{
					foreach (float z in new[] { z1, z2 })
					{
						double sy = m.TransformVector(new Vec4f(x, y, z, 1f)).Y;
						top = Math.Max(top, sy);
						bottom = Math.Min(bottom, sy);
					}
				}
			}
			// model up is screen up
			return -(top + bottom) / 2.0;
		}
		catch (Exception)
		{
			return 0.0;
		}
	}

	private const double StripWidth = 4.0;

	private const double StripHeightPct = 0.25;

	/// <summary>The strip's left edge, left of the list (in the window's frame), unscaled from the list's edge.</summary>
	private const double StripLeft = -13.0;

	/// <summary>Visible part of the list (it may scroll): strips of rows outside it are neither drawn nor clicked.</summary>
	public ElementBounds Visible;

	private bool RowVisible(Rectangled rect)
	{
		if (Visible == null)
		{
			return true;
		}
		double mid = rect.Y + rect.Height / 2.0;
		return mid >= Visible.absY && mid <= Visible.absY + Visible.OuterHeight;
	}

	/// <summary>Where a click picks the color: around the strip, a bit bigger than it.</summary>
	/// <summary>Top of a strip of height h: centered on the middle of the model on the icon, not on the row.</summary>
	private double StripY(int i, Rectangled rect, double h)
	{
		double middle = (middles != null && i < middles.Length) ? Math.Clamp(middles[i], -0.3, 0.3) : 0.0;
		// the icon is drawn at half the row size, centered at the row's middle
		return rect.Y + (rect.Height - h) / 2.0 + middle * GuiElement.scaled(IconSize) / 2.0;
	}

	private bool OverStrip(int i, Rectangled rect, double mx, double my)
	{
		double x = rect.X + GuiElement.scaled(StripLeft);
		double h = strip.Height;
		double y = StripY(i, rect, h);
		double pad = GuiElement.scaled(4.0);
		return RowVisible(rect) && mx >= x - pad && mx < x + strip.Width + pad && my >= y - pad && my < y + h + pad;
	}

	/// <summary>Index of the container whose color strip is at the mouse, or -1.</summary>
	public int StripAt(double mx, double my)
	{
		if (Colors == null)
		{
			return -1;
		}
		int found = -1;
		ForEachBlock(delegate(int i, double size, Rectangled rect, double x, double y, bool inside)
		{
			if (found < 0 && OverStrip(i, rect, x, y))
			{
				found = i;
			}
		}, mx, my);
		return found;
	}

	private void ForEachBlock(Action<int, double, Rectangled, double, double, bool> action, double mx = -1.0, double my = -1.0)
	{
		if (mx < 0.0)
		{
			mx = api.Input.MouseX;
		}
		if (my < 0.0)
		{
			my = api.Input.MouseY;
		}
		double num = GuiElement.scaled(IconSize);
		Rectangled rectangled = new Rectangled(Bounds.renderX, Bounds.renderY, num, GuiElement.scaled(RowHeight));
		for (int i = 0; i < blocks.Count; i++)
		{
			bool arg = rectangled.PointInside(mx, my);
			action(i, num, rectangled, mx, my, arg);
			rectangled.Y += rectangled.Height;
		}
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		base.OnMouseMove(api, args);
		if (mouseDownX >= 0.0)
		{
			double num = (double)api.Input.MouseX - mouseDownX;
			double num2 = (double)api.Input.MouseY - mouseDownY;
			if (num * num + num2 * num2 >= DragDistance * DragDistance)
			{
				ForEachBlock(SetDragging, mouseDownX, mouseDownY);
				mouseDownX = (mouseDownY = -1.0);
			}
		}
	}

	private void SetDragging(int i, double size, Rectangled rect, double mx, double my, bool inside)
	{
		if (inside)
		{
			dragFrom = i;
		}
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		base.OnMouseUpOnElement(api, args);
		ForEachBlock(OnMouseUp);
		if (dragFrom >= 0 && dragTo >= 0 && dragFrom != dragTo)
		{
			inventory.Reorder(dragFrom, dragTo);
		}
		dragFrom = (dragTo = -1);
		mouseDownX = (mouseDownY = -1.0);
	}

	private void OnMouseUp(int i, double size, Rectangled rect, double mx, double my, bool inside)
	{
		if (dragFrom >= 0)
		{
			var (x, num) = boundsRect.ClosestInside(mx, my);
			if (IsOverBlock(rect, i, x, num))
			{
				bool flag = num <= rect.Y + rect.Height / 2.0;
				dragTo = i + ((!flag) ? 1 : 0);
				if (dragTo > dragFrom)
				{
					dragTo--;
				}
			}
		}
		else
		{
			bool flag2 = close.Rect.PointInside(mx - rect.X, my - rect.Y);
			bool flag3 = split.Rect.PointInside(mx - rect.X, my - rect.Y);
			if (flag2 || flag3)
			{
				inventory.Remove(i, flag3);
			}
		}
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		base.OnMouseUpOnElement(api, args);
		dragFrom = (dragTo = -1);
		ForEachBlock(OnMouseDown);
	}

	private void OnMouseDown(int i, double size, Rectangled rect, double mx, double my, bool inside)
	{
		if (inside)
		{
			bool flag = close.Rect.PointInside(mx - rect.X, my - rect.Y);
			bool flag2 = split.Rect.PointInside(mx - rect.X, my - rect.Y);
			if (!flag && !flag2)
			{
				mouseDownX = mx;
				mouseDownY = my;
			}
		}
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		base.RenderInteractiveElements(deltaTime);
		boundsRect.X = Bounds.renderX;
		boundsRect.Y = Bounds.renderY;
		boundsRect.Width = Bounds.OuterWidth;
		boundsRect.Height = Bounds.OuterHeight;
		int num = hoveredIndex;
		hoveredIndex = -1;
		this.deltaTime = deltaTime;
		stripHovered = false;
		ForEachBlock(Render);
		stripTooltip.Render(stripHovered, deltaTime);
		if (num != hoveredIndex)
		{
			this.OnBlockHover?.Invoke(hoveredIndex);
		}
		highlight.SetTarget(hoveredIndex >= 0 ? blocks[hoveredIndex].entity : null, ContainerColors.OutlineColor(Colors, hoveredIndex));
		close.EnsureTooltipRendered(deltaTime);
		split.EnsureTooltipRendered(deltaTime);
	}

	private void Render(int i, double size, Rectangled rect, double mx, double my, bool inside)
	{
		bool flag = inside && dragFrom < 0;
		float num = (float)(size / 2.0);
		if (flag)
		{
			hoveredIndex = i;
			num *= 1.25f;
		}
		(double, double) tuple = boundsRect.ClosestInside(mx, my);
		double num2 = tuple.Item1;
		double num3 = tuple.Item2;
		double posZ = 200.0;
		if (dragFrom != i)
		{
			if (dragFrom >= 0 && IsOverBlock(rect, i, num2, num3))
			{
				bool flag2 = num3 <= rect.Y + rect.Height / 2.0;
				double num4 = (flag2 ? rect.Y : (rect.Y + rect.Height));
				double num5 = ((i == 0 && flag2) ? 0.0 : (-0.08));
				api.Render.Render2DTexturePremultipliedAlpha(dragLine.TextureId, rect.X + dragRect.X, num4 + num5 * size, dragRect.Width, dragRect.Height);
			}
			num2 = rect.X + 0.48 * size;
			num3 = rect.Y + 0.4 * size;
			posZ = 100.0;
		}
		dummySlot.Itemstack = blocks[i].stack;
		api.Render.RenderItemstackToGui(dummySlot, num2, num3, posZ, num, -1, shading: true, rotate: false, showStackSize: false);
		if (Colors != null && i < Colors.Length && dragFrom != i && RowVisible(rect))
		{
			// wider under the mouse, to show it can be clicked
			bool over = dragFrom < 0 && OverStrip(i, rect, mx, my);
			stripHovered |= over;
			double h = strip.Height;
			double w = over ? strip.Width * 1.5 : strip.Width;
			double x = rect.X + GuiElement.scaled(StripLeft) - (w - strip.Width) / 2.0;
			api.Render.Render2DTexturePremultipliedAlpha(strip.TextureId, x, StripY(i, rect, h), w, h, 250f, ContainerColors.Tint(Colors[i]));
		}
		if (flag)
		{
			close.Render(rect.X, rect.Y, deltaTime);
			split.Render(rect.X, rect.Y, deltaTime);
		}
	}

	private bool IsOverBlock(Rectangled rect, int index, double x, double y)
	{
		Rectangled rectangled = ((index == blocks.Count - 1) ? boundsRect : rect);
		if (x >= rect.X && x <= rect.X + rect.Width && y >= rect.Y)
		{
			return y <= rectangled.Y + rectangled.Height;
		}
		return false;
	}

	public override void Dispose()
	{
		base.Dispose();
		highlight.Dispose();
		close.Tooltip.Dispose();
		split.Tooltip.Dispose();
		stripTooltip.Dispose();
		DisposeTextures();
	}

	private void DisposeTextures()
	{
		strip.Dispose();
		close.DisposeTextures();
		split.DisposeTextures();
		dragLine.Dispose();
	}
}
