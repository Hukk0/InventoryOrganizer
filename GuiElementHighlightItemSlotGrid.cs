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

	private readonly LoadedTexture[] textures;

	private readonly OrderedDictionary<int, ItemSlot> rendered;

	private int highlight = -1;

	public GuiElementHighlightItemSlotGrid(ICoreClientAPI capi, IInventory inventory, Action<object> SendPacketHandler, int cols, ElementBounds bounds, int[] boundaries)
		: base(capi, inventory, SendPacketHandler, cols, null, bounds)
	{
		this.boundaries = boundaries;
		textures = boundaries.Select((int _) => new LoadedTexture(capi)).ToArray();
		Traverse traverse = Traverse.Create(this);
		traverse.Field<bool>("isLastSlotGridInComposite").Value = true;
		rendered = traverse.Field<OrderedDictionary<int, ItemSlot>>("renderedSlots").Value;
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
		int width = (int)Bounds.InnerWidth + 8;
		int height = (int)Bounds.InnerHeight + 8;
		int start = 0;
		int nRendered = 0;
		int i = 0;
		for (int num = boundaries.Length; i < num; i++)
		{
			int next = ((i < num - 1) ? boundaries[i + 1] : inventory.Count);
			Icons.MakeTexture(ref textures[i], delegate(Context ctx)
			{
				DrawOutline(ctx, start, next - 1, ref nRendered);
			}, width, height);
			start = next;
		}
	}

	private void DrawOutline(Context context, int start, int end, ref int nRendered)
	{
		int num = -1;
		int num2 = -1;
		for (int i = start; i <= end; i++)
		{
			if (rendered.ContainsKey(i))
			{
				if (num < 0 && i >= start)
				{
					num = nRendered;
				}
				num2 = nRendered;
				nRendered++;
			}
		}
		start = num;
		end = num2;
		int num3 = SlotBounds.Length;
		if (start < 0 || end < 0 || start >= num3 || end >= num3)
		{
			return;
		}
		ElementBounds elementBounds = SlotBounds[start];
		ElementBounds elementBounds2 = SlotBounds[end];
		ElementBounds elementBounds3 = SlotBounds[(end < cols) ? end : (cols - 1)];
		double num4 = GuiElement.scaled(elementBounds.fixedX - 1.0) + 4.0;
		double num5 = GuiElement.scaled(elementBounds.fixedY - 1.0) + 4.0;
		double num6 = GuiElement.scaled(elementBounds2.fixedX + elementBounds2.fixedWidth + 1.0) + 4.0;
		double num7 = GuiElement.scaled(elementBounds2.fixedY + elementBounds2.fixedHeight + 1.0) + 4.0;
		double num8 = GuiElement.scaled(elementBounds3.fixedX + elementBounds3.fixedWidth + 1.0) + 4.0;
		double num9 = GuiElement.scaled(-1.0) + 4.0;
		double num10 = GuiElement.scaled(elementBounds.fixedHeight + 2.0);
		double num11 = GuiElement.scaled(4.0);
		if (num7 - num5 < 1.1 * num10)
		{
			GuiElement.RoundRectangle(context, num4, num5, num6 - num4, num7 - num5, num11);
		}
		else
		{
			double num12 = Math.PI / 2.0;
			context.NewPath();
			context.Arc(num4 + num11, num5 + num11, num11, -2.0 * num12, -1.0 * num12);
			context.Arc(num8 - num11, num5 + num11, num11, -1.0 * num12, 0.0);
			if (num8 - num6 < 0.1 * num10)
			{
				context.Arc(num6 - num11, num7 - num11, num11, 0.0, 1.0 * num12);
			}
			else
			{
				context.Arc(num8 - num11, num7 - num10 - num11, num11, 0.0, 1.0 * num12);
				context.ArcNegative(num6 + num11, num7 - num10 + num11, num11, -1.0 * num12, -2.0 * num12);
				context.Arc(num6 - num11, num7 - num11, num11, 0.0, 1.0 * num12);
			}
			context.Arc(num9 + num11, num7 - num11, num11, 1.0 * num12, 2.0 * num12);
			if (num4 > 0.1 * num10)
			{
				context.Arc(num9 + num11, num5 + num10 + num11, num11, 2.0 * num12, 3.0 * num12);
				context.ArcNegative(num4 - num11, num5 + num10 - num11, num11, 1.0 * num12, 0.0);
			}
			context.ClosePath();
		}
		context.SetSourceRGBA(new double[4] { 1.0, 1.0, 1.0, 0.8 });
		context.LineWidth = GuiElement.scaled(2.0);
		context.Operator = Operator.Source;
		context.Stroke();
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		base.RenderInteractiveElements(deltaTime);
		if (highlight >= 0 && highlight < boundaries.Length && boundaries.Length > 1)
		{
			api.Render.Render2DTexturePremultipliedAlpha(textures[highlight].TextureId, Bounds.renderX - 4.0, Bounds.renderY - 4.0, Bounds.OuterWidth + 8.0, Bounds.OuterHeight + 8.0);
		}
	}

	public override void Dispose()
	{
		base.Dispose();
		DisposeTextures();
	}

	private void DisposeTextures()
	{
		LoadedTexture[] array = textures;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Dispose();
		}
	}
}
