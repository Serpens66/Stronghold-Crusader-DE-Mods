using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIVParser.Core;
using AIVPlacement.Core;
using MapParser.Core;

namespace CastlePlanner.AIVPlacement.Core
{
    public enum LobbyEvaluationFailureKind
    {
        None,
        RequestNotReady,
        MapReadFailed,
        MapChangedDuringRead,
        MapSnapshotUnavailable,
        KeepAnchorUnavailable,
        AivSourceUnavailable,
        AivChangedDuringRead,
        AivParseFailed,
        PlacementEvaluationFailed,
        NativeAutoSelectionAmbiguous,
        PriorAiSelectionUnknown,
        StartOverlapUnproven
    }

    public enum LobbyEvaluationCacheDisposition
    {
        Computed,
        ResultCacheHit,
        SharedInFlight
    }

    public sealed class LobbyPlacementPhaseTimings
    {
        public LobbyPlacementPhaseTimings(
            TimeSpan mapParse,
            TimeSpan snapshot,
            TimeSpan aivParse,
            TimeSpan projection,
            TimeSpan ruleEvaluation,
            bool mapCacheHit,
            bool mapLoadShared)
        {
            MapParse = mapParse;
            Snapshot = snapshot;
            AivParse = aivParse;
            Projection = projection;
            RuleEvaluation = ruleEvaluation;
            MapCacheHit = mapCacheHit;
            MapLoadShared = mapLoadShared;
        }

        public static LobbyPlacementPhaseTimings Empty { get; } =
            new LobbyPlacementPhaseTimings(
                TimeSpan.Zero,
                TimeSpan.Zero,
                TimeSpan.Zero,
                TimeSpan.Zero,
                TimeSpan.Zero,
                false,
                false);

        public TimeSpan MapParse { get; }
        public TimeSpan Snapshot { get; }
        public TimeSpan AivParse { get; }
        public TimeSpan Projection { get; }
        public TimeSpan RuleEvaluation { get; }
        public bool MapCacheHit { get; }
        public bool MapLoadShared { get; }
    }

    public sealed class LobbyPlacementWorkerResult
    {
        public LobbyPlacementWorkerResult(
            AivPlacementRotationSelection selection,
            LobbyEvaluationFailureKind failureKind,
            string failureMessage,
            LobbyPlacementPhaseTimings timings,
            IReadOnlyList<int> elevatedMoatTilesByRotation = null,
            IReadOnlyList<int> elevatedDrawbridgeTilesByRotation = null,
            IReadOnlyList<bool> potentialPriorKeepRemovalByRotation = null,
            IReadOnlyList<IReadOnlyList<int>> plannedCoreTilesByRotation = null)
        {
            Selection = selection;
            FailureKind = failureKind;
            FailureMessage = failureMessage ?? string.Empty;
            Timings = timings ?? LobbyPlacementPhaseTimings.Empty;
            ElevatedMoatTilesByRotation = elevatedMoatTilesByRotation == null
                ? Array.Empty<int>()
                : new ReadOnlyCollection<int>(elevatedMoatTilesByRotation.ToArray());
            ElevatedDrawbridgeTilesByRotation = elevatedDrawbridgeTilesByRotation == null
                ? Array.Empty<int>()
                : new ReadOnlyCollection<int>(elevatedDrawbridgeTilesByRotation.ToArray());
            PotentialPriorKeepRemovalByRotation = potentialPriorKeepRemovalByRotation == null
                ? Array.Empty<bool>()
                : new ReadOnlyCollection<bool>(potentialPriorKeepRemovalByRotation.ToArray());
            PlannedCoreTilesByRotation = plannedCoreTilesByRotation == null
                ? Array.Empty<IReadOnlyList<int>>()
                : new ReadOnlyCollection<IReadOnlyList<int>>(plannedCoreTilesByRotation
                    .Select(tiles => (IReadOnlyList<int>)new ReadOnlyCollection<int>(tiles.ToArray()))
                    .ToArray());
        }

        public AivPlacementRotationSelection Selection { get; }
        public LobbyEvaluationFailureKind FailureKind { get; }
        public string FailureMessage { get; }
        public LobbyPlacementPhaseTimings Timings { get; }
        // Map-height exposure only; this does not predict the later build steps.
        public IReadOnlyList<int> ElevatedMoatTilesByRotation { get; }
        public IReadOnlyList<int> ElevatedDrawbridgeTilesByRotation { get; }
        public IReadOnlyList<bool> PotentialPriorKeepRemovalByRotation { get; }
        public IReadOnlyList<IReadOnlyList<int>> PlannedCoreTilesByRotation { get; }
        public bool IsEvaluable => FailureKind == LobbyEvaluationFailureKind.None && Selection != null;

        public static LobbyPlacementWorkerResult NotEvaluable(
            LobbyEvaluationFailureKind failureKind,
            string message,
            IReadOnlyList<bool> priorKeepRemovalByRotation = null) =>
            new LobbyPlacementWorkerResult(
                null,
                failureKind,
                message,
                LobbyPlacementPhaseTimings.Empty,
                potentialPriorKeepRemovalByRotation: priorKeepRemovalByRotation);
    }

    public sealed class AivPlacementCandidateWorkItem
    {
        internal AivPlacementCandidateWorkItem(
            AivPlacementCheckRequest request,
            AivPlacementCandidateRequest candidate,
            LobbyFileStamp mapStamp,
            LobbyAivSourceStamp aivStamp,
            string assetText,
            AivStartScenario scenario)
        {
            Request = request;
            Candidate = candidate;
            MapStamp = mapStamp;
            AivStamp = aivStamp;
            AssetText = assetText;
            if (scenario == null)
                throw new ArgumentNullException(nameof(scenario));
            var starts = new Dictionary<int, AivStartRebuildState>();
            var rotations = new Dictionary<int, AivRotation>();
            foreach (KeyValuePair<int, AivStartRebuildState> pair in scenario.RebuiltStartsBySlot)
            {
                starts.Add(pair.Key, pair.Value);
                rotations.Add(pair.Key, pair.Value.Rotation);
            }
            RebuiltStartsBySlot = new ReadOnlyDictionary<int, AivStartRebuildState>(starts);
            RebuiltStartRotationsBySlot = new ReadOnlyDictionary<int, AivRotation>(
                rotations);
            RetainedStartSlotMask = request.RetainedStartSlotMask &
                ~scenario.AbsentStartSlotMask;
            RetainedStartSlotIndexes = new ReadOnlyCollection<int>(
                request.RetainedStartSlotIndexes.Where(slot =>
                    (scenario.AbsentStartSlotMask & (1 << slot)) == 0).ToArray());
        }

        public AivPlacementCheckRequest Request { get; }
        public AivPlacementCandidateRequest Candidate { get; }
        public LobbyFileStamp MapStamp { get; }
        public LobbyAivSourceStamp AivStamp { get; }
        public string AssetText { get; }
        public IReadOnlyDictionary<int, AivStartRebuildState> RebuiltStartsBySlot { get; }
        public IReadOnlyDictionary<int, AivRotation> RebuiltStartRotationsBySlot { get; }
        public int RetainedStartSlotMask { get; }
        public IReadOnlyList<int> RetainedStartSlotIndexes { get; }
    }

    public interface ILobbyPlacementCandidateWorker
    {
        LobbyPlacementWorkerResult Evaluate(
            AivPlacementCandidateWorkItem workItem,
            CancellationToken cancellationToken);
    }

    public sealed class AivPlacementCandidateEvaluation
    {
        // TODO: Expose an Auto rotation in CastlePlanner only after this managed
        // best-fit evaluation is proven to select exactly the same rotation as
        // Vanilla's native SelectBestFit for all supported AIV structures.
        internal AivPlacementCandidateEvaluation(
            AivPlacementCandidateRequest candidate,
            LobbyPlacementWorkerResult workerResult,
            LobbyEvaluationCacheDisposition cacheDisposition)
        {
            CandidateId = candidate.CandidateId;
            CandidateName = candidate.Name;
            Source = candidate.Source;
            Selection = workerResult.Selection;
            FailureKind = workerResult.FailureKind;
            FailureMessage = workerResult.FailureMessage;
            CacheDisposition = cacheDisposition;
            Timings = cacheDisposition == LobbyEvaluationCacheDisposition.Computed
                ? workerResult.Timings
                : LobbyPlacementPhaseTimings.Empty;
            ElevatedMoatTilesByRotation = workerResult.ElevatedMoatTilesByRotation;
            ElevatedDrawbridgeTilesByRotation = workerResult.ElevatedDrawbridgeTilesByRotation;
            PotentialPriorKeepRemovalByRotation = workerResult.PotentialPriorKeepRemovalByRotation;
            PlannedCoreTilesByRotation = workerResult.PlannedCoreTilesByRotation;
        }

