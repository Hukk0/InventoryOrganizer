using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

public static class Icons
{
	private static ICoreClientAPI api;

	private static double[] mainColor = GuiStyle.DialogDefaultTextColor;

	private static readonly double[] shadowColor = new double[4] { 0.0, 0.0, 0.0, 0.3 };

	// Обычные кнопки — золотистая подсветка (как иконки заголовка в Autochisel),
	// красная — только у крестика закрытия, как у ванильного.
	private static readonly double[] hoverColor1 = new double[4] { 0.98, 0.8, 0.4, 1.0 };

	private static readonly double[] hoverColor2 = new double[4] { 0.98, 0.8, 0.4, 0.6 };

	private static readonly double[] closeHoverColor1 = new double[4] { 0.8, 0.0, 0.0, 1.0 };

	private static readonly double[] closeHoverColor2 = new double[4] { 0.8, 0.0, 0.0, 0.6 };

	public static void DrawCloseHover(Context context, Action<Context, double, double, double, double, double[]> icon, Rectangled rect)
	{
		context.Operator = Operator.Source;
		icon(context, rect.X + 1.5, rect.Y + 1.5, rect.Width - 4.0, rect.Height - 4.0, closeHoverColor1);
		icon(context, rect.X + 2.0, rect.Y + 2.0, rect.Width - 4.0, rect.Height - 4.0, closeHoverColor2);
	}

	public static void Setup(ICoreClientAPI api)
	{
		Icons.api = api;
	}

	public static void Draw(Context context, Action<Context, double, double, double, double, double[]> icon, Rectangled rect)
	{
		context.Operator = Operator.Over;
		icon(context, rect.X + 4.0, rect.Y + 4.0, rect.Width - 4.0, rect.Height - 4.0, shadowColor);
		context.Operator = Operator.Source;
		icon(context, rect.X + 2.0, rect.Y + 2.0, rect.Width - 4.0, rect.Height - 4.0, mainColor);
		context.Operator = Operator.Over;
	}

	public static void DrawHover(Context context, Action<Context, double, double, double, double, double[]> icon, Rectangled rect)
	{
		context.Operator = Operator.Source;
		icon(context, rect.X + 1.5, rect.Y + 1.5, rect.Width - 4.0, rect.Height - 4.0, hoverColor1);
		icon(context, rect.X + 2.0, rect.Y + 2.0, rect.Width - 4.0, rect.Height - 4.0, hoverColor2);
	}

	/// <summary>Цвет кнопки, ждущей второго нажатия (как кнопка удаления в Autochisel).</summary>
	private static readonly double[] armedColor = new double[4] { 1.0, 0.55, 0.45, 1.0 };

	/// <summary>Цвет короткой вспышки после выполненного действия.</summary>
	private static readonly double[] doneColor = new double[4] { 0.55, 0.9, 0.45, 1.0 };

	public static void DrawDone(Context context, Action<Context, double, double, double, double, double[]> icon, Rectangled rect)
	{
		context.Operator = Operator.Source;
		icon(context, rect.X + 2.0, rect.Y + 2.0, rect.Width - 4.0, rect.Height - 4.0, doneColor);
		context.Operator = Operator.Over;
	}

	/// <summary>Иконка тем же контуром, что основной проход Draw, но цветом «ждёт подтверждения» — ложится поверх.</summary>
	public static void DrawArmed(Context context, Action<Context, double, double, double, double, double[]> icon, Rectangled rect)
	{
		context.Operator = Operator.Source;
		icon(context, rect.X + 2.0, rect.Y + 2.0, rect.Width - 4.0, rect.Height - 4.0, armedColor);
		context.Operator = Operator.Over;
	}

	public static void MakeContext(int width, int height, out Context context, out ImageSurface surface)
	{
		surface = new ImageSurface(Format.Argb32, width, height);
		context = new Context(surface);
		context.SetSourceRGBA(0.0, 0.0, 0.0, 0.0);
		context.Paint();
		context.Antialias = Antialias.Best;
	}

