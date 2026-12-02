using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

public static class ExtensionMethods
{
	private static ScrolledBounds scrollBounds;

	public static string GetDialogTitle(this BlockEntityOpenableContainer self)
	{
		if (self is BlockEntityGenericContainer blockEntityGenericContainer)
		{
			return Lang.Get(blockEntityGenericContainer.dialogTitleLangCode);
		}
		if (!(self is BlockEntityGenericTypedContainer { DialogTitle: var dialogTitle }))
		{
			self.Api.Logger.Warning("Could not get dialog title for container entity of type " + self.GetType().FullName + ".");
			return null;
		}
		return dialogTitle;
	}

	public static int FindColumns(this BlockEntity self)
	{
		if (!(self is BlockEntityGenericTypedContainer { quantityColumns: var quantityColumns }))
		{
			return 4;
		}
		return quantityColumns;
	}

	public static (double, double) ClosestInside(this Rectangled rect, double x, double y)
	{
		return (x.ClosestInRange(rect.X, rect.Width), y.ClosestInRange(rect.Y, rect.Height));
	}

	public static double ClosestInRange(this double value, double min, double length)
	{
		double num = min + length;
		if (value < min)
		{
			return min;
		}
		if (value > num)
		{
			return num;
		}
		return value;
	}

	public static GuiComposer BeginScroll(this GuiComposer composer, ScrolledBounds bounds, string key = null)
	{
		scrollBounds = bounds;
		return bounds.BeginScroll(composer, key);
	}

	public static GuiComposer EndScroll(this GuiComposer composer)
	{
		ScrolledBounds scrolledBounds = scrollBounds;
		scrollBounds = null;
		return scrolledBounds?.EndScroll(composer) ?? composer;
	}

	/// <summary>
	/// Управление игрока для действий в мире: Ctrl/Shift тут — переназначаемые «ctrl»/«shift» из настроек.
	/// Верхом игра пишет их в управление того, на ком сидишь (SystemPlayerControl), — берём так же.
	/// </summary>
	public static EntityControls InWorldControls(this ICoreClientAPI self)
	{
		EntityPlayer entity = self.World?.Player?.Entity;
		return entity?.MountedOn?.Controls ?? entity?.Controls;
	}

	/// <summary>Физические клавиши — для кликов в окнах (там и сама игра смотрит на них).</summary>
	public static bool ModifierDown(this ICoreClientAPI self, Modifier modifiers)
	{
		bool[] keys = self.Input.KeyboardKeyStateRaw;
		bool and = IsSet(Modifier.And);
		if (Check(Modifier.Shift, GlKeys.LShift, GlKeys.RShift))
		{
			return !and;
		}
		if (Check(Modifier.Control, GlKeys.LControl, GlKeys.RControl))
		{
			return !and;
		}
		if (Check(Modifier.Alt, GlKeys.AltLeft, GlKeys.AltRight))
		{
			return !and;
		}
		return and;
		bool Check(Modifier m, GlKeys key1, GlKeys key2)
		{
			if (IsSet(m))
			{
				return (keys[(int)key1] || keys[(int)key2]) == !and;
			}
			return false;
		}
		bool IsSet(Modifier m)
		{
			return (modifiers & m) != 0;
		}
	}
}
