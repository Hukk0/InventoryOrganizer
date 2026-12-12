using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

public class Comparer : IComparer<ItemStack>
{
	public static readonly Comparer Name = new Comparer(ByName, ByAmount, ByDurability);

	public static readonly Comparer Code = new Comparer(ByCodePath, ByCodeDomain, ByAmount, ByDurability);

	public static readonly Comparer TypeName = new Comparer(ByType, ByName, ByAmount, ByDurability);

	private readonly System.Func<ItemStack, ItemStack, int>[] comparers;

	private static bool CompareNullableEnum<T>(T x, T y, out int res)
	{
		if (x == null)
		{
			res = ((y != null) ? (-1) : 0);
			return y != null;
		}
		res = (x as Enum).CompareTo(y);
		return true;
	}

	private static int ComparePresence<T>(T x, T y)
	{
		bool flag = x != null;
		int num = ((y != null) ? 1 : 0);
		return (flag ? 1 : 0) - num;
	}

	// Стопка может быть «без данных»: игра не нашла сам предмет (Collectible == null) или у него нет кода
	// (например, предмет убранного мода). Такие сравниваем как пустые значения, а не падаем на них.
	private static string NameOf(ItemStack stack)
	{
		return (stack.Collectible == null) ? null : stack.GetName();
	}

	private static int ByType(ItemStack x, ItemStack y)
	{
		int res = x.Class.CompareTo(y.Class);
		if (res != 0)
		{
			return res;
		}
		if (x.Class == EnumItemClass.Block)
		{
			return Nullable.Compare(x.Block?.BlockMaterial, y.Block?.BlockMaterial);
		}
		if (CompareNullableEnum(x.Item?.Tool, y.Item?.Tool, out res))
		{
			return res;
		}
		return ComparePresence(x.Item?.NutritionProps, y.Item?.NutritionProps);
	}

	private static int ByName(ItemStack x, ItemStack y)
	{
		return string.Compare(NameOf(x), NameOf(y), StringComparison.CurrentCulture);
	}

	private static int ByCodePath(ItemStack x, ItemStack y)
	{
		return string.CompareOrdinal(x.Collectible?.Code?.Path, y.Collectible?.Code?.Path);
	}

	private static int ByCodeDomain(ItemStack x, ItemStack y)
	{
		return string.CompareOrdinal(x.Collectible?.Code?.Domain, y.Collectible?.Code?.Domain);
	}

	private static int ByAmount(ItemStack x, ItemStack y)
	{
		return y.StackSize.CompareTo(x.StackSize);
	}

	// целые инструменты, оружие и броня — раньше изношенных
	private static int ByDurability(ItemStack x, ItemStack y)
	{
		return DurabilityOf(y).CompareTo(DurabilityOf(x));
	}

	private static int DurabilityOf(ItemStack stack)
	{
		return stack.Collectible?.GetRemainingDurability(stack) ?? 0;
	}

	private Comparer(params System.Func<ItemStack, ItemStack, int>[] comparers)
	{
		this.comparers = comparers;
	}

	public int Compare(ItemStack x, ItemStack y)
	{
		if (x == null || y == null)
		{
			return ((y != null) ? 1 : 0) - ((x != null) ? 1 : 0);
		}
		int num = 0;
		System.Func<ItemStack, ItemStack, int>[] array = comparers;
		for (int i = 0; i < array.Length; i++)
		{
			num = array[i](x, y);
			if (num != 0)
			{
				break;
			}
		}
		return num;
	}
}
