using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

/// <summary>Color wheel: the angle is the hue, the distance from the center the saturation. Brightness is set outside.</summary>
public class GuiElementColorWheel : GuiElement
{
	public double H;

	public double S;

	public double V = 1.0;

	private readonly Action onChange;

	private LoadedTexture tex;

	private bool dragging;

	public GuiElementColorWheel(ICoreClientAPI capi, ElementBounds bounds, Action onChange)
		: base(capi, bounds)
	{
		this.onChange = onChange;
		tex = new LoadedTexture(capi);
	}

	public override void ComposeElements(Context ctx, ImageSurface surface)
	{
		Bounds.CalcWorldBounds();
		Redraw();
	}

	public void Redraw()
	{
		int size = Math.Max(8, (int)Bounds.InnerWidth);
		int stride = size * 4;
		byte[] data = new byte[stride * size];
		double r = size / 2.0;
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				double dx = x + 0.5 - r;
				double dy = y + 0.5 - r;
				double d = Math.Sqrt(dx * dx + dy * dy);
				if (d > r)
				{
					continue;
				}
				double h = (Math.Atan2(dy, dx) / (2.0 * Math.PI) + 1.0) % 1.0;
				Hsv(h, Math.Min(1.0, d / r), V, out double cr, out double cg, out double cb);
				// 1 px soft edge
				double a = Math.Clamp(r - d, 0.0, 1.0);
				int o = y * stride + x * 4;
				data[o] = (byte)(cb * 255.0 * a);
				data[o + 1] = (byte)(cg * 255.0 * a);
				data[o + 2] = (byte)(cr * 255.0 * a);
				data[o + 3] = (byte)(255.0 * a);
			}
		}
		using ImageSurface img = new ImageSurface(data, Format.Argb32, size, size, stride);
		using (Context c = new Context(img))
		{
			// marker of the picked color
			double mx = r + Math.Cos(H * 2.0 * Math.PI) * S * r;
			double my = r + Math.Sin(H * 2.0 * Math.PI) * S * r;
			c.LineWidth = 2.0;
			c.SetSourceRGBA(0.0, 0.0, 0.0, 1.0);
			c.Arc(mx, my, 6.0, 0.0, 2.0 * Math.PI);
			c.Stroke();
			c.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
			c.Arc(mx, my, 4.0, 0.0, 2.0 * Math.PI);
			c.Stroke();
		}
		generateTexture(img, ref tex);
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		if (tex.TextureId != 0)
		{
			api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, Bounds.renderX, Bounds.renderY, tex.Width, tex.Height);
		}
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		base.OnMouseDownOnElement(api, args);
		dragging = true;
		Pick(args.X, args.Y);
		args.Handled = true;
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		if (dragging)
		{
			Pick(args.X, args.Y);
		}
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		dragging = false;
		base.OnMouseUp(api, args);
	}

	private void Pick(int mouseX, int mouseY)
	{
		double r = Bounds.InnerWidth / 2.0;
		double dx = mouseX - (Bounds.absX + Bounds.absPaddingX + r);
		double dy = mouseY - (Bounds.absY + Bounds.absPaddingY + r);
		H = (Math.Atan2(dy, dx) / (2.0 * Math.PI) + 1.0) % 1.0;
		S = Math.Min(1.0, Math.Sqrt(dx * dx + dy * dy) / r);
		Redraw();
		onChange?.Invoke();
	}

	public override void Dispose()
	{
		base.Dispose();
		tex.Dispose();
	}

	public static void Hsv(double h, double s, double v, out double r, out double g, out double b)
	{
		double i = Math.Floor(h * 6.0);
		double f = h * 6.0 - i;
		double p = v * (1.0 - s);
		double q = v * (1.0 - f * s);
		double t = v * (1.0 - (1.0 - f) * s);
		switch ((int)i % 6)
		{
		case 0: r = v; g = t; b = p; break;
		case 1: r = q; g = v; b = p; break;
		case 2: r = p; g = v; b = t; break;
		case 3: r = p; g = q; b = v; break;
		case 4: r = t; g = p; b = v; break;
		default: r = v; g = p; b = q; break;
		}
	}

	public static void ToHsv(double r, double g, double b, out double h, out double s, out double v)
	{
		double max = Math.Max(r, Math.Max(g, b));
		double min = Math.Min(r, Math.Min(g, b));
		v = max;
		double d = max - min;
		s = (max <= 0.0) ? 0.0 : (d / max);
		if (d <= 0.0)
		{
			h = 0.0;
			return;
		}
		if (max == r)
		{
			h = ((g - b) / d + 6.0) % 6.0;
		}
		else if (max == g)
		{
			h = (b - r) / d + 2.0;
		}
		else
		{
			h = (r - g) / d + 4.0;
		}
		h /= 6.0;
	}
}

