using RedBird.Core.Memory;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;

namespace ImprovedHunters
{
    internal sealed partial class ImprovedHuntersRuntime
    {
        // The original corpse ranking is retained when improved pathfinding is disabled.
        private const int LegacyCorpseCostBonus = 50;
        private const int MaximumCorpsesPerHunter = 24;
        private const int CorpseChoiceEveryScans = 10;
        private const ushort HunterWalksToCorpseState = 0xB;

        private readonly List<int> freeCorpses = new List<int>();
        private Dictionary<int, HunterTargetSnapshot> hunterHitCorpses = new Dictionary<int, HunterTargetSnapshot>();
        private readonly HashSet<int> corpsesChosenThisScan = new HashSet<int>();
        private HunterCorpseChoicePatch hunterCorpseChoicePatch;
        private bool rankedCorpseChoiceFailureLogged;

        private bool IsCorpseChoiceEnabled =>
            hunterCorpseChoicePatch?.IsAvailable == true &&
            Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) &&
            settings.CollectFreeCorpses &&
            targetSelectionModeAllowed;

        private bool UsesCorpseEfficiency => IsCorpseChoiceEnabled && CanRunHunterPathfinding();

        private void InitializeHunterCorpseChoicePatch(ReadOnlySpan<byte> memory, ulong imageBase, bool referenceHashMatches)
        {
            try
            {
                hunterCorpseChoicePatch = new HunterCorpseChoicePatch(
                    log, hookRegion, memory, imageBase, referenceHashMatches, RefreshRankedCorpseChoice);
                ApplyCorpseChoiceRule();
            }
            catch (Exception exception)
            {
                hunterCorpseChoicePatch?.Dispose();
                hunterCorpseChoicePatch = null;
                Shared.DebugLogHelper.LogError(log, $"Improved Hunters corpse choice is unavailable; Hunters keep Vanilla's corpse rule: {exception}");
            }
        }

        private void ApplyCorpseChoiceRule()
        {
            ResetCorpseChoices();
            hunterCorpseChoicePatch?.SetMode(IsCorpseChoiceEnabled, UsesCorpseEfficiency);
        }

        private void ResetCorpseChoices()
        {
            hunterCorpseChoicePatch?.Clear();
            hunterHitCorpses.Clear();
            freeCorpses.Clear();
        }

        // The event arrives during native death processing. Corpse eligibility is checked when ranking.
        private unsafe void OnUnitKilledByProjectile(UnitKilledByProjectileEventArgs args)
        {
            try
            {
                if (!IsCorpseChoiceEnabled ||
                    args.AttackedUnitId <= 0 || args.AttackedUnitId > int.MaxValue ||
                    args.ProjectileId <= 0 || args.ProjectileId > int.MaxValue ||
                    !GameProjectileManagerAPI.Instance.TryGetProjectileById((int)args.ProjectileId, out GameProjectile* projectile) ||
                    projectile == null ||
                    projectile->r_ProjectileType != ProjectileType.ArcherArrow ||
                    projectile->r_TargetUnidId == args.AttackedUnitId ||
                    !APIShared.UnitAccess.TryGetById(projectile->r_SourceUnitId, out GameUnit* shooter, out _) ||
                    shooter->r_UnitChimp != eChimps.CHIMP_TYPE_HUNTER || !IsOriginalHunter(projectile->r_SourceUnitId, shooter))
                {
                    return;
                }

                int killedUnitId = (int)args.AttackedUnitId;
                if (!UsesCorpseEfficiency)
                {
                    if (killedUnitId <= ushort.MaxValue && APIShared.UnitAccess.TryGetById(killedUnitId, out GameUnit* killed, out _) &&
                        killed->r_GlobalId != 0 && shooter->r_GlobalId != 0)
                    {
                        ObserveHunterIdentity(projectile->r_SourceUnitId, shooter->r_GlobalId);
                        hunterHitCorpses[projectile->r_SourceUnitId] = new HunterTargetSnapshot((ushort)killedUnitId, killed->r_GlobalId);
                    }
                }
                else if (APIShared.UnitAccess.TryGetById(killedUnitId, out GameUnit* prey, out _) &&
                    settings.IsKnownAnimal(prey->r_UnitChimp) && !freeCorpses.Contains(killedUnitId))
                {
                    freeCorpses.Add(killedUnitId);
                }
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogError(log, $"Improved Hunters could not read a projectile kill: {exception}");
            }
        }

        private unsafe void RebuildFreeCorpses(SimpleNativeArray<GameUnit> units)
        {
            freeCorpses.Clear();
            for (int index = 0; index < units.Length; index++)
            {
                if (IsFreeUsableCorpse(units.GetValuePointer(index)))
                    freeCorpses.Add(index + 1);
            }
        }

