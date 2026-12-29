using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using GrandKitchenLines;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}");
    if (!ok) failures++;
}

// 1. Rules.
Check(Enumerable.Range(0, 15).GroupBy(w => LineRules.LineOf(w, 3)).All(g => g.Count() == 5), "15 workers split 5/5/5");
Check(LineRules.LineOf(-1, 3) == 0, "unknown worker goes to line 0");
Check(LineRules.WithAttached(20, 290, 20) == 290, "Output crate 270 on a 20-box recipe: 290 allowed");
Check(LineRules.WithAttached(20, 20, 20) == 20, "no attachment: recipe capacity only (stock)");
Check(LineRules.WithAttached(40, 290, 20) == 310, "two lines making the good plus 270 attached: 310");
Check(LineRules.WithAttached(20, 10, 20) == 20, "storable below setup never lowers the lines total");
Check(LineRules.Feeds(new[] { ("A", (IEnumerable<string>)new[] { "Log" }, (IEnumerable<string>)new[] { "Bread" }), ("B", new[] { "Bread" }, new[] { "Meal" }) }).Count == 1, "feed detected");
Check(LineRules.Feeds(new[] { ("A", (IEnumerable<string>)new[] { "Log" }, (IEnumerable<string>)new[] { "Bread" }), ("B", new[] { "Wheat" }, new[] { "Meal" }) }).Count == 0, "no false feed");

// 1b. Register fast path, as AllowedAmountPostfix uses it: a miss keeps the stock result, a hit gives the lines value.
var live = new LineRules.Register<object, string>();
var kitchen = new object();
var other = new object();
int Allowed(object owner, int stock, int lines, int now, int setup) => live.TryGet(owner, out _) ? LineRules.WithAttached(lines, now, setup) : stock;
Check(live.Count == 0 && Allowed(kitchen, 20, 20, 290, 20) == 20, "empty register: stock result");
live.Add(kitchen, "GK");
Check(Allowed(kitchen, 20, 20, 290, 20) == 290 && Allowed(kitchen, 20, 20, 20, 20) == 20 && Allowed(kitchen, 20, 40, 290, 20) == 310, "registered kitchen: 290, 20, 310 as before");
Check(Allowed(other, 7, 20, 290, 20) == 7 && !live.TryGet(null, out _), "other manufactory or null: stock result");
live.Add(kitchen, "GK");
Check(live.Count == 1, "adding twice (InitializeEntity + finished state) keeps one entry");
live.Remove(kitchen);
Check(live.Count == 0 && Allowed(kitchen, 20, 20, 290, 20) == 20, "removed on delete: stock result");
live.Add(kitchen, "GK");
live.Add(other, "RW");
live.Clear();
Check(live.Count == 0 && !live.TryGet(other, out _), "cleared on unload");

// 1c. Lazy patching, as Patches.EnsureApplied uses it: the patch runs on the first kitchen only.
var applied = new LineRules.Once();
var applies = 0;
Check(!applied.Done && applies == 0, "no kitchen yet: not patched");
Check(applied.Run(() => applies++) && applied.Done && applies == 1, "first kitchen: patched once");
Check(!applied.Run(() => applies++) && applies == 1, "second kitchen or finished state: no second patch");
var failed = new LineRules.Once();
try { failed.Run(() => throw new InvalidOperationException("patch failed")); } catch (InvalidOperationException) { }
Check(failed.Done && !failed.Run(() => applies++) && applies == 1, "a failed patch is not retried for every kitchen");

// 2. Private members the Harmony patches reach by name (breaks on a game update that renames them).
var managed = args[0];
AssemblyLoadContext.Default.Resolving += (c, n) => { var p = Path.Combine(managed, n.Name + ".dll"); return File.Exists(p) ? c.LoadFromAssemblyPath(p) : null; };
var ws = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.Workshops.dll"));
const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
foreach (var (type, member) in new[] { ("Manufactory", "<CurrentRecipe>k__BackingField"), ("Manufactory", "<ProductionProgress>k__BackingField"),
    ("Manufactory", "<FuelRemaining>k__BackingField"), ("Manufactory", "_ingredientsConsumed"), ("ProduceExecutor", "_worker"),
    ("ProduceExecutor", "_manufactory"), ("ProduceWorkplaceBehavior", "_manufactory"), ("RecipeGoodDisallower", "DisallowedGoodsChanged") })
{
    Check(ws.GetType("Timberborn.Workshops." + type)?.GetField(member, F) != null, $"field {type}.{member}");
}
foreach (var (type, method) in new[] { ("RecipeGoodDisallower", "AllowedAmount"), ("ProduceExecutor", "Tick"), ("ProduceExecutor", "Launch"),
    ("ProduceWorkplaceBehavior", "Decide"), ("Manufactory", "SetRecipe") })
{
    Check(ws.GetType("Timberborn.Workshops." + type)?.GetMethod(method, F) != null, $"method {type}.{method}");
}
Check(ws.GetType("Timberborn.Workshops.Manufactory")?.GetProperty("Inventory", F) != null, "property Manufactory.Inventory");
var inv = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.InventorySystem.dll"));
Check(inv.GetType("Timberborn.InventorySystem.Inventory")?.GetProperty("AllowedGoods", F) != null, "property Inventory.AllowedGoods");

