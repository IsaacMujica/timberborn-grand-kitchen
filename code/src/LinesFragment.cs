using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.DropdownSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.GoodsUI;
using Timberborn.Localization;
using Timberborn.TooltipSystem;
using Timberborn.Workshops;
using Timberborn.WorkshopsUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace GrandKitchenLines
{
    /// With lines on, one card per line replaces the stock recipe dropdown and progress block (line 1 keeps its stock row hidden).
    public sealed class LinesFragment : IEntityPanelFragment
    {
        private const string NoRecipe = "Manufactory.NoRecipeOption";
        private const string FuelKey = "Work.FuelRemaining";
        private const string HeaderKey = "GrandKitchenLines.Header";
        private const string WorkerOneKey = "GrandKitchenLines.WorkerOne";
        private const string WorkerManyKey = "GrandKitchenLines.WorkerMany";
        private const string NextMealKey = "GrandKitchenLines.NextMeal";
        private const string NextMealNoneKey = "GrandKitchenLines.NextMealNone";
        private const string PerMealKey = "GrandKitchenLines.PerMeal";
        private const string PerMealNoneKey = "GrandKitchenLines.PerMealNone";
        private const string NoRecipeLineKey = "GrandKitchenLines.NoRecipeLine";
        private const string NoRecipeFirstKey = "GrandKitchenLines.NoRecipeFirst";
        private const string IngredientKey = "GrandKitchenLines.Ingredient";
        private const string SplitTooltipKey = "GrandKitchenLines.SplitTooltip";
        // Indexed by (int)LineStatus.
        private static readonly string[] StatusKeys =
        {
            "GrandKitchenLines.Status.Working", "GrandKitchenLines.Status.Waiting", "GrandKitchenLines.Status.NoWorkers",
            "GrandKitchenLines.Status.Paused", "GrandKitchenLines.Status.NoRecipe",
        };
        // Stock warning text colour: CommonStyle.uss .game-text--red is "color: red". Set inline, because the class alone loses
        // to .entity-panel__text (same specificity, later style sheet), which these labels copy from the stock fuel line.
        private static readonly Color ShortColor = Color.red;
        // Read-only call of a private stock method (power and limiter efficiency); not a Harmony patch. Null: use 1.
        private static readonly Func<Manufactory, float> Efficiency = LoadEfficiency();

        private readonly VisualElementLoader _loader;
        private readonly DropdownItemsSetter _itemsSetter;
        private readonly ILoc _loc;
        private readonly ITooltipRegistrar _tooltips;
        private readonly GoodDescriber _goods;
        private readonly ManufactoryInventoryFragment _inventory;
        private readonly List<Card> _cards = new List<Card>();
        private VisualElement _root;
        private VisualElement _stockRecipe;
        private VisualElement _stockProgress;
        private GrandKitchenLines _lines;
        private BaseComponent _entity;
        private ManufactoryDescriber _describer;

        public LinesFragment(VisualElementLoader loader, DropdownItemsSetter itemsSetter, ILoc loc, ITooltipRegistrar tooltips,
            GoodDescriber goods, ManufactoryInventoryFragment inventory)
        {
            _loader = loader;
            _itemsSetter = itemsSetter;
            _loc = loc;
            _tooltips = tooltips;
            _goods = goods;
            _inventory = inventory;
        }

        public VisualElement InitializeFragment()
        {
            _root = new VisualElement();
            _root.style.display = DisplayStyle.None;
            return _root;
        }

        public void ShowFragment(BaseComponent entity)
        {
            _lines = entity.GetComponent<GrandKitchenLines>();
            if (!GrandKitchenLines.On) _lines = null; // lines off: no rows, and UpdateFragment must not index them (16:37 slot crash)
            if (!_lines) return;
            _entity = entity;
            _describer = _lines.Manufactory.GetComponent<ManufactoryDescriber>();
            while (_cards.Count < _lines.LineCount)
            {
                _cards.Add(CreateCard());
            }
            for (var i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                card.Root.style.display = i < _lines.LineCount ? DisplayStyle.Flex : DisplayStyle.None;
                if (i >= _lines.LineCount) continue;
                _itemsSetter.SetLocalizableItems(card.Dropdown, new LineDropdown(_lines, i, _loc, OnLineChanged));
                card.Reset();
            }
            PlaceAndHideStock();
            _root.style.display = DisplayStyle.Flex;
        }

        public void ClearFragment()
        {
            _lines = null;
            _entity = null;
            _root.style.display = DisplayStyle.None;
        }

        public void UpdateFragment()
        {
            if (!_lines) return;
            // The stock fragments show themselves again on every update; hide them after they ran.
            PlaceAndHideStock();
            var eff = Efficiency == null ? 1f : Efficiency(_lines.Manufactory);
            for (var i = 0; i < _lines.LineCount; i++)
            {
                UpdateCard(_cards[i], i, eff);
            }
        }

        private Card CreateCard()
        {
            var card = new Card(_loader, _tooltips);
            _root.Add(card.Root);
            return card;
        }

        /// Puts the card block right after the stock progress block and hides the stock recipe and progress blocks.
        private void PlaceAndHideStock()
        {
            var parent = _root.parent;
            if (parent == null) return;
            if (_stockRecipe == null || _stockProgress == null)
            {
                foreach (var child in parent.Children())
                {
                    if (child == _root) continue;
                    if (_stockRecipe == null && child.Q<Dropdown>("Recipes") != null) _stockRecipe = child;
                    if (_stockProgress == null && child.Q("ProgressText") != null) _stockProgress = child;
                }
            }
            if (_stockProgress != null && parent.IndexOf(_root) != parent.IndexOf(_stockProgress) + 1)
            {
                _root.RemoveFromHierarchy();
                parent.Insert(parent.IndexOf(_stockProgress) + 1, _root);
            }
            if (_stockRecipe != null) _stockRecipe.style.display = DisplayStyle.None;
            if (_stockProgress != null) _stockProgress.style.display = DisplayStyle.None;
        }

        private void UpdateCard(Card c, int i, float eff)
        {
            var recipe = _lines.RecipeOf(i);
            if (recipe != c.Recipe)
            {
                c.Recipe = recipe;
                c.InputWrapper.Clear();
                c.OutputWrapper.Clear();
                var count = 0;
                if (recipe != null)
                {
                    var (input, output) = _describer.DescribeRecipe(recipe);
                    c.InputWrapper.Add(input);
                    c.OutputWrapper.Add(output);
                    count = recipe.Ingredients.Length;
                }
                while (c.Ingredients.childCount > count)
                {
                    c.Ingredients.RemoveAt(c.Ingredients.childCount - 1);
                }
                while (c.Ingredients.childCount < count)
                {
                    var label = new Label();
                    CopyTextClasses(label, c.FuelRemaining);
                    c.Ingredients.Add(label);
                }
                c.Held = new int[count];
                Array.Fill(c.Held, -1);
                c.Dropdown.UpdateSelectedValue();
                c.Workers = -1; // forces the header and time labels to be written again
            }

            if (recipe == null)
            {
                if (c.Workers != -2)
                {
                    c.Workers = -2;
                    c.Header.text = i == 0 ? _loc.T(NoRecipeFirstKey) : _loc.T(NoRecipeLineKey, i + 1);
                }
                c.StatusText.style.display = DisplayStyle.None;
                c.Progress.style.display = DisplayStyle.None;
                c.NextMeal.style.display = DisplayStyle.None;
                c.Ingredients.style.display = DisplayStyle.None;
                return;
            }
            c.StatusText.style.display = DisplayStyle.Flex;
            c.Progress.style.display = DisplayStyle.Flex;
            c.NextMeal.style.display = DisplayStyle.Flex;
            c.Ingredients.style.display = DisplayStyle.Flex;

            var workers = _lines.WorkersOf(i);
            var status = LineRules.Status(true, _lines.Paused, workers, _lines.HasInputs(i));
            if (workers != c.Workers || status != c.Status)
            {
                c.Workers = workers;
                c.Status = status;
                var workerText = workers == 1 ? _loc.T(WorkerOneKey, 1) : _loc.T(WorkerManyKey, workers);
                c.Header.text = _loc.T(HeaderKey, i + 1, workerText);
                c.StatusText.text = _loc.T(StatusKeys[(int)status]);
            }

            var progress = _lines.ProgressOf(i);
            var percent = Mathf.FloorToInt(progress * 100);
            if (percent != c.Percent)
            {
                c.Percent = percent;
                c.ProgressText.text = percent + "%";
            }

            var perMeal = LineRules.HoursPerMeal(recipe.CycleDurationInHours, workers);
            var tenthsPerMeal = perMeal == null ? -1 : Mathf.RoundToInt(perMeal.Value * 10);
            if (tenthsPerMeal != c.TenthsPerMeal)
            {
                c.TenthsPerMeal = tenthsPerMeal;
                c.CraftingTime.text = perMeal == null ? _loc.T(PerMealNoneKey)
                    : _loc.T(PerMealKey, perMeal.Value.ToString(LineRules.HoursFormat(perMeal.Value)));
            }

            var left = status == LineStatus.Working ? LineRules.HoursLeft(progress, recipe.CycleDurationInHours, workers, eff) : null;
            var tenthsLeft = left == null ? -1 : Mathf.RoundToInt(left.Value * 10);
            if (tenthsLeft != c.TenthsLeft)
            {
                c.TenthsLeft = tenthsLeft;
                c.NextMeal.text = left == null ? _loc.T(NextMealNoneKey)
                    : _loc.T(NextMealKey, left.Value.ToString(LineRules.HoursFormat(left.Value)));
            }

            c.FuelRemaining.style.display = recipe.ConsumesFuel ? DisplayStyle.Flex : DisplayStyle.None;
            if (recipe.ConsumesFuel)
            {
                var fuelPercent = Mathf.FloorToInt(_lines.FuelOf(i) * 100);
                if (fuelPercent != c.FuelPercent)
                {
                    c.FuelPercent = fuelPercent;
                    c.FuelRemaining.text = _loc.T(FuelKey, fuelPercent.ToString());
                }
            }

            for (var k = 0; k < recipe.Ingredients.Length; k++)
            {
                var g = recipe.Ingredients[k];
                var held = _lines.Manufactory.Inventory.AmountInStock(g.Id);
                if (held == c.Held[k]) continue;
                c.Held[k] = held;
                var label = (Label)c.Ingredients[k];
                label.text = _loc.T(IngredientKey, _goods.GetDescribedGood(g.Id).DisplayName, held, g.Amount);
                label.style.color = held < g.Amount ? new StyleColor(ShortColor) : new StyleColor(StyleKeyword.Null);
            }
        }

        private void OnLineChanged(int line)
        {
            if (line > 0 && _entity != null)
            {
                _inventory.ClearFragment();
                _inventory.ShowFragment(_entity);
            }
        }

        private static Func<Manufactory, float> LoadEfficiency()
        {
            try
            {
                return AccessTools.MethodDelegate<Func<Manufactory, float>>(AccessTools.Method(typeof(Manufactory), "ProductionEfficiency"));
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Light panel text: copy the classes of a stock label; else the class our panel text uses.
        private static void CopyTextClasses(VisualElement target, VisualElement source)
        {
            if (source == null)
            {
                target.AddToClassList("entity-panel__text");
                return;
            }
            foreach (var c in source.GetClasses())
            {
                target.AddToClassList(c);
            }
        }

        /// One line block: the stock recipe row, the stock progress block and the rows we add (times, next meal, ingredients).
        private sealed class Card
        {
            public readonly VisualElement Root = new VisualElement();
            public readonly Label Header = new Label();
            // Second header row: the line's status, in the stock secondary text style (fits long Spanish texts).
            public readonly Label StatusText = new Label();
            public readonly VisualElement Row;
            public readonly Dropdown Dropdown;
            public readonly VisualElement Progress;
            public readonly Label ProgressText;
            public readonly Label CraftingTime;
            public readonly Label FuelRemaining;
            public readonly VisualElement InputWrapper;
            public readonly VisualElement OutputWrapper;
            public readonly Label NextMeal = new Label();
            public readonly VisualElement Ingredients = new VisualElement();
            // Last shown values, so labels are only written when they change.
            public RecipeSpec Recipe;
            public int Workers;
            public LineStatus Status;
            public int Percent;
            public int TenthsLeft;
            public int TenthsPerMeal;
            public int FuelPercent;
            public int[] Held;

            public Card(VisualElementLoader loader, ITooltipRegistrar tooltips)
            {
                Row = loader.LoadVisualElement("Game/EntityPanel/ManufactoryFragment");
                Dropdown = Row.Q<Dropdown>("Recipes");
                Progress = loader.LoadVisualElement("Game/EntityPanel/ProductionProgressFragment");
                Progress.style.display = DisplayStyle.Flex;
                ProgressText = Progress.Q<Label>("ProgressText");
                CraftingTime = Progress.Q<Label>("CraftingTime");
                FuelRemaining = Progress.Q<Label>("FuelRemaining");
                InputWrapper = Progress.Q<VisualElement>("InputWrapper");
                OutputWrapper = Progress.Q<VisualElement>("OutputWrapper");
                var stock = Row.Query<Label>().Where(l => l.GetFirstAncestorOfType<Dropdown>() == null).First(); // not the dropdown's own text
                CopyTextClasses(Header, stock);
                CopyTextClasses(NextMeal, FuelRemaining);
                tooltips.RegisterLocalizable(Header, SplitTooltipKey);
                Root.style.marginBottom = 6;
                StatusText.AddToClassList("entity-panel__sub-text");
                // Stock panels never put text on the tan frame: every fragment's text sits in a green sub-box
                // (ManufactoryFragment.uxml: entity-sub-panel bg-sub-box--green). So the two header rows go in that box, above the dropdown.
                var box = Row.Q<VisualElement>("ManufactoryFragment") ?? Row;
                box.Insert(0, StatusText);
                box.Insert(0, Header);
                Root.Add(Row);
                Root.Add(Progress);
                // Same reason: the next-meal and ingredient rows go in the progress block's green box, under the stock fuel line.
                var progressBox = Progress.Q<VisualElement>("ProductionProgressFragment") ?? Root;
                progressBox.Add(NextMeal);
                progressBox.Add(Ingredients);
            }

            /// Makes the next update write every label again.
            public void Reset()
            {
                Recipe = null;
                Workers = -1;
                Status = LineStatus.NoRecipe;
                Percent = -1;
                TenthsLeft = int.MinValue;
                TenthsPerMeal = int.MinValue;
                FuelPercent = -1;
                Held = new int[0];
            }
        }

        private sealed class LineDropdown : IExtendedDropdownProvider
        {
            private readonly GrandKitchenLines _lines;
            private readonly int _line;
            private readonly Action<int> _changed;

            public LineDropdown(GrandKitchenLines lines, int line, ILoc loc, Action<int> changed)
            {
                _lines = lines;
                _line = line;
                _changed = changed;
                Items = new[] { NoRecipe }.Concat(LineRules.SortByName(lines.Manufactory.ProductionRecipes, r => loc.T(r.DisplayLocKey), CultureInfo.CurrentCulture).Select(r => r.DisplayLocKey)).ToList();
            }

            public IReadOnlyList<string> Items { get; }
            public string GetValue() => _lines.RecipeOf(_line)?.DisplayLocKey ?? NoRecipe;

            public void SetValue(string value)
            {
                _lines.SetLineRecipe(_line, Find(value));
                _changed(_line);
            }

            public string FormatDisplayText(string value, bool selected) => value;
            public Sprite GetIcon(string value) => Find(value)?.UIIcon.Value;
            public ImmutableArray<string> GetItemClasses(string value) => ImmutableArray<string>.Empty;
            private RecipeSpec Find(string value) => _lines.Manufactory.ProductionRecipes.FirstOrDefault(r => r.DisplayLocKey == value);
        }
    }
}
