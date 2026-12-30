using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

/// <summary>
/// A color per container (by InventoryID, per world) for its outline in the merged window. Until one is picked,
/// the container's own color: the overall color of its model, made bright enough to read as an outline.
/// </summary>
public static class ContainerColors
{
	/// <summary>The swatches: Catppuccin Latte accents (visible on the light slots).</summary>
	public static readonly int[] Palette =
	{
		0xD20F39, // red
		0xFE640B, // peach
		0xDF8E1D, // yellow
		0x40A02B, // green
		0x179299, // teal
		0x1E66F5, // blue
		0x8839EF, // mauve
		0xEA76CB, // pink
	};

	private const string ShowAllKey = "inventoryorganizer-outlines-all";

	private static string Key(ICoreClientAPI capi) => "inventoryorganizer-colors-" + capi.World.SavegameIdentifier;

	/// <summary>Outlines of all containers at once, or only of the one under the mouse.</summary>
	public static bool ShowAll(ICoreClientAPI capi) => capi.Settings.Bool[ShowAllKey];

	public static void SetShowAll(ICoreClientAPI capi, bool value) => capi.Settings.Bool[ShowAllKey] = value;

	private static Dictionary<string, int> Load(ICoreClientAPI capi)
	{
		Dictionary<string, int> map = new Dictionary<string, int>();
		foreach (string entry in capi.Settings.Strings[Key(capi)] ?? new List<string>())
		{
			int eq = entry.LastIndexOf('=');
			if (eq > 0 && int.TryParse(entry.Substring(eq + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
			{
				map[entry.Substring(0, eq)] = rgb & 0xFFFFFF;
			}
		}
		return map;
	}

	private static void Save(ICoreClientAPI capi, Dictionary<string, int> map)
	{
		capi.Settings.Strings[Key(capi)] = map.Select(e => e.Key + "=" + e.Value.ToString("X6")).ToList();
	}

	/// <param name="own">The container's own color: picking it again forgets the choice.</param>
	public static void Set(ICoreClientAPI capi, string id, int rgb, int own)
	{
		Dictionary<string, int> map = Load(capi);
		rgb &= 0xFFFFFF;
		if (rgb == (own & 0xFFFFFF))
		{
			map.Remove(id);
		}
		else
		{
			map[id] = rgb;
		}
		Save(capi, map);
	}

	/// <summary>The color feature is on (the "Container colors" setting).</summary>
	public static bool Enabled => InventoryTweaks.Settings?.Colors ?? true;

	/// <summary>Color when nothing better is known.</summary>
	public const int Default = 0xFFFFFF;

	// Shared by the slot outline and the wireframe in the world.
	public static int OutlineColor(int[] colors, int index)
	{
		return Enabled && colors != null && index >= 0 && index < colors.Length ? colors[index] : Default;
	}

	private static string AutoKey(ICoreClientAPI capi) => "inventoryorganizer-autocolors-" + capi.World.SavegameIdentifier;

	/// <summary>
	/// Each container's own color (the one it has until another is picked): its model's color, or, with "distinct
	/// colors" on, a palette color given on first sight and kept: the one least used in this window (picked colors
	/// included), then in this world, so containers side by side differ.
	/// </summary>
	public static int[] Own(ICoreClientAPI capi, IList<string> ids, IList<int> model)
	{
		if (!InventoryTweaks.Settings.DistinctColors)
		{
			return model.ToArray();
		}
		Dictionary<string, int> picked = Load(capi);
		Dictionary<string, int> auto = new Dictionary<string, int>();
		foreach (string entry in capi.Settings.Strings[AutoKey(capi)] ?? new List<string>())
		{
			int eq = entry.LastIndexOf('=');
			if (eq > 0 && int.TryParse(entry.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < Palette.Length)
			{
				auto[entry.Substring(0, eq)] = index;
			}
		}
		int[] world = new int[Palette.Length];
		int[] window = new int[Palette.Length];
		foreach (int index in auto.Values)
		{
			world[index]++;
		}
		foreach (string id in ids)
		{
			int index = picked.TryGetValue(id, out int rgb) ? Array.IndexOf(Palette, rgb) : (auto.TryGetValue(id, out int a) ? a : -1);
			if (index >= 0)
			{
				window[index]++;
			}
		}
		bool changed = false;
		int previous = -1;
		foreach (string id in ids)
		{
			if (!auto.TryGetValue(id, out int index))
			{
				// Even a manually colored container needs a base color for the reset button.
				int prev = previous;
				index = Enumerable.Range(0, Palette.Length).OrderBy(p => window[p]).ThenByDescending(p => prev < 0 ? 0 : Distance(Palette[p], prev)).ThenBy(p => world[p]).First();
				auto[id] = index;
				world[index]++;
				changed = true;
				if (!picked.ContainsKey(id))
				{
					window[index]++;
				}
			}
			previous = picked.TryGetValue(id, out int rgb) ? rgb : Palette[index];
		}
		if (changed)
		{
			capi.Settings.Strings[AutoKey(capi)] = auto.Select(e => e.Key + "=" + e.Value.ToString(CultureInfo.InvariantCulture)).ToList();
		}
		return ids.Select(id => Palette[auto[id]]).ToArray();
	}

	/// <summary>
	/// Palette colors for things in a row that have no lasting identity (the bag slots): each one the least used so
	/// far, of those the one least like the one before it, as <see cref="Own"/> picks them. Nothing is saved.
	/// </summary>
	public static int[] Spread(int count)
	{
		int[] used = new int[Palette.Length];
		int[] result = new int[count];
		int previous = -1;
		for (int i = 0; i < count; i++)
		{
			int prev = previous;
			int index = Enumerable.Range(0, Palette.Length).OrderBy(p => used[p]).ThenByDescending(p => prev < 0 ? 0 : Distance(Palette[p], prev)).First();
			used[index]++;
			result[i] = previous = Palette[index];
		}
		return result;
	}

	/// <summary>How different two colors look (squared distance, red and blue weighted as the eye sees them).</summary>
	private static int Distance(int a, int b)
	{
		int dr = ((a >> 16) & 0xFF) - ((b >> 16) & 0xFF);
		int dg = ((a >> 8) & 0xFF) - ((b >> 8) & 0xFF);
		int db = (a & 0xFF) - (b & 0xFF);
		return 2 * dr * dr + 4 * dg * dg + 3 * db * db;
	}

	/// <summary>RGB per container: the picked one, else its own (model) color.</summary>
	public static int[] For(ICoreClientAPI capi, IList<string> ids, IList<int> own)
	{
		Dictionary<string, int> map = Load(capi);
		return ids.Select((id, i) => map.TryGetValue(id, out int rgb) ? rgb : own[i]).ToArray();
	}

	/// <summary>
	/// The overall color of a container's model (its texture colors averaged), brightened and a little saturated so
	/// it reads as an outline: wooden chests come out warm brown-orange, a golden chest yellow, a clay vessel
	/// terracotta, a linen sack pale straw.
	/// </summary>
	public static int ModelColor(ICoreClientAPI capi, ItemStack stack, BlockEntity entity)
	{
		// a bag that paints its own slots (the mining bags, the quiver): the outline goes with that background
		string slotBg = null;
		try
		{
			slotBg = stack?.ItemAttributes?["backpack"]?["slotBgColor"]?.AsString();
		}
		catch (Exception)
		{
		}
		if (!string.IsNullOrEmpty(slotBg) && slotBg.StartsWith("#") && slotBg.Length >= 7)
		{
			try
			{
				double[] bg = ColorUtil.Hex2Doubles(slotBg);
				GuiElementColorWheel.ToHsv(bg[0], bg[1], bg[2], out double bh, out double bs, out double bv);
				// the same hue, deeper and a little darker than the pale background, so the edge stands out on it
				bs = Math.Clamp(bs * 1.6, 0.5, 0.9);
				bv = Math.Clamp(bv * 0.85, 0.6, 0.9);
				GuiElementColorWheel.Hsv(bh, bs, bv, out double br, out double bgr, out double bbl);
				return ((int)Math.Round(br * 255.0) << 16) | ((int)Math.Round(bgr * 255.0) << 8) | (int)Math.Round(bbl * 255.0);
			}
			catch (Exception)
			{
			}
		}
		double r = 0.0, g = 0.0, b = 0.0, n = 0.0;
		void Add(int c)
		{
			// the atlas' random texel colors are plain ARGB (red in bits 16-23, unlike its average color, which is
			// stored the other way round); texels that are (nearly) transparent don't count
			double a = ((c >> 24) & 0xFF) / 255.0;
			if (a < 0.5 || c == -1)
			{
				return;
			}
			r += ((c >> 16) & 0xFF) * a;
			g += ((c >> 8) & 0xFF) * a;
			b += (c & 0xFF) * a;
			n += a;
		}
		try
		{
			string type = (entity as Vintagestory.GameContent.BlockEntityGenericTypedContainer)?.type;
			if (type != null && entity.Block?.Textures != null)
			{
				// a typed container (chest, trunk, basket...): the textures of its type, e.g. "reed-lid" and
				// "reed-sidesWE" for a reed basket (the block's own random color looks for one texture by a fixed
				// name, which some types don't have)
				List<KeyValuePair<string, CompositeTexture>> own = entity.Block.Textures
					.Where(t => t.Value?.Baked != null && t.Value.Baked.TextureSubId > 0 && t.Key.StartsWith(type + "-", StringComparison.OrdinalIgnoreCase))
					.ToList();
				// what shows from outside: a vessel's inside and its plain ceramic (the same brown for every painted
				// one) would turn a blue or green pattern brown
				List<KeyValuePair<string, CompositeTexture>> outside = own.Where(t => !Hidden(t.Key.Substring(type.Length + 1))).ToList();
				foreach (KeyValuePair<string, CompositeTexture> texture in (outside.Count > 0) ? outside : own)
				{
					for (int i = 0; i < 30; i++)
					{
						Add(capi.BlockTextureAtlas.GetRandomColor(texture.Value.Baked.TextureSubId, i));
					}
				}
			}
			if (n <= 0.0 && entity != null && stack?.Block != null && entity.Block == stack.Block)
			{
				// a placed container: its block knows its type (wood, gold, clay...)
				foreach (BlockFacing face in new[] { BlockFacing.UP, BlockFacing.NORTH, BlockFacing.EAST })
				{
					for (int i = 0; i < 30; i++)
					{
						Add(entity.Block.GetRandomColor(capi, entity.Pos, face, i));
					}
				}
			}
			if (n <= 0.0 && stack?.Item?.Textures != null && stack.Item.Textures.Count > 0)
			{
				// a bag: all of its textures, not just the first (the sturdy backpack is leather over a shape whose
				// first texture is the plain cloth one)
				foreach (CompositeTexture texture in stack.Item.Textures.Values)
				{
					if (texture?.Baked == null)
					{
						continue;
					}
					for (int i = 0; i < 30; i++)
					{
						Add(capi.ItemTextureAtlas.GetRandomColor(texture.Baked.TextureSubId, i));
					}
				}
			}
			if (n <= 0.0 && stack != null)
			{
				for (int i = 0; i < 90; i++)
				{
					Add(stack.Collectible.GetRandomColor(capi, stack));
				}
			}
		}
		catch (Exception)
		{
			n = 0.0;
		}
		if (n <= 0.0)
		{
			return Default;
		}
		GuiElementColorWheel.ToHsv(r / n / 255.0, g / n / 255.0, b / n / 255.0, out double h, out double s, out double v);
		// a grey stays grey (iron, stone), anything with a hue gets enough of it to tell apart
		if (s > 0.08)
		{
			s = Math.Clamp(s * 1.5, 0.4, 0.9);
		}
		v = Math.Clamp(v * 1.4, 0.65, 1.0);
		GuiElementColorWheel.Hsv(h, s, v, out double rr, out double gg, out double bb);
		return ((int)Math.Round(rr * 255.0) << 16) | ((int)Math.Round(gg * 255.0) << 8) | (int)Math.Round(bb * 255.0);
	}

	/// <summary>A texture of a container that hardly shows on its model: its inside, a vessel's plain ceramic.</summary>
	public static bool Hidden(string key)
	{
		return key.IndexOf("inside", StringComparison.OrdinalIgnoreCase) >= 0 || key.Equals("ceramic", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>Tint for a white premultiplied-alpha texture (so rgb is multiplied by alpha too).</summary>
	public static Vec4f Tint(int rgb, float alpha = 1f)
	{
		return new Vec4f(((rgb >> 16) & 0xFF) / 255f * alpha, ((rgb >> 8) & 0xFF) / 255f * alpha, (rgb & 0xFF) / 255f * alpha, alpha);
	}
}