/// <summary>Vertical brightness bar beside the wheel: the picked hue from full brightness (top) down to black.</summary>
public class GuiElementValueBar : GuiElement
{
	public double H;

	public double S;

	public double V = 1.0;

	private readonly Action onChange;

	private LoadedTexture tex;

	private bool dragging;

	public GuiElementValueBar(ICoreClientAPI capi, ElementBounds bounds, Action onChange)
		: base(capi, bounds)
	{
		this.onChange = onChange;
		tex = new LoadedTexture(capi);
	}

	public override void ComposeElements(Context ctx, ImageSurface surface)
	{
		Bounds.CalcWorldBounds();
		Redraw();
	}

	public void Redraw()
	{
		int w = Math.Max(4, (int)Bounds.InnerWidth);
		int h = Math.Max(8, (int)Bounds.InnerHeight);
		double knob = Math.Max(2.0, GuiElement.scaled(3.0));
		using ImageSurface img = new ImageSurface(Format.Argb32, w, h);
		using (Context c = new Context(img))
		{
			double inset = knob;
			GuiElementColorWheel.Hsv(H, S, 1.0, out double r, out double g, out double b);
			using (LinearGradient gradient = new LinearGradient(0.0, inset, 0.0, h - inset))
			{
				gradient.AddColorStop(0.0, new Color(r, g, b, 1.0));
				gradient.AddColorStop(1.0, new Color(0.0, 0.0, 0.0, 1.0));
				GuiElement.RoundRectangle(c, inset, inset, w - 2.0 * inset, h - 2.0 * inset, (w - 2.0 * inset) / 4.0);
				c.SetSource(gradient);
				c.FillPreserve();
			}
			c.LineWidth = 1.0;
			c.SetSourceRGBA(0.0, 0.0, 0.0, 0.6);
			c.Stroke();
			// the marker: a white bar with a dark rim across the whole width
			double y = inset + (1.0 - V) * (h - 2.0 * inset);
			GuiElement.RoundRectangle(c, 1.0, y - knob / 2.0 - 1.0, w - 2.0, knob + 2.0, (knob + 2.0) / 2.0);
			c.SetSourceRGBA(0.0, 0.0, 0.0, 1.0);
			c.Fill();
			GuiElement.RoundRectangle(c, 2.0, y - knob / 2.0, w - 4.0, knob, knob / 2.0);
			c.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
			c.Fill();
		}
		generateTexture(img, ref tex);
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		if (tex.TextureId != 0)
		{
			api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, Bounds.renderX, Bounds.renderY, tex.Width, tex.Height);
		}
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		base.OnMouseDownOnElement(api, args);
		dragging = true;
		Pick(args.Y);
		args.Handled = true;
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		if (dragging)
		{
			Pick(args.Y);
		}
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		dragging = false;
		base.OnMouseUp(api, args);
	}

	private void Pick(int mouseY)
	{
		double inset = Math.Max(2.0, GuiElement.scaled(3.0));
		double top = Bounds.absY + Bounds.absPaddingY + inset;
		double height = Math.Max(1.0, Bounds.InnerHeight - 2.0 * inset);
		V = 1.0 - Math.Clamp((mouseY - top) / height, 0.0, 1.0);
		Redraw();
		onChange?.Invoke();
	}

	public override void Dispose()
	{
		base.Dispose();
		tex.Dispose();
	}
}

/// <summary>A white icon drawn over a button (the button below takes the clicks).</summary>
public class GuiElementIconOverlay : GuiElement
{
	private readonly Action<Context, double, double, double> draw;

	private LoadedTexture tex;

	public GuiElementIconOverlay(ICoreClientAPI capi, ElementBounds bounds, Action<Context, double, double, double> draw)
		: base(capi, bounds)
	{
		this.draw = draw;
		tex = new LoadedTexture(capi);
	}

