using System;
using System.Linq;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

public class GuiElementHighlightItemSlotGrid : GuiElementItemSlotGrid
{
	private readonly int[] boundaries;

	/// <summary>Outlines for all containers shown together: solid outer edges, dashed shared ones (see DrawEdges).</summary>
	private readonly LoadedTexture[] textures;

	/// <summary>Thick outlines filling the whole gap (a single container: the hovered one).</summary>
	private readonly LoadedTexture[] thick;

	/// <summary>The same with square corners, for the hovered container among all outlines: a rounded corner
	/// would leave a dark notch where it meets the neighbour's edge.</summary>
	private readonly LoadedTexture[] square;

	// the plain white outline of the hovered container with container colors off (as before colors existed)
	private readonly LoadedTexture[] plain;

	/// <summary>Slot tint per container, drawn under the items ("all outlines").</summary>
	private readonly LoadedTexture[] fills;

	/// <summary>Which container each shown slot belongs to (by rendered index), for the slot tint.</summary>
	private int[] slotOwner;

	private readonly OrderedDictionary<int, ItemSlot> rendered;

	private int highlight = -1;

	public GuiElementHighlightItemSlotGrid(ICoreClientAPI capi, IInventory inventory, Action<object> SendPacketHandler, int cols, ElementBounds bounds, int[] boundaries)
		: base(capi, inventory, SendPacketHandler, cols, null, bounds)
	{
		this.boundaries = boundaries;
		textures = boundaries.Select((int _) => new LoadedTexture(capi)).ToArray();
		thick = boundaries.Select((int _) => new LoadedTexture(capi)).ToArray();
		square = boundaries.Select((int _) => new LoadedTexture(capi)).ToArray();
		plain = boundaries.Select((int _) => new LoadedTexture(capi)).ToArray();
		fills = boundaries.Select((int _) => new LoadedTexture(capi)).ToArray();
		Traverse traverse = Traverse.Create(this);
		traverse.Field<bool>("isLastSlotGridInComposite").Value = true;
		rendered = traverse.Field<OrderedDictionary<int, ItemSlot>>("renderedSlots").Value;
	}

