using System;
using System.IO;
using APIShared.Modifiers;
using BepInEx;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;

namespace ProviderFixture
{
    [BepInPlugin(Id, Id, "0.1.0")]
    [BepInDependency("000shcdese", "2.15.0")]
    [BepInDependency("APIShared_Serp", "0.102.6")]
#if SECOND
    [BepInDependency(Other)]
#endif
    public sealed class Provider : BaseUnityPlugin
    {
#if FIRST_FACTOR
        private const string Id = "EffectAlpha", Other = "EffectBeta";
        private const int Factor = 2;
#else
        private const string Id = "EffectBeta", Other = "EffectAlpha";
        private const int Factor = 3;
#endif
        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", "EffectAcceptance_Serp.run");
            if (!File.Exists(request)) return;
            var lines = File.ReadAllLines(request);
            if (lines.Length != 2 || lines[1] != "providers" || !Guid.TryParseExact(lines[0], "N", out _)) return;
            var log = Logger;
            CrusaderLibrary.Instance.LibraryLoaded += _ =>
            {
                var key = new EffectKey(Id, "group");
                if (!GameEffects.Catalog.TryRegisterEffect(key)) throw new InvalidOperationException(Id);
                GameEffects.Ready += session =>
                {
                    var target = new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.Unit(eChimps.CHIMP_TYPE_SWORDSMAN));
                    if (!session.For(key).TryApply("group", EffectCatalog.MaximumHealth, target, Factor))
                        throw new InvalidOperationException(Id);
                    log.LogInfo("PROVIDER_READY " + Id);
                };
            };
        }
    }
}
