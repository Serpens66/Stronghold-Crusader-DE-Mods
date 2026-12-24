using APIShared.GameModes;
// Boundary doubles only. The service, state machine and public contracts are production sources.
using System.Reflection;
namespace BepInEx.Logging { public class ManualLogSource { } }
namespace R3
{
    public class Observable<T> { }
    public class Stream<T>
    {
        readonly List<Action<T>> observers = new();
        public IDisposable Subscribe(Action<T> observer) { observers.Add(observer); return new Token(() => observers.Remove(observer)); }
        public void Send(T value) { foreach (var observer in observers.ToArray()) observer(value); }
    }
    class Token(Action end) : IDisposable { public void Dispose() => end(); }
}
namespace SHCDESE.EventAPI
{
    public class EventHookBase { }
    public class R3EventHook<T> { }
    public enum EventHookPhase { Pre, Post }
    public class MapEvent { public EventHookPhase Phase; public byte bMultiplayerSave; public int CampaignMapId; public long ReturnValue; }
    public class Channel { public R3.Stream<MapEvent> Observable = new(); }
    public static class MapLoaderR3EventHooks { public static Channel OnUnloadMap = new(), OnStartMap = new(); }
}
namespace SHCDESE.EventAPI.MapLoader { public class MapStartEventArgs { } public class MapUnloadEventArgs { } }
namespace APIShared.Internal
{
    // The installed-member validation has its own real-assembly tests. This fixture
    // replaces that SDK boundary, just as it replaces MonoMod installation.
    internal class ManagedMemberContract
    {
        public ManagedMemberContract Field(Type t, string n, Type f) => this;
        public ManagedMemberContract Method(Type t, string n, Type r, params Type[] p) => this;
    }
    internal static class ManagedMemberContracts
    {
        public static bool TryValidate(string id, BepInEx.Logging.ManualLogSource log, out APIShared.NativeCapabilityDiagnostic diagnostic) { diagnostic = null; return true; }
    }
}
namespace APIShared
{
    internal static class SavegameModSettings
    { public static void ReportRestoreFailure(Exception error) => MarkRestoreFailed();
        public static void BeginLoad(string path, bool multiplayer) { }
        public static void FinishLoad() { }
        public static void ApplyBeforeLoad(bool multiplayer) { }
        public static void ApplyLoadedSettings(MissionContext context) { }
        public static void MarkRestoreFailed() { }
    }
}
namespace MonoMod.RuntimeDetour
{
    public class HookConfig { public bool ManualApply; public string ID; }
    public class Hook : IDisposable
    {
        public static readonly List<Hook> All = new();
        public static int FailApplyAt;
        readonly MethodInfo method;
        public MethodInfo Target => method;
        public readonly Delegate Callback;
        public bool Applied, Disposed;
        public Hook(MethodInfo method, Delegate callback, HookConfig config) { this.method = method; Callback = callback; All.Add(this); }
        public T GenerateTrampoline<T>() where T : Delegate => (T)method.CreateDelegate(typeof(T));
        public void Apply() { if (FailApplyAt == All.IndexOf(this) + 1) throw new Exception("apply"); Applied = true; }
        public void Undo() => Applied = false;
        public void Dispose() => Disposed = true;
    }
}
namespace APIShared.GameModes
{
    public enum GameModeKind { Unknown, MapEditor, Campaign, VanillaTrail, CustomTrail, StandaloneMission, CustomGame, Tutorial, CoopTrail, SandsOfTime }
    // Mode policy itself is exercised against the real snapshot in APISharedTests.
    public readonly struct GameModeSnapshot(GameModeKind kind) { public GameModeKind Kind => kind; public bool IsMissionContent => kind == GameModeKind.Campaign || kind == GameModeKind.VanillaTrail; public bool IsRealMultiplayer { get; init; } public int CampaignMapId => 0; public int EventTrailType => -1; public int CoopTrailId => 0; public GameModeSnapshot WithRestartProvenance(GameModeSnapshot source) => this; }
    public static class GameModeHelper
    { public static Action<string> ReportModeDecision; public static void BeginModeDecisions() { }
        public static GameModeSnapshot CaptureMission(bool multiplayer, bool save, int campaign, int trail, bool editor, EngineInterface.LoadMapReturnData? data, GameModeKind intent, int? coopTrail = null) => new(intent) { IsRealMultiplayer = multiplayer };
    }
}
namespace APIShared
{
    public enum NativeCapabilityState { Available, Faulted, ValidationFailed }
    public class NativeCapabilityDiagnostic(string id, NativeCapabilityState state, string unused, string reason) { public string Reason => reason; }
    public static class NativeCapabilityIds { public const string MissionLifecycle = "mission"; }
    public static class NativeApiLog
    {
        public static bool Fail;
        public static void Info(BepInEx.Logging.ManualLogSource log, string message) { if (Fail) throw new Exception("logger"); }
        public static void Debug(BepInEx.Logging.ManualLogSource log, string message) { if (Fail) throw new Exception("logger"); }
        public static void Error(BepInEx.Logging.ManualLogSource log, string message) { if (Fail) throw new Exception("logger"); }
    }
}
public static class Enums { public enum GameModes { FreeBuild } public enum SceneIDS { ActualMainGame, FrontEnd, Options } }
public class FileHeader { public bool missionMap, skirmishMap; public string filePath; }
public class EngineInterface
{
    public struct MultiplayerSetupData { }
    public struct LoadMapReturnData
    {
        public int errorCode, playerID, mapSize, difficulty_level, skirmishTrail, skirmishTrailLevel, mission_level, siege_or_invasion, multiplayerMap, coopMissionID;
    }
    public static LoadMapReturnData newMapEditor(int size, int type, bool siege, bool multiplayer) => default;
    public static MultiplayerSetupData initMultiplayerGame(bool skirmish, byte[] restart, int coopTrail, int coopMission, bool test, bool custom, bool extreme) => default;
    public static LoadMapReturnData loadMap(int campaign, string file, bool dummy, bool save, int trail, int mission, bool classic) => default;
    public static LoadMapReturnData LoadSaveFile(string file) => default;
    public static LoadMapReturnData LoadMapFile(string file, bool editor) => default;
}
public class EditorDirector
{
    public static EditorDirector instance = new(); public int gameLocalPlayerID = 1;
    public static Func<bool> LoadBody;
    public void createNewMap(int size, Enums.GameModes mode, bool siege, bool multiplayer) { }
    public bool loadMapIntoEditor(string file, string name) => LoadBody?.Invoke() == true;
    public void LoadCampaignMap(int id, int difficulty) { }
    public void LoadSkirmishMap(int type, int id, int difficulty) { }
    public bool LoadCustomTrailMap(string name, int id, int difficulty) => false;
    public void loadSaveGame(string file, string name, FileHeader header) { }
    public void postLoading(EngineInterface.LoadMapReturnData data, bool thread, bool save) { }
}
namespace CrusaderDE
{
    public class HUD_IngameMenu { public class RestartMapInfo { } public class RestartSkirmishMapInfo { public bool customTestMission; public FileHeader selectedHeader; } public static Action<int> ButtonBody; public void ButtonIngameMenuFunction(int function) => ButtonBody?.Invoke(function); }
    public class HUD_ConfirmationPopup { public static void ShowConfirmationOKMessage(string title, Action ok, string reason) => throw new NotSupportedException(); public static Action Yes, No; public static void ShowConfirmation(string title, Action yes, Action no, bool multiplayer = false, bool masters = false) { Yes = yes; No = no; } }
    public class FRONT_StandaloneMission { public static void StartMap(HUD_IngameMenu.RestartMapInfo info) { } }
    public class FRONT_Multiplayer
    { public static bool coopGame; public bool singlePlayerCoop, trailMakerMode;
        public static Action RestartBody;
        public void StartSkirmishGame(HUD_IngameMenu.RestartSkirmishMapInfo info) { }
        public void RestartSkirmishGame(HUD_IngameMenu.RestartSkirmishMapInfo info) => RestartBody?.Invoke();
    }
    public class HUD_Tutorial { public void StartTutorial() { } }
    public class MainViewModel { public static bool viewModelLoaded; public static MainViewModel Instance; public bool Show_BlackOut, Show_MP_LoadingBlack; public void InitNewScene(Enums.SceneIDS scene) => throw new NotSupportedException(); public Enums.SceneIDS CurrentScreenNo = Enums.SceneIDS.ActualMainGame; public void GoToScreen(Enums.SceneIDS target) { if (target != Enums.SceneIDS.Options) CurrentScreenNo = target; } }
}
public class Platform_Multiplayer
{ public class MPLobby { }
    public class MPLobbyMember { }
    public MPLobby activeLobby;
    public List<MPGameMember> gameMembers;
    public static bool MPGameActive;
    public void LeaveLobby(bool notify = true) => throw new NotSupportedException();
    public void exitMP() => throw new NotSupportedException();
    public static Platform_Multiplayer Instance = new(); public bool Host;
    public class MPData { } public class MPGameMember { }
    public bool IsGameMemberHost() => Host;
    public void StartGame(EngineInterface.MultiplayerSetupData setup, FileHeader map, int trail, int mission) { }
    public void StartSave(EngineInterface.MultiplayerSetupData setup, FileHeader map) { }
    public bool processMessage(MPData data, MPGameMember member, bool thread) { Program.MessageBody?.Invoke(); return true; }
}
public class FatControler
{
    public static Enums.SceneIDS currentScene = Enums.SceneIDS.ActualMainGame;
    public void NewScene(Enums.SceneIDS target) { currentScene = target; }
    public void ExitApp() { }
}
namespace APIShared
{
    // Start admission, Coop import and lobby settings are separate services with their own tests.
    // These doubles admit every start so the lifecycle state machine is exercised in isolation.
    internal static class CoopAiStartImportService
    {
        public static void NotifyCoopInitialization(int coopTrail, int coopMission) { }
        public static void NotifyAttemptFinished() { }
    }
    internal static class MapRecordLoadCoordinator
    { public static void AbortBeforeMapLoad(string error) => throw new NotSupportedException();
        internal sealed class NativeAdmissionTicket { }
        public static string PendingPreparationToken => null;
        public static bool MatchesFile(NativeAdmissionTicket ticket, string path) => true;
        public static void RejectNativeAdmission(string token, string reason) { }
        public static bool TryGetLobbyPacketAdmission(out string token, out string a, out string b, out string c)
        { token = a = b = c = null; return false; }
        public static bool ValidateStart(string path, bool multiplayer) => true;
        public static bool ValidateNativeAdmission(string path, bool multiplayer) => true;
        public static void Abort(string reason) { }
        public static void FinishLoad() { }
    }
}
namespace APIShared.Economy
{
    internal static class WorkerProductionRuntime
    {
        internal sealed class RestartAgreement { }
        public static bool TryCaptureRestartApproval(long session, out RestartAgreement approval)
        { approval = null; return false; }
        public static string ValidateNativeAdmission(MissionContext context) => null; }
}
namespace APIShared.ModSettings
{
    internal static class LobbySettingsReceiveRuntime { public static void FlushBeforeMultiplayerStart() { } }
}
namespace APIShared.Internal
{
    // A non-null monitor keeps the production path that loads under the engine lock.
    internal static class EngineMonitor { public static readonly object Current = new(); }
}
namespace APIShared.Units.AiMilitary
{
    internal sealed class AiMilitaryService
    {
        public static readonly AiMilitaryService Instance = new();
        public long Generation => 0;
        public bool DidRawRestoreFail => false;
        public void CompleteNativeLoad() { }
    }
}
namespace APIShared.Units.AiMilitary.Orders
{
    internal static class AiRecruitMutationReceipts
    {
        public static IDisposable Enter(Func<bool> isCurrentWorld) => new Scope();
        sealed class Scope : IDisposable { public void Dispose() { } }
    }
}

