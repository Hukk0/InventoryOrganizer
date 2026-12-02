using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;

/// <summary>
/// Синхронизация содержимого сундуков с сервером.
///
/// 1) Все инвентарные пакеты (7/8/9), затрагивающие сундук, отправляются через пакет блок-сущности
///    этого сундука — так же, как это делает ванильный диалог сундука. Тогда сервер проверяет
///    дальность/приват и при отказе присылает откат (SendInventoryRollback), а не молча
///    игнорирует пакет (как в ServerSystemInventory, если инвентарь не открыт на сервере).
///
/// 2) Запрос полного содержимого: пакет ActivateInventorySlot с TargetLastChanged = long.MaxValue.
///    Сервер в handleActivateInventorySlotPacket видит lastChanged &lt; TargetLastChanged,
///    ничего не меняет и просто отправляет Packet_InventoryContents (полное содержимое).
///    Ответ приходит ТОЛЬКО если сервер действительно открыл этот инвентарь для игрока —
///    это же используется как подтверждение открытия.
/// </summary>
[HarmonyPatch]
public static class InventorySync
{
	/// <summary>Сколько ждать ответа сервера на запрос содержимого, мс.</summary>
	public const long Timeout = 5000;

	private static readonly Dictionary<string, long> pending = new Dictionary<string, long>();

	private static ICoreClientAPI api;

	private static readonly Dictionary<string, Action<object>> senders = new Dictionary<string, Action<object>>();

	public static void Setup(ICoreClientAPI capi)
	{
		api = capi;
		pending.Clear();
		senders.Clear();
	}

	/// <summary>Пакеты этого инвентаря отправлять так (как делает его окно). null — убрать.</summary>
	public static void SetSender(InventoryBase inv, Action<object> send)
	{
		if (inv?.InventoryID == null)
		{
			return;
		}
		if (send == null)
		{
			senders.Remove(inv.InventoryID);
		}
		else
		{
			senders[inv.InventoryID] = send;
		}
	}

	public static bool IsPending(InventoryBase inv)
	{
		return inv != null && pending.ContainsKey(inv.InventoryID);
	}

	/// <summary>true, если запрос висит дольше таймаута — сервер, скорее всего, отказал в открытии.</summary>
	public static bool IsTimedOut(InventoryBase inv)
	{
		if (inv == null || api == null || !pending.TryGetValue(inv.InventoryID, out long since))
		{
			return false;
		}
		return api.InWorldEllapsedMilliseconds - since > Timeout;
	}

	public static void Forget(InventoryBase inv)
	{
		if (inv != null)
		{
			pending.Remove(inv.InventoryID);
		}
	}

	/// <summary>Попросить сервер прислать актуальное содержимое сундука.</summary>
	public static void RequestContents(ICoreClientAPI capi, InventoryBase inv, BlockPos pos)
	{
		if (inv == null || pos == null || inv.Count == 0)
		{
			return;
		}
		Packet_Client packet = new Packet_Client
		{
			Id = 7,
			ActivateInventorySlot = new Packet_ActivateInventorySlot
			{
				TargetInventoryId = inv.InventoryID,
				TargetSlot = 0,
				TargetLastChanged = long.MaxValue,
				MouseButton = 0,
				Modifiers = 0
			}
		};
		if (!pending.ContainsKey(inv.InventoryID))
		{
			pending[inv.InventoryID] = capi.InWorldEllapsedMilliseconds;
		}
		// сумка на земле: запрос идёт тем же путём, что и её пакеты (через хранилище со сдвигом)
		if (senders.TryGetValue(inv.InventoryID, out Action<object> send))
		{
			send(packet);
			return;
		}
		capi.Network.SendBlockEntityPacket(pos.X, pos.InternalY, pos.Z, packet);
	}

	/// <summary>Запросить содержимое всех сундуков, входящих в инвентарь (merged или одиночный сундук).</summary>
	public static void RequestContents(ICoreClientAPI capi, InventoryBase inventory)
	{
		foreach (var (inv, pos) in Containers(capi, inventory))
		{
			RequestContents(capi, inv, pos);
		}
	}

