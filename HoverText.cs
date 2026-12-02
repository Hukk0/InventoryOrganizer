using Vintagestory.API.Client;

public class HoverText
{
	private readonly double delay;

	private readonly GuiElementHoverText element;

	private string text;

	private double hoverTime;

	private bool dirty;

	public string Text
	{
		get
		{
			return text;
		}
		set
		{
			if (text != value)
			{
				text = value;
				dirty = true;
			}
		}
	}

	public HoverText(ICoreClientAPI api, string text, double delay = 1.0, int maxWidth = 200)
	{
		this.text = text;
		this.delay = delay;
		ElementBounds bounds = ElementBounds.Fixed(0.0, 0.0, 1.0, 1.0).WithParent(ElementBounds.Empty);
		element = new GuiElementHoverText(api, text, CairoFont.WhiteDetailText(), maxWidth, bounds);
		element.SetAutoDisplay(on: false);
		element.SetVisible(on: true);
		element.SetAutoWidth(on: true);
	}

	public void Render(bool inside, float deltaTime)
	{
		if (inside)
		{
			hoverTime += deltaTime;
		}
		else
		{
			hoverTime = 0.0;
		}
		if (hoverTime >= delay)
		{
			if (dirty)
			{
				element.SetNewText(text);
				dirty = false;
			}
			element.RenderInteractiveElements(deltaTime);
		}
	}

	public void Dispose()
	{
		element.Dispose();
	}
}