	public override void ComposeElements(Context ctx, ImageSurface surface)
	{
		Bounds.CalcWorldBounds();
		int size = Math.Max(4, (int)Math.Min(Bounds.InnerWidth, Bounds.InnerHeight));
		using ImageSurface img = new ImageSurface(Format.Argb32, size, size);
		using (Context c = new Context(img))
		{
			c.SetSourceRGBA(GuiStyle.DialogDefaultTextColor);
			draw(c, 0.0, 0.0, size);
		}
		generateTexture(img, ref tex);
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		if (tex.TextureId != 0)
		{
			api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, Bounds.renderX, Bounds.renderY, tex.Width, tex.Height);
		}
	}

	public override void Dispose()
	{
		base.Dispose();
		tex.Dispose();
	}

	/// <summary>Counter-clockwise arrow (↺): back to the default (the same icon as in Auto Chisel).</summary>
	public static void DrawReset(Context ctx, double x, double y, double s)
	{
		double cx = x + s / 2.0;
		double cy = y + s / 2.0;
		double r = s * 0.34;
		// ring from the top-left going clockwise almost all the way round; the arrowhead at the start points back
		double a0 = -Math.PI / 2.0 - 0.55;
		double a1 = a0 + Math.PI * 2.0 - 0.95;
		ctx.NewPath();
		ctx.LineWidth = Math.Max(1.5, s * 0.13);
		ctx.LineCap = LineCap.Round;
		ctx.Arc(cx, cy, r, a0, a1);
		ctx.Stroke();
		double ex = cx + Math.Cos(a0) * r;
		double ey = cy + Math.Sin(a0) * r;
		double tx = Math.Sin(a0);
		double ty = 0.0 - Math.Cos(a0);
		double nx = Math.Cos(a0);
		double ny = Math.Sin(a0);
		double head = s * 0.24;
		ctx.NewPath();
		ctx.MoveTo(ex + tx * head, ey + ty * head);
		ctx.LineTo(ex - tx * head * 0.35 + nx * head * 0.8, ey - ty * head * 0.35 + ny * head * 0.8);
		ctx.LineTo(ex - tx * head * 0.35 - nx * head * 0.8, ey - ty * head * 0.35 - ny * head * 0.8);
		ctx.ClosePath();
		ctx.Fill();
	}
}

/// <summary>
/// Picks a container's color: a small wheel for hue and saturation with a brightness bar beside it, one row of
/// Catppuccin swatches, the color as hex text (type your own), a button back to the container's own color.
/// Every change is applied at once.
/// </summary>
public class GuiDialogColorWheel : GuiDialog
{
	private const double WheelSize = 140.0;

	private const double BarWidth = 18.0;

	private const double Gap = 10.0;

	private const double Swatch = 16.0;

	private const double Top = 34.0;

	private const double ContentWidth = WheelSize + Gap + BarWidth;

	private readonly Action<int> onChange;

	private readonly Action<int> onDone;

	private readonly int own;

	private GuiElementColorWheel wheel;

	private GuiElementValueBar bar;

	private int rgb;

	// set while the hex field is filled in from code, so its change event doesn't feed back
	private bool updatingHex;

	public override string ToggleKeyCombinationCode => null;

	public override bool PrefersUngrabbedMouse => false;

	/// <summary>Width of the whole dialog, unscaled (to place it beside the merged window).</summary>
	public static double Width => ContentWidth + 2.0 * GuiStyle.ElementToDialogPadding;

	/// <param name="own">The container's own color (from its model), for the reset button.</param>
	/// <param name="onChange">Every change while picking (to show it at once).</param>
	/// <param name="onDone">The final color, when the dialog closes (to save it).</param>
	public GuiDialogColorWheel(ICoreClientAPI capi, int rgb, int own, double x, double y, Action<int> onChange, Action<int> onDone)
		: base(capi)
	{
		this.onChange = onChange;
		this.onDone = onDone;
		this.rgb = rgb & 0xFFFFFF;
		this.own = own & 0xFFFFFF;
		Compose(x, y);
	}

