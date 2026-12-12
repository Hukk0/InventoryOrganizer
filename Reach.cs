using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

/// <summary>
/// Дальность взаимодействия с блоком, посчитанная так же, как это делает сервер (1.22):
/// ServerPlayer.isInInteractionRangeOf — расстояние от глаз игрока до ближайшей точки
/// selection box'ов блока должно быть &lt;= PickingRange + slack (сервер использует slack = 0.25).
/// Если сервер отклонит открытие (пакет 1000), он молча НЕ откроет инвентарь,
/// а клиент будет думать что сундук открыт — отсюда «фейковые» предметы.
/// </summary>
public static class Reach
{
	/// <summary>Запас, который даёт сервер при проверке (BlockEntity.CachedAccessPerms -> IsInInteractionRangeOf(pos)).</summary>
	public const float ServerSlack = 0.25f;

	/// <summary>
	/// Запас при открытии сундуков. Меньше серверного: позиция игрока на сервере немного отстаёт
	/// от клиентской, поэтому открываем только то, что сервер гарантированно примет.
	/// </summary>
	public const float OpenSlack = 0f;

	public static Vec3d EyePos(IClientPlayer player)
	{
		EntityPlayer entity = player.Entity;
		return new Vec3d(entity.Pos.X + entity.LocalEyePos.X, entity.Pos.Y + entity.LocalEyePos.Y, entity.Pos.Z + entity.LocalEyePos.Z);
	}

	public static double DistanceTo(ICoreClientAPI api, BlockPos pos)
	{
		IClientPlayer player = api.World.Player;
		if (player?.Entity == null || player.Entity.Pos.Dimension != pos.dimension)
		{
			return double.PositiveInfinity;
		}
		Vec3d eye = EyePos(player);
		IBlockAccessor accessor = api.World.BlockAccessor;
		Cuboidf[] boxes = accessor.GetBlock(pos).GetSelectionBoxes(accessor, pos);
		if (boxes == null || boxes.Length == 0)
		{
			return Math.Sqrt(eye.SquareDistanceTo(pos.X, pos.Y, pos.Z));
		}
		double min = double.PositiveInfinity;
		foreach (Cuboidf box in boxes)
		{
			min = Math.Min(min, box.ToDouble().Translate(pos.X, pos.Y, pos.Z).ShortestDistanceFrom(eye.X, eye.Y, eye.Z));
		}
		return min;
	}

	public static bool InRange(ICoreClientAPI api, BlockPos pos, float slack)
	{
		return api.World.Player?.WorldData != null && DistanceTo(api, pos) <= api.World.Player.WorldData.PickingRange + slack;
	}
}
