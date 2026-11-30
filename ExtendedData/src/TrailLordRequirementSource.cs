using CrusaderDE;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ExtendedData
{
    // Approval is scoped to the exact mission bytes and player that could not be verified.
    internal sealed class TrailLordAuthoringUnavailableException : Exception
    {
        internal TrailLordAuthoringUnavailableException(string trailPath, string missionDigest,
            TrailLordSlot slot, Exception inner) : base(inner.Message, inner)
        {
            TrailPath = trailPath;
            MissionDigest = missionDigest;
            PlayerId = slot.PlayerId;
            LordName = slot.LordName;
        }

        internal string TrailPath { get; }
        internal string MissionDigest { get; }
        internal int PlayerId { get; }
        internal string LordName { get; }

        internal bool Matches(string trailPath, string missionDigest, int playerId) =>
            PlayerId == playerId && string.Equals(TrailPath, trailPath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(MissionDigest, missionDigest, StringComparison.Ordinal);
    }

    internal static class TrailLordRequirementSource
    {
        internal static IReadOnlyList<TrailLordSlot> CaptureForSave(
            string sourceTrailPath, HUD_IngameMenu.RestartSkirmishMapInfo restart,
            ISet<int> includedPlayerIds, out IReadOnlyList<string> warnings)
        {
            var problems = new List<string>();
            warnings = problems;
            TrailLordRequirements stored = null;
            bool readStored = false;
            var fixes = new FixesLordPreferencesBridge();
            var slots = new List<TrailLordSlot>();
            foreach (int playerId in TrailLordPackageRuntime.CustomLordPlayerIds(restart, includedPlayerIds))
            {
                var info = restart.aivs[playerId - 1];
                TrailLordSlot current = TrailLordPackageRuntime.SavedIdentity(info, playerId);
                try
                {
                    var source = TrailLordPackageRuntime.FindMakerSource(info);
                    if (source != null)
                    {
                        slots.Add(TrailLordPackageRuntime.CaptureSlot(info, playerId, fixes, source));
                        continue;
                    }
                }
                catch (Exception exception) when (IsSourceReadFailure(exception))
                {
                    problems.Add(current.LordName + " (player " + playerId + "): " + exception.Message);
                }

                if (!readStored)
                {
                    stored = string.IsNullOrWhiteSpace(sourceTrailPath) ? null :
                        TrailLordRequirements.ReadUnbound(sourceTrailPath, out _);
                    readStored = true;
                }
                TrailLordSlot fallback = stored?.Slots.FirstOrDefault(slot => SameConfiguration(slot, current));
                if (fallback?.Presentation?.MediaId != null)
                {
                    try
                    {
                        TrailLordMediaStore.BindAndVerify(new[] { fallback.Presentation },
                            Path.GetDirectoryName(Path.GetFullPath(sourceTrailPath)));
                    }
                    catch (Exception exception) when (exception is IOException ||
                        exception is UnauthorizedAccessException || exception is InvalidDataException)
                    {
                        problems.Add(current.LordName + " (player " + playerId + "): " + exception.Message);
                        fallback.Presentation = TrailLordMediaStore.SelectMedia(fallback.Presentation, false);
                    }
                }
                slots.Add(WithStoredExtras(current, fallback));
            }
            return slots;
        }

        internal static IReadOnlyList<TrailLordSlot> ReadForExport(string trailPath,
            HUD_IngameMenu.RestartSkirmishMapInfo restart, ISet<int> includedPlayerIds, bool includeMedia = false,
            IReadOnlyCollection<TrailLordAuthoringUnavailableException> approvals = null)
        {
            trailPath = Path.GetFullPath(trailPath);
            TrailLordRequirements stored = TrailLordRequirements.ReadUnbound(trailPath, out bool bound);
            var slots = new List<TrailLordSlot>();
            var fixes = new FixesLordPreferencesBridge();
            string missionDigest = null;
            foreach (int playerId in TrailLordPackageRuntime.CustomLordPlayerIds(restart, includedPlayerIds))
            {
                var info = restart.aivs[playerId - 1];
                TrailLordSlot current = TrailLordPackageRuntime.SavedIdentity(info, playerId);
                TrailLordSlot saved = stored?.Slots.FirstOrDefault(slot => slot.PlayerId == playerId);
                if (saved != null && !SameConfiguration(saved, current))
                {
                    if (bound)
                        throw new InvalidDataException("Stored Lord requirements do not match player " + playerId +
                            " of [" + Path.GetFileName(trailPath) + "].");
                    // An older Maker can rewrite the AIC without renewing its sidecar.
                    saved = null;
                }
                if (!bound && saved?.EmbeddedValuesOnly == true)
                    saved = null;
                TrailLordSlot slot = saved != null ? WithStoredExtras(current, saved) :
                    RecoverLegacySlot(trailPath, info, current, fixes, approvals, ref missionDigest);
                if (!slot.EmbeddedValuesOnly || slot.Presentation != null)
                    slot.Presentation = SelectExportMedia(slot.Presentation, info, trailPath, includeMedia);
                slots.Add(slot);
            }
            CompleteLegacyFixesSources(slots, fixes, trailPath, restart);
            return slots;
        }

        private static void CompleteLegacyFixesSources(IReadOnlyList<TrailLordSlot> slots, FixesLordPreferencesBridge fixes,
            string trailPath, HUD_IngameMenu.RestartSkirmishMapInfo restart)
        {
            if (!fixes.Installed || !slots.Any(slot => !slot.EmbeddedValuesOnly && slot.FixesSources == null))
                return;
            // Missing sources predate explicit Fixes inheritance. Preserve all recorded values
            // while completing the missing inheritance at the author/export stage.
            var captured = LordDataSnapshot.CreateTrail("author:" + trailPath, true,
                slots.Where(slot => !slot.EmbeddedValuesOnly).Select(slot => new LordDataSlot
                {
                    PlayerId = slot.PlayerId, LordType = slot.LordType, LordName = slot.LordName,
                    ConfigName = slot.ConfigName, ConfigChecksum = slot.ConfigChecksum, ModLordJson = slot.ModLordJson,
                    Presentation = slot.Presentation, FixesJson = slot.FixesJson, FixesSources = slot.FixesSources,
                }));
            var completed = fixes.CompleteSources(captured,
                slot => restart.aivs[slot.PlayerId - 1].lordConfig.lordData.opponent_type);
            foreach (LordDataSlot slot in completed.Slots)
                slots.Single(value => value.PlayerId == slot.PlayerId).FixesSources = slot.FixesSources;
        }

        private static TrailLordSlot RecoverLegacySlot(string trailPath, FRONT_Multiplayer.MPAIVInfo info,
            TrailLordSlot current, FixesLordPreferencesBridge fixes, IReadOnlyCollection<TrailLordAuthoringUnavailableException> approvals,
            ref string missionDigest)
        {
            try
            {
                var source = TrailLordPackageRuntime.FindMakerSource(info, requireSavedAic: true);
                if (source == null)
                    throw new InvalidDataException("No unique installed package matches the saved Lord and AIC checksum.");
                // Save only gameplay data identified by the exact AIC, keeping the Trail's mixed AIVs.
                return TrailLordPackageRuntime.CaptureSlot(info, current.PlayerId, fixes, source, presentationOptional: true);
            }
            catch (Exception error) when (IsSourceReadFailure(error))
            {
                if (missionDigest == null)
                    missionDigest = TrailLordRequirements.GetMissionDigest(trailPath);
                string digest = missionDigest;
                if (approvals?.Any(gap => gap.Matches(trailPath, digest, current.PlayerId)) != true)
                    throw new TrailLordAuthoringUnavailableException(trailPath, digest, current, error);
                return WithStoredExtras(current, null);
            }
        }

        private static LordPresentationData SelectExportMedia(LordPresentationData presentation,
            FRONT_Multiplayer.MPAIVInfo info, string trailPath, bool includeMedia)
        {
            if (!includeMedia && presentation?.MetadataJson != null)
                return TrailLordMediaStore.SelectMedia(presentation, false);

            // An existing, verified content-addressed copy is preferable to present-day local files.
            string savedMediaId = presentation?.MediaId;
            if (includeMedia && savedMediaId != null)
            {
                try
                {
                    TrailLordMediaStore.BindAndVerify(new[] { presentation }, Path.GetDirectoryName(trailPath));
                    return TrailLordMediaStore.SelectMedia(presentation, true);
                }
                catch (Exception error) when (IsSourceReadFailure(error)) { }
            }

            try
            {
                var source = TrailLordPackageRuntime.FindMakerSource(info, requireSavedAic: true);
                if (source != null)
                {
                    var installed = TrailLordMediaStore.Capture(source.Name, source.Config.path);
                    if (presentation?.MetadataJson == null)
                        presentation = installed;
                    else if (!string.Equals(installed.MetadataJson, presentation.MetadataJson, StringComparison.Ordinal))
                        return TrailLordMediaStore.SelectMedia(presentation, false);
                    installed.DisplayName = presentation.DisplayName;
                    var candidate = TrailLordMediaStore.SelectMedia(installed, includeMedia);
                    if (savedMediaId == null || string.Equals(candidate.MediaId, savedMediaId, StringComparison.Ordinal))
                        return candidate;
                }
            }
            catch (Exception error) when (IsSourceReadFailure(error)) { }
            // Missing or different optional media cannot replace saved metadata or gameplay values.
            return TrailLordMediaStore.SelectMedia(presentation, false);
        }

        private static bool IsSourceReadFailure(Exception error) =>
            error is IOException || error is UnauthorizedAccessException || error is InvalidDataException ||
            error is ArgumentException || error is FormatException || error is InvalidOperationException;

        private static bool SameConfiguration(TrailLordSlot stored, TrailLordSlot current) =>
            stored.PlayerId == current.PlayerId &&
            (!stored.LordType.HasValue || stored.LordType == current.LordType) &&
            string.Equals(stored.LordName, current.LordName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(stored.ConfigName, current.ConfigName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(stored.ConfigChecksum, current.ConfigChecksum, StringComparison.Ordinal);

        private static TrailLordSlot WithStoredExtras(TrailLordSlot current, TrailLordSlot saved)
        {
            if (saved == null)
            {
                current.EmbeddedValuesOnly = true;
                return current;
            }
            current.Presentation = saved.Presentation;
            current.RequiresInstalledPackage = saved.RequiresInstalledPackage;
            current.PackageDigest = saved.PackageDigest;
            current.ModLordJson = saved.ModLordJson;
            current.FixesJson = saved.FixesJson;
            current.FixesSources = saved.FixesSources;
            current.EmbeddedValuesOnly = saved.EmbeddedValuesOnly;
            return current;
        }
    }
}