	private void Compose(double x, double y)
	{
		ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
		bg.BothSizing = ElementSizing.FitToChildren;
		ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.LeftTop).WithFixedAlignmentOffset(x, y);
		wheel = new GuiElementColorWheel(capi, ElementBounds.Fixed(0.0, Top, WheelSize, WheelSize), OnWheel);
		bar = new GuiElementValueBar(capi, ElementBounds.Fixed(WheelSize + Gap, Top, BarWidth, WheelSize), OnBar);
		double swatchY = Top + WheelSize + 10.0;
		// one row across the whole width
		int count = ContainerColors.Palette.Length;
		double swatch = Math.Min(Swatch, Math.Floor((ContentWidth - 5.0 * (count - 1)) / count));
		double rowY = swatchY + swatch + 10.0;
		const double rowH = 26.0;
		const double hexW = 72.0;
		const double resetW = 28.0;
		double okX = hexW + 6.0 + resetW + 6.0;
		int[] argb = Array.ConvertAll(ContainerColors.Palette, c => c | unchecked((int)0xFF000000));
		ElementBounds resetBounds = ElementBounds.Fixed(hexW + 6.0, rowY, resetW, rowH);
		// opens beside its window every time: a place the game kept from "Movable" would win over it
		capi.Gui.SetDialogPosition("inventoryorganizer-colorwheel", null);
		SingleComposer = capi.Gui.CreateCompo("inventoryorganizer-colorwheel", dialog)
			.AddShadedDialogBG(bg)
			.AddDialogTitleBar(Lang.Get("inventoryorganizer:color-title"), () => TryClose())
			.BeginChildElements(bg)
			.AddInteractiveElement(wheel, "wheel")
			.AddInteractiveElement(bar, "value")
			.AddColorListPicker(argb, OnSwatch, ElementBounds.Fixed(0.0, swatchY, swatch, swatch), 10000, "swatches")
			.AddTextInput(ElementBounds.Fixed(0.0, rowY, hexW, rowH), OnHex, CairoFont.TextInput(), "hex")
			.AddSmallButton("", OnReset, resetBounds, EnumButtonStyle.Small, "reset")
			.AddInteractiveElement(new GuiElementIconOverlay(capi, ElementBounds.Fixed(hexW + 6.0 + (resetW - 18.0) / 2.0, rowY + (rowH - 18.0) / 2.0, 18.0, 18.0), GuiElementIconOverlay.DrawReset))
			.AddHoverText(Lang.Get("inventoryorganizer:color-reset"), CairoFont.WhiteSmallText(), 220, resetBounds.FlatCopy())
			.AddSmallButton(Lang.Get("inventoryorganizer:ok"), () => TryClose(), ElementBounds.Fixed(okX, rowY, ContentWidth - okX, rowH), EnumButtonStyle.Small)
			.EndChildElements()
			.Compose();
		ShowColor(rgb, hex: true);
	}

	/// <summary>Moves the wheel, bar, swatch selection (and the hex text) to a color, without reporting it.</summary>
	private void ShowColor(int color, bool hex)
	{
		ToHsv(color, out double h, out double s, out double v);
		wheel.H = bar.H = h;
		wheel.S = bar.S = s;
		wheel.V = bar.V = v;
		if (hex)
		{
			SetHex(Hex(color));
		}
		SingleComposer.ColorListPickerSetValue("swatches", Array.IndexOf(ContainerColors.Palette, color));
		wheel.Redraw();
		bar.Redraw();
	}

	private void OnSwatch(int index)
	{
		if (index < 0 || index >= ContainerColors.Palette.Length)
		{
			return;
		}
		rgb = ContainerColors.Palette[index];
		ShowColor(rgb, hex: true);
		onChange(rgb);
	}

	private bool OnReset()
	{
		rgb = own;
		ShowColor(rgb, hex: true);
		onChange(rgb);
		return true;
	}

	private void OnBar()
	{
		wheel.V = bar.V;
		wheel.Redraw();
		Update();
	}

	private void OnWheel()
	{
		bar.H = wheel.H;
		bar.S = wheel.S;
		bar.Redraw();
		Update();
	}

	private void Update()
	{
		GuiElementColorWheel.Hsv(wheel.H, wheel.S, wheel.V, out double r, out double g, out double b);
		rgb = ((int)Math.Round(r * 255.0) << 16) | ((int)Math.Round(g * 255.0) << 8) | (int)Math.Round(b * 255.0);
		SetHex(Hex(rgb));
		SingleComposer.ColorListPickerSetValue("swatches", Array.IndexOf(ContainerColors.Palette, rgb));
		onChange(rgb);
	}

	/// <summary>Typed by hand: taken as soon as it is a whole color (#rrggbb, rrggbb or #rgb).</summary>
	private void OnHex(string text)
	{
		if (updatingHex || !TryParseHex(text, out int color) || color == rgb)
		{
			return;
		}
		rgb = color;
		ShowColor(rgb, hex: false);
		onChange(rgb);
	}

	private static bool TryParseHex(string text, out int color)
	{
		color = 0;
		string s = (text ?? "").Trim().TrimStart('#');
		if (s.Length == 3)
		{
			s = new string(new char[6] { s[0], s[0], s[1], s[1], s[2], s[2] });
		}
		return s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out color);
	}

	// SetValue(string, bool) returns void in 1.22 and bool in 1.23: called by name so one build runs on both
	private static readonly System.Reflection.MethodInfo setValue = HarmonyLib.AccessTools.Method(typeof(GuiElementEditableTextBase), "SetValue", new[] { typeof(string), typeof(bool) });

	private void SetHex(string text)
	{
		GuiElementTextInput input = SingleComposer?.GetTextInput("hex");
		if (input == null || input.GetText() == text)
		{
			return;
		}
		updatingHex = true;
		try
		{
			setValue?.Invoke(input, new object[] { text, true });
		}
		finally
		{
			updatingHex = false;
		}
	}

	private static void ToHsv(int color, out double h, out double s, out double v)
	{
		GuiElementColorWheel.ToHsv(((color >> 16) & 0xFF) / 255.0, ((color >> 8) & 0xFF) / 255.0, (color & 0xFF) / 255.0, out h, out s, out v);
	}

	private static string Hex(int color)
	{
		return "#" + (color & 0xFFFFFF).ToString("x6");
	}

	public override void OnGuiClosed()
	{
		base.OnGuiClosed();
		onDone(rgb);
		Dispose();
	}
}
