using System;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

[HarmonyPatch]
public static class Patch_ChestDialog
{
	private static ICoreClientAPI api;

	private static GuiDialog current = null;

	private static bool allowCloseInventory = true;

	public static bool AllowCloseInventory => allowCloseInventory;

	public static void Setup(ICoreClientAPI api)
	{
		Patch_ChestDialog.api = api;
		current = null;
		allowCloseInventory = true;
	}

	public static bool BlockCloseInventory(Func<bool> action)
	{
		allowCloseInventory = false;
		try
		{
			return action();
		}
		finally
		{
			allowCloseInventory = true;
		}
	}

	// Полный конструктор (со сдвигом номера пакета): через него идёт и короткий (сундуки),
	// и окно сумки, поставленной на землю (BlockEntityContainedBagWorkspace).
	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiDialogBlockEntityInventory), MethodType.Constructor, new Type[]
	{
		typeof(string),
		typeof(InventoryBase),
		typeof(BlockPos),
		typeof(int),
		typeof(int),
		typeof(ICoreClientAPI)
	})]
	public static void InventoryDialog_Ctor(GuiDialogBlockEntityInventory __instance)
	{
		current = __instance;
	}

	/// <summary>
	/// Окно, которое уже открыто, игра создаёт «дубликатом»: без инвентаря и без шапки. Тогда current остался бы
	/// висеть, и следующая чужая шапка (например, объединённого окна) получила бы кнопки этого пустого окна — вылет.
	/// Поэтому после создания окна current забываем в любом случае, даже при исключении.
	/// </summary>
	[HarmonyFinalizer]
	[HarmonyPatch(typeof(GuiDialogBlockEntityInventory), MethodType.Constructor, new Type[]
	{
		typeof(string),
		typeof(InventoryBase),
		typeof(BlockPos),
		typeof(int),
		typeof(int),
		typeof(ICoreClientAPI)
	})]
	public static void InventoryDialog_CtorEnd()
	{
		current = null;
	}

	[HarmonyFinalizer]
	[HarmonyPatch(typeof(GuiDialogCreatureContents), nameof(GuiDialogCreatureContents.Compose))]
	public static void CreatureContents_ComposeEnd()
	{
		current = null;
	}

	[HarmonyFinalizer]
	[HarmonyPatch(typeof(GuiDialogInventory), "ComposeSurvivalInvDialog")]
	public static void PlayerInventoryDialogComposeEnd()
	{
		current = null;
	}

	/// <summary>Окно содержимого животного (седельные сумки и т.п.).</summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiDialogCreatureContents), nameof(GuiDialogCreatureContents.Compose))]
	public static void CreatureContents_Compose(GuiDialogCreatureContents __instance)
	{
		current = __instance;
	}

	/// <summary>Если заголовок не помещается слева от наших иконок — укорачиваем его с многоточием.</summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "ComposeTextElements")]
	public static void TitleBar_FitTitle(GuiElementDialogTitleBar __instance, Context ctx, ref string ___text)
	{
		TitleBarAdditions.For(__instance).FitTitle(ctx, ref ___text);
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiDialogInventory), "ComposeSurvivalInvDialog")]
	public static void PlayerInventoryDialogCompose(GuiDialogInventory __instance)
	{
		current = __instance;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), MethodType.Constructor, new Type[]
	{
		typeof(ICoreClientAPI),
		typeof(string),
		typeof(GuiComposer),
		typeof(Action),
		typeof(CairoFont),
		typeof(ElementBounds)
	})]
	public static void TitleBar_Ctor(GuiElementDialogTitleBar __instance)
	{
		if (current != null)
		{
			TitleBarAdditions.For(__instance).Activate(api, current);
			current = null;
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "ComposeTextElements")]
	public static void TitleBar_Compose(GuiElementDialogTitleBar __instance, Context ctx, ImageSurface surface, Rectangled ___menuIconRect)
	{
		TitleBarAdditions.For(__instance).Compose(ctx, surface, ___menuIconRect);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "RenderInteractiveElements")]
	public static void TitleBar_Render(GuiElementDialogTitleBar __instance, float deltaTime)
	{
		TitleBarAdditions.For(__instance).Render(deltaTime);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "OnMouseUp")]
	public static void TitleBar_MouseUp(GuiElementDialogTitleBar __instance, MouseEvent args)
	{
		TitleBarAdditions.For(__instance).OnMouseUp(args);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "OnMouseDown")]
	public static void TitleBar_MouseDown(GuiElementDialogTitleBar __instance, MouseEvent args)
	{
		TitleBarAdditions.For(__instance).OnMouseDown(args);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "OnMouseMove")]
	public static void TitleBar_MouseMove(GuiElementDialogTitleBar __instance, MouseEvent args)
	{
		TitleBarAdditions.For(__instance).OnMouseMove(args);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "OnKeyDown")]
	public static void TitleBar_KeyDown(GuiElementDialogTitleBar __instance, KeyEvent args)
	{
		TitleBarAdditions.For(__instance).OnKeyDown(args);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElement), "OnKeyPress")]
	public static void TitleBar_KeyPress(GuiElement __instance, KeyEvent args)
	{
		if (__instance is GuiElementDialogTitleBar titleBar)
		{
			TitleBarAdditions.For(titleBar).OnKeyPress(args);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GuiElementDialogTitleBar), "Dispose")]
	public static void TitleBar_Dispose(GuiElementDialogTitleBar __instance)
	{
		TitleBarAdditions.For(__instance).Dispose();
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GuiDialogBlockEntity), "OnGuiClosed")]
	public static bool EntityDialog_OnGuiClosed()
	{
		return allowCloseInventory;
	}

	// пакет сервера сундуку перехватывает ServerPackets.Patch_OpenableContainer (1.22 и 1.23)
}