namespace APIShared.Maps { }
namespace APIShared.Buildings
{
    internal sealed class AiBuildingAccessSelection { public static AiBuildingAccessSelection Empty => new(); }
    internal static class AiBuildingAccessExemptions
    {
        public static AiBuildingAccessSelection CaptureRequested() => AiBuildingAccessSelection.Empty;
        public static bool TryArm(long id, AiBuildingAccessSelection selection) => true;
        public static void Retire(long id) { }
    }
}
namespace APIShared.Multiplayer
{
    internal static class SimulationAgreement
    {
        internal sealed class Attempt
        {
            internal string PreparationToken { get; init; }
            internal bool AiBuildingAccessEnabled => false;
            internal Buildings.AiBuildingAccessSelection AiBuildingAccess => Buildings.AiBuildingAccessSelection.Empty;
        }
        internal static Attempt PrepareAttempt(long? source, string token) => new() { PreparationToken = token };
        internal static void SendNativeAdmissionFault(Attempt attempt) { }
        internal static void Retire(long id) { }
        internal static string Admit(MissionContext context, Attempt attempt, out bool notify)
        { notify = false; return null; }
    }
}

namespace APIShared
{
    // Steam lobby provenance is outside this isolated lifecycle suite. Fail on accidental use.
    internal sealed partial class MissionLifecycleService
    {
        private sealed class MultiplayerMapStart { }
        private sealed class MultiplayerMapArguments { }
        private MultiplayerMapStart completedMap;
        private long completedMapSession;
        internal static bool TryValidateMultiplayerRestart(EngineInterface.MultiplayerSetupData setup,
            FileHeader map, int coop, int mission, out string reason) => throw new NotSupportedException();
        private void StartMultiplayerMap(Platform_Multiplayer platform, EngineInterface.MultiplayerSetupData setup,
            FileHeader map, int coop, int mission) => throw new NotSupportedException();
        private void CheckMultiplayerMapBeforeNativeLoad(Operation op) => throw new NotSupportedException();
        private void PublishCompletedMap(Operation op, MissionContext context)
        {
            if (op.ValidatedMap != null) throw new NotSupportedException();
        }
    }
}

