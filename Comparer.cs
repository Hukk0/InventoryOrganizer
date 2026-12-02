using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

public class Comparer : IComparer<ItemStack>
{
	public static readonly Comparer Name = new Comparer(ByName, ByAmount);

	public static readonly Comparer Code = new Comparer(ByCodePath, ByCodeDomain, ByAmount);

	public static readonly Comparer TypeName = new Comparer(ByType, ByName, ByAmount);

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

	private static int ByType(ItemStack x, ItemStack y)
	{
		int res = x.Class.CompareTo(y.Class);
		if (res != 0)
		{
			return res;
		}
		if (x.Class == EnumItemClass.Block)
		{
			return x.Block.BlockMaterial.CompareTo(y.Block.BlockMaterial);
		}
		if (CompareNullableEnum(x.Item.Tool, y.Item.Tool, out res))
		{
			return res;
		}
		return ComparePresence(x.Item.NutritionProps, y.Item.NutritionProps);
	}

	private static int ByName(ItemStack x, ItemStack y)
	{
		return x.GetName().CompareTo(y.GetName());
	}

	private static int ByCodePath(ItemStack x, ItemStack y)
	{
		return string.CompareOrdinal(x.Collectible.Code.Path, y.Collectible.Code.Path);
	}

	private static int ByCodeDomain(ItemStack x, ItemStack y)
	{
		return string.CompareOrdinal(x.Collectible.Code.Domain, y.Collectible.Code.Domain);
	}

	private static int ByAmount(ItemStack x, ItemStack y)
	{
		return y.StackSize.CompareTo(x.StackSize);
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