	public event Action<int> HoveredContainer;

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		int previous = hoverSlotId;
		base.OnMouseMove(api, args);
		if (HoveredContainer == null || hoverSlotId < 0 || previous == hoverSlotId) return;
		int i = Array.BinarySearch(boundaries, hoverSlotId);
		HoveredContainer(i >= 0 ? i : ~i - 1);
	}

	// Follow the owners of the rows in view, not a percentage of the inventory.
	// A trunk, a basket and a bag all take one icon but very different numbers of slots.
	public void FollowSlots(ScrolledBounds list, float offset, int rows, double step)
	{
		if (slotOwner == null || slotOwner.Length == 0) return;
		int firstRow = (int)Math.Floor(offset / step + 0.5);
		int first = Math.Min(firstRow * cols, slotOwner.Length - 1);
		int last = Math.Min(first + rows * cols, slotOwner.Length) - 1;
		int start = slotOwner[first], end = slotOwner[last];
		double pitch = GuiElementBlockList.RowHeight;
		if ((end - start + 1) * pitch > list.Height)
		{
			// More containers than icons fit. Prefer the slot under the stationary mouse during wheel scrolling.
			int focus = first == 0 ? first : last == slotOwner.Length - 1 ? last : (first + last) / 2;
			for (int k = first; k <= last; k++)
			{
				if (!SlotBounds[k].PointInside(api.Input.MouseX, api.Input.MouseY)) continue;
				focus = k;
				break;
			}
			start = end = slotOwner[focus];
		}
		list.ShowRows(start, end, pitch, center: true);
	}

	public void SetHighlight(int i)
	{
		highlight = i;
	}

	public override void ComposeElements(Context unusedCtx, ImageSurface unusedSurface)
	{
		base.ComposeElements(unusedCtx, unusedSurface);
		ComposeOutlines();
	}

	public void ComposeOutlines()
	{
		DisposeTextures();
		int start = 0;
		int nRendered = 0;
		int num = boundaries.Length;
		// each container's first and last slot among the shown ones (search hides some)
		firstShown = new int[num];
		lastShown = new int[num];
		for (int i = 0; i < num; i++)
		{
			int next = ((i < num - 1) ? boundaries[i + 1] : inventory.Count);
			firstShown[i] = -1;
			lastShown[i] = -1;
			for (int s = start; s < next; s++)
			{
				if (rendered.ContainsKey(s))
				{
					if (firstShown[i] < 0)
					{
						firstShown[i] = nRendered;
					}
					lastShown[i] = nRendered;
					nRendered++;
				}
			}
			start = next;
		}
		// which container each shown slot belongs to
		int shown = Math.Min(nRendered, SlotBounds.Length);
		int[] owner = new int[shown];
		for (int i = 0; i < num; i++)
		{
			for (int k = firstShown[i]; k >= 0 && k <= lastShown[i] && k < shown; k++)
			{
				owner[k] = i;
			}
		}
		slotOwner = owner;
		// the textures are drawn when first shown, each only as tall as its container's rows: with many containers
		// and slots, whole-grid textures for every container (three each) took hundreds of MB and froze the game on
		// opening and on every step of a resize
		built = new bool[4, num];
	}

	private bool[,] built = new bool[4, 0];

	private int[] firstShown = new int[0];

	private int[] lastShown = new int[0];

	/// <summary>Per container: where its textures start (pixels below the grid's top, as drawn).</summary>
	private int[] tops = new int[0];

	private const int Edges = 0, Thick = 1, Square = 2, Plain = 3;

	/// <summary>The container's texture of that kind, drawn now if it hasn't been yet.</summary>
	private LoadedTexture Texture(int kind, int i)
	{
		LoadedTexture[] set = kind switch { Edges => textures, Thick => thick, Square => square, _ => plain };
		if (i < 0 || i >= set.Length || i >= built.GetLength(1) || SlotBounds.Length == 0)
		{
			return null;
		}
		if (!built[kind, i])
		{
			built[kind, i] = true;
			int a = firstShown[i];
			int b = lastShown[i];
			int[] owner = slotOwner;
			if (a < 0 || owner == null)
			{
				return set[i];
			}
			if (tops.Length != set.Length)
			{
				tops = new int[set.Length];
			}
			ElementBounds first = SlotBounds[0];
			double stepY = first.fixedHeight + unscaledSlotPadding;
			double Px(double v) => Math.Round(GuiElement.scaled(v)) + 4.0;
			// its rows, with room for the line in the gap above and below
			int top = Math.Max(0, (int)Px(first.fixedY + a / cols * stepY - unscaledSlotPadding) - 8);
			int bottom = Math.Min((int)Bounds.InnerHeight + 8, (int)Px(first.fixedY + (b / cols + 1) * stepY) + 8);
			tops[i] = top;
			int width = (int)Bounds.InnerWidth + 8;
			int height = Math.Max(1, bottom - top);
			int container = i;
			Action<Context> draw = kind switch
			{
				Edges => ctx => DrawEdges(ctx, container, a, b, owner),
				Thick => ctx => DrawOutline(ctx, a, b, wide: true),
				Plain => ctx => DrawOutline(ctx, a, b, wide: false, lineWidth: Math.Max(1.0, Math.Round(GuiElement.scaled(2.0)))),
				_ => ctx => DrawSquare(ctx, container, a, b, owner),
			};
			Icons.MakeTexture(ref set[i], ctx =>
			{
				ctx.Translate(0.0, -top);
				draw(ctx);
			}, width, height, sharp: kind != Thick && kind != Plain);
		}
		return set[i];
	}

	/// <summary>
	/// The container's outline for "all outlines": thick lines down the middle of the gaps around its slots. An outer
	/// edge, or one shared with a container of the same color, is solid; one shared with a different color is split
	/// lengthwise, each container filling its own side, with a dark thread between (each tinted with its own color).
	/// </summary>
	private void DrawEdges(Context context, int container, int start, int end, int[] owner)
	{
		int n = owner.Length;
		if (start < 0 || end < 0 || start >= n)
		{
			return;
		}
		end = Math.Min(end, n - 1);
		ElementBounds first = SlotBounds[0];
		double slotW = first.fixedWidth;
		double slotH = first.fixedHeight;
		double stepX = slotW + unscaledSlotPadding;
		double stepY = slotH + unscaledSlotPadding;
		double Px(double v) => Math.Round(GuiElement.scaled(v)) + 4.0;
		// The gap before column c / row r, in whole pixels, and a whole-pixel point in its middle where one
		// container's piece ends and the next one's begins: pieces are filled rectangles that meet exactly there,
		// with no soft (antialiased) edge between two colors
		double GX0(int c) => Px(first.fixedX + c * stepX - unscaledSlotPadding);
		double GX1(int c) => Px(first.fixedX + c * stepX);
		double GY0(int r) => Px(first.fixedY + r * stepY - unscaledSlotPadding);
		double GY1(int r) => Px(first.fixedY + r * stepY);
		double SX(int c) => GX0(c) + Math.Floor((GX1(c) - GX0(c)) / 2.0);
		double SY(int r) => GY0(r) + Math.Floor((GY1(r) - GY0(r)) / 2.0);
		int Owner(int k) => (k >= 0 && k < n) ? owner[k] : -1;
		// only edges with no slot on the other side: between containers the slot tint shows whose slot is whose
		var horizontal = new System.Collections.Generic.HashSet<(int c, int r)>();
		var vertical = new System.Collections.Generic.HashSet<(int c, int r)>();
		for (int k = start; k <= end; k++)
		{
			int r = k / cols;
			int c = k % cols;
			if (Owner(k - cols) < 0)
			{
				horizontal.Add((c, r));
			}
			if (Owner(k + cols) < 0)
			{
				horizontal.Add((c, r + 1));
			}
			if (c == 0 || Owner(k - 1) < 0)
			{
				vertical.Add((c, r));
			}
			if (c == cols - 1 || Owner(k + 1) < 0)
			{
				vertical.Add((c + 1, r));
			}
		}
		context.Operator = Operator.Source;
		context.Antialias = Antialias.None;
		context.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
		context.NewPath();
		// a horizontal piece along row line r over column c; a vertical one along column line c over row r
		foreach (var (c, r) in horizontal)
		{
			context.Rectangle(SX(c), GY0(r), SX(c + 1) - SX(c), GY1(r) - GY0(r));
		}
		foreach (var (c, r) in vertical)
		{
			context.Rectangle(GX0(c), SY(r), GX1(c) - GX0(c), SY(r + 1) - SY(r));
		}
		// a corner of this container (a horizontal and a vertical piece meeting): fill the whole gap crossing
		foreach (var (c, r) in vertical)
		{
			foreach (int rr in new int[2] { r, r + 1 })
			{
				if (horizontal.Contains((c, rr)) || horizontal.Contains((c - 1, rr)))
				{
					context.Rectangle(GX0(c), GY0(rr), GX1(c) - GX0(c), GY1(rr) - GY0(rr));
				}
			}
		}
		context.Fill();
	}

	/// <summary>
	/// The hovered container among all outlines: every gap around its slots filled whole, in whole pixels, square
	/// corners. It covers the neighbours' edges next to it, with no soft edge or seam against them.
	/// </summary>
	private void DrawSquare(Context context, int container, int start, int end, int[] owner)
	{
		int n = owner.Length;
		if (start < 0 || end < 0 || start >= n)
		{
			return;
		}
		end = Math.Min(end, n - 1);
		ElementBounds first = SlotBounds[0];
		double stepX = first.fixedWidth + unscaledSlotPadding;
		double stepY = first.fixedHeight + unscaledSlotPadding;
		double Px(double v) => Math.Round(GuiElement.scaled(v)) + 4.0;
		double GX0(int c) => Px(first.fixedX + c * stepX - unscaledSlotPadding);
		double GX1(int c) => Px(first.fixedX + c * stepX);
		double GY0(int r) => Px(first.fixedY + r * stepY - unscaledSlotPadding);
		double GY1(int r) => Px(first.fixedY + r * stepY);
		bool Mine(int k) => k >= start && k <= end;
		context.Operator = Operator.Source;
		context.Antialias = Antialias.None;
		context.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
		context.NewPath();
		for (int k = start; k <= end; k++)
		{
			int r = k / cols;
			int c = k % cols;
			if (!Mine(k - cols))
			{
				context.Rectangle(GX0(c), GY0(r), GX1(c + 1) - GX0(c), GY1(r) - GY0(r));
			}
			if (!Mine(k + cols))
			{
				context.Rectangle(GX0(c), GY0(r + 1), GX1(c + 1) - GX0(c), GY1(r + 1) - GY0(r + 1));
			}
			if (c == 0 || !Mine(k - 1))
			{
				context.Rectangle(GX0(c), GY0(r), GX1(c) - GX0(c), GY1(r + 1) - GY0(r));
			}
			if (c == cols - 1 || !Mine(k + 1))
			{
				context.Rectangle(GX0(c + 1), GY0(r), GX1(c + 1) - GX0(c + 1), GY1(r + 1) - GY0(r));
			}
		}
		context.Fill();
	}

	/// <summary>The container's slots filled white, tinted with its color under the items ("all outlines").</summary>
	private void DrawFill(Context context, int start, int end, int shown)
	{
		if (start < 0 || end < 0 || start >= shown)
		{
			return;
		}
		end = Math.Min(end, shown - 1);
		ElementBounds first = SlotBounds[0];
		double stepX = first.fixedWidth + unscaledSlotPadding;
		double stepY = first.fixedHeight + unscaledSlotPadding;
		double Px(double v) => Math.Round(GuiElement.scaled(v)) + 4.0;
		for (int k = start; k <= end; k++)
		{
			double x = first.fixedX + k % cols * stepX;
			double y = first.fixedY + k / cols * stepY;
			context.Rectangle(Px(x), Px(y), Px(x + first.fixedWidth) - Px(x), Px(y + first.fixedHeight) - Px(y));
		}
		context.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
		context.Fill();
	}

	private static void Stroke(Context context, System.Collections.Generic.List<(double x1, double y1, double x2, double y2)> edges)
	{
		if (edges.Count == 0)
		{
			return;
		}
		context.NewPath();
		foreach (var (x1, y1, x2, y2) in edges)
		{
			context.MoveTo(x1, y1);
			context.LineTo(x2, y2);
		}
		context.Stroke();
	}

	private void DrawOutline(Context context, int start, int end, bool wide, bool rounded = true, double lineWidth = 0.0)
	{
		int num3 = SlotBounds.Length;
		if (start < 0 || end < 0 || start >= num3 || end >= num3)
		{
			return;
		}
		// The outline runs in the gap around the container's slots, but only in the half of the gap on its own
		// side: where two containers meet, their lines lie side by side instead of on top of each other
		ElementBounds first = SlotBounds[0];
		double slotW = first.fixedWidth;
		double slotH = first.fixedHeight;
		double stepX = slotW + unscaledSlotPadding;
		double stepY = slotH + unscaledSlotPadding;
		// Whole screen pixels: slot edges are rounded, the line is half the gap (whole pixels too) and sits right
		// against the slot edge, so it is sharp and never shares a pixel with the neighbour's line
		double Px(double v) => Math.Round(GuiElement.scaled(v)) + 4.0;
		double gap = Px(stepX) - Px(slotW);
		// wide: the whole gap, for a single container on its own (nothing next to it is outlined)
		// lineWidth: a set width (the plain outline)
		double width = lineWidth > 0.0 ? lineWidth : (wide ? Math.Max(2.0, gap) : Math.Max(1.0, Math.Floor(gap / 2.0)));
		double offset = width / 2.0;
		double L(int c) => Px(first.fixedX + c * stepX) - offset;
		double R(int c) => Px(first.fixedX + c * stepX + slotW) + offset;
		double T(int r) => Px(first.fixedY + r * stepY) - offset;
		double B(int r) => Px(first.fixedY + r * stepY + slotH) + offset;
		int r0 = start / cols;
		int c0 = start % cols;
		int r1 = end / cols;
		int c1 = end % cols;
		int last = Math.Min(cols, num3) - 1;
		double radius = rounded ? 1.5 * width : 0.0;
		context.NewPath();
		if (r0 == r1)
		{
			RoundedPolygon(context, radius, (L(c0), T(r0)), (R(c1), T(r0)), (R(c1), B(r0)), (L(c0), B(r0)));
		}
		else if (r1 == r0 + 1 && c1 < c0)
		{
			// the two pieces don't touch: two boxes
			RoundedPolygon(context, radius, (L(c0), T(r0)), (R(last), T(r0)), (R(last), B(r0)), (L(c0), B(r0)));
			RoundedPolygon(context, radius, (L(0), T(r1)), (R(c1), T(r1)), (R(c1), B(r1)), (L(0), B(r1)));
		}
		else
		{
			var points = new System.Collections.Generic.List<(double, double)> { (L(c0), T(r0)), (R(last), T(r0)) };
			if (c1 == last)
			{
				points.Add((R(last), B(r1)));
			}
			else
			{
				points.Add((R(last), B(r1 - 1)));
				points.Add((R(c1), B(r1 - 1)));
				points.Add((R(c1), B(r1)));
			}
			points.Add((L(0), B(r1)));
			if (c0 > 0)
			{
				points.Add((L(0), T(r0 + 1)));
				points.Add((L(c0), T(r0 + 1)));
			}
			RoundedPolygon(context, radius, points.ToArray());
		}
		context.Operator = Operator.Source;
		// square corners lie on whole pixels: no soft edge (it would show as a faint line against the neighbour)
		context.Antialias = rounded ? Antialias.Gray : Antialias.None;
		context.LineJoin = LineJoin.Miter;
		context.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
		context.LineWidth = width;
		context.Stroke();
	}

	/// <summary>
	/// A closed polygon (clockwise on screen) with its outer corners rounded off; inner corners stay square,
	/// a rounded one would cut into the neighbouring container's line.
	/// </summary>
	private static void RoundedPolygon(Context context, double radius, params (double x, double y)[] p)
	{
		int n = p.Length;
		if (radius <= 0.0)
		{
			// square corners: a plain polygon (a zero-size corner curve makes the stroke stick out past the corner)
			context.MoveTo(p[0].x, p[0].y);
			for (int i = 1; i < n; i++)
			{
				context.LineTo(p[i].x, p[i].y);
			}
			context.ClosePath();
			return;
		}
		for (int i = 0; i < n; i++)
		{
			var prev = p[(i + n - 1) % n];
			var cur = p[i];
			var next = p[(i + 1) % n];
			double inLen = Math.Max(Math.Abs(cur.x - prev.x), Math.Abs(cur.y - prev.y));
			double outLen = Math.Max(Math.Abs(next.x - cur.x), Math.Abs(next.y - cur.y));
			// a right turn (clockwise) is an outer corner
			bool outer = (cur.x - prev.x) * (next.y - cur.y) - (cur.y - prev.y) * (next.x - cur.x) > 0;
			double r = outer ? Math.Min(radius, Math.Min(inLen, outLen) / 2.0) : 0.0;
			// points on the two edges, r away from the corner
			double ax = cur.x - Math.Sign(cur.x - prev.x) * r;
			double ay = cur.y - Math.Sign(cur.y - prev.y) * r;
			double bx = cur.x + Math.Sign(next.x - cur.x) * r;
			double by = cur.y + Math.Sign(next.y - cur.y) * r;
			if (i == 0)
			{
				context.MoveTo(ax, ay);
			}
			else
			{
				context.LineTo(ax, ay);
			}
			context.CurveTo(cur.x, cur.y, cur.x, cur.y, bx, by);
		}
		context.ClosePath();
	}

	/// <summary>Color per container (RGB); white when not set.</summary>
	public int[] Colors;

	/// <summary>All outlines at once, or only the hovered container's.</summary>
	public bool ShowAll;

	public override void RenderInteractiveElements(float deltaTime)
	{
		// a single container in the merged window gets its outline and tint too, the same as several
		if (!ContainerColors.Enabled)
		{
			SlotTint.Set(this, null);
			base.RenderInteractiveElements(deltaTime);
			// colors off: only a white outline around the hovered container, as before colors existed (a window of one
			// container needs none)
			if (highlight >= 0 && highlight < boundaries.Length && boundaries.Length > 1)
			{
				RenderOutline(Plain, highlight, ColorOf(highlight), 0.8f);
			}
			return;
		}
		bool hovered = highlight >= 0 && highlight < boundaries.Length;
		// slot tint: shows whose slot is whose; the hovered container's stays, the others fade. SlotTint draws it
		// right after each slot's background, under the item, so the items keep their colors
		int[] slotOwner = this.slotOwner;
		int lit = highlight;
		if (ShowAll && slotOwner != null)
		{
			SlotTint.Set(this, k => (k < slotOwner.Length) ? ContainerColors.Tint(ColorOf(slotOwner[k]), (hovered && slotOwner[k] != lit) ? 0.12f : 0.3f) : null);
		}
		else
		{
			SlotTint.Set(this, null);
		}
		base.RenderInteractiveElements(deltaTime);
		if (ShowAll)
		{
			// outer edges in each container's color; the hovered one fully outlined on top, the others dimmed
			for (int i = 0; i < textures.Length; i++)
			{
				if (i != highlight)
				{
					RenderOutline(Edges, i, ColorOf(i), hovered ? 0.35f : 1f);
				}
			}
			if (hovered)
			{
				RenderOutline(Square, highlight, ColorOf(highlight), 1f);
			}
		}
		else if (hovered)
		{
			// only the hovered container: a thick outline in its color (white unless one was picked)
			RenderOutline(Thick, highlight, ColorOf(highlight), 0.9f);
		}
	}

	private int ColorOf(int i)
	{
		return ContainerColors.OutlineColor(Colors, i);
	}

	private void RenderOutline(int kind, int i, int rgb, float alpha, float z = 50f)
	{
		LoadedTexture texture = Texture(kind, i);
		if (texture == null || texture.TextureId == 0)
		{
			return;
		}
		// pixel for pixel: at the texture's own size and a whole-pixel position, so it isn't resampled (resampling
		// softens the ends of the pieces, and two pieces meeting end to end show a faint break)
		api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Math.Round(Bounds.renderX) - 4.0, Math.Round(Bounds.renderY) - 4.0 + tops[i], texture.Width, texture.Height, z, ContainerColors.Tint(rgb, alpha));
	}

	public override void Dispose()
	{
		base.Dispose();
		DisposeTextures();
	}

	private void DisposeTextures()
	{
		foreach (LoadedTexture texture in textures.Concat(thick).Concat(square).Concat(plain).Concat(fills))
		{
			texture.Dispose();
		}
	}
}
