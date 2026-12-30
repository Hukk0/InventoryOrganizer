using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Cairo;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using Format = Cairo.Format;
using PixelFormat = OpenTK.Graphics.OpenGL.PixelFormat;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

/// <summary>
/// Закреплённые слоты, как избранное в Terraria: клик колёсиком по слоту хотбара, рюкзака или хранилища (в его
/// окне или в объединённом). Колёсиком по сумке в слоте у хотбара — все слоты этой сумки, по хранилищу в списке
/// объединённого окна — все его слоты (закрепляет все, если хоть один не закреплён, иначе снимает).
/// Закрепляется сам слот (по номеру), а не предмет: «Быстро сложить» его не трогает и не кладёт в пустой,
/// сортировка не двигает, «Забрать всё» не берёт из него и не кладёт в него новые предметы
/// (докладывать в уже лежащую там стопку можно — так пополняются стрелы, факелы и т.п.).
/// Хранится на клиенте в ModConfig: слоты игрока общие для всех миров, слоты хранилищ — по миру.
/// </summary>
[HarmonyPatch]
public static class SlotLocks
{
	private class Config
	{
		public List<string> Locked = new List<string>();
	}

	public const string FileName = "inventoryorganizer-locks.json";

	/// <summary>Файл, когда мод назывался Chest Organizer Reborn: читаем, если нового ещё нет.</summary>
	private const string OldFileName = "chestorganizerreborn-locks.json";

	private static ICoreClientAPI api;

	private static HashSet<string> locked = new HashSet<string>();

	private static LoadedTexture lockTexture;

	private static int lockTextureSize;

	private static LoadedTexture overlay;

	private static int overlayW;

	private static int overlayH;

	private static bool shapeFailed;

	public static void Setup(ICoreClientAPI capi)
	{
		api = capi;
		InstallStrongBack();
		locked = new HashSet<string>();
		try
		{
			Config config = capi.LoadModConfig<Config>(FileName) ?? capi.LoadModConfig<Config>(OldFileName);
			if (config?.Locked != null)
			{
				locked.UnionWith(config.Locked);
			}
		}
		catch (Exception e)
		{
			capi.Logger.Warning("[inventoryorganizer] Could not load " + FileName + ": " + e.Message);
		}
	}

	// Intercept only flips in Strong Back's switch command, including remapped keys.
	private static bool strongBackChanged;

	private static void InstallStrongBack()
	{
		var type = AccessTools.TypeByName("XSkills.XSkillsPlayerInventory");
		if (type == null) return;
		var method = AccessTools.DeclaredMethod(type, "SwitchInventories", Type.EmptyTypes);
		if (method == null) return;
		var harmony = new Harmony("inventoryorganizer");
		harmony.Patch(method,
			transpiler: new HarmonyMethod(typeof(SlotLocks), nameof(ReplaceStrongBackFlip)),
			finalizer: new HarmonyMethod(typeof(SlotLocks), nameof(FinishStrongBack)));
	}

	private static IEnumerable<CodeInstruction> ReplaceStrongBackFlip(IEnumerable<CodeInstruction> instructions)
	{
		var flip = AccessTools.Method(typeof(InventoryBase), nameof(InventoryBase.TryFlipItems), new[] { typeof(int), typeof(ItemSlot) });
		return Transpilers.MethodReplacer(instructions, flip, AccessTools.Method(typeof(SlotLocks), nameof(StrongBackFlip)));
	}

	private static object StrongBackFlip(InventoryBase extra, int index, ItemSlot other)
	{
		object packet = extra.TryFlipItems(index, other);
		if (packet == null || extra.ClassName != "xskillshotbar" || other.Inventory?.ClassName != "hotbar") return packet;
		string a = Key(extra[index]);
		string b = Key(other);
		if (a == null || b == null || locked.Contains(a) == locked.Contains(b)) return packet;
		if (locked.Remove(a)) locked.Add(b);
		else
		{
			locked.Remove(b);
			locked.Add(a);
		}
		strongBackChanged = true;
		return packet;
	}

