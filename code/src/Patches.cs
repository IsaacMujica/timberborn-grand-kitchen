using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.BehaviorSystem;
using Timberborn.InventorySystem;
using Timberborn.WorkSystem;
using Timberborn.Workshops;
using UnityEngine;

namespace GrandKitchenLines
{
    /// Every patch is a pass-through unless the switch is on and the building has a GrandKitchenLines component.
    internal static class Patches
    {
        private static readonly AccessTools.FieldRef<ProduceExecutor, Worker> ExecutorWorker = AccessTools.FieldRefAccess<ProduceExecutor, Worker>("_worker");
        private static readonly AccessTools.FieldRef<ProduceExecutor, Manufactory> ExecutorManufactory = AccessTools.FieldRefAccess<ProduceExecutor, Manufactory>("_manufactory");
        private static readonly AccessTools.FieldRef<ProduceWorkplaceBehavior, Manufactory> BehaviorManufactory = AccessTools.FieldRefAccess<ProduceWorkplaceBehavior, Manufactory>("_manufactory");
        // RecipeGoodDisallower is internal, so it is found by name, but only in its own
        // assembly: AccessTools.TypeByName scans every loaded assembly.
        private static readonly Type DisallowerType = typeof(Manufactory).Assembly.GetType("Timberborn.Workshops.RecipeGoodDisallower", true);
        internal const string HarmonyId = "Isaac.HearthAndHarvest.GrandKitchen.Lines";
        internal static readonly LineRules.Once Applied = new LineRules.Once();

        /// Patches on the first kitchen of a session with lines on, so a town without kitchens (or with the switch off) runs
        /// none of the patches. Called from InitializeEntity on the main thread, after LinesSwitch.Load: the game loads every
        /// ILoadableSingleton before it instantiates and initializes the saved entities (SingletonLifecycleService.LoadAll).
        /// Never unpatched: later loads reuse the patches, which pass through when no kitchen is registered.
        internal static void EnsureApplied()
        {
            if (Applied.Done || !GrandKitchenLines.On) return;
            Applied.Run(() => Apply(HarmonyId));
            Debug.Log("[GrandKitchenLines] patches applied (first kitchen)");
        }

        private static readonly FieldInfo DisallowedEvent = AccessTools.Field(DisallowerType, "DisallowedGoodsChanged");

        private static void Apply(string id)
        {
            var harmony = new Harmony(id);
            var me = typeof(Patches);
            HarmonyMethod Method(string name) => new HarmonyMethod(me.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
            harmony.Patch(AccessTools.Method(typeof(ProduceWorkplaceBehavior), nameof(ProduceWorkplaceBehavior.Decide)),
                prefix: Method(nameof(DecidePrefix)), finalizer: Method(nameof(ExitFinalizer)));
            harmony.Patch(AccessTools.Method(typeof(ProduceExecutor), nameof(ProduceExecutor.Launch)),
                prefix: Method(nameof(ExecutorPrefix)), finalizer: Method(nameof(ExitFinalizer)));
            harmony.Patch(AccessTools.Method(typeof(ProduceExecutor), nameof(ProduceExecutor.Tick)),
                prefix: Method(nameof(ExecutorPrefix)), finalizer: Method(nameof(ExitFinalizer)));
            harmony.Patch(AccessTools.Method(DisallowerType, "AllowedAmount"), postfix: Method(nameof(AllowedAmountPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Manufactory), nameof(Manufactory.SetRecipe)), postfix: Method(nameof(SetRecipePostfix)));
        }

        /// Kitchens with lines, by GameObject (BaseComponent.GameObject is a cached field, not a lookup). Filled by
        /// GrandKitchenLines from InitializeEntity to DeleteEntity, cleared on game unload (LinesSwitch).
        internal static readonly LineRules.Register<GameObject, GrandKitchenLines> Live = new LineRules.Register<GameObject, GrandKitchenLines>();

        // Hot path for every manufactory in town: an empty register or a miss returns before any GetComponent.
        private static GrandKitchenLines Find(BaseComponent component) =>
            Live.Count != 0 && GrandKitchenLines.On && !(component is null) && Live.TryGet(component.GameObject, out var lines) ? lines : null;

        private static void DecidePrefix(ProduceWorkplaceBehavior __instance, BehaviorAgent agent, out GrandKitchenLines __state)
        {
            var lines = Find(BehaviorManufactory(__instance));
            __state = !(lines is null) && lines.Enter(agent.GetComponent<Worker>()) ? lines : null;
        }

        private static void ExecutorPrefix(ProduceExecutor __instance, out GrandKitchenLines __state)
        {
            var lines = Find(ExecutorManufactory(__instance));
            __state = !(lines is null) && lines.Enter(ExecutorWorker(__instance)) ? lines : null;
        }

        private static Exception ExitFinalizer(Exception __exception, GrandKitchenLines __state)
        {
            if (!(__state is null)) __state.Exit();
            return __exception;
        }

        private static void AllowedAmountPostfix(BaseComponent __instance, string goodId, ref int __result)
        {
            var lines = Find(__instance);
            if (!(lines is null)) __result = lines.AllowedAmount(goodId);
        }

        // The stock SetRecipe only re-announces the new recipe's goods; goods of the other lines must stay allowed.
        private static void SetRecipePostfix(Manufactory __instance)
        {
            if (!GrandKitchenLines.On || !__instance.Enabled) return;
            var lines = __instance.GetComponent<GrandKitchenLines>();
            if (lines) lines.RefreshAllowedGoods();
        }

        internal static void RaiseDisallowedGoodsChanged(IGoodDisallower disallower, IEnumerable<string> goods)
        {
            if (!(DisallowedEvent?.GetValue(disallower) is EventHandler<DisallowedGoodsChangedEventArgs> handler)) return;
            foreach (var good in goods)
            {
                handler(disallower, new DisallowedGoodsChangedEventArgs(good));
            }
        }
    }
}
