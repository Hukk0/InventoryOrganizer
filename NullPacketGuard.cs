using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

/// <summary>
/// Наши префиксы на InventoryBase.ActivateSlot (Shift+клик с сеткой как слотами, Ctrl+клик) сами отправляют пакеты
/// и возвращают null — игра это допускает: её сетка слотов при null ничего не шлёт.
/// Но другие моды (например AutoLoot Reforged) отправляют результат ActivateSlot не глядя,
/// и сериализация null-пакета роняет игру. Поэтому null-пакеты в клиентских Send*Packet просто пропускаем.
/// </summary>
[HarmonyPatch]
public static class NullPacketGuard
{
	public static IEnumerable<MethodBase> TargetMethods()
	{
		var type = AccessTools.TypeByName("Vintagestory.Client.NoObf.NetworkAPI");
		if (type == null)
		{
			return Enumerable.Empty<MethodBase>();
		}
		string[] names = { "SendPacketClient", "SendEntityPacket", "SendEntityPacketWithOffset", "SendBlockEntityPacket", "SendBlockEntityPacketWithOffset" };
		return AccessTools.GetDeclaredMethods(type)
			.Where(m => names.Contains(m.Name))
			.Where(m => { var p = m.GetParameters(); return p.Length > 0 && p[p.Length - 1].ParameterType == typeof(object); })
			.Cast<MethodBase>();
	}

	public static bool Prefix(object[] __args)
	{
		return __args[__args.Length - 1] != null;
	}
}