        private unsafe void UpdateCorpseChoices(SimpleNativeArray<GameUnit> units, List<IntPtr> hunters, long timestamp)
        {
            if (!IsCorpseChoiceEnabled)
            {
                // Idle Hunters must not keep waking up for a choice that nothing will use.
                if (freeCorpses.Count != 0)
                {
                    freeCorpses.Clear();
                    ResetCorpseChoices();
                }

                return;
            }

            RebuildFreeCorpses(units);
            corpsesChosenThisScan.Clear();
            long scan = timestamp / NativeScanIntervalMapTicks;
            bool ranked = UsesCorpseEfficiency;
            foreach (IntPtr hunterAddress in hunters)
            {
                GameUnit* hunter = (GameUnit*)hunterAddress.ToPointer();
                if (hunter == null || !APIShared.UnitAccess.IsReallyAlive(hunter) || hunter->r_CurrentHealth == 0)
                    continue;

                int hunterUnitId = checked((int)(hunter - units._array) + 1);
                KeepCorpseForWalkingHunter(units, hunter);
                ForgetChoiceNoLongerFree(units, hunterUnitId);
                if (!ranked && hunterHitCorpses.TryGetValue(hunterUnitId, out HunterTargetSnapshot hitCorpse))
                {
                    // Stays his until it is taken or no longer free, ahead of the normal ranking.
                    if (hitCorpse.UnitId > 0 && hitCorpse.UnitId <= units.Length &&
                        units.GetValuePointer(hitCorpse.UnitId - 1)->r_GlobalId == hitCorpse.GlobalId &&
                        TryOfferCorpse(units, hunter, hunterUnitId, hitCorpse.UnitId, timestamp))
                    {
                        // A Hunter on his way drops that prey now; Vanilla then searches, which takes the corpse.
                        if (*(ushort*)((byte*)hunter + 0x2BC) == 1 && *(uint*)((byte*)hunter + 0x39C) != 0)
                            TryAbandonHunterTarget((byte*)hunter, hunterUnitId);
                        continue;
                    }

                    hunterHitCorpses.Remove(hunterUnitId);
                }

                if (freeCorpses.Count == 0)
                {
                    hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                    continue;
                }

                ushort state = *(ushort*)((byte*)hunter + 0x2BC);
                if (state != 0 && (scan + hunterUnitId) % CorpseChoiceEveryScans != 0)
                    continue;

                ChooseCorpseForHunter(units, hunter, hunterUnitId, timestamp, ranked, afterShot: false);
            }
        }

        // Vanilla only sends a Hunter to a deer or goat corpse beside him, which outlasts that walk. A free corpse
        // from farther away would vanish on the way, so its timer waits until he has arrived and Vanilla sets it.
        private static unsafe void KeepCorpseForWalkingHunter(SimpleNativeArray<GameUnit> units, GameUnit* hunter)
        {
            byte* bytes = (byte*)hunter;
            int target = *(ushort*)(bytes + 0x39A);
            if (*(ushort*)(bytes + 0x2BC) != HunterWalksToCorpseState || target <= 0 || target > units.Length)
                return;

            GameUnit* corpse = units.GetValuePointer(target - 1);
            if (corpse->r_GlobalId == *(uint*)(bytes + 0x39C) && *(ushort*)((byte*)corpse + 0x29C) != 0 && !IsFadingCorpse(corpse))
                *(ushort*)((byte*)corpse + 0x2C4) = 0;
        }

        // A deer or goat corpse fades out once a Hunter has reached it or its time is over. Its reservation ends
        // then too, so it must not count as free: its meat is taken, and another Hunter would get it again.
        // For rabbits, camels and chickens this state is the normal corpse; the mod removes those on arrival.
        private static unsafe bool IsFadingCorpse(GameUnit* corpse) =>
            !IsShortLivedPrey(corpse->r_UnitChimp) && *(ushort*)((byte*)corpse + 0x2BC) == HunterCorpsePickupAiState;

        // A choice can be a second old when the Hunter comes to use it, and the native check does not know this state.
        private unsafe void ForgetChoiceNoLongerFree(SimpleNativeArray<GameUnit> units, int hunterUnitId)
        {
            if (!hunterCorpseChoicePatch.TryGetChoice(hunterUnitId, out int corpseUnitId, out uint corpseGlobalId))
                return;

            GameUnit* corpse = corpseUnitId <= units.Length ? units.GetValuePointer(corpseUnitId - 1) : null;
            if (corpse == null || corpse->r_GlobalId != corpseGlobalId || !IsFreeUsableCorpse(corpse))
                hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
        }