	public static void MakeTexture(ref LoadedTexture texture, Action<Context> draw, int width, int height, bool white = true, bool sharp = false)
	{
		mainColor = (white ? GuiStyle.DialogDefaultTextColor : GuiStyle.ColorSchematic);
		MakeContext(width, height, out Context context, out ImageSurface surface);
		draw(context);
		CompleteTexture(ref texture, context, surface, sharp);
	}

	public static Pattern CopyFrom(ImageSurface surface, double x, double y)
	{
		float gUIScale = RuntimeEnv.GUIScale;
		SurfacePattern surfacePattern = new SurfacePattern(surface);
		Matrix matrix = surfacePattern.Matrix;
		matrix.Scale(gUIScale, gUIScale);
		matrix.Translate(x, y);
		surfacePattern.Matrix = matrix;
		return surfacePattern;
	}

	/// <param name="sharp">No smoothing when drawn: each texture pixel stays one whole screen pixel, even when the
	/// texture lands a fraction of a pixel off (pixel-exact outlines would otherwise get soft, see-through edges).</param>
	public static void CompleteTexture(ref LoadedTexture texture, Context context, ImageSurface surface, bool sharp = false)
	{
		api.Gui.LoadOrUpdateCairoTexture(surface, linearMag: !sharp, ref texture);
		surface.Dispose();
		context.Dispose();
	}

	public static void MakeTexture(ref LoadedTexture texture, Action<Context, Action<Context, double, double, double, double, double[]>, Rectangled> draw, Action<Context, double, double, double, double, double[]> icon, int size, bool white = true)
	{
		MakeTexture(ref texture, delegate(Context ctx)
		{
			draw(ctx, icon, new Rectangled(0.0, 0.0, size, size));
		}, size, size, white);
	}

	public static void MakeTexture(ref LoadedTexture texture, Action<Context, Action<Context, double, double, double, double, double[]>, Rectangled> draw, Action<Context, double, double, double, double, double[]> icon, int width, int height, bool white = true)
	{
		MakeTexture(ref texture, delegate(Context ctx)
		{
			draw(ctx, icon, new Rectangled(0.0, 0.0, width, height));
		}, width, height, white);
	}

	private static Pattern SetupContext(Context context, double x, double y, double width, double height, double[] color, double iconWidth, double iconHeight)
	{
		Pattern pattern = new SolidPattern(color[0], color[1], color[2], color[3]);
		Matrix matrix = context.Matrix;
		double num = Math.Min(width / iconWidth, height / iconHeight);
		matrix.Translate(x + Math.Max(0.0, (width - iconWidth * num) / 2.0), y + Math.Max(0.0, (height - iconHeight * num) / 2.0));
		matrix.Scale(num, num);
		context.Matrix = matrix;
		context.LineWidth = 20.0;
		context.MiterLimit = 10.0;
		context.LineCap = LineCap.Butt;
		context.LineJoin = LineJoin.Miter;
		context.Tolerance = 0.1;
		context.Antialias = Antialias.Default;
		context.SetSource(pattern);
		return pattern;
	}

	public static void Cross(Context context, double x, double y, double size, double _, double[] color)
	{
		double lineWidth = size / 6.0;
		context.SetSourceRGBA(color);
		api.Gui.Icons.DrawCross(context, x, y, lineWidth, size - 4.0);
	}

