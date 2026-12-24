using APIShared;
using APIShared.Pathfinding;
using APIShared.Presentation;
using BepInEx;
using BepInEx.Logging;
using SHCDESE.Interop;
using System.IO;

namespace LadderInfantry
{
    [BepInPlugin(Guid, "Ladder Infantry Test", "0.1.0")]
    [BepInDependency("000shcdese", "2.15.0")]
    [BepInDependency("APIShared_Serp", "0.104.0")]
    [BepInDependency("Pathfinding_Serp", "0.1.43")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "LadderInfantry_Serp";

        // Military units on foot. Archers, Spearmen, Macemen and Bedouin Skirmishers already use ladders.
        private static readonly eChimps[] Climbers =
        {
            eChimps.CHIMP_TYPE_XBOWMAN, eChimps.CHIMP_TYPE_PIKEMAN, eChimps.CHIMP_TYPE_SWORDSMAN,
            eChimps.CHIMP_TYPE_ENGINEER, eChimps.CHIMP_TYPE_MONK,
            eChimps.CHIMP_TYPE_ARAB_BOW, eChimps.CHIMP_TYPE_ARAB_SLAVE, eChimps.CHIMP_TYPE_ARAB_SLINGER,
            eChimps.CHIMP_TYPE_ARAB_SWORDSMAN, eChimps.CHIMP_TYPE_ARAB_GRENADIER,
            eChimps.CHIMP_TYPE_BEDOUIN_HEALER, eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH, eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER,
            eChimps.CHIMP_TYPE_BEDOUIN_SAPPER, eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER,
            eChimps.CHIMP_TYPE_LADDERMAN
        };

        private static ManualLogSource log;
        private static string pictures;

        // The component is destroyed by the startup cleanup; the API keeps the static callback.
        private void Awake()
        {
            log = Logger;
            pictures = Path.Combine(Path.GetDirectoryName(Info.Location), "Climbing");
            ApiShared.ForMod(Guid).WhenReady(api =>
            {
                if (!api.Ui.TryPost(AllowClimbers))
                    Shared.DebugLogHelper.LogError(log, "LADDER_INFANTRY the Unity dispatcher refused the startup call; no further unit uses ladders");
            });
        }

        private static void AllowClimbers()
        {
            int allowed = 0;
            foreach (eChimps type in Climbers)
            {
                if (LadderClimbers.TryAllowType(Guid, type, out string reason)) allowed++;
                else Shared.DebugLogHelper.LogError(log, $"LADDER_INFANTRY {type} cannot use ladders: {reason}");
            }
            Shared.DebugLogHelper.LogInfo(log, $"LADDER_INFANTRY ready: {allowed} of {Climbers.Length} additional unit types use ladders");

            // Without them the soldiers show their walking pictures on the ladder.
            if (!UnitPictures.TryRegisterFolder(Guid, "climbing", pictures,
                    (in UnitPicture picture) => LadderClimbers.GetClimbPicture(picture.UnitId, picture.Image), out string failure))
                Shared.DebugLogHelper.LogError(log, $"LADDER_INFANTRY climbing pictures unavailable: {failure}");
        }
    }
}