        private unsafe bool TryOfferCorpse(SimpleNativeArray<GameUnit> units, GameUnit* hunter, int hunterUnitId, int corpseUnitId, long timestamp)
        {
            if (corpseUnitId <= 0 || corpseUnitId > units.Length)
                return false;

            GameUnit* corpse = units.GetValuePointer(corpseUnitId - 1);
            if (!IsFreeUsableCorpse(corpse) ||
                corpsesChosenThisScan.Contains(corpseUnitId) ||
                !IsOwnerAllowed(hunter->r_ControllableForPlayerId, corpse) ||
                !AllowsPrey(hunterUnitId, corpseUnitId, corpse->r_UnitChimp, true) ||
                !IsCorpseReachable(hunterUnitId, corpseUnitId, corpse, timestamp))
            {
                return false;
            }

            corpsesChosenThisScan.Add(corpseUnitId);
            hunterCorpseChoicePatch.Set(hunterUnitId, corpseUnitId, corpse->r_GlobalId);
            return true;
        }

        // A nonzero target ID is the result of the State-0 search, including any continuation handoff.
        // State 10 calls with zero so a new search and a same-target continuation can be distinguished.
        private unsafe int RefreshRankedCorpseChoice(int hunterUnitId, int liveTargetId)
        {
            try
            {
                var units = GameUnitManagerAPI.Instance.GetUnitArray();
                if (!UsesCorpseEfficiency || units._array == null || hunterUnitId <= 0 || hunterUnitId > units.Length)
                {
                    hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                    return 0;
                }

                GameUnit* hunter = units.GetValuePointer(hunterUnitId - 1);
                ObserveHunterIdentity(hunterUnitId, hunter->r_GlobalId);
                if (liveTargetId != 0)
                {
                    if (!RankedCorpseBeatsSearchResult(units, hunter, hunterUnitId, liveTargetId))
                        hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                    return 0;
                }

                if (freeCorpses.Count == 0)
                {
                    hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                    return 0;
                }

                return ChooseCorpseForHunter(units, hunter, hunterUnitId, HunterSimulationTime.Now, ranked: true, afterShot: true);
            }
            catch (Exception exception)
            {
                hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                if (!rankedCorpseChoiceFailureLogged)
                {
                    rankedCorpseChoiceFailureLogged = true;
                    Shared.DebugLogHelper.LogError(log, $"Improved Hunters could not compare a free corpse with live prey: {exception}");
                }
                return 0;
            }
        }

        private unsafe bool RankedCorpseBeatsSearchResult(
            SimpleNativeArray<GameUnit> units, GameUnit* hunter, int hunterUnitId, int liveTargetId)
        {
            if (liveTargetId <= 0 || liveTargetId > units.Length ||
                !hunterCorpseChoicePatch.TryGetChoice(hunterUnitId, out int corpseId, out uint corpseGlobal) ||
                corpseId > units.Length ||
                !TryGetHunterOrigin(hunter, hunter->r_ControllableForPlayerId, out int originX, out int originY, out int roundTrip))
            {
                return false;
            }

            GameUnit* corpse = units.GetValuePointer(corpseId - 1);
            GameUnit* prey = units.GetValuePointer(liveTargetId - 1);
            if (corpse->r_GlobalId != corpseGlobal || !IsFreeUsableCorpse(corpse) || !settings.IsKnownAnimal(prey->r_UnitChimp))
                return false;

            int corpseApproach = GetChebyshevDistance(originX, originY, corpse->r_CurrentTilePositionX, corpse->r_CurrentTilePositionY) * 10;
            int liveApproach = GetChebyshevDistance(originX, originY, prey->r_CurrentTilePositionX, prey->r_CurrentTilePositionY) * 10;
            int corpseCycle = HunterEfficiency.EstimateCycleCost(HunterHutWorkCost, roundTrip, corpseApproach, 0);
            int liveCycle = EstimateLivePreyCycleCost(prey->r_UnitChimp, roundTrip, liveApproach);
            return HunterEfficiency.Compare(settings.GetMeatAmount(corpse->r_UnitChimp), corpseCycle,
                settings.GetMeatAmount(prey->r_UnitChimp), liveCycle) > 0;
        }

