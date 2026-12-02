using System;

/// <summary>
/// Строит метку закреплённого слота по форме самого слота: берёт альфу текстуры слота
/// (как её нарисовала игра или мод интерфейса — DarkUI и т.п.), находит край формы и закрашивает
/// полосу заданной ширины вдоль верхнего края — черточку посередине, только на прямом участке
/// (скругления углов не захватывает). Ничего не знает о теме интерфейса.
/// Без зависимостей от игры.
/// </summary>
public static class SlotCornerMask
{
	/// <param name="alpha">альфа текстуры слота, построчно сверху вниз, width*height</param>
	/// <param name="band">ширина полосы вдоль края, px</param>
	/// <param name="length">длина черточки, px</param>
	/// <param name="rgb">цвет 0..1</param>
	/// <returns>BGRA с предумноженной альфой (формат Cairo ARGB32), stride = width*4</returns>
	public static byte[] Build(byte[] alpha, int width, int height, double band, double length, double[] rgb)
	{
		byte[] result = new byte[width * height * 4];
		bool Inside(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && alpha[y * width + x] >= 128;
		// рамка формы — по непрозрачным пикселям
		int minX = width, minY = height, maxX = -1;
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				if (Inside(x, y))
				{
					minX = Math.Min(minX, x);
					minY = Math.Min(minY, y);
					maxX = Math.Max(maxX, x);
				}
			}
		}
		if (maxX < 0)
		{
			return result;
		}
		// прямой участок верхнего края — непрозрачные пиксели самой верхней строки формы
		int topMinX = maxX, topMaxX = minX;
		for (int x = minX; x <= maxX; x++)
		{
			if (Inside(x, minY))
			{
				topMinX = Math.Min(topMinX, x);
				topMaxX = Math.Max(topMaxX, x);
			}
		}
		double center = (minX + maxX + 1) / 2.0;
		int r = (int)Math.Ceiling(band) + 2;
		for (int y = minY; y < height && y - minY < band + 2; y++)
		{
			for (int x = topMinX; x <= topMaxX; x++)
			{
				if (Math.Abs(x + 0.5 - center) > length / 2)
				{
					continue;
				}
				byte a = alpha[y * width + x];
				double cover;
				if (a >= 128)
				{
					// расстояние до ближайшего пикселя снаружи формы
					double best = double.MaxValue;
					for (int dy = -r; dy <= r; dy++)
					{
						for (int dx = -r; dx <= r; dx++)
						{
							if (!Inside(x + dx, y + dy))
							{
								best = Math.Min(best, Math.Sqrt(dx * dx + dy * dy));
							}
						}
					}
					// край формы проходит примерно в полпикселе от центра соседнего внешнего пикселя
					cover = Math.Clamp(band - (best - 0.5) + 0.5, 0.0, 1.0);
				}
				else
				{
					// сглаженный внешний край формы — тем же цветом с его же прозрачностью
					cover = Inside(x, y + 1) ? a / 255.0 : 0.0;
				}
				if (cover <= 0.0)
				{
					continue;
				}
				int i = (y * width + x) * 4;
				result[i] = (byte)Math.Round(rgb[2] * cover * 255);
				result[i + 1] = (byte)Math.Round(rgb[1] * cover * 255);
				result[i + 2] = (byte)Math.Round(rgb[0] * cover * 255);
				result[i + 3] = (byte)Math.Round(cover * 255);
			}
		}
		return result;
	}
}