        public int CandidateId { get; }
        public string CandidateName { get; }
        public string Source { get; }
        public AivPlacementRotationSelection Selection { get; }
        public LobbyEvaluationFailureKind FailureKind { get; }
        public string FailureMessage { get; }
        public LobbyEvaluationCacheDisposition CacheDisposition { get; }
        public LobbyPlacementPhaseTimings Timings { get; }
        public IReadOnlyList<int> ElevatedMoatTilesByRotation { get; }
        public IReadOnlyList<int> ElevatedDrawbridgeTilesByRotation { get; }
        public IReadOnlyList<bool> PotentialPriorKeepRemovalByRotation { get; private set; }
        public IReadOnlyList<IReadOnlyList<int>> PlannedCoreTilesByRotation { get; }

        internal void MergePotentialPriorKeepRemoval(
            IEnumerable<AivPlacementCandidateEvaluation> scenarios)
        {
            AivPlacementCandidateEvaluation[] values = scenarios.ToArray();
            int count = values.Max(value => value.PotentialPriorKeepRemovalByRotation.Count);
            PotentialPriorKeepRemovalByRotation = new ReadOnlyCollection<bool>(
                Enumerable.Range(0, count).Select(index => values.Any(value =>
                    index < value.PotentialPriorKeepRemovalByRotation.Count &&
                    value.PotentialPriorKeepRemovalByRotation[index])).ToArray());
        }
        public AivPlacementStatus Status => Selection == null
            ? AivPlacementStatus.NotEvaluable
            : Selection.Status;
    }

    /// <summary>Immutable source context captured before candidate evaluation can abort.</summary>
    public sealed class AivPlacementCandidateDiagnostic
    {
        internal AivPlacementCandidateDiagnostic(AivPlacementCandidateRequest candidate)
        {
            CandidateId = candidate.CandidateId;
            Name = candidate.Name;
            SourceKind = candidate.SourceKind;
            Source = candidate.Source;
            FailureKind = candidate.FailureKind;
        }

        public int CandidateId { get; }
        public string Name { get; }
        public LobbyCandidateSourceKind SourceKind { get; }
        public string Source { get; }
        public LobbyRequestFailureKind FailureKind { get; }
    }

    public sealed class AivPlacementCheckResult
    {
        internal AivPlacementCheckResult(
            AivPlacementCheckRequest request,
            AivPlacementStatus status,
            AivPlacementCandidateEvaluation selectedCandidate,
            AivPlacementResult selectedVariant,
            IEnumerable<AivPlacementCandidateEvaluation> candidates,
            LobbyEvaluationFailureKind failureKind,
            string failureMessage,
            TimeSpan elapsed)
        {
            SourceDiagnostics = new ReadOnlyCollection<AivPlacementCandidateDiagnostic>(
                request.Candidates.Where(candidate => !candidate.IsAvailable)
                    .Select(candidate => new AivPlacementCandidateDiagnostic(candidate)).ToList());
            Generation = request.Generation;
            PlayerId = request.PlayerId;
            KeepSlotIndex = request.KeepSlotIndex;
            PreBuildSetting = request.PreBuildSetting;
            Status = status;
            SelectedCandidate = selectedCandidate;
            SelectedVariant = selectedVariant;
            Candidates = new ReadOnlyCollection<AivPlacementCandidateEvaluation>(
                new List<AivPlacementCandidateEvaluation>(
                    candidates ?? Array.Empty<AivPlacementCandidateEvaluation>()));
            FailureKind = failureKind;
            FailureMessage = failureMessage ?? string.Empty;
            Elapsed = elapsed;
        }

        public long Generation { get; }
        public int PlayerId { get; }
        public int KeepSlotIndex { get; }
        public int PreBuildSetting { get; }
        public AivPlacementStatus Status { get; }
        public AivPlacementCandidateEvaluation SelectedCandidate { get; }
        public AivPlacementResult SelectedVariant { get; }
        public IReadOnlyList<AivPlacementCandidateEvaluation> Candidates { get; }
        public LobbyEvaluationFailureKind FailureKind { get; }
        public string FailureMessage { get; }
        public TimeSpan Elapsed { get; }
        public IReadOnlyList<AivPlacementCandidateDiagnostic> SourceDiagnostics { get; }
    }

    public sealed class AivPlacementBatchResult
    {
        internal AivPlacementBatchResult(
            IEnumerable<AivPlacementCheckResult> results,
            IDictionary<int, int> selectedCandidateIdsByPlayer)
        {
            Results = new ReadOnlyCollection<AivPlacementCheckResult>(
                new List<AivPlacementCheckResult>(results));
            SelectedCandidateIdsByPlayer = new ReadOnlyDictionary<int, int>(
                new Dictionary<int, int>(selectedCandidateIdsByPlayer));
        }

        public IReadOnlyList<AivPlacementCheckResult> Results { get; }
        public IReadOnlyDictionary<int, int> SelectedCandidateIdsByPlayer { get; }
    }

