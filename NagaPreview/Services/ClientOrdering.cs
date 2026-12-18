using NagaPreview.Models;

namespace NagaPreview.Services;

// The user's client order (character names). Position hotkeys, next/previous, Arrange and the client
// list all follow it. Pure list logic so the log-replay harness can test it.
public static class ClientOrdering
{
    // Appends characters the order doesn't know yet (alphabetically among themselves). True if it changed.
    public static bool Learn(List<string> order, IEnumerable<string> names)
    {
        var known = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase);
        var added = names.Where(n => !string.IsNullOrWhiteSpace(n) && known.Add(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        order.AddRange(added);
        return added.Count > 0;
    }

    // Logged-in clients in the user's order, then clients still at character select (by PID).
    public static List<EveClient> Sort(IEnumerable<EveClient> clients, IReadOnlyList<string> order)
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < order.Count; i++) index.TryAdd(order[i], i);
        return clients
            .OrderBy(c => c.IsLoggedIn && index.TryGetValue(c.DisplayName, out var i) ? i : int.MaxValue)
            .ThenBy(c => c.IsLoggedIn ? 0 : 1)
            .ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.ProcessId)
            .ToList();
    }

    // Moves one character to a new index (clamped). False if nothing changed.
    public static bool Move(List<string> order, string name, int newIndex)
    {
        int old = order.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (old < 0) return false;
        newIndex = Math.Clamp(newIndex, 0, order.Count - 1);
        if (newIndex == old) return false;
        var item = order[old];
        order.RemoveAt(old);
        order.Insert(newIndex, item);
        return true;
    }

    // After a reorder the previews swap places: the k-th character (new order) that has a position takes
    // the position the k-th character had in the old order. Characters without a position are left alone.
    public static Dictionary<string, T> Reassign<T>(IReadOnlyList<string> oldOrder, IReadOnlyList<string> newOrder, IReadOnlyDictionary<string, T> positions)
    {
        var slots = oldOrder.Where(positions.ContainsKey).Select(n => positions[n]).ToList();
        var names = newOrder.Where(positions.ContainsKey).ToList();
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        for (int k = 0; k < names.Count && k < slots.Count; k++) result[names[k]] = slots[k];
        return result;
    }
}
