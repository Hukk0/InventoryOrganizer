using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// План сортировки: какой предмет в каком слоте должен оказаться, с учётом того, что слоты принимают не всё
/// (сумка для руды, колчан и т.п.). Без зависимостей от игры: предметы и слоты — номера, «принимает ли» — таблица.
/// Предмет i в начале лежит в слоте start[i].
/// </summary>
public static class SortPlan
{
	/// <param name="order">Предметы в порядке сортировки.</param>
	/// <param name="start">Где предмет лежит сейчас.</param>
	/// <param name="classOf">Вид слота: слоты одного вида принимают одно и то же.</param>
	/// <param name="accepts">Принимает ли вид слота предмет: [предмет][вид].</param>
	/// <param name="slotOrder">В каком порядке занимать слоты (сначала особые, потом обычные).</param>
	/// <returns>Для каждого слота — номер предмета или -1.</returns>
	/// <remarks>
	/// Каждый слот по очереди получает первый по порядку предмет, который он принимает, если при этом всем остальным
	/// предметам ещё хватает подходящих мест. Запасная раскладка (place) всё время полная: она начинается с того, как
	/// предметы лежат сейчас, поэтому места хватит всегда.
	/// </remarks>
	public static int[] Build(int[] order, int[] start, int[] classOf, bool[][] accepts, int[] slotOrder)
	{
		int classes = classOf.Length == 0 ? 0 : classOf.Max() + 1;
		int[] place = start.Select(s => classOf[s]).ToArray();
		int[] free = new int[classes];
		foreach (int c in classOf)
		{
			free[c]++;
		}
		foreach (int c in place)
		{
			free[c]--;
		}
		bool[] done = new bool[start.Length];
		int[] target = Enumerable.Repeat(-1, classOf.Length).ToArray();
		List<int> left = order.ToList();
		foreach (int slot in slotOrder)
		{
			int c = classOf[slot];
			for (int k = 0; k < left.Count; k++)
			{
				int item = left[k];
				if ((accepts[item][c] || place[item] == c) && Claim(item, c))
				{
					target[slot] = item;
					done[item] = true;
					left.RemoveAt(k);
					break;
				}
			}
		}
		return target;

		// отвести предмету место вида c, при необходимости сдвинув ещё не поставленные предметы
		bool Claim(int item, int c)
		{
			int from = place[item];
			if (from == c)
			{
				return true;
			}
			if (free[c] > 0)
			{
				free[c]--;
				free[from]++;
				place[item] = c;
				return true;
			}
			// свободных мест этого вида нет: ищем цепочку сдвигов до вида, где место есть (или освобождается из-под item)
			int[] via = Enumerable.Repeat(-1, classes).ToArray();
			bool[] seen = new bool[classes];
			Queue<int> queue = new Queue<int>();
			queue.Enqueue(c);
			seen[c] = true;
			while (queue.Count > 0)
			{
				int cur = queue.Dequeue();
				for (int j = 0; j < place.Length; j++)
				{
					if (done[j] || j == item || place[j] != cur)
					{
						continue;
					}
					for (int next = 0; next < classes; next++)
					{
						if (seen[next] || !accepts[j][next])
						{
							continue;
						}
						seen[next] = true;
						via[next] = j;
						if (free[next] > 0 || next == from)
						{
							free[from]++;
							free[next]--;
							for (int at = next; at != c;)
							{
								int moved = via[at];
								int prev = place[moved];
								place[moved] = at;
								at = prev;
							}
							place[item] = c;
							return true;
						}
						queue.Enqueue(next);
					}
				}
			}
			return false;
		}
	}

	/// <summary>
	/// Выполнить план перестановками двух слотов. swap(a, b) меняет содержимое слотов (b может быть пуст) и говорит,
	/// получилось ли; fits(предмет, слот) — проверка заранее, чтобы не пробовать заведомо невозможное.
	/// </summary>
	public static void Run(int[] target, int[] start, int[] slotOrder, Func<int, int, bool> fits, Func<int, int, bool> swap)
	{
		int[] at = Enumerable.Repeat(-1, target.Length).ToArray();
		int[] where = start.ToArray();
		for (int i = 0; i < start.Length; i++)
		{
			at[start[i]] = i;
		}
		// второй и третий проход — для того, что сначала мешали соседи
		for (int pass = 0; pass < 3; pass++)
		{
			bool all = true;
			foreach (int slot in slotOrder)
			{
				int want = target[slot];
				if (want < 0 || at[slot] == want)
				{
					continue;
				}
				int source = where[want];
				int here = at[slot];
				if (here >= 0 && !fits(here, source))
				{
					// то, что здесь лежит, туда нельзя: убираем его сначала в свободный подходящий слот
					int spare = Array.FindIndex(slotOrder, s => at[s] < 0 && fits(here, s));
					if (spare < 0 || !Swap(slot, slotOrder[spare]))
					{
						all = false;
						continue;
					}
				}
				all &= Swap(source, slot);
			}
			if (all)
			{
				return;
			}
		}

		// из занятого a в b
		bool Swap(int a, int b)
		{
			if (!swap(a, b))
			{
				return false;
			}
			(at[a], at[b]) = (at[b], at[a]);
			if (at[a] >= 0)
			{
				where[at[a]] = a;
			}
			if (at[b] >= 0)
			{
				where[at[b]] = b;
			}
			return true;
		}
	}
}
