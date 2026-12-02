using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

/// <summary>
/// Пакеты сервера для блоков (открытие сундука / сумки на земле) одинаково для 1.22 и 1.23.
/// В 1.22 игра зовёт OnReceivedServerPacket(int, byte[]), в 1.23 основной — OnReceivedServerPacket(int, SerializedData)
/// (ref struct, которого в 1.22 нет), а byte[] устарел. Поэтому:
///  - сами байты берём раньше, в GeneralPacketHandler.HandleBlockEntityMessage — там они byte[] в обеих версиях;
///  - наши префиксы ставим на тот вариант OnReceivedServerPacket, который в этой версии игры главный,
///    и параметр с данными в них не объявляем (тип у него разный).
/// </summary>
public static class ServerPackets
{
	/// <summary>Данные пакета, который сейчас обрабатывается (только внутри HandleBlockEntityMessage).</summary>
	public static byte[] Current { get; private set; }

	[HarmonyPatch]
	public static class Patch_Capture
	{
		public static MethodBase TargetMethod()
		{
			return AccessTools.Method("Vintagestory.Client.NoObf.GeneralPacketHandler:HandleBlockEntityMessage", new[] { typeof(Packet_Server) });
		}

		public static void Prefix(Packet_Server packet)
		{
			Current = packet?.BlockEntityMessage?.Data;
		}

		public static void Finalizer()
		{
			Current = null;
		}
	}

	/// <summary>
	/// Объявленный в типе OnReceivedServerPacket(int, …): вариант не с byte[] (1.23, SerializedData), если он есть, иначе byte[] (1.22).
	/// </summary>
	public static MethodBase ServerPacketMethod(Type type)
	{
		var all = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
			.Where(m => m.Name == "OnReceivedServerPacket")
			.Where(m => { var p = m.GetParameters(); return p.Length == 2 && p[0].ParameterType == typeof(int); })
			.ToList();
		return all.FirstOrDefault(m => m.GetParameters()[1].ParameterType != typeof(byte[])) ?? all.FirstOrDefault();
	}

	/// <summary>Содержимое из пакета 5000 (BlockEntityContainerOpen): две строки, байт столбцов, дерево атрибутов.</summary>
	public static TreeAttribute OpenPacketTree(byte[] data)
	{
		if (data == null || data.Length == 0)
		{
			return null;
		}
		using MemoryStream stream = new MemoryStream(data);
		BinaryReader reader = new BinaryReader(stream);
		reader.ReadString();
		reader.ReadString();
		reader.ReadByte();
		// FromBytes(BinaryReader) в 1.23 запрещён (Obsolete error), FromBytes(byte[]) есть в обеих версиях
		TreeAttribute tree = new TreeAttribute();
#pragma warning disable CS0618
		tree.FromBytes(data[(int)stream.Position..]);
#pragma warning restore CS0618
		return tree;
	}

	/// <summary>Сундуки и прочие BlockEntityOpenableContainer: по возможности — в объединённое окно.</summary>
	[HarmonyPatch]
	public static class Patch_OpenableContainer
	{
		public static MethodBase TargetMethod()
		{
			return ServerPacketMethod(typeof(BlockEntityOpenableContainer));
		}

		public static bool Prefix(BlockEntityOpenableContainer __instance, int __0)
		{
			return !MergedInventory.OnServerPacket(__instance, __0, Current);
		}
	}

	/// <summary>Ответ сервера на открытие сумки на земле: по возможности — в объединённое окно вместо отдельного.</summary>
	[HarmonyPatch]
	public static class Patch_BagWorkspace
	{
		public static MethodBase TargetMethod()
		{
			return ServerPacketMethod(typeof(BlockEntityContainedBagWorkspace));
		}

		public static bool Prefix(int __0, BlockEntityContainer ___be, int ___slotId, InventoryGeneric ___wrapperInv, GuiDialogBlockEntityInventory ___invDialog)
		{
			if (__0 != 5000 || ___invDialog != null || !(___be is BlockEntityGroundStorage be) || !(be.Api is ICoreClientAPI capi) || !GroundBags.HasBag(be, ___slotId))
			{
				return true;
			}
			return !MergedInventory.OnBagServerPacket(capi, be, ___slotId, ___wrapperInv, Current);
		}
	}
}
