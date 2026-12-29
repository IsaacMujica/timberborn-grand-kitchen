using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.BlueprintSystem;
using Timberborn.Buildings;
using Timberborn.EntitySystem;
using Timberborn.InventorySystem;
using Timberborn.Persistence;
using Timberborn.WorkSystem;
using Timberborn.Workshops;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace GrandKitchenLines
{
    public record GrandKitchenLinesSpec : ComponentSpec
    {
        [Serialize]
        public int Lines { get; init; }
    }

    /// <summary>
    /// Line 0 is the stock Manufactory (its recipe, progress, fuel). Lines 1.. keep the same four values here. While a worker of
    /// line k decides or works, <see cref="Enter"/> exchanges line k's values with the Manufactory's, the stock code runs on them,
    /// and <see cref="Exit"/> exchanges them back. Exchange is its own inverse, so line 0's values sit in slot k meanwhile.
    /// </summary>
    public class GrandKitchenLines : BaseComponent, IAwakableComponent, IPersistentEntity, IFinishedStateListener, IInitializableEntity, IDeletableEntity
    {
        private static readonly ComponentKey Key = new ComponentKey("GrandKitchenLines");
        private static readonly AccessTools.FieldRef<Manufactory, RecipeSpec> RecipeRef = AccessTools.FieldRefAccess<Manufactory, RecipeSpec>("<CurrentRecipe>k__BackingField");
        private static readonly AccessTools.FieldRef<Manufactory, float> ProgressRef = AccessTools.FieldRefAccess<Manufactory, float>("<ProductionProgress>k__BackingField");
        private static readonly AccessTools.FieldRef<Manufactory, float> FuelRef = AccessTools.FieldRefAccess<Manufactory, float>("<FuelRemaining>k__BackingField");
        private static readonly AccessTools.FieldRef<Manufactory, bool> ConsumedRef = AccessTools.FieldRefAccess<Manufactory, bool>("_ingredientsConsumed");

        private struct Line
        {
            public RecipeSpec Recipe;
            public float Progress;
            public float Fuel;
            public bool Consumed;
        }

        private Line[] _lines;
        private int _entered;
        private Manufactory _manufactory;
        private Workplace _workplace;
        private PausableBuilding _paused;
        private Dictionary<string, int> _storableAtSetup;

        public Manufactory Manufactory => _manufactory;
        public int LineCount => _lines.Length;
        public static bool On => LinesSwitch.On;

        public void Awake()
        {
            _manufactory = GetComponent<Manufactory>();
            _workplace = GetComponent<Workplace>();
            _paused = GetComponent<PausableBuilding>();
            _lines = new Line[Mathf.Max(1, GetComponent<GrandKitchenLinesSpec>().Lines)];
        }

        public void InitializeEntity()
        {
            Patches.Live.Add(GameObject, this);
            Patches.EnsureApplied();
            SnapshotStorable();
            // Self-check: the blueprint rule (check_mod.py) also makes every line combination safe; recheck it at load.
            var feeds = LineRules.Feeds(_manufactory.ProductionRecipes.Select(r => (r.Id,
                r.Ingredients.Select(g => g.Id).Concat(r.ConsumesFuel ? new[] { r.Fuel } : new string[0]),
                r.Products.Select(g => g.Id))));
            if (feeds.Count > 0)
            {
                Debug.LogError($"[GrandKitchenLines] {Name}: a line's output feeds another line's input, so lines can starve each other: {string.Join("; ", feeds)}");
            }
        }

        /// Recipe of line i, wherever its values are right now.
        public RecipeSpec RecipeOf(int i)
        {
            if (i == 0)
            {
                return _entered == 0 ? _manufactory.CurrentRecipe : _lines[_entered].Recipe;
            }
            return i == _entered ? _manufactory.CurrentRecipe : _lines[i].Recipe;
        }

        public float ProgressOf(int i) => i == 0 ? (_entered == 0 ? _manufactory.ProductionProgress : _lines[_entered].Progress)
            : i == _entered ? _manufactory.ProductionProgress : _lines[i].Progress;

        public float FuelOf(int i) => i == 0 ? (_entered == 0 ? _manufactory.FuelRemaining : _lines[_entered].Fuel)
            : i == _entered ? _manufactory.FuelRemaining : _lines[i].Fuel;

        public bool ConsumedOf(int i) => i == 0 ? (_entered == 0 ? ConsumedRef(_manufactory) : _lines[_entered].Consumed)
            : i == _entered ? ConsumedRef(_manufactory) : _lines[i].Consumed;

        /// Workers of line i (a line without a recipe counts its workers under line 0).
        public int WorkersOf(int i)
        {
            if (!_workplace)
            {
                return 0;
            }
            var workers = _workplace.AssignedWorkers;
            var count = 0;
            for (var w = 0; w < workers.Count; w++)
            {
                if (LineOfWorker(workers[w]) == i) count++;
            }
            return count;
        }

        public bool Paused => _paused && _paused.Paused;

        /// Inputs for line i are in stock now (shared inventory, so lines compete for the same goods): Consumed, or every
        /// ingredient UnreservedAmountInStock >= amount; for a fuel recipe also FuelOf(i) > 0 or UnreservedAmountInStock(fuel) > 0.
        public bool HasInputs(int i)
        {
            var recipe = RecipeOf(i);
            if (recipe == null)
            {
                return false;
            }
            if (ConsumedOf(i))
            {
                return true;
            }
            var inventory = _manufactory.Inventory;
            for (var k = 0; k < recipe.Ingredients.Length; k++)
            {
                var g = recipe.Ingredients[k];
                if (inventory.UnreservedAmountInStock(g.Id) < g.Amount) return false;
            }
            if (recipe.ConsumesFuel && FuelOf(i) <= 0f && inventory.UnreservedAmountInStock(recipe.Fuel) <= 0) return false;
            return true;
        }

        public void SetLineRecipe(int i, RecipeSpec recipe)
        {
            if (i == 0)
            {
                _manufactory.SetRecipe(recipe);
                return;
            }
            _lines[i] = new Line { Recipe = recipe };
            RefreshAllowedGoods();
        }

        /// Line a worker belongs to; a line without a recipe lends its workers to line 0.
        public int LineOfWorker(Worker worker)
        {
            if (!_workplace || !worker)
            {
                return 0;
            }
            var workers = _workplace.AssignedWorkers;
            var index = -1;
            for (var w = 0; w < workers.Count; w++)
            {
                if (workers[w] == worker)
                {
                    index = w;
                    break;
                }
            }
            var line = LineRules.LineOf(index, _lines.Length);
            return _lines[line].Recipe == null ? 0 : line;
        }

        /// Returns false when nothing was exchanged (line 0, or already entered by an outer call).
        public bool Enter(Worker worker)
        {
            if (_entered != 0)
            {
                return false;
            }
            var line = LineOfWorker(worker);
            if (line == 0)
            {
                return false;
            }
            Exchange(line);
            _entered = line;
            return true;
        }

        public void Exit()
        {
            var line = _entered;
            _entered = 0;
            Exchange(line);
        }

        private void Exchange(int i)
        {
            var m = _manufactory;
            var held = _lines[i];
            _lines[i] = new Line { Recipe = RecipeRef(m), Progress = ProgressRef(m), Fuel = FuelRef(m), Consumed = ConsumedRef(m) };
            RecipeRef(m) = held.Recipe;
            ProgressRef(m) = held.Progress;
            FuelRef(m) = held.Fuel;
            ConsumedRef(m) = held.Consumed;
        }

        // Storable amount per good before any attachment; Attached Storage raises it later (its first scan is 25 ticks in).
        private void SnapshotStorable()
        {
            if (_storableAtSetup != null || !_manufactory || _manufactory.Inventory == null) return;
            _storableAtSetup = new Dictionary<string, int>();
            foreach (var g in _manufactory.Inventory.AllowedGoods)
            {
                _storableAtSetup[g.StorableGood.GoodId] = g.Amount;
            }
        }

        private int Storable(string goodId)
        {
            foreach (var g in _manufactory.Inventory.AllowedGoods)
            {
                if (g.StorableGood.GoodId == goodId) return g.Amount;
            }
            return 0;
        }

        /// Stock limit per good is the current recipe's capacity; with lines it is the sum over every line's recipe,
        /// plus any room an attached storage added to the inventory (Output or Input mode).
        public int AllowedAmount(string goodId)
        {
            SnapshotStorable();
            var total = LinesTotal(goodId);
            if (_storableAtSetup == null) return total;
            return LineRules.WithAttached(total, Storable(goodId), _storableAtSetup.TryGetValue(goodId, out var b) ? b : 0);
        }

        private int LinesTotal(string goodId)
        {
            var total = 0;
            for (var i = 0; i < _lines.Length; i++)
            {
                var recipe = RecipeOf(i);
                if (recipe != null)
                {
                    total += Capacity(recipe, goodId);
                }
            }
            return total;
        }

        // Same per-recipe limits as the stock RecipeGoodDisallower.SetLimitsForRecipe (later entries overwrite earlier ones).
        private static int Capacity(RecipeSpec recipe, string goodId)
        {
            var limit = 0;
            foreach (var g in recipe.Ingredients)
            {
                if (g.Id == goodId) limit = recipe.GetCapacity(g.ToGoodAmount());
            }
            foreach (var g in recipe.Products)
            {
                if (g.Id == goodId) limit = recipe.GetCapacity(g.ToGoodAmount());
            }
            if (recipe.ConsumesFuel && recipe.Fuel == goodId)
            {
                limit = recipe.FuelCapacity;
            }
            return limit;
        }

        /// Tells the inventory that the allowed amount of every good this building can use may have changed.
        public void RefreshAllowedGoods()
        {
            var disallower = GetComponent<IGoodDisallower>();
            if (disallower == null || !On)
            {
                return;
            }
            var goods = new HashSet<string>();
            foreach (var r in _manufactory.ProductionRecipes)
            {
                goods.UnionWith(r.Ingredients.Select(g => g.Id));
                goods.UnionWith(r.Products.Select(g => g.Id));
                if (r.ConsumesFuel) goods.Add(r.Fuel);
            }
            Patches.RaiseDisallowedGoodsChanged(disallower, goods);
        }

        // Add again here: if the stock disallower's finished hook ran before our InitializeEntity, this refresh corrects it.
        public void OnEnterFinishedState()
        {
            Patches.Live.Add(GameObject, this);
            Patches.EnsureApplied();
            RefreshAllowedGoods();
        }

        public void DeleteEntity() => Patches.Live.Remove(GameObject);

        public void OnExitFinishedState()
        {
        }

        public void Save(IEntitySaver entitySaver)
        {
            var saver = entitySaver.GetComponent(Key);
            for (var i = 1; i < _lines.Length; i++)
            {
                var line = _lines[i];
                if (line.Recipe == null) continue;
                saver.Set(new PropertyKey<string>($"Recipe{i}"), line.Recipe.Id);
                saver.Set(new PropertyKey<float>($"Progress{i}"), line.Progress);
                saver.Set(new PropertyKey<float>($"Fuel{i}"), line.Fuel);
                saver.Set(new PropertyKey<bool>($"Consumed{i}"), line.Consumed);
            }
        }

        public void Load(IEntityLoader entityLoader)
        {
            if (!entityLoader.TryGetComponent(Key, out var loader)) return;
            for (var i = 1; i < _lines.Length; i++)
            {
                var recipeKey = new PropertyKey<string>($"Recipe{i}");
                if (!loader.Has(recipeKey)) continue;
                var id = loader.Get(recipeKey);
                var recipe = _manufactory.ProductionRecipes.FirstOrDefault(r => r.Id == id);
                if (recipe == null) continue;
                _lines[i] = new Line
                {
                    Recipe = recipe,
                    Progress = loader.Get(new PropertyKey<float>($"Progress{i}")),
                    Fuel = loader.Get(new PropertyKey<float>($"Fuel{i}")),
                    Consumed = loader.Get(new PropertyKey<bool>($"Consumed{i}")),
                };
            }
        }
    }
}
