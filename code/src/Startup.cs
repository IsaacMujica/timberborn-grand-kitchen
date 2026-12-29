using Bindito.Core;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.EntityPanelSystem;
using Timberborn.Modding;
using Timberborn.ModManagerScene;
using Timberborn.SettingsSystem;
using Timberborn.SingletonSystem;
using Timberborn.TemplateInstantiation;
using UnityEngine;

namespace GrandKitchenLines
{
    public sealed class LinesModStarter : IModStarter
    {
        public void StartMod(IModEnvironment modEnvironment)
        {
            // Harmony patches wait for the first kitchen (Patches.EnsureApplied).
            Debug.Log("[GrandKitchenLines] loaded; patches wait for the first kitchen");
        }
    }

    public sealed class LinesSettings : ModSettingsOwner
    {
        public LinesSettings(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods) : base(settings, registry, mods)
        {
            Lines = new ModSetting<bool>(true, ModSettingDescriptor.Create("Three recipe lines")
                .SetTooltip("Grand Kitchen and Ration Works run 3 recipe lines of 5 workers, each with its own recipe. Off: one recipe for all 15 workers, like 0.1.3. Applies when a save loads."));
        }

        public ModSetting<bool> Lines { get; }
        public override ModSettingsContext ChangeableOn => ModSettingsContext.MainMenu;
        protected override string ModId => "Isaac.HearthAndHarvest.GrandKitchen";
    }

    /// The switch is read once per game load, so a building never changes mode while workers are inside.
    public sealed class LinesSwitch : ILoadableSingleton, IUnloadableSingleton
    {
        internal static bool On { get; private set; }
        // Mod Settings' own key ("ModSetting.{ModId}.{type}.{property}"). Read directly: LinesSettings fills its values in
        // its own Load(), which can run after this one (0.2.0-test slot read "on" with the key stored as off).
        internal const string Key = "ModSetting.Isaac.HearthAndHarvest.GrandKitchen.LinesSettings.Lines";
        private readonly ISettings _settings;

        public LinesSwitch(ISettings settings) => _settings = settings;

        public void Load()
        {
            On = _settings.GetBool(Key, true);
            Debug.Log($"[GrandKitchenLines] three recipe lines: {(On ? "on" : "off")}");
        }

        public void Unload() => Patches.Live.Clear();
    }

    [Context("MainMenu")]
    public sealed class LinesMenuConfigurator : Configurator
    {
        protected override void Configure() => Bind<LinesSettings>().AsSingleton();
    }

    [Context("Game")]
    public sealed class LinesGameConfigurator : Configurator
    {
        protected override void Configure()
        {
            Bind<LinesSettings>().AsSingleton();
            Bind<LinesSwitch>().AsSingleton();
            Bind<LinesFragment>().AsSingleton();
            Bind<GrandKitchenLines>().AsTransient();  // decorator components must be bound (0.2.0-test load: "No binding exists")
            MultiBind<TemplateModule>().ToProvider(ProvideTemplateModule).AsSingleton();
            MultiBind<EntityPanelModule>().ToProvider<PanelModuleProvider>().AsSingleton();
        }

        private static TemplateModule ProvideTemplateModule()
        {
            var builder = new TemplateModule.Builder();
            builder.AddDecorator<GrandKitchenLinesSpec, GrandKitchenLines>();
            return builder.Build();
        }

        private sealed class PanelModuleProvider : IProvider<EntityPanelModule>
        {
            private readonly LinesFragment _fragment;

            public PanelModuleProvider(LinesFragment fragment) => _fragment = fragment;

            public EntityPanelModule Get()
            {
                var builder = new EntityPanelModule.Builder();
                builder.AddMiddleFragment(_fragment, 1);
                return builder.Build();
            }
        }
    }
}