	private static void FinishStrongBack()
	{
		if (!strongBackChanged) return;
		strongBackChanged = false;
		StoreLocks();
	}

	public static void Dispose()
	{
		lockTexture?.Dispose();
		lockTexture = null;
		lockTextureSize = 0;
		overlay?.Dispose();
		overlay = null;
		overlayW = 0;
		overlayH = 0;
		shapeFailed = false;
		api = null;
	}

	/// <summary>Можно ли закрепить слот: хотбар и рюкзак игрока (кроме левой руки и слотов под сумки) и слоты хранилищ.</summary>
	public static bool Lockable(ItemSlot slot)
	{
		return Key(slot) != null;
	}

	public static bool IsLocked(ItemSlot slot)
	{
		string key = Key(slot);
		return key != null && locked.Contains(key);
	}

	private static string Key(ItemSlot slot)
	{
		if (slot == null || slot is ItemSlotOffhand || slot is ItemSlotBackpack || api?.World?.Player?.InventoryManager == null)
		{
			return null;
		}
		if (slot.Inventory is InventoryBasePlayer inv)
		{
			string name = inv.ClassName;
			// Strong Back exposes its own slots through the backpack grid. Keep their keys separate.
			if ((name != "hotbar" && name != "backpack" && name != "xskillshotbar") || api.World.Player.InventoryManager.GetOwnInventory(name) != inv)
			{
				return null;
			}
			int id = inv.GetSlotId(slot);
			return id < 0 ? null : name + ":" + id;
		}
		// a container's slot (in its own window or in the merged one): by the container's InventoryID, in this world
		if (slot.Inventory is InventoryBase container && !(container is MergedInventory) && !string.IsNullOrEmpty(container.InventoryID))
		{
			int id = container.GetSlotId(slot);
			return id < 0 ? null : "world/" + api.World.SavegameIdentifier + "/" + container.InventoryID + ":" + id;
		}
		return null;
	}

	private static void Save()
	{
		api.Gui.PlaySound("toggleswitch");
		StoreLocks();
	}

	private static void StoreLocks()
	{
		try
		{
			List<string> list = new List<string>(locked);
			list.Sort(StringComparer.Ordinal);
			api.StoreModConfig(new Config { Locked = list }, FileName);
		}
		catch (Exception e)
		{
			api.Logger.Warning("[inventoryorganizer] Could not save " + FileName + ": " + e.Message);
		}
	}

	private static void Toggle(ItemSlot slot)
	{
		string key = Key(slot);
		if (key == null)
		{
			return;
		}
		if (!locked.Remove(key))
		{
			locked.Add(key);
		}
		Save();
	}

	/// <summary>
	/// All these slots at once (a bag's, a container's): locks them all if any isn't locked yet, else unlocks them.
	/// In creative only unlocks (the middle button copies a stack there). False when none of them can be locked.
	/// </summary>
	public static bool ToggleAll(IEnumerable<ItemSlot> slots)
	{
		if (api == null)
		{
			return false;
		}
		List<string> keys = new List<string>();
		foreach (ItemSlot slot in slots)
		{
			string key = Key(slot);
			if (key != null)
			{
				keys.Add(key);
			}
		}
		if (keys.Count == 0)
		{
			return false;
		}
		bool lockAll = keys.Exists(k => !locked.Contains(k));
		if (lockAll && api.World?.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative)
		{
			return false;
		}
		foreach (string key in keys)
		{
			if (lockAll)
			{
				locked.Add(key);
			}
			else
			{
				locked.Remove(key);
			}
		}
		Save();
		return true;
	}