    public readonly struct LobbyFileStamp : IEquatable<LobbyFileStamp>
    {
        private LobbyFileStamp(string path, bool exists, long length, long lastWriteUtcTicks)
        {
            Path = path;
            Exists = exists;
            Length = length;
            LastWriteUtcTicks = lastWriteUtcTicks;
        }

        public string Path { get; }
        public bool Exists { get; }
        public long Length { get; }
        public long LastWriteUtcTicks { get; }

        public static LobbyFileStamp Capture(string path)
        {
            string normalized = NormalizePath(path);
            try
            {
                var info = new Shared.RuntimeFiles.Metadata(normalized);
                return info.Exists
                    ? new LobbyFileStamp(normalized, true, info.Length, info.LastWriteTimeUtc.Ticks)
                    : new LobbyFileStamp(normalized, false, 0, 0);
            }
            catch
            {
                return new LobbyFileStamp(normalized, false, 0, 0);
            }
        }

        public bool Equals(LobbyFileStamp other) =>
            StringComparer.OrdinalIgnoreCase.Equals(Path, other.Path) &&
            Exists == other.Exists &&
            Length == other.Length &&
            LastWriteUtcTicks == other.LastWriteUtcTicks;

        public override bool Equals(object obj) => obj is LobbyFileStamp other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(Path ?? string.Empty);
                hash = hash * 397 ^ Exists.GetHashCode();
                hash = hash * 397 ^ Length.GetHashCode();
                return hash * 397 ^ LastWriteUtcTicks.GetHashCode();
            }
        }

        public override string ToString() =>
            $"{Path}|{(Exists ? 1 : 0)}|{Length}|{LastWriteUtcTicks}";

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;
            try
            {
                return Shared.RuntimeFiles.FullPath(path);
            }
            catch
            {
                return path;
            }
        }
    }

    public readonly struct LobbyAivSourceStamp : IEquatable<LobbyAivSourceStamp>
    {
        internal LobbyAivSourceStamp(
            LobbyCandidateSourceKind sourceKind,
            string source,
            ulong checksum,
            LobbyFileStamp fileStamp,
            string contentHash)
        {
            SourceKind = sourceKind;
            Source = source ?? string.Empty;
            Checksum = checksum;
            FileStamp = fileStamp;
            ContentHash = contentHash ?? string.Empty;
        }

        public LobbyCandidateSourceKind SourceKind { get; }
        public string Source { get; }
        public ulong Checksum { get; }
        public LobbyFileStamp FileStamp { get; }
        public string ContentHash { get; }

        public bool Equals(LobbyAivSourceStamp other) =>
            SourceKind == other.SourceKind &&
            StringComparer.OrdinalIgnoreCase.Equals(Source, other.Source) &&
            Checksum == other.Checksum &&
            FileStamp.Equals(other.FileStamp) &&
            string.Equals(ContentHash, other.ContentHash, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is LobbyAivSourceStamp other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)SourceKind;
                hash = hash * 397 ^ StringComparer.OrdinalIgnoreCase.GetHashCode(Source);
                hash = hash * 397 ^ Checksum.GetHashCode();
                hash = hash * 397 ^ FileStamp.GetHashCode();
                return hash * 397 ^ StringComparer.Ordinal.GetHashCode(ContentHash);
            }
        }
    }

    public sealed class AivPlacementEvaluationService
    {
        public const string AnalyzerVersion = "chat14-possible-starts-v1";

        private readonly object sync = new object();
        private readonly ILobbyPlacementCandidateWorker worker;
        private readonly SemaphoreSlim concurrency;
        private readonly BoundedLruCache<AivPlacementEvaluationKey, LobbyPlacementWorkerResult> resultCache;
        private readonly Dictionary<InFlightKey, Task<LobbyPlacementWorkerResult>> inFlight =
            new Dictionary<InFlightKey, Task<LobbyPlacementWorkerResult>>();

        public AivPlacementEvaluationService(
            int maximumResultEntries = 256,
            int maximumMapEntries = 4,
            int maximumConcurrency = 2)
            : this(
                new OfflineLobbyPlacementCandidateWorker(maximumMapEntries),
                maximumResultEntries,
                maximumConcurrency)
        {
        }

        public AivPlacementEvaluationService(
            ILobbyPlacementCandidateWorker worker,
            int maximumResultEntries = 256,
            int maximumConcurrency = 2)
        {
            this.worker = worker ?? throw new ArgumentNullException(nameof(worker));
            if (maximumResultEntries < 1)
                throw new ArgumentOutOfRangeException(nameof(maximumResultEntries));
            if (maximumConcurrency < 1)
                throw new ArgumentOutOfRangeException(nameof(maximumConcurrency));

            resultCache = new BoundedLruCache<AivPlacementEvaluationKey, LobbyPlacementWorkerResult>(
                maximumResultEntries);
            concurrency = new SemaphoreSlim(maximumConcurrency, maximumConcurrency);
        }

        public Task<AivPlacementCheckResult> EvaluateAsync(
            AivPlacementCheckRequest request,
            IReadOnlyDictionary<string, string> scriptExtenderAssets = null,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (scriptExtenderAssets != null)
            {
                foreach (KeyValuePair<string, string> pair in scriptExtenderAssets)
                    assets[pair.Key] = pair.Value;
            }

            // File metadata and every parse/evaluation phase stay off Unity's main thread.
            return Task.Run(() => EvaluateRequestCoreAsync(
                request,
                assets,
                AivPossibleStartStates.Initial.Scenarios[0],
                cancellationToken,
                null),
                cancellationToken);
        }

        public Task<AivPlacementBatchResult> EvaluateBatchAsync(
            AivPlacementRequestBatch batch,
            IReadOnlyDictionary<string, string> scriptExtenderAssets = null,
            Func<AivPlacementCheckResult, int?> selectCandidateId = null,
            CancellationToken cancellationToken = default,
            Action<long, int, AivPlacementCandidateEvaluation> candidateCompleted = null)
        {
            if (batch == null)
                throw new ArgumentNullException(nameof(batch));

            var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (scriptExtenderAssets != null)
            {
                foreach (KeyValuePair<string, string> pair in scriptExtenderAssets)
                    assets[pair.Key] = pair.Value;
            }

            // Players are evaluated in the same order in which Vanilla rebuilds their starts.
            return Task.Run(() => EvaluateBatchCoreAsync(
                batch,
                assets,
                selectCandidateId,
                cancellationToken,
                candidateCompleted),
                cancellationToken);
        }

        public static string BuildSourceFingerprint(
            AivPlacementRequestBatch batch,
            IReadOnlyDictionary<string, string> scriptExtenderAssets = null)
        {
            if (batch == null)
                throw new ArgumentNullException(nameof(batch));

            var text = new StringBuilder();
            foreach (AivPlacementCheckRequest request in batch.Requests)
            {
                text.Append(LobbyFileStamp.Capture(request.MapPath)).Append('|')
                    .Append(request.PreBuildSetting).Append('|')
                    .Append(request.KeepSlotIndex).Append('|')
                    .Append(request.RetainedStartSlotMask).Append('|')
                    .Append(request.UsesMapFacingRotation ? 'M' : 'F').Append('|')
                    .Append((int)request.InitialRotation).Append('|');
                foreach (AivPlacementCandidateRequest candidate in request.Candidates)
                {
                    text.Append((int)candidate.SourceKind).Append('|')
                        .Append(candidate.Source).Append('|')
                        .Append(candidate.Checksum).Append('|');
                    if (candidate.SourceKind == LobbyCandidateSourceKind.File)
                    {
                        text.Append(LobbyFileStamp.Capture(candidate.Source));
                    }
                    else if (candidate.SourceKind == LobbyCandidateSourceKind.EmbeddedRaw)
                    {
                        text.Append(candidate.RawDataHash);
                    }
                    else
                    {
                        string content = null;
                        scriptExtenderAssets?.TryGetValue(candidate.Source, out content);
                        text.Append(HashText(content));
                    }
                    text.Append('|');
                }
            }
            return HashText(text.ToString());
        }

        private async Task<AivPlacementCheckResult> EvaluateRequestCoreAsync(
            AivPlacementCheckRequest request,
            IReadOnlyDictionary<string, string> assets,
            AivStartScenario scenario,
            CancellationToken cancellationToken,
            Action<long, int, AivPlacementCandidateEvaluation> candidateCompleted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var elapsed = Stopwatch.StartNew();
            if (!request.IsReady)
            {
                return new AivPlacementCheckResult(
                    request,
                    AivPlacementStatus.NotEvaluable,
                    null,
                    null,
                    Array.Empty<AivPlacementCandidateEvaluation>(),
                    LobbyEvaluationFailureKind.RequestNotReady,
                    request.FailureKind.ToString(),
                    elapsed.Elapsed);
            }

            LobbyFileStamp mapStamp = LobbyFileStamp.Capture(request.MapPath);
            string rebuiltStartState = scenario.Key;
            var pending = new List<Task<CandidateFetch>>(request.Candidates.Count);
            var candidates = new List<AivPlacementCandidateEvaluation>(request.Candidates.Count);
            foreach (AivPlacementCandidateRequest candidate in request.Candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string assetText = null;
                if (candidate.SourceKind == LobbyCandidateSourceKind.ScriptExtenderAsset)
                    assets.TryGetValue(candidate.Source, out assetText);

                LobbyAivSourceStamp aivStamp = CreateAivStamp(candidate, assetText);
                var key = new AivPlacementEvaluationKey(
                    mapStamp,
                    aivStamp,
                    request.KeepSlotIndex,
                    request.RetainedStartSlotMask & ~scenario.AbsentStartSlotMask,
                    rebuiltStartState,
                    request.UsesMapFacingRotation,
                    request.InitialRotation,
                    request.PreBuildSetting,
                    AnalyzerVersion);
                var item = new AivPlacementCandidateWorkItem(
                    request,
                    candidate,
                    mapStamp,
                    aivStamp,
                    assetText,
                    scenario);
                Task<CandidateFetch> task = GetOrEvaluateAsync(key, item, cancellationToken);
                if (candidateCompleted == null)
                    pending.Add(task);
                else
                {
                    CandidateFetch fetch = await task.ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    var evaluation = new AivPlacementCandidateEvaluation(
                        candidate, fetch.Result, fetch.Disposition);
                    candidates.Add(evaluation);
                    candidateCompleted(request.Generation, request.PlayerId, evaluation);
                }
            }

            if (candidateCompleted == null)
            {
                CandidateFetch[] fetched = await Task.WhenAll(pending).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                for (int index = 0; index < fetched.Length; index++)
                    candidates.Add(new AivPlacementCandidateEvaluation(
                        request.Candidates[index], fetched[index].Result, fetched[index].Disposition));
            }

            elapsed.Stop();
            return Aggregate(request, candidates, elapsed.Elapsed);
        }

        private async Task<AivPlacementBatchResult> EvaluateBatchCoreAsync(
            AivPlacementRequestBatch batch,
            IReadOnlyDictionary<string, string> assets,
            Func<AivPlacementCheckResult, int?> selectCandidateId,
            CancellationToken cancellationToken,
            Action<long, int, AivPlacementCandidateEvaluation> candidateCompleted)
        {
            var results = new List<AivPlacementCheckResult>(batch.Requests.Count);
            var selectedCandidateIds = new Dictionary<int, int>();
            AivPossibleStartStates possibleStarts = AivPossibleStartStates.Initial;
            bool priorStartUnknown = false;
            int priorUnknownPlayerId = -1;
            LobbyEvaluationFailureKind priorFailureKind = LobbyEvaluationFailureKind.None;
            string priorFailureMessage = string.Empty;
            foreach (AivPlacementCheckRequest request in batch.Requests.OrderBy(value => value.PlayerId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var scenarioResults = new Dictionary<string, AivPlacementCheckResult>(
                    StringComparer.Ordinal);
                AivPlacementCheckResult result = priorStartUnknown && request.IsReady
                    ? NotEvaluable(
                        request,
                        Array.Empty<AivPlacementCandidateEvaluation>(),
                        LobbyEvaluationFailureKind.PriorAiSelectionUnknown,
                        $"Earlier AI player {priorUnknownPlayerId} has no proven start state " +
                        $"({priorFailureKind}: {priorFailureMessage}).",
                        TimeSpan.Zero)
                    : await EvaluatePossibleStartsAsync(
                        request, assets, possibleStarts, cancellationToken,
                        candidateCompleted, scenarioResults).ConfigureAwait(false);
                results.Add(result);
                int? selectedCandidateId = selectCandidateId?.Invoke(result);
                if (selectedCandidateId.HasValue)
                {
                    AivPlacementCandidateEvaluation selectedCandidate = result.Candidates
                        .FirstOrDefault(candidate => candidate.CandidateId == selectedCandidateId.Value);
                    if (selectedCandidate == null)
                    {
                        throw new InvalidOperationException(
                            $"Selected candidate {selectedCandidateId.Value} does not exist for player {request.PlayerId}.");
                    }

                    selectedCandidateIds.Add(request.PlayerId, selectedCandidateId.Value);
                }

                if (priorStartUnknown || !request.IsReady)
                {
                    if (priorUnknownPlayerId < 0)
                    {
                        priorStartUnknown = true;
                        priorUnknownPlayerId = request.PlayerId;
                        priorFailureKind = result.FailureKind;
                        priorFailureMessage = result.FailureMessage;
                    }
                    continue;
                }
                if (scenarioResults.Count != possibleStarts.Scenarios.Count)
                {
                    priorStartUnknown = true;
                    priorUnknownPlayerId = request.PlayerId;
                    priorFailureKind = result.FailureKind;
                    priorFailureMessage = result.FailureMessage;
                    continue;
                }

                var startsByScenario = new Dictionary<string, IReadOnlyList<AivStartRebuildState>>(
                    StringComparer.Ordinal);
                foreach (AivStartScenario scenario in possibleStarts.Scenarios)
                {
                    AivPlacementCheckResult scenarioResult = scenarioResults[scenario.Key];
                    if (!TryGetPossibleSelectedStarts(
                            scenarioResult.Candidates, selectedCandidateId,
                            out IReadOnlyList<AivStartRebuildState> starts))
                    {
                        priorStartUnknown = true;
                        priorUnknownPlayerId = request.PlayerId;
                        priorFailureKind = scenarioResult.FailureKind;
                        priorFailureMessage =
                            "a possible candidate, rotation or start marker is not proven";
                        break;
                    }
                    startsByScenario.Add(scenario.Key, starts);
                }
                if (priorStartUnknown)
                    continue;
                if (!possibleStarts.TryAppend(
                        request.KeepSlotIndex, startsByScenario,
                        out AivPossibleStartStates next))
                {
                    priorStartUnknown = true;
                    priorUnknownPlayerId = request.PlayerId;
                    priorFailureKind = LobbyEvaluationFailureKind.PriorAiSelectionUnknown;
                    priorFailureMessage = "the number of possible start states exceeds the safe limit";
                }
                else
                    possibleStarts = next;
            }
            return new AivPlacementBatchResult(results, selectedCandidateIds);
        }

        private async Task<AivPlacementCheckResult> EvaluatePossibleStartsAsync(
            AivPlacementCheckRequest request,
            IReadOnlyDictionary<string, string> assets,
            AivPossibleStartStates possibleStarts,
            CancellationToken cancellationToken,
            Action<long, int, AivPlacementCandidateEvaluation> candidateCompleted,
            IDictionary<string, AivPlacementCheckResult> scenarioResults)
        {
            if (!request.IsReady)
                return await EvaluateRequestCoreAsync(
                    request, assets, possibleStarts.Scenarios[0],
                    cancellationToken, null).ConfigureAwait(false);
            if ((long)possibleStarts.Scenarios.Count * request.Candidates.Count > 512)
            {
                return NotEvaluable(request,
                    Array.Empty<AivPlacementCandidateEvaluation>(),
                    LobbyEvaluationFailureKind.PriorAiSelectionUnknown,
                    "The possible earlier start states exceed the bounded evaluation work limit.",
                    TimeSpan.Zero);
            }
            if (possibleStarts.Scenarios.Count == 1)
            {
                AivStartScenario only = possibleStarts.Scenarios[0];
                AivPlacementCheckResult result = await EvaluateRequestCoreAsync(
                    request, assets, only, cancellationToken,
                    candidateCompleted).ConfigureAwait(false);
                scenarioResults.Add(only.Key, result);
                return result;
            }

            var all = new List<AivPlacementCheckResult>(possibleStarts.Scenarios.Count);
            foreach (AivStartScenario scenario in possibleStarts.Scenarios)
            {
                AivPlacementCheckResult result = await EvaluateRequestCoreAsync(
                    request, assets, scenario, cancellationToken, null).ConfigureAwait(false);
                scenarioResults.Add(scenario.Key, result);
                all.Add(result);
            }

            if (all.Any(value => value.Candidates.Count != request.Candidates.Count))
                return NotEvaluable(request, Array.Empty<AivPlacementCandidateEvaluation>(),
                    LobbyEvaluationFailureKind.PriorAiSelectionUnknown,
                    "At least one possible earlier start state could not be evaluated.",
                    TimeSpan.Zero);

            var sharedCandidates = new List<AivPlacementCandidateEvaluation>(
                request.Candidates.Count);
            for (int index = 0; index < request.Candidates.Count; index++)
            {
                int candidateIndex = index;
                AivPlacementCandidateEvaluation first = all[0].Candidates[index];
                if (all.All(value => FitsAreIdentical(
                        first, value.Candidates[candidateIndex])))
                {
                    first.MergePotentialPriorKeepRemoval(
                        all.Select(value => value.Candidates[candidateIndex]));
                    sharedCandidates.Add(first);
                    continue;
                }
                AivPlacementCandidateEvaluation unproven = all
                    .Select(value => value.Candidates[candidateIndex])
                    .FirstOrDefault(value => value.Selection == null);
                string reason = unproven == null
                    ? "Possible earlier start states produce different fit results."
                    : $"A possible earlier start cannot be proven " +
                      $"({unproven.FailureKind}: {unproven.FailureMessage}).";
                AivPlacementCandidateEvaluation[] scenarioCandidates = all
                    .Select(value => value.Candidates[candidateIndex]).ToArray();
                int rotationCount = scenarioCandidates.Max(value =>
                    value.PotentialPriorKeepRemovalByRotation.Count);
                bool[] priorKeepRisk = Enumerable.Range(0, rotationCount)
                    .Select(rotationIndex => scenarioCandidates.Any(value =>
                        rotationIndex < value.PotentialPriorKeepRemovalByRotation.Count &&
                        value.PotentialPriorKeepRemovalByRotation[rotationIndex]))
                    .ToArray();
                sharedCandidates.Add(new AivPlacementCandidateEvaluation(
                    request.Candidates[index],
                    LobbyPlacementWorkerResult.NotEvaluable(
                        LobbyEvaluationFailureKind.PriorAiSelectionUnknown,
                        reason,
                        priorKeepRisk),
                    LobbyEvaluationCacheDisposition.Computed));
            }
            foreach (AivPlacementCandidateEvaluation candidate in sharedCandidates)
                candidateCompleted?.Invoke(request.Generation, request.PlayerId, candidate);
            return Aggregate(request, sharedCandidates,
                TimeSpan.FromTicks(all.Sum(value => value.Elapsed.Ticks)));
        }

        private static bool FitsAreIdentical(
            AivPlacementCandidateEvaluation left,
            AivPlacementCandidateEvaluation right)
        {
            if (left.CandidateId != right.CandidateId ||
                left.Selection == null || right.Selection == null ||
                left.Selection.Variants.Count != right.Selection.Variants.Count ||
                !left.ElevatedMoatTilesByRotation.SequenceEqual(
                    right.ElevatedMoatTilesByRotation) ||
                !left.ElevatedDrawbridgeTilesByRotation.SequenceEqual(
                    right.ElevatedDrawbridgeTilesByRotation))
                return false;
            for (int index = 0; index < left.Selection.Variants.Count; index++)
            {
                AivPlacementResult a = left.Selection.Variants[index];
                AivPlacementResult b = right.Selection.Variants[index];
                if (a.Status != b.Status || a.Rotation != b.Rotation ||
                    a.Score.SequentialBuildScore != b.Score.SequentialBuildScore ||
                    a.Score.FitPercentage != b.Score.FitPercentage ||
                    a.Score.EvaluatedTileCount != b.Score.EvaluatedTileCount ||
                    a.Score.BlockedTileCount != b.Score.BlockedTileCount ||
                    a.FirstBlockingBuildStep != b.FirstBlockingBuildStep ||
                    a.Issues.Count != b.Issues.Count)
                    return false;
                for (int issueIndex = 0; issueIndex < a.Issues.Count; issueIndex++)
                {
                    AivPlacementIssue x = a.Issues[issueIndex];
                    AivPlacementIssue y = b.Issues[issueIndex];
                    if (x.Kind != y.Kind || x.TileId != y.TileId ||
                        x.ElementIndex != y.ElementIndex ||
                        x.BuildIndex != y.BuildIndex ||
                        !x.MapCoordinate.Equals(y.MapCoordinate))
                        return false;
                }
            }
            return true;
        }

        private static bool TryGetPossibleSelectedStarts(
            IReadOnlyList<AivPlacementCandidateEvaluation> candidates,
            int? forcedCandidateId,
            out IReadOnlyList<AivStartRebuildState> starts)
        {
            var possibleStarts = new HashSet<AivStartRebuildState>();
            starts = null;
            if (candidates.Count == 0 || candidates.Any(value => value.Selection == null))
                return false;
            if (forcedCandidateId.HasValue)
            {
                AivPlacementCandidateEvaluation forced = candidates.FirstOrDefault(
                    value => value.CandidateId == forcedCandidateId.Value);
                if (forced?.Selection == null ||
                    !TryGetSelectedStartState(forced.Selection.BestVariant,
                        out AivStartRebuildState forcedStart))
                    return false;
                starts = new[] { forcedStart };
                return true;
            }

            IReadOnlyList<NativeAivAutoDecision> decisions =
                NativeAivAutoSelector.SelectPossible(candidates);
            if (decisions.Count == 0)
                return false;
            foreach (NativeAivAutoDecision outcome in decisions)
            {
                if (!outcome.CandidateId.HasValue)
                    continue;
                AivPlacementCandidateEvaluation candidate = candidates.FirstOrDefault(
                    value => value.CandidateId == outcome.CandidateId.Value);
                if (candidate?.Selection == null || outcome.RotationIndex < 0 ||
                    outcome.RotationIndex >= candidate.Selection.Variants.Count ||
                    !TryGetSelectedStartState(
                        candidate.Selection.Variants[outcome.RotationIndex],
                        out AivStartRebuildState start))
                    return false;
                possibleStarts.Add(start);
            }
            starts = possibleStarts.ToArray();
            return true;
        }

        private static bool TryGetSelectedStartState(
            AivPlacementResult variant,
            out AivStartRebuildState start)
        {
            start = default;
            if (variant?.Castle == null)
                return false;
            start = new AivStartRebuildState(
                variant.Rotation, variant.Castle.AivKeepAnchor);
            return true;
        }

        private Task<CandidateFetch> GetOrEvaluateAsync(
            AivPlacementEvaluationKey key,
            AivPlacementCandidateWorkItem item,
            CancellationToken cancellationToken)
        {
            var inFlightKey = new InFlightKey(key, cancellationToken);
            Task<LobbyPlacementWorkerResult> task;
            bool owner = false;
            lock (sync)
            {
                if (resultCache.TryGetValue(key, out LobbyPlacementWorkerResult cached))
                {
                    return Task.FromResult(new CandidateFetch(
                        cached,
                        LobbyEvaluationCacheDisposition.ResultCacheHit));
                }

                if (!inFlight.TryGetValue(inFlightKey, out task))
                {
                    task = RunWorkerAsync(item, cancellationToken);
                    inFlight.Add(inFlightKey, task);
                    owner = true;
                }
            }

            return FinishCandidateAsync(key, inFlightKey, task, owner);
        }

        private async Task<LobbyPlacementWorkerResult> RunWorkerAsync(
            AivPlacementCandidateWorkItem item,
            CancellationToken cancellationToken)
        {
            await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(
                    () => worker.Evaluate(item, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return LobbyPlacementWorkerResult.NotEvaluable(
                    LobbyEvaluationFailureKind.PlacementEvaluationFailed,
                    ex.ToString());
            }
            finally
            {
                concurrency.Release();
            }
        }

        private async Task<CandidateFetch> FinishCandidateAsync(
            AivPlacementEvaluationKey key,
            InFlightKey inFlightKey,
            Task<LobbyPlacementWorkerResult> task,
            bool owner)
        {
            try
            {
                LobbyPlacementWorkerResult result = await task.ConfigureAwait(false);
                lock (sync)
                {
                    if (owner && inFlight.TryGetValue(inFlightKey, out Task<LobbyPlacementWorkerResult> current) &&
                        ReferenceEquals(current, task))
                    {
                        inFlight.Remove(inFlightKey);
                        // Proven failures are cached too; cancellation never reaches this path.
                        resultCache.Set(key, result);
                    }
                }

                return new CandidateFetch(
                    result,
                    owner
                        ? LobbyEvaluationCacheDisposition.Computed
                        : LobbyEvaluationCacheDisposition.SharedInFlight);
            }
            catch
            {
                lock (sync)
                {
                    if (owner && inFlight.TryGetValue(inFlightKey, out Task<LobbyPlacementWorkerResult> current) &&
                        ReferenceEquals(current, task))
                    {
                        inFlight.Remove(inFlightKey);
                    }
                }
                throw;
            }
        }

        private static AivPlacementCheckResult Aggregate(
            AivPlacementCheckRequest request,
            IReadOnlyList<AivPlacementCandidateEvaluation> candidates,
            TimeSpan elapsed)
        {
            if (candidates.Count == 0)
            {
                return NotEvaluable(
                    request,
                    candidates,
                    LobbyEvaluationFailureKind.AivSourceUnavailable,
                    "No AIV candidates were available.",
                    elapsed);
            }

            foreach (AivPlacementCandidateEvaluation candidate in candidates)
            {
                if (candidate.Selection != null)
                    continue;
                return NotEvaluable(
                    request,
                    candidates,
                    candidate.FailureKind == LobbyEvaluationFailureKind.None
                        ? LobbyEvaluationFailureKind.PlacementEvaluationFailed
                        : candidate.FailureKind,
                    candidate.FailureMessage,
                    elapsed);
            }

            NativeAivAutoDecision decision = NativeAivAutoSelector.SelectCertain(candidates);
            if (!decision.IsCertain)
            {
                return NotEvaluable(
                    request,
                    candidates,
                    LobbyEvaluationFailureKind.NativeAutoSelectionAmbiguous,
                    "Vanilla's candidate or rotation depends on its random start or rotation mode.",
                    elapsed);
            }

            if (!decision.CandidateId.HasValue)
            {
                return new AivPlacementCheckResult(
                    request,
                    AivPlacementStatus.Impossible,
                    null,
                    null,
                    candidates,
                    LobbyEvaluationFailureKind.None,
                    string.Empty,
                    elapsed);
            }

            AivPlacementCandidateEvaluation selected = candidates.Single(
                candidate => candidate.CandidateId == decision.CandidateId.Value);
            AivPlacementResult variant = selected.Selection.Variants[decision.RotationIndex];
            return Selected(
                request,
                candidates,
                selected,
                variant,
                decision.Status,
                elapsed);
        }
        private static AivPlacementCheckResult Selected(
            AivPlacementCheckRequest request,
            IReadOnlyList<AivPlacementCandidateEvaluation> candidates,
            AivPlacementCandidateEvaluation candidate,
            AivPlacementResult variant,
            AivPlacementStatus status,
            TimeSpan elapsed) =>
            new AivPlacementCheckResult(
                request,
                status,
                candidate,
                variant,
                candidates,
                LobbyEvaluationFailureKind.None,
                string.Empty,
                elapsed);

        private static AivPlacementCheckResult NotEvaluable(
            AivPlacementCheckRequest request,
            IReadOnlyList<AivPlacementCandidateEvaluation> candidates,
            LobbyEvaluationFailureKind failureKind,
            string message,
            TimeSpan elapsed) =>
            new AivPlacementCheckResult(
                request,
                AivPlacementStatus.NotEvaluable,
                null,
                null,
                candidates,
                failureKind,
                message,
                elapsed);

        private static LobbyAivSourceStamp CreateAivStamp(
            AivPlacementCandidateRequest candidate,
            string assetText) =>
            candidate.SourceKind == LobbyCandidateSourceKind.File
                ? new LobbyAivSourceStamp(
                    candidate.SourceKind,
                    candidate.Source,
                    candidate.Checksum,
                    LobbyFileStamp.Capture(candidate.Source),
                    string.Empty)
                : new LobbyAivSourceStamp(
                    candidate.SourceKind,
                    candidate.Source,
                    candidate.Checksum,
                    default,
                    candidate.SourceKind == LobbyCandidateSourceKind.EmbeddedRaw
                        ? candidate.RawDataHash
                        : HashText(assetText));

        private static string HashText(string value)
        {
            if (value == null)
                return "<missing>";
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
                var result = new StringBuilder(hash.Length * 2);
                foreach (byte item in hash)
                    result.Append(item.ToString("x2"));
                return result.ToString();
            }
        }

        private readonly struct CandidateFetch
        {
            public CandidateFetch(
                LobbyPlacementWorkerResult result,
                LobbyEvaluationCacheDisposition disposition)
            {
                Result = result;
                Disposition = disposition;
            }

            public LobbyPlacementWorkerResult Result { get; }
            public LobbyEvaluationCacheDisposition Disposition { get; }
        }

        private readonly struct InFlightKey : IEquatable<InFlightKey>
        {
            public InFlightKey(
                AivPlacementEvaluationKey evaluationKey,
                CancellationToken cancellationToken)
            {
                EvaluationKey = evaluationKey;
                CancellationToken = cancellationToken;
            }

            public AivPlacementEvaluationKey EvaluationKey { get; }
            public CancellationToken CancellationToken { get; }

            public bool Equals(InFlightKey other) =>
                EvaluationKey.Equals(other.EvaluationKey) &&
                CancellationToken.Equals(other.CancellationToken);

            public override bool Equals(object obj) => obj is InFlightKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return EvaluationKey.GetHashCode() * 397 ^ CancellationToken.GetHashCode();
                }
            }
        }
    }

    public sealed class OfflineLobbyPlacementCandidateWorker : ILobbyPlacementCandidateWorker
    {
        private readonly object mapSync = new object();
        private readonly BoundedLruCache<LobbyFileStamp, PreparedMap> mapCache;
        private readonly Dictionary<LobbyFileStamp, Lazy<PreparedMap>> mapInFlight =
            new Dictionary<LobbyFileStamp, Lazy<PreparedMap>>();
        private readonly AivCastleProjector projector = new AivCastleProjector();
        private readonly AivPlacementEvaluator evaluator = new AivPlacementEvaluator();

        public OfflineLobbyPlacementCandidateWorker(int maximumMapEntries = 4)
        {
            if (maximumMapEntries < 1)
                throw new ArgumentOutOfRangeException(nameof(maximumMapEntries));
            mapCache = new BoundedLruCache<LobbyFileStamp, PreparedMap>(maximumMapEntries);
        }

        public LobbyPlacementWorkerResult Evaluate(
            AivPlacementCandidateWorkItem workItem,
            CancellationToken cancellationToken)
        {
            if (workItem == null)
                throw new ArgumentNullException(nameof(workItem));
            cancellationToken.ThrowIfCancellationRequested();

            PreparedMapLookup mapLookup = GetPreparedMap(workItem.MapStamp);
            cancellationToken.ThrowIfCancellationRequested();
            if (!mapLookup.Map.IsReady)
            {
                return Failure(
                    mapLookup.Map.FailureKind,
                    mapLookup.Map.FailureMessage,
                    mapLookup,
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    TimeSpan.Zero);
            }

            MapKeepAnchorResult keep = mapLookup.Map.Anchors.GetSlot(workItem.Request.KeepSlotIndex);
            if (keep.Status != MapKeepAnchorStatus.Exact || !keep.Coordinate.HasValue)
            {
                return Failure(
                    LobbyEvaluationFailureKind.KeepAnchorUnavailable,
                    keep.FailureKind.ToString(),
                    mapLookup,
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    TimeSpan.Zero);
            }

            IAivPlacementTileSource placementMap;
            TimeSpan normalizedSnapshotElapsed;
            try
            {
                placementMap = mapLookup.Map.GetPlacementMap(
                    workItem.RetainedStartSlotMask,
                    workItem.RetainedStartSlotIndexes,
                    workItem.RebuiltStartsBySlot,
                    out normalizedSnapshotElapsed);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return Failure(
                    LobbyEvaluationFailureKind.MapSnapshotUnavailable,
                    ex.Message,
                    mapLookup,
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    TimeSpan.Zero);
            }

            bool startOverlapUnproven = workItem.RebuiltStartsBySlot.Count != 0 &&
                placementMap is AivPreplacementMapState preplacement &&
                (preplacement.HasCrossOwnerStartWallAdjacency ||
                 preplacement.HasPotentialConnectedRecordCleanup);

            var aivTimer = Stopwatch.StartNew();
            AivJsonLoadResult loaded;
            if (workItem.Candidate.SourceKind == LobbyCandidateSourceKind.File)
            {
                if (!workItem.AivStamp.FileStamp.Exists)
                {
                    return Failure(
                        LobbyEvaluationFailureKind.AivSourceUnavailable,
                        $"AIV file is unavailable: {workItem.Candidate.Source}",
                        mapLookup,
                        aivTimer.Elapsed,
                        TimeSpan.Zero,
                        TimeSpan.Zero);
                }
                loaded = AivJsonFileLoader.Load(workItem.Candidate.Source);
                cancellationToken.ThrowIfCancellationRequested();
                if (!LobbyFileStamp.Capture(workItem.Candidate.Source).Equals(
                        workItem.AivStamp.FileStamp))
                {
                    return Failure(
                        LobbyEvaluationFailureKind.AivChangedDuringRead,
                        $"AIV file changed while it was being read: {workItem.Candidate.Source}",
                        mapLookup,
                        aivTimer.Elapsed,
                        TimeSpan.Zero,
                        TimeSpan.Zero);
                }
            }
            else if (workItem.Candidate.SourceKind == LobbyCandidateSourceKind.EmbeddedRaw)
            {
                try
                {
                    loaded = new AivJsonLoadResult(
                        AivRawDataDecoder.Decode(workItem.Candidate.RawData),
                        Array.Empty<AivDiagnostic>());
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException)
                {
                    return Failure(
                        LobbyEvaluationFailureKind.AivParseFailed,
                        $"Embedded AIV data is invalid: {ex.Message}",
                        mapLookup, aivTimer.Elapsed, TimeSpan.Zero, TimeSpan.Zero);
                }
            }
            else
            {
                if (workItem.AssetText == null)
                {
                    return Failure(
                        LobbyEvaluationFailureKind.AivSourceUnavailable,
                        $"Script Extender AIV asset is unavailable: {workItem.Candidate.Source}",
                        mapLookup,
                        aivTimer.Elapsed,
                        TimeSpan.Zero,
                        TimeSpan.Zero);
                }
                loaded = AivJsonFileLoader.LoadText(
                    workItem.AssetText,
                    workItem.Candidate.Source);
                cancellationToken.ThrowIfCancellationRequested();
            }

            AivParseResult parsed = new AivBlueprintParser().Parse(
                loaded.Document,
                workItem.Candidate.Source,
                loaded.Diagnostics);
            cancellationToken.ThrowIfCancellationRequested();
            aivTimer.Stop();
            AivDiagnostic firstError = parsed.Diagnostics.FirstOrDefault(
                value => value.Severity == AivDiagnosticSeverity.Error);
            if (firstError != null)
            {
                return Failure(
                    LobbyEvaluationFailureKind.AivParseFailed,
                    $"{firstError.Code}: {firstError.Message}",
                    mapLookup,
                    aivTimer.Elapsed,
                    TimeSpan.Zero,
                    TimeSpan.Zero);
            }

            try
            {
                TimeSpan projectionElapsed = TimeSpan.Zero;
                TimeSpan ruleElapsed = TimeSpan.Zero;
                var variants = new List<AivPlacementResult>(4);
                var elevatedMoatTilesByRotation = new List<int>(4);
                var elevatedDrawbridgeTilesByRotation = new List<int>(4);
                var priorKeepRemovalByRotation = new List<bool>(4);
                var plannedCoreTilesByRotation = new List<IReadOnlyList<int>>(4);
                bool unprovenCandidateRead = false;
                AivRotation initialRotation = workItem.Request.UsesMapFacingRotation
                    ? AivInitialRotationResolver.ResolveMapFacing(keep.Coordinate.Value)
                    : workItem.Request.InitialRotation;
                AivRotation rotation = initialRotation;
                for (int index = 0; index < 4; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var projectionTimer = Stopwatch.StartNew();
                    AivProjectedCastle castle = projector.Project(
                        parsed.Blueprint,
                        keep.Coordinate.Value,
                        rotation);
                    cancellationToken.ThrowIfCancellationRequested();
                    projectionTimer.Stop();
                    projectionElapsed += projectionTimer.Elapsed;

                    priorKeepRemovalByRotation.Add(
                        placementMap is AivPreplacementMapState startMap &&
                        startMap.CouldRemoveEarlierKeep(castle));
                    plannedCoreTilesByRotation.Add(castle.OccupiedTiles
                        .Where(tile => tile.Kind == AivProjectedTileKind.CoreFootprint &&
                            placementMap.Geometry.TryGetTileId(
                                tile.MapCoordinate.X, tile.MapCoordinate.Y, out _))
                        .Select(tile => placementMap.Geometry.GetTileId(
                            tile.MapCoordinate.X, tile.MapCoordinate.Y))
                        .Distinct().ToArray());

                    if (placementMap is AivPreplacementMapState reconstructed &&
                        reconstructed.HasUnprovenNativeStartInteraction(castle))
                        unprovenCandidateRead = true;

                    if (!startOverlapUnproven && !unprovenCandidateRead)
                    {
                        var ruleTimer = Stopwatch.StartNew();
                        variants.Add(evaluator.Evaluate(placementMap, castle));
                        elevatedMoatTilesByRotation.Add(MoatBuildExposure.Count(placementMap, castle));
                        elevatedDrawbridgeTilesByRotation.Add(MoatBuildExposure.CountDrawbridge(placementMap, castle));
                        cancellationToken.ThrowIfCancellationRequested();
                        ruleTimer.Stop();
                        ruleElapsed += ruleTimer.Elapsed;
                    }
                    rotation = NextRotation(rotation);
                }

                if (startOverlapUnproven || unprovenCandidateRead)
                    return Failure(
                        LobbyEvaluationFailureKind.StartOverlapUnproven,
                        startOverlapUnproven
                            ? "An earlier AI start may clear a connected building record whose fit-layer effects are not reconstructed."
                            : "This AIV reads tiles near an earlier AI start whose native construction is not fully proven.",
                        mapLookup,
                        aivTimer.Elapsed,
                        projectionElapsed,
                        ruleElapsed,
                        priorKeepRemovalByRotation);

                AivPlacementRotationSelection selection = evaluator.SelectRotationResults(
                    variants,
                    initialRotation);
                return new LobbyPlacementWorkerResult(
                    selection,
                    LobbyEvaluationFailureKind.None,
                    string.Empty,
                    new LobbyPlacementPhaseTimings(
                        mapLookup.MapParse,
                        mapLookup.Snapshot + normalizedSnapshotElapsed,
                        aivTimer.Elapsed,
                        projectionElapsed,
                        ruleElapsed,
                        mapLookup.CacheHit,
                        mapLookup.Shared),
                    elevatedMoatTilesByRotation,
                    elevatedDrawbridgeTilesByRotation,
                    priorKeepRemovalByRotation,
                    plannedCoreTilesByRotation: plannedCoreTilesByRotation);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return Failure(
                    LobbyEvaluationFailureKind.PlacementEvaluationFailed,
                    ex.Message,
                    mapLookup,
                    aivTimer.Elapsed,
                    TimeSpan.Zero,
                    TimeSpan.Zero);
            }
        }

        private PreparedMapLookup GetPreparedMap(LobbyFileStamp stamp)
        {
            Lazy<PreparedMap> lazy;
            bool owner = false;
            lock (mapSync)
            {
                if (mapCache.TryGetValue(stamp, out PreparedMap cached))
                    return new PreparedMapLookup(cached, true, false);
                if (!mapInFlight.TryGetValue(stamp, out lazy))
                {
                    lazy = new Lazy<PreparedMap>(
                        () => PrepareMap(stamp),
                        LazyThreadSafetyMode.ExecutionAndPublication);
                    mapInFlight.Add(stamp, lazy);
                    owner = true;
                }
            }

            PreparedMap map = lazy.Value;
            lock (mapSync)
            {
                if (owner)
                {
                    mapInFlight.Remove(stamp);
                    mapCache.Set(stamp, map);
                }
            }
            return new PreparedMapLookup(map, false, !owner);
        }

        private static PreparedMap PrepareMap(LobbyFileStamp stamp)
        {
            if (!stamp.Exists)
            {
                return PreparedMap.Failure(
                    LobbyEvaluationFailureKind.MapReadFailed,
                    $"Map file is unavailable: {stamp.Path}");
            }

            try
            {
                var parseTimer = Stopwatch.StartNew();
                MapDocument document = MapFileReader.Parse(stamp.Path);
                parseTimer.Stop();
                if (!LobbyFileStamp.Capture(stamp.Path).Equals(stamp))
                {
                    return PreparedMap.Failure(
                        LobbyEvaluationFailureKind.MapChangedDuringRead,
                        $"Map file changed while it was being read: {stamp.Path}",
                        parseTimer.Elapsed,
                        TimeSpan.Zero);
                }

                MapKeepAnchors anchors = MapKeepAnchors.Create(document);
                return PreparedMap.Success(
                    document,
                    anchors,
                    parseTimer.Elapsed,
                    TimeSpan.Zero);
            }
            catch (Exception ex)
            {
                return PreparedMap.Failure(
                    LobbyEvaluationFailureKind.MapSnapshotUnavailable,
                    ex.Message);
            }
        }

        private static LobbyPlacementWorkerResult Failure(
            LobbyEvaluationFailureKind kind,
            string message,
            PreparedMapLookup map,
            TimeSpan aivParse,
            TimeSpan projection,
            TimeSpan rules,
            IReadOnlyList<bool> priorKeepRemovalByRotation = null) =>
            new LobbyPlacementWorkerResult(
                null,
                kind,
                message,
                new LobbyPlacementPhaseTimings(
                    map.MapParse,
                    map.Snapshot,
                    aivParse,
                    projection,
                    rules,
                    map.CacheHit,
                    map.Shared),
                potentialPriorKeepRemovalByRotation: priorKeepRemovalByRotation);

        private static AivRotation NextRotation(AivRotation rotation) =>
            rotation == AivRotation.Degrees270
                ? AivRotation.Degrees0
                : (AivRotation)((int)rotation + 90);

        private sealed class PreparedMap
        {
            private readonly object placementMapSync = new object();
            private readonly Dictionary<string, IAivPlacementTileSource> placementMaps =
                new Dictionary<string, IAivPlacementTileSource>(StringComparer.Ordinal);

            private PreparedMap(
                MapDocument document,
                MapKeepAnchors anchors,
                LobbyEvaluationFailureKind failureKind,
                string failureMessage,
                TimeSpan mapParse,
                TimeSpan snapshotElapsed)
            {
                Document = document;
                Anchors = anchors;
                FailureKind = failureKind;
                FailureMessage = failureMessage ?? string.Empty;
                MapParse = mapParse;
                SnapshotElapsed = snapshotElapsed;
            }

            public MapDocument Document { get; }
            public MapKeepAnchors Anchors { get; }
            public LobbyEvaluationFailureKind FailureKind { get; }
            public string FailureMessage { get; }
            public TimeSpan MapParse { get; }
            public TimeSpan SnapshotElapsed { get; }
            public bool IsReady => FailureKind == LobbyEvaluationFailureKind.None;

            public IAivPlacementTileSource GetPlacementMap(
                int retainedStartSlotMask,
                IReadOnlyList<int> retainedStartSlotIndexes,
                IReadOnlyDictionary<int, AivStartRebuildState> rebuiltStartsBySlot,
                out TimeSpan elapsed)
            {
                string stateKey = retainedStartSlotMask + ":" +
                    AivStartStateKey.Build(rebuiltStartsBySlot);
                lock (placementMapSync)
                {
                    if (placementMaps.TryGetValue(stateKey, out IAivPlacementTileSource cached))
                    {
                        elapsed = TimeSpan.Zero;
                        return cached;
                    }

                    var timer = Stopwatch.StartNew();
                    // Serialized start buildings are placeholders; retain only starts already active natively.
                    IAivPlacementTileSource created = AivPreplacementMapState.Create(
                        Document,
                        retainedStartSlotIndexes,
                        rebuiltStartsBySlot);
                    timer.Stop();
                    placementMaps.Add(stateKey, created);
                    elapsed = timer.Elapsed;
                    return created;
                }
            }

            public static PreparedMap Success(
                MapDocument document,
                MapKeepAnchors anchors,
                TimeSpan mapParse,
                TimeSpan snapshotElapsed) =>
                new PreparedMap(
                    document,
                    anchors,
                    LobbyEvaluationFailureKind.None,
                    string.Empty,
                    mapParse,
                    snapshotElapsed);

            public static PreparedMap Failure(
                LobbyEvaluationFailureKind kind,
                string message,
                TimeSpan mapParse = default,
                TimeSpan snapshotElapsed = default) =>
                new PreparedMap(null, null, kind, message, mapParse, snapshotElapsed);
        }

        private readonly struct PreparedMapLookup
        {
            public PreparedMapLookup(PreparedMap map, bool cacheHit, bool shared)
            {
                Map = map;
                CacheHit = cacheHit;
                Shared = shared;
            }

            public PreparedMap Map { get; }
            public bool CacheHit { get; }
            public bool Shared { get; }
            public TimeSpan MapParse => CacheHit || Shared ? TimeSpan.Zero : Map.MapParse;
            public TimeSpan Snapshot => CacheHit || Shared ? TimeSpan.Zero : Map.SnapshotElapsed;
        }
    }

    internal readonly struct AivPlacementEvaluationKey : IEquatable<AivPlacementEvaluationKey>
    {
        public AivPlacementEvaluationKey(
            LobbyFileStamp map,
            LobbyAivSourceStamp aiv,
            int keepSlot,
            int retainedStartSlotMask,
            string rebuiltStartState,
            bool usesMapFacingRotation,
            AivRotation rotation,
            int preBuildSetting,
            string analyzerVersion)
        {
            Map = map;
            Aiv = aiv;
            KeepSlot = keepSlot;
            RetainedStartSlotMask = retainedStartSlotMask;
            RebuiltStartState = rebuiltStartState;
            UsesMapFacingRotation = usesMapFacingRotation;
            Rotation = rotation;
            PreBuildSetting = preBuildSetting;
            AnalyzerVersion = analyzerVersion;
        }

        public LobbyFileStamp Map { get; }
        public LobbyAivSourceStamp Aiv { get; }
        public int KeepSlot { get; }
        public int RetainedStartSlotMask { get; }
        public string RebuiltStartState { get; }
        public bool UsesMapFacingRotation { get; }
        public AivRotation Rotation { get; }
        public int PreBuildSetting { get; }
        public string AnalyzerVersion { get; }

        public bool Equals(AivPlacementEvaluationKey other) =>
            Map.Equals(other.Map) &&
            Aiv.Equals(other.Aiv) &&
            KeepSlot == other.KeepSlot &&
            RetainedStartSlotMask == other.RetainedStartSlotMask &&
            string.Equals(RebuiltStartState, other.RebuiltStartState, StringComparison.Ordinal) &&
            UsesMapFacingRotation == other.UsesMapFacingRotation &&
            Rotation == other.Rotation &&
            PreBuildSetting == other.PreBuildSetting &&
            string.Equals(AnalyzerVersion, other.AnalyzerVersion, StringComparison.Ordinal);

        public override bool Equals(object obj) =>
            obj is AivPlacementEvaluationKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Map.GetHashCode();
                hash = hash * 397 ^ Aiv.GetHashCode();
                hash = hash * 397 ^ KeepSlot;
                hash = hash * 397 ^ RetainedStartSlotMask;
                hash = hash * 397 ^ (RebuiltStartState?.GetHashCode() ?? 0);
                hash = hash * 397 ^ UsesMapFacingRotation.GetHashCode();
                hash = hash * 397 ^ (int)Rotation;
                hash = hash * 397 ^ PreBuildSetting;
                return hash * 397 ^ (AnalyzerVersion?.GetHashCode() ?? 0);
            }
        }
    }

    internal static class AivStartStateKey
    {
        public static string Build(IReadOnlyDictionary<int, AivStartRebuildState> startsBySlot)
        {
            var state = new StringBuilder();
            foreach (KeyValuePair<int, AivStartRebuildState> pair in startsBySlot.OrderBy(item => item.Key))
            {
                if (pair.Key < 0 || pair.Key >= MapKeepAnchors.SlotCount)
                    throw new ArgumentOutOfRangeException(nameof(startsBySlot));
                state.Append(pair.Key).Append(':')
                    .Append((int)pair.Value.Rotation).Append(':')
                    .Append(pair.Value.Marker.EncodedOffset).Append(';');
            }
            return state.ToString();
        }
    }

    public static class MoatBuildExposure
    {
        // This is a map-height warning, not a sequential constructor simulation.
        public static int Count(IAivPlacementTileSource map, AivProjectedCastle castle) =>
            CountMapper(map, castle, 106);

        public static int CountDrawbridge(IAivPlacementTileSource map, AivProjectedCastle castle) =>
            CountMapper(map, castle, 105);

        private static int CountMapper(IAivPlacementTileSource map, AivProjectedCastle castle, int mapper)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (castle == null) throw new ArgumentNullException(nameof(castle));
            var tileIds = new HashSet<int>();
            foreach (AivProjectedElement element in castle.Elements)
            {
                if (element.Mapper.Value != mapper) // Native 106=moat, 105=drawbridge.
                    continue;
                foreach (AivProjectedTile tile in element.OccupiedTiles)
                {
                    MapCoordinate coordinate = tile.MapCoordinate;
                    if (map.Geometry.TryGetTileId(coordinate.X, coordinate.Y, out int tileId) &&
                        map.GetTileEvidence(tileId).Height > 12)
                        tileIds.Add(tileId);
                }
            }
            return tileIds.Count;
        }
    }

    internal sealed class BoundedLruCache<TKey, TValue>
    {
        private readonly int capacity;
        private readonly Dictionary<TKey, LinkedListNode<Entry>> entries;
        private readonly LinkedList<Entry> usage = new LinkedList<Entry>();

        public BoundedLruCache(int capacity)
        {
            this.capacity = capacity;
            entries = new Dictionary<TKey, LinkedListNode<Entry>>();
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            if (!entries.TryGetValue(key, out LinkedListNode<Entry> node))
            {
                value = default;
                return false;
            }

            usage.Remove(node);
            usage.AddFirst(node);
            value = node.Value.Value;
            return true;
        }

        public void Set(TKey key, TValue value)
        {
            if (entries.TryGetValue(key, out LinkedListNode<Entry> existing))
            {
                existing.Value = new Entry(key, value);
                usage.Remove(existing);
                usage.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<Entry>(new Entry(key, value));
            usage.AddFirst(node);
            entries.Add(key, node);
            if (entries.Count <= capacity)
                return;

            LinkedListNode<Entry> oldest = usage.Last;
            usage.RemoveLast();
            entries.Remove(oldest.Value.Key);
        }

        private readonly struct Entry
        {
            public Entry(TKey key, TValue value)
            {
                Key = key;
                Value = value;
            }

            public TKey Key { get; }
            public TValue Value { get; }
        }
    }
}