        private unsafe int ChooseCorpseForHunter(
            SimpleNativeArray<GameUnit> units, GameUnit* hunter, int hunterUnitId, long timestamp, bool ranked, bool afterShot)
        {
            int owner = hunter->r_ControllableForPlayerId;
            if (!TryGetHunterOrigin(hunter, owner, out int originX, out int originY, out int roundTrip))
            {
                hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                return 0;
            }

            bool hasBest = false;
            BestTarget best = default;
            int checkedCorpses = 0;
            foreach (int corpseUnitId in freeCorpses)
            {
                if (corpseUnitId > units.Length)
                    continue;

                GameUnit* corpse = units.GetValuePointer(corpseUnitId - 1);
                if ((!afterShot && corpsesChosenThisScan.Contains(corpseUnitId)) ||
                    !IsFreeUsableCorpse(corpse) || !IsOwnerAllowed(owner, corpse) ||
                    !AllowsPrey(hunterUnitId, corpseUnitId, corpse->r_UnitChimp, true))
                    continue;

                int distance = GetChebyshevDistance(originX, originY, corpse->r_CurrentTilePositionX, corpse->r_CurrentTilePositionY);
                if (!HunterSearchRangePolicy.IsWithin(distance, settings.HunterSearchRange))
                    continue;

                if (!ranked && checkedCorpses++ >= MaximumCorpsesPerHunter)
                {
                    break;
                }

                int approach = distance * 10;
                int huntCost = ranked ? 0 : GetPreyHandlingCost(corpse->r_UnitChimp) - LegacyCorpseCostBonus;
                int cycle = HunterEfficiency.EstimateCycleCost(HunterHutWorkCost, roundTrip, approach, huntCost);
                var candidate = new BestTarget(corpseUnitId, corpse->r_GlobalId, corpse->r_UnitChimp, settings.GetMeatAmount(corpse->r_UnitChimp), approach, roundTrip, cycle);
                if ((!hasBest || IsBetterTarget(candidate, best)) &&
                    IsCorpseReachable(hunterUnitId, corpseUnitId, corpse, timestamp))
                {
                    best = candidate;
                    hasBest = true;
                }
            }

            if (hasBest && !ranked &&
                TryGetTargetSelectionForHunter(hunterUnitId, timestamp, out TargetSelection selection) &&
                selection.HasTarget && !IsBetterTarget(best, selection.BestTarget))
            {
                hasBest = false;
            }

            int next = 1;
            if (hasBest && afterShot)
            {
                if (TryGetSurvivingPreyForCorpseComparison(units, hunterUnitId, timestamp, originX, originY, roundTrip, out BestTarget currentPrey))
                {
                    hasBest = HunterEfficiency.Compare(best.MeatAmount, best.CycleCost, currentPrey.MeatAmount, currentPrey.CycleCost) > 0;
                }
                else
                {
                    // The new State-0 search will compare the corpse against its actual live result.
                    next = HunterNativeStubs.ContinueToRankedSearch;
                }
            }

            if (!hasBest)
            {
                hunterCorpseChoicePatch.Set(hunterUnitId, 0, 0);
                return 0;
            }

            if (!afterShot)
                corpsesChosenThisScan.Add(best.UnitId);
            hunterCorpseChoicePatch.Set(hunterUnitId, best.UnitId, best.GlobalId);
            return next;
        }

        private unsafe bool TryGetSurvivingPreyForCorpseComparison(
            SimpleNativeArray<GameUnit> units, int hunterUnitId, long timestamp,
            int originX, int originY, int roundTrip, out BestTarget target)
        {
            target = default;
            if (hunterPostShotContinuation == null ||
                !hunterPostShotContinuation.TryGetStateTenContinuation(hunterUnitId, timestamp, out var continuation))
            {
                return false;
            }

            GameUnit* prey = units.GetValuePointer(continuation.PreyUnitId - 1);
            int distance = GetChebyshevDistance(originX, originY, prey->r_CurrentTilePositionX, prey->r_CurrentTilePositionY);
            int approach = distance * 10;
            target = new BestTarget(continuation.PreyUnitId, continuation.PreyGlobalId, continuation.PreyType,
                settings.GetMeatAmount(continuation.PreyType), approach, roundTrip,
                EstimateLivePreyCycleCost(continuation.PreyType, roundTrip, approach));
            return true;
        }

        private unsafe bool IsFreeUsableCorpse(GameUnit* unit)
        {
            if (unit == null || unit->r_AliveState != AliveState.IsAlive)
                return false;

            byte* bytes = (byte*)unit;
            if (*(ushort*)(bytes + 0x29C) == 0 ||
                *(ushort*)(bytes + 0x448) != 0 ||
                IsFadingCorpse(unit) ||
                !settings.IsKnownAnimal(unit->r_UnitChimp) ||
                !IsRuntimeHuntingEnabled(unit->r_UnitChimp))
            {
                return false;
            }

            // Rabbits and the like vanish soon; one whose keep-alive time is over is no target any more.
            return !shortLivedCorpsePreserveUntil.TryGetValue(unit->r_GlobalId, out long preserveUntil) ||
                preserveUntil != ExpiredShortLivedCorpsePreserve;
        }

        private unsafe bool IsCorpseReachable(int hunterUnitId, int corpseUnitId, GameUnit* corpse, long timestamp)
        {
            return hunterPclReachability == null ||
                !hunterPclReachability.TryIsReachable(hunterUnitId, corpseUnitId, corpse->r_GlobalId, corpse->r_UnitChimp, timestamp, out bool reachable, allowCorpse: true) ||
                reachable;
        }
    }
}