	/// <summary>Все сундуки, из которых состоит инвентарь, с их позициями.</summary>
	public static IEnumerable<(InventoryBase inv, BlockPos pos)> Containers(ICoreClientAPI capi, InventoryBase inventory)
	{
		if (inventory is MergedInventory merged)
		{
			return merged.Parts;
		}
		BlockPos pos = ContainerPos(capi, inventory);
		if (pos != null)
		{
			return new[] { (inventory, pos) };
		}
		// сумка на земле, седельные сумки и т.п.: без позиции сундука — запросить содержимое нельзя,
		// пакеты уходят обычным способом, но переносить в них и из них можно
		if (inventory != null && !(inventory is InventoryBasePlayer))
		{
			return new[] { (inventory, (BlockPos)null) };
		}
		return Array.Empty<(InventoryBase, BlockPos)>();
	}

	/// <summary>Позиция сундука-владельца инвентаря или null, если это не инвентарь открываемого контейнера.</summary>
	public static BlockPos ContainerPos(ICoreClientAPI capi, IInventory inventory)
	{
		if (!(inventory is InventoryBase inv) || inv.Pos == null || inv is InventoryBasePlayer)
		{
			return null;
		}
		BlockEntityOpenableContainer be = capi.World.BlockAccessor.GetBlockEntity<BlockEntityOpenableContainer>(inv.Pos);
		if (be == null || be.Inventory != inv)
		{
			return null;
		}
		return inv.Pos;
	}

	/// <summary>
	/// Отправка инвентарного пакета клиента. Если пакет касается сундука — через пакет блок-сущности
	/// этого сундука (с серверной проверкой дальности и откатом), иначе — обычным способом.
	/// </summary>
	public static void SendPacket(ICoreClientAPI capi, object obj)
	{
		if (!(obj is Packet_Client packet))
		{
			return;
		}
		IPlayerInventoryManager manager = capi.World.Player.InventoryManager;
		// окна со своим способом отправки (сумка на земле, животное) — так же, как их слотовая сетка
		string[] ids = packet.Id switch
		{
			7 => new[] { packet.ActivateInventorySlot?.TargetInventoryId },
			8 => new[] { packet.MoveItemstack?.SourceInventoryId, packet.MoveItemstack?.TargetInventoryId },
			9 => new[] { packet.Flipitemstacks?.TargetInventoryId, packet.Flipitemstacks?.SourceInventoryId },
			_ => Array.Empty<string>()
		};
		foreach (string id in ids)
		{
			if (id != null && senders.TryGetValue(id, out Action<object> send))
			{
				send(packet);
				return;
			}
		}
		BlockPos pos = null;
		switch (packet.Id)
		{
		case 7:
			pos = ContainerPos(capi, manager.GetInventory(packet.ActivateInventorySlot?.TargetInventoryId ?? ""));
			break;
		case 8:
			pos = ContainerPos(capi, manager.GetInventory(packet.MoveItemstack?.SourceInventoryId ?? ""))
				?? ContainerPos(capi, manager.GetInventory(packet.MoveItemstack?.TargetInventoryId ?? ""));
			break;
		case 9:
			pos = ContainerPos(capi, manager.GetInventory(packet.Flipitemstacks?.TargetInventoryId ?? ""))
				?? ContainerPos(capi, manager.GetInventory(packet.Flipitemstacks?.SourceInventoryId ?? ""));
			break;
		}
		if (pos != null)
		{
			capi.Network.SendBlockEntityPacket(pos.X, pos.InternalY, pos.Z, packet);
		}
		else
		{
			capi.Network.SendPacketClient(packet);
		}
	}

	/// <summary>
	/// Выполнить действие, когда все сундуки инвентаря получили актуальные данные с сервера.
	/// Пока ответ не пришёл — ждём; по таймауту действие отменяется.
	/// </summary>
	public static void RunWhenSynced(ICoreClientAPI capi, InventoryBase inventory, Action action)
	{
		long start = capi.InWorldEllapsedMilliseconds;
		Try(0f);
		void Try(float dt)
		{
			bool waiting = Containers(capi, inventory).Any(c => IsPending(c.inv));
			if (!waiting)
			{
				action();
				return;
			}
			if (capi.InWorldEllapsedMilliseconds - start > Timeout)
			{
				capi.TriggerIngameError(typeof(InventorySync), "inventoryorganizer-nosync", Lang.Get("inventoryorganizer:nosync"));
				RequestContents(capi, inventory);
				return;
			}
			capi.Event.RegisterCallback(Try, 50);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(InventoryNetworkUtil), "UpdateFromPacket", new Type[]
	{
		typeof(IWorldAccessor),
		typeof(Packet_InventoryContents)
	})]
	public static void OnContentsReceived(InventoryBase ___inv)
	{
		if (___inv != null)
		{
			pending.Remove(___inv.InventoryID);
		}
	}
}