public class Director
{
    public static Director instance;
    public bool SimRunning;
    public void EndMultiplayer() => throw new NotSupportedException();
    public void GenericDelayCoroutine(Action action, float delay) => throw new NotSupportedException();
}
namespace Steamworks { public struct CSteamID { } }
namespace UnityEngine { public static class Application { public static event Action quitting; } }
namespace APIShared
{
    static class APISharedPlugin { public const string PluginGuid = "APIShared_Serp"; }
    static class LobbySelectedMapHeader { public static FileHeader Read(object menu) => throw new NotSupportedException(); }
    static class SavegameLoadCoordinator { public static void RejectNativeAdmission(string token, string reason) => throw new NotSupportedException(); }
}
namespace APIShared.Maps
{
    static class MapLoadPolicy
    {
        public static bool HasProvider => false;
        public static bool CanAlias => false;
        public const int NativeFileNameLimit = 255;
        public static (string Rejection, string NativeFileName) Evaluate(string path) => throw new NotSupportedException();
        public static T RunWithName<T>(string file, string alias, Func<T> body) => throw new NotSupportedException();
    }
}
namespace APIShared.Savegames
{
    class MultiplayerSavePreparation { public static MultiplayerSavePreparation Current => null; public string OperationId => null; }
}
namespace APIShared.Presentation
{
    static class IngameMenuActions { public static bool TryExecuteVanillaOverride(object self, int function) => false; }
    static class CoopLordRestartPresentation
    {
        public static byte[] ReadSaveHeader(FileHeader file) => throw new NotSupportedException();
        public static byte[] ConsumeSavedRestart(ref FileHeader pending, byte[] restart, Func<FileHeader, byte[]> read) => throw new NotSupportedException();
    }
}
namespace APIShared.ScriptExtenderFixes
{
    static class LobbyStartPacketRuntime
    {
        public static object BeginNativeStart(Platform_Multiplayer platform, long id) => null;
        public static void EndNativeStart(object receipt, bool success) { }
    }
}
namespace APIShared.Lobby { static class LobbyLaunchStatus { public static void WriteAttemptError(object log, string text, object error) { } } }
namespace APIShared.Localization { static class UiText { public static string Get(string key) => key; } }
namespace APIShared.Internal
{
    static class UnityMainThreadDispatch
    {
        public static bool IsMainThread => true;
        public static bool TryEnqueue(Action action) => throw new NotSupportedException();
    }
}
namespace APIShared.Economy
{
    static class AutoTrade
    {
        public static void PrepareLegacy(long id, string file) { }
        public static void CompleteNativeLoad(long id, MissionStartKind kind, string file, bool multiplayer) { }
    }
    static class WeaponProductionRuntime { public static void BindWorkerObservationWorld(long id, object world) { } }
}
