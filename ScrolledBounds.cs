using System;
using Vintagestory.API.Client;

public class ScrolledBounds
{
	private class GuiElementLimitedScrollbar : GuiElementScrollbar
	{
		private readonly ElementBounds limit;

		public GuiElementLimitedScrollbar(ICoreClientAPI capi, Action<float> onScroll, ElementBounds bounds, ElementBounds limit)
			: base(capi, onScroll, bounds)
		{
			this.limit = limit;
		}

		public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
		{
			if (limit.PointInside(api.Input.MouseX, api.Input.MouseY))
			{
				base.OnMouseWheel(api, args);
			}
		}
	}

	private static readonly double padding = GuiElementItemSlotGridBase.unscaledSlotPadding;

	private static readonly double scrollMargin = 10.0 - padding;

	private readonly bool useScroll;

	private readonly bool useInset;

	private readonly double outerWidth;

	private readonly double outerHeight;

	private readonly double viewHeight;

	public readonly ElementBounds Inner;

	public readonly ElementBounds Outer;

	private readonly ElementBounds view;

	private readonly ElementBounds inset;

	private ElementBounds scroll;

	private GuiElementScrollbar scrollbar;

	/// <summary>Extra room left of the view that scrolled content may draw into (set before composing).</summary>
	public double ClipLeft;

	public double Width => outerWidth;

	public double Height => outerHeight;

	public ScrolledBounds(ElementBounds outer, ElementBounds inner, double? insetMargin = null)
		: this(outer.fixedX, outer.fixedY, inner.fixedWidth, inner.fixedHeight, outer.fixedHeight, insetMargin)
	{
	}

	public ScrolledBounds(double x, double y, double innerWidth, double innerHeight, double viewHeight, double? insetMargin = null)
	{
		useScroll = innerHeight > viewHeight;
		view = ElementBounds.Fixed(x, y, innerWidth, viewHeight);
		useInset = insetMargin.HasValue;
		double valueOrDefault = insetMargin.GetValueOrDefault();
		this.viewHeight = viewHeight;
		outerHeight = viewHeight + 2.0 * valueOrDefault;
		inset = view.ForkBoundingParent(valueOrDefault, valueOrDefault, valueOrDefault, valueOrDefault);
		Outer = inset.ForkBoundingParent(0.0, 0.0, useScroll ? 20.0 : 0.0);
		outerWidth = Outer.fixedWidth;
		// scrolled content sits where the view is (inside the inset), not at the Outer's left edge
		Inner = (useScroll ? ElementBounds.Fixed(valueOrDefault, 0.0, innerWidth, innerHeight).WithParent(Outer) : view);
		SetChildren(view, inset, Outer);
	}

	private void SetChildren(params ElementBounds[] bounds)
	{
		for (int i = 0; i < bounds.Length - 1; i++)
		{
			if (bounds[i] != bounds[i + 1])
			{
				bounds[i].ChildBounds.Add(bounds[i + 1]);
			}
		}
	}

	public GuiComposer BeginScroll(GuiComposer composer, string key = null)
	{
		Outer.CalcWorldBounds();
		if (useInset)
		{
			composer.AddInset(inset);
		}
		if (useScroll)
		{
			// a little wider than the view, so the outlines around the edge slots (in the gap outside them) show
			ElementBounds elementBounds = view.CopyOffsetedSibling(-padding - ClipLeft, -padding, 2.0 * padding + ClipLeft, padding - 3.0);
			composer.AddInteractiveElement(Scrollbar(composer.Api), key).BeginClip(elementBounds);
		}
		return composer;
	}

	public GuiComposer EndScroll(GuiComposer composer)
	{
		if (useScroll)
		{
			composer.EndClip();
		}
		return composer;
	}

	public GuiElementScrollbar Scrollbar(ICoreClientAPI api)
	{
		scroll = ElementStdBounds.VerticalScrollbar(inset).WithParent(Outer);
		scrollbar = new GuiElementLimitedScrollbar(api, OnScroll, scroll, Outer);
		return scrollbar;
	}

	/// <param name="y">Scroll position to restore (clamped to the new range).</param>
	public void SetupScrollbar(float y = 0f)
	{
		if (scrollbar == null)
		{
			return;
		}
		float total = (float)(Inner.fixedHeight + padding);
		scrollbar.SetHeights((float)viewHeight, total);
		scrollbar.CurrentYPosition = y;
		// clamps y to the range and moves Inner
		scrollbar.SetNewTotalHeight(total);
	}

	private void OnScroll(float value)
	{
		if (useScroll)
		{
			Inner.fixedY = scrollMargin - (double)value;
			Inner.CalcWorldBounds();
		}
	}
}