// 3. Every building with GrandKitchenLinesSpec: no recipe's output feeds another recipe's input (any line combination is then safe).
var recipeFiles = args.Skip(1).SelectMany(r => Directory.GetFiles(r, "Recipe.*.blueprint.json", SearchOption.AllDirectories));
var recipes = new Dictionary<string, (string, IEnumerable<string>, IEnumerable<string>)>();
foreach (var f in recipeFiles)
{
    var r = JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("RecipeSpec");
    var ins = r.GetProperty("Ingredients").EnumerateArray().Select(g => g.GetProperty("Id").GetString()).ToList();
    if (r.TryGetProperty("Fuel", out var fuel) && !string.IsNullOrEmpty(fuel.GetString())) ins.Add(fuel.GetString());
    recipes[r.GetProperty("Id").GetString()] = (r.GetProperty("Id").GetString(), ins, r.GetProperty("Products").EnumerateArray().Select(g => g.GetProperty("Id").GetString()).ToList());
}
var kitchens = 0;
foreach (var f in Directory.GetFiles(args[1], "*.blueprint.json", SearchOption.AllDirectories))
{
    var root = JsonDocument.Parse(File.ReadAllText(f)).RootElement;
    if (!root.TryGetProperty("GrandKitchenLinesSpec", out _)) continue;
    kitchens++;
    var ids = root.GetProperty("ManufactorySpec").GetProperty("ProductionRecipeIds").EnumerateArray().Select(e => e.GetString()).ToList();
    var missing = ids.Where(i => !recipes.ContainsKey(i)).ToList();
    Check(missing.Count == 0, $"{Path.GetFileName(f)}: all {ids.Count} recipes found {string.Join(",", missing)}");
    var feeds = LineRules.Feeds(ids.Where(recipes.ContainsKey).Select(i => recipes[i]));
    Check(feeds.Count == 0, $"{Path.GetFileName(f)}: no line feeds another {string.Join("; ", feeds)}");
}
Check(kitchens == 2, $"2 kitchens carry GrandKitchenLinesSpec (found {kitchens})");

// 4. Lines panel rules (game-free): sort, hours, format, status.
bool Near(float? v, float want) => v.HasValue && System.Math.Abs(v.Value - want) < 1e-4f;
var sortedEs = LineRules.SortByName(new[] { "Zanahoria", "ávena", "Nabo", "Ñame", "Arroz" }, s => s, new CultureInfo("es-ES")).ToList();
Check(string.Join(",", sortedEs) == "Arroz,ávena,Nabo,Ñame,Zanahoria", "sort es-ES: Arroz, ávena, Nabo, Ñame, Zanahoria");
var sortedEn = LineRules.SortByName(new[] { "Root stew", "carrot cake", "Berry pie" }, s => s, new CultureInfo("en-US")).ToList();
Check(string.Join(",", sortedEn) == "Berry pie,carrot cake,Root stew", "sort en-US ignores case");
var withNone = new[] { "NONE" }.Concat(LineRules.SortByName(new[] { "Aaa", "Bbb" }, s => s, new CultureInfo("en-US"))).ToList();
Check(withNone[0] == "NONE" && withNone.Count == 3, "no recipe stays first even when a name sorts before it");
Check(Near(LineRules.HoursLeft(0f, 3f, 5, 1f), 0.6f), "HoursLeft: fresh 3 h cycle, 5 workers = 0.6 h");
Check(Near(LineRules.HoursLeft(0.5f, 3f, 5, 1f), 0.3f), "HoursLeft: half done = 0.3 h");
Check(Near(LineRules.HoursLeft(1f, 3f, 5, 1f), 0f), "HoursLeft: done = 0 h");
Check(Near(LineRules.HoursLeft(1.5f, 3f, 5, 1f), 0f), "HoursLeft: progress clamped to 1");
Check(LineRules.HoursLeft(0f, 3f, 0, 1f) == null, "HoursLeft: no workers = null");
Check(LineRules.HoursLeft(0f, 3f, 5, 0f) == null, "HoursLeft: no efficiency = null");
Check(Near(LineRules.HoursLeft(0f, 3f, 5, 0.5f), 1.2f), "HoursLeft: half efficiency = 1.2 h");
Check(Near(LineRules.HoursPerMeal(3f, 5), 0.6f), "HoursPerMeal: 3 h over 5 workers = 0.6");
Check(LineRules.HoursPerMeal(3f, 0) == null, "HoursPerMeal: no workers = null");
Check(Near(LineRules.HoursPerMeal(3f, 15), 0.2f) && !Near(LineRules.HoursPerMeal(3f, 15), 0.6f), "HoursPerMeal: 15 workers give 0.2, not the 5-worker 0.6");
Check(LineRules.HoursFormat(0.5f) == "0.##" && LineRules.HoursFormat(3f) == "0.#" && LineRules.HoursFormat(12f) == "F0", "HoursFormat: 0.##, 0.#, F0 by size");
Check(LineRules.Status(false, true, 5, true) == LineStatus.NoRecipe, "Status: no recipe wins");
Check(LineRules.Status(true, true, 5, true) == LineStatus.Paused, "Status: paused");
Check(LineRules.Status(true, false, 0, true) == LineStatus.NoWorkers, "Status: no workers");
Check(LineRules.Status(true, false, 5, false) == LineStatus.Waiting, "Status: waiting for ingredients");
Check(LineRules.Status(true, false, 5, true) == LineStatus.Working, "Status: working");
Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