	public static void Sort(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 144.0);
		context.NewPath();
		for (int i = 0; i < 3; i++)
		{
			double x2 = 158 - i * 52;
			double y2 = 14 + i * 58;
			context.MoveTo(0.0, y2);
			context.LineTo(x2, y2);
		}
		context.StrokePreserve();
		pattern.Dispose();
		context.Restore();
	}

	public static void Find(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 158.0);
		context.NewPath();
		context.MoveTo(154.0, 154.0);
		context.LineTo(112.0, 112.0);
		context.Arc(56.0, 56.0, 56.0, Math.PI / 4.0, 7.0685834705770345);
		context.StrokePreserve();
		pattern.Dispose();
		context.Restore();
	}

	public static void Merge(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 128.0);
		context.NewPath();
		context.MoveTo(79.0, 0.0);
		context.LineTo(79.0, 128.0);
		context.MoveTo(0.0, 64.0);
		context.LineTo(16.0, 64.0);
		context.MoveTo(142.0, 64.0);
		context.LineTo(158.0, 64.0);
		context.Stroke();
		context.MoveTo(16.0, 23.0);
		context.LineTo(69.0, 64.0);
		context.LineTo(16.0, 105.0);
		context.Fill();
		context.MoveTo(142.0, 23.0);
		context.LineTo(89.0, 64.0);
		context.LineTo(142.0, 105.0);
		context.Fill();
		pattern.Dispose();
		context.Restore();
	}

	public static void Split(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 128.0);
		context.NewPath();
		context.MoveTo(79.0, 0.0);
		context.LineTo(79.0, 128.0);
		context.MoveTo(53.0, 64.0);
		context.LineTo(105.0, 64.0);
		context.Stroke();
		context.MoveTo(53.0, 23.0);
		context.LineTo(0.0, 64.0);
		context.LineTo(53.0, 105.0);
		context.Fill();
		context.MoveTo(105.0, 23.0);
		context.LineTo(168.0, 64.0);
		context.LineTo(105.0, 105.0);
		context.Fill();
		pattern.Dispose();
		context.Restore();
	}

	/// <summary>Пополнить / забрать всё: стрелка вниз в открытый ящик (в инвентарь игрока).</summary>
	public static void Restock(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 158.0);
		context.NewPath();
		context.MoveTo(10.0, 88.0);
		context.LineTo(10.0, 148.0);
		context.LineTo(148.0, 148.0);
		context.LineTo(148.0, 88.0);
		context.MoveTo(79.0, 0.0);
		context.LineTo(79.0, 60.0);
		context.Stroke();
		context.MoveTo(42.0, 56.0);
		context.LineTo(116.0, 56.0);
		context.LineTo(79.0, 112.0);
		context.Fill();
		pattern.Dispose();
		context.Restore();
	}

	/// <summary>Быстро сложить: стрелка вверх из открытого ящика (из инвентаря в окно).</summary>
	public static void QuickStack(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 158.0);
		context.NewPath();
		context.MoveTo(10.0, 88.0);
		context.LineTo(10.0, 148.0);
		context.LineTo(148.0, 148.0);
		context.LineTo(148.0, 88.0);
		context.MoveTo(79.0, 50.0);
		context.LineTo(79.0, 124.0);
		context.Stroke();
		context.MoveTo(42.0, 56.0);
		context.LineTo(116.0, 56.0);
		context.LineTo(79.0, 0.0);
		context.Fill();
		pattern.Dispose();
		context.Restore();
	}

	/// <summary>Container outlines: two overlapping frames.</summary>
	public static void Outlines(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 158.0, 158.0);
		context.LineWidth = 18.0;
		context.NewPath();
		context.Rectangle(9.0, 9.0, 90.0, 90.0);
		context.Rectangle(59.0, 59.0, 90.0, 90.0);
		context.Stroke();
		pattern.Dispose();
		context.Restore();
	}

	public static void Divider(Context context, double x, double y, double width, double height, double[] color)
	{
		context.Save();
		Pattern pattern = SetupContext(context, x, y, width, height, color, 1000.0, 100.0);
		context.LineWidth = 16.0;
		context.NewPath();
		context.MoveTo(10.0, 10.0);
		context.LineTo(30.0, 50.0);
		context.LineTo(10.0, 90.0);
		context.MoveTo(30.0, 50.0);
		context.LineTo(970.0, 50.0);
		context.LineTo(990.0, 10.0);
		context.MoveTo(970.0, 50.0);
		context.LineTo(990.0, 90.0);
		context.Stroke();
		pattern.Dispose();
		context.Restore();
	}
}
