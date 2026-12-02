using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

/// <summary>
/// Tints a slot's background in its container's color, right after the game draws that background and before the
/// item: the slot is colored, the item on it keeps its own colors. (Drawn on top afterwards, even half see-through,
/// the tint dulled the items.)
/// </summary>
[HarmonyPatch(typeof(GuiElementItemSlotGridBase), "RenderInteractiveElements")]
public static class SlotTint
{
	/// <summary>Per grid: the tint of the slot at this rendered index (premultiplied, see ContainerColors.Tint), or null.</summary>
	private static readonly ConditionalWeakTable<GuiElementItemSlotGridBase, Func<int, Vec4f>> providers = new ConditionalWeakTable<GuiElementItemSlotGridBase, Func<int, Vec4f>>();

	[ThreadStatic]
	private static GuiElementItemSlotGridBase current;

	[ThreadStatic]
	private static Func<int, Vec4f> provider;

	private static LoadedTexture white;

	private static ICoreClientAPI api;

	public static void Setup(ICoreClientAPI capi)
	{
		api = capi;
		white = null;
	}

	/// <summary>Sets (or with null removes) the tints of this grid's slots.</summary>
	public static void Set(GuiElementItemSlotGridBase grid, Func<int, Vec4f> tint)
	{
		providers.Remove(grid);
		if (tint != null)
		{
			providers.Add(grid, tint);
		}
	}

	public static void Prefix(GuiElementItemSlotGridBase __instance)
	{
		current = __instance;
		provider = providers.TryGetValue(__instance, out Func<int, Vec4f> p) ? p : null;
	}

	public static void Finalizer()
	{
		current = null;
		provider = null;
	}

	private static readonly MethodInfo DrawBounds = AccessTools.Method(typeof(IRenderAPI), "Render2DTexturePremultipliedAlpha", new[] { typeof(int), typeof(ElementBounds), typeof(float), typeof(Vec4f) });

	/// <summary>The slot backgrounds are drawn with the (texture, bounds) overload: each such call is followed by the tint.</summary>
	public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo background = AccessTools.Method(typeof(SlotTint), nameof(Background));
		foreach (CodeInstruction instruction in instructions)
		{
			if ((instruction.opcode == OpCodes.Callvirt || instruction.opcode == OpCodes.Call) && instruction.operand is MethodInfo m && m == DrawBounds)
			{
				yield return new CodeInstruction(OpCodes.Call, background).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
			}
			else
			{
				yield return instruction;
			}
		}
	}

	public static void Background(IRenderAPI render, int textureId, ElementBounds bounds, float z, Vec4f color)
	{
		render.Render2DTexturePremultipliedAlpha(textureId, bounds, z, color);
		if (provider == null || current?.SlotBounds == null)
		{
			return;
		}
		try
		{
			int index = Array.IndexOf(current.SlotBounds, bounds);
			Vec4f tint = (index >= 0) ? provider(index) : null;
			if (tint == null)
			{
				return;
			}
			if (white == null || white.TextureId == 0)
			{
				white = new LoadedTexture(api);
				Icons.MakeTexture(ref white, ctx =>
				{
					ctx.SetSourceRGBA(1.0, 1.0, 1.0, 1.0);
					ctx.Paint();
				}, 4, 4, sharp: true);
			}
			render.Render2DTexturePremultipliedAlpha(white.TextureId, bounds, z, tint);
		}
		catch (Exception e)
		{
			provider = null;
			api?.Logger.Warning("[inventoryorganizer] Slot tint failed: " + e.Message);
		}
	}
}