	/// <summary>The slots of the bag in this bag slot of the player's own backpack inventory; null if it isn't one.</summary>
	private static List<ItemSlot> BagContents(ItemSlot bagSlot)
	{
		if (!(bagSlot is ItemSlotBackpack) || bagSlot.Empty || !(bagSlot.Inventory is InventoryBasePlayer inv) || api.World.Player.InventoryManager.GetOwnInventory("backpack") != inv)
		{
			return null;
		}
		int bag = inv.GetSlotId(bagSlot);
		List<ItemSlot> slots = new List<ItemSlot>();
		foreach (ItemSlot slot in inv)
		{
			if (slot is ItemSlotBagContent content && content.BagIndex == bag)
			{
				slots.Add(slot);
			}
		}
		return slots;
	}

	/// <summary>
	/// Клик колёсиком по слоту переключает закрепление. Alt не подходит (игра по нему отпускает мышь
	/// и крутит камеру), Ctrl+клик занят xinvtweaks; колёсико в выживании игра ни для чего не использует
	/// (в креативе им копируется стопка, поэтому там колёсиком закрепление только снимается).
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiElementItemSlotGridBase), "SlotClick")]
	public static bool SlotClick(IInventory ___inventory, int slotId, EnumMouseButton mouseButton)
	{
		if (mouseButton != EnumMouseButton.Middle || api == null)
		{
			return true;
		}
		ItemSlot slot = ___inventory?[slotId];
		// a bag in its slot by the hotbar: all of the bag's slots at once
		List<ItemSlot> bag = BagContents(slot);
		if (bag != null)
		{
			return !ToggleAll(bag);
		}
		if (!Lockable(slot))
		{
			return true;
		}
		// в креативе колёсиком копируется стопка: закрепление там только снимается
		if (api.World?.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative && !IsLocked(slot))
		{
			return true;
		}
		Toggle(slot);
		return false;
	}

	/// <summary>
	/// Закреплённое нельзя выбросить: Q / Ctrl+Q вызывают у клиента DropItem для слота под курсором
	/// или активного слота хотбара — для закреплённого слота отменяем. Взять предмет мышью и выкинуть
	/// из курсора по-прежнему можно (как в Terraria).
	/// </summary>
	[HarmonyPatch]
	public static class Patch_DropItem
	{
		public static System.Reflection.MethodBase TargetMethod()
		{
			return AccessTools.Method("Vintagestory.Client.NoObf.ClientPlayerInventoryManager:DropItem", new[] { typeof(ItemSlot), typeof(bool) });
		}

		public static bool Prefix(ItemSlot slot, ref bool __result)
		{
			if (!IsLocked(slot))
			{
				InventoryTweaks.NoteDrop(slot);
				return true;
			}
			__result = false;
			api?.TriggerIngameError(typeof(SlotLocks), "inventoryorganizer-lockeddrop", Lang.Get("inventoryorganizer:lockeddrop"));
			return false;
		}
	}

	/// <summary>Рамка вокруг закреплённых слотов, как у избранного в Terraria.</summary>
	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementItemSlotGridBase), "RenderInteractiveElements")]
	public static void Render(GuiElementItemSlotGridBase __instance)
	{
		if (api == null || locked.Count == 0 || __instance.SlotBounds == null)
		{
			return;
		}
		ElementBounds parent = __instance.Bounds?.ParentBounds;
		int i = 0;
		foreach (KeyValuePair<int, ItemSlot> pair in __instance.renderedSlots)
		{
			if (i >= __instance.SlotBounds.Length)
			{
				break;
			}
			ElementBounds b = __instance.SlotBounds[i++];
			if (b == null || (parent != null && !b.PartiallyInside(parent)) || !IsLocked(pair.Value))
			{
				continue;
			}
			LoadedTexture overlay = ShapedOverlay(__instance.slotTexture);
			if (overlay != null)
			{
				// тем же способом, что игра рисует сам слот — совпадёт пиксель в пиксель
				api.Render.Render2DTexturePremultipliedAlpha(overlay.TextureId, b, 300f);
			}
			else
			{
				int size = (int)Math.Round(b.InnerWidth);
				EnsureTexture(size);
				api.Render.Render2DTexturePremultipliedAlpha(lockTexture.TextureId, b.renderX, b.renderY, size, size, 300f);
			}
		}
	}

	/// <summary>
	/// Метка по форме слота: читаем из видеокарты текстуру слота (её нарисовала игра или мод интерфейса)
	/// и строим загибы по её краю (SlotCornerMask). Форма у всех слотов одна, поэтому читаем один раз
	/// и дальше берём из кэша; заново — только если изменился размер слота (масштаб интерфейса).
	/// При ошибке — null, тогда рисуются обычные прямые загибы.
	/// </summary>
	private static LoadedTexture ShapedOverlay(LoadedTexture slotTexture)
	{
		if (slotTexture == null || slotTexture.TextureId == 0 || shapeFailed)
		{
			return null;
		}
		if (overlay != null && overlayW == slotTexture.Width && overlayH == slotTexture.Height)
		{
			return overlay;
		}
		int id = slotTexture.TextureId;
		try
		{
			int prev = GL.GetInteger(GetPName.TextureBinding2D);
			GL.BindTexture(TextureTarget.Texture2D, id);
			GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureWidth, out int w);
			GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureHeight, out int h);
			byte[] raw = null;
			if (w > 0 && h > 0 && w <= 1024 && h <= 1024)
			{
				raw = new byte[w * h * 4];
				GL.GetTexImage(TextureTarget.Texture2D, 0, PixelFormat.Bgra, PixelType.UnsignedByte, raw);
			}
			GL.BindTexture(TextureTarget.Texture2D, prev);
			if (raw == null)
			{
				shapeFailed = true;
				return null;
			}
			byte[] alpha = new byte[w * h];
			for (int i = 0; i < alpha.Length; i++)
			{
				alpha[i] = raw[i * 4 + 3];
			}
			// ванильная окантовка — линия scaled(4.5) по краю, внутрь попадает scaled(2.25): полоса той же ширины
			// золотая черточка длиной 12 посередине верхнего края, на окантовке слота
			byte[] bgra = SlotCornerMask.Build(alpha, w, h, GuiElement.scaled(2.25), GuiElement.scaled(12.0), new[] { 0.98, 0.78, 0.3 });
			LoadedTexture tex = overlay ?? new LoadedTexture(api);
			using (ImageSurface surface = new ImageSurface(Format.Argb32, w, h))
			{
				surface.Flush();
				int stride = surface.Stride;
				byte[] buf = new byte[stride * h];
				for (int y = 0; y < h; y++)
				{
					Array.Copy(bgra, y * w * 4, buf, y * stride, w * 4);
				}
				Marshal.Copy(buf, 0, surface.DataPtr, buf.Length);
				surface.MarkDirty();
				api.Gui.LoadOrUpdateCairoTexture(surface, linearMag: true, ref tex);
			}
			overlay = tex;
			overlayW = slotTexture.Width;
			overlayH = slotTexture.Height;
			return tex;
		}
		catch (Exception e)
		{
			shapeFailed = true;
			api.Logger.Warning("[inventoryorganizer] Could not read slot texture, using plain lock marks: " + e.Message);
			return null;
		}
	}

	private static void EnsureTexture(int size)
	{
		if (lockTexture != null && lockTextureSize == size)
		{
			return;
		}
		lockTexture?.Dispose();
		lockTexture = new LoadedTexture(api);
		lockTextureSize = size;
		Icons.MakeContext(size, size, out Context ctx, out ImageSurface surface);
		// Запасной вариант, если форму слота прочитать не удалось: та же черточка на верхнем краю
		// ванильной окантовки (линия scaled(4.5) по краю, внутрь попадает scaled(2.25)).
		double w = GuiElement.scaled(2.25);
		double len = GuiElement.scaled(12.0);
		ctx.SetSourceRGBA(0.98, 0.78, 0.3, 1.0);
		ctx.Rectangle((size - len) / 2, 0, len, w);
		ctx.Fill();
		Icons.CompleteTexture(ref lockTexture, ctx, surface);
	}
}
