using System;
using System.Collections.Generic;
using System.Linq;

namespace GrandKitchenLines
{
    public enum LineStatus { Working, Waiting, NoWorkers, Paused, NoRecipe }

    /// Game-free rules, shared with the test project.
    public static class LineRules
    {
        /// Line of a worker: its place in the workplace list, wrapped over the lines (15 workers, 3 lines: 5 each).
        public static int LineOf(int workerIndex, int lineCount) => workerIndex < 0 || lineCount <= 0 ? 0 : workerIndex % lineCount;

        /// Allowed amount of one good with lines: the sum over the lines' recipes, plus what other mods (Attached Storage)
        /// added to the inventory's storable amount since the building was set up. The game caps stock at
        /// Min(disallower allowed amount, storable amount), so without the extra the attached room is never used.
        public static int WithAttached(int linesTotal, int storableNow, int storableAtSetup) =>
            linesTotal + System.Math.Max(0, storableNow - storableAtSetup);

        /// Live kitchens by entity, so the patches on every manufactory can skip GetComponent. Keys compare by reference
        /// (no Unity equality call). Not thread-safe: main thread only, like the game code it is called from.
        public sealed class Register<TKey, TValue> where TKey : class where TValue : class
        {
            private readonly Dictionary<TKey, TValue> _map = new Dictionary<TKey, TValue>(new ByReference());

            public int Count => _map.Count;
            public void Add(TKey key, TValue value) { if (key != null) _map[key] = value; }
            public void Remove(TKey key) { if (key != null) _map.Remove(key); }
            public void Clear() => _map.Clear();

            public bool TryGet(TKey key, out TValue value)
            {
                value = null;
                return _map.Count != 0 && key != null && _map.TryGetValue(key, out value);
            }

            private sealed class ByReference : IEqualityComparer<TKey>
            {
                public bool Equals(TKey a, TKey b) => ReferenceEquals(a, b);
                public int GetHashCode(TKey k) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k);
            }
        }

        /// Runs an action the first time only (lazy Harmony patching). Marked done before the action runs, so a failed
        /// patch is not retried for every kitchen. Not thread-safe: main thread only.
        public sealed class Once
        {
            public bool Done { get; private set; }

            public bool Run(System.Action action)
            {
                if (Done) return false;
                Done = true;
                action();
                return true;
            }
        }

        /// Pairs "producer -> consumer (good)" where one recipe's product is another recipe's ingredient. Empty = the lines can't feed each other.
        public static List<string> Feeds(IEnumerable<(string Id, IEnumerable<string> Inputs, IEnumerable<string> Outputs)> recipes)
        {
            var list = new List<(string Id, HashSet<string> In, IEnumerable<string> Out)>();
            foreach (var r in recipes)
            {
                list.Add((r.Id, new HashSet<string>(r.Inputs), r.Outputs));
            }
            var found = new List<string>();
            foreach (var producer in list)
            {
                foreach (var consumer in list)
                {
                    foreach (var good in producer.Out)
                    {
                        if (consumer.In.Contains(good))
                        {
                            found.Add($"{producer.Id} -> {consumer.Id} ({good})");
                        }
                    }
                }
            }
            return found;
        }

        /// Priority: no recipe, paused, no workers, missing ingredients, else working.
        public static LineStatus Status(bool hasRecipe, bool paused, int workers, bool hasInputs)
        {
            if (!hasRecipe) return LineStatus.NoRecipe;
            if (paused) return LineStatus.Paused;
            if (workers <= 0) return LineStatus.NoWorkers;
            return hasInputs ? LineStatus.Working : LineStatus.Waiting;
        }

        /// Work hours to the next meal: (1 - progress) * cycle / (workers * efficiency). Null when the line can't progress
        /// (workers <= 0, efficiency <= 0 or cycle <= 0). Progress is clamped to 0..1.
        public static float? HoursLeft(float progress, float cycleHours, int workers, float efficiency)
        {
            if (workers <= 0 || efficiency <= 0f || cycleHours <= 0f) return null;
            var done = System.Math.Max(0f, System.Math.Min(1f, progress));
            return (1f - done) * cycleHours / (workers * efficiency);
        }

        /// Hours per meal with this line's own workers (stock divides by all desired workers). Null when workers <= 0.
        public static float? HoursPerMeal(float cycleHours, int workers)
        {
            if (workers <= 0) return null;
            return cycleHours / workers;
        }

        /// Same number format as the stock ManufactoryDescriber.GetCraftingTimeFormat: "0.##" below 1, "0.#" below 10, else "F0".
        public static string HoursFormat(float hours) => hours < 1f ? "0.##" : hours < 10f ? "0.#" : "F0";

        /// Items sorted A-Z by display name with the given culture (ignore case), stable for equal names.
        public static List<T> SortByName<T>(IEnumerable<T> items, System.Func<T, string> name, System.Globalization.CultureInfo culture) =>
            items.OrderBy(name, StringComparer.Create(culture, true)).ToList();
    }
}
