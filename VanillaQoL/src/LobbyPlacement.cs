using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BugfixesAndQoL;
using CastlePlanner.AIVPlacement.Core;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using Slot=CrusaderDE.FRONT_Multiplayer.MPAIVInfo;
using Castle=CustomisationFileManager.CustomAIV;

namespace VanillaQoL
{
    internal static partial class LordChoices
    {
        internal sealed partial class Presets
        {
            static readonly System.Reflection.FieldInfo mapHeader=AccessTools.Field(typeof(FRONT_Multiplayer),"selectedMPHeader");
            static readonly System.Reflection.FieldInfo setupField=AccessTools.Field(typeof(FRONT_Multiplayer),"MPsetupData");
            static readonly AivPlacementEvaluationService evaluator=new AivPlacementEvaluationService(64,1,1);
            readonly AivSelectionListViewModel selection=new AivSelectionListViewModel();
            FrameworkElement vanillaSelection,selectedHost;
            RenderWork check;
            CancellationTokenSource cancellation;
            Task<AivPracticeBatch> pendingFit;
            string fingerprint;
            int player;
            long revision;
            Slot target;

            internal void ReleaseSelection()
            {
                CloseSelection();
                selection.Detach();
            }
            void AttachSelection()
            {
                if(!(ViewInstance.FindName("Player1_Kick") is FrameworkElement kick) ||
                    !(kick.Parent is Grid row) || !(row.Parent is StackPanel list) || !(list.Parent is Panel parent))return;
                selectedHost=OriginalUi.Element("AI","BugfixesAndQoLAivSelectionListHost",parent);
                selectedHost.DataContext=selection;
                parent.Children.Insert(parent.Children.IndexOf(list)+1,selectedHost);
                vanillaSelection=list;
                selection.RemoveRequested+=RemoveCandidate;
                check=new RenderWork(FinishFit);
            }

            bool Editable(Slot slot)=>Allowed() && ReferenceEquals(slot,editing) &&
                !slot.builtIn && !slot.community && !slot.historical &&
                (ViewInstance.FindName("AIV_User") as RadioButton)?.IsChecked==true;

            void RemoveCandidate(Castle castle)
            {
                if(!Editable(editing) || editing.aivs==null || open)return;
                int index=editing.aivs.FindIndex(item=>ReferenceEquals(item,castle));
                if(index<0 || index>=Limit)return;
                // The same per-row action is already part of Vanilla's AI settings.
                ViewInstance.ButtonClicked("Kick_"+(index+1));
            }

            void StopFit()
            {
                check?.CancelPending();
                var token=cancellation;
                cancellation=null;
                if(token!=null)
                {
                    token.Cancel();
                    pendingFit.ContinueWith(done=>{_=done.Exception;token.Dispose();},TaskScheduler.Default);
                }
                pendingFit=null;
                target=null;
                fingerprint=null;
            }
            void CloseSelection()
            {
                StopFit();
                if(selectedHost==null)return;
                selectedHost.Visibility=Visibility.Collapsed;
                vanillaSelection.Visibility=Visibility.Visible;
                selection.Refresh(null,false);
                AivCandidateStatusApi.ClearAll();
            }

            void RefreshSelection(Slot slot)
            {
                if(selectedHost==null)return;
                if(!Allowed() || slot==null || !ReferenceEquals(slot,editing)){CloseSelection();return;}
                selection.Limit=slot.builtIn || slot.community || slot.historical?Math.Max(1,slot.aivs?.Count??0):Limit;
                selection.Refresh(slot,Editable(slot));
                selectedHost.Visibility=Visibility.Visible;
                vanillaSelection.Visibility=Visibility.Collapsed;
                try
                {
                    if(slot.aivs==null || slot.aivs.Count==0 || slot.aivs.Count>8 || slot.aivs.Count>selection.Limit)
                    {StopFit();AivCandidateStatusApi.ClearAll();return;}
                    var capture=CaptureLobby(slot,out int id);
                    if(capture==null){StopFit();AivCandidateStatusApi.ClearAll();return;}
                    string key=LobbyRequestBuilder.BuildFingerprint(capture);
                    if(ReferenceEquals(slot,target) && key==fingerprint && id==player)return;
                    StopFit();
                    AivCandidateStatusApi.ClearAll();
                    player=id;target=slot;fingerprint=key;
                    long version=++revision;
                    var source=new CancellationTokenSource();
                    var token=source.Token;
                    pendingFit=Task.Run(async ()=>{
                        token.ThrowIfCancellationRequested();
                        var batch=new LobbyRequestBuilder().Build(version,capture,string.Empty);
                        if(batch.Requests.Any(request=>request.FailureKind!=LobbyRequestFailureKind.None))
                            return AivPracticeBatch.Unavailable(batch,"Unverified start state");
                        var stamp=LobbyFileStamp.Capture(capture.MapPath);
                        var assets=new Dictionary<string,string>();
                        var native=await evaluator.EvaluateBatchAsync(batch,assets,null,token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        var practice=AivGeometricPractice.Evaluate(batch,assets,native,token);
                        if(!stamp.Equals(LobbyFileStamp.Capture(capture.MapPath)))
                            return AivPracticeBatch.Unavailable(batch,"Map changed");
                        return practice;
                    },token);
                    cancellation=source;
                    check.SetContinuous(true);
                }
                catch(Exception e){StopFit();AivCandidateStatusApi.ClearAll();Plugin.Log.LogWarning("AIV check: "+e.Message);}
            }

            static string Label(string suffix)=>OriginalUi.Text("Planner","CastlePlanner.AIVPlacement."+suffix);
            void FinishFit()
            {
                try
                {
                    if(!Allowed() || !ReferenceEquals(editing,target)){CloseSelection();return;}
                    if(pendingFit==null || !pendingFit.IsCompleted)return;
                    check.CancelPending();
                    var result=pendingFit.GetAwaiter().GetResult();
                    var capture=CaptureLobby(target,out int id);
                    if(capture==null || player!=id || result.Generation!=revision ||
                        LobbyRequestBuilder.BuildFingerprint(capture)!=fingerprint)
                    {RefreshSelection(editing);return;}
                    if(!result.Players.TryGetValue(id,out var values))return;
                    int count=target.aivs.Count;
                    var keys=new ulong[count];
                    var states=new int[count];
                    var scores=new int[count];
                    var tips=new string[count];
                    for(int i=0;i<count;i++)
                    {
                        if(!values.TryGetValue(i,out var fit))return;
                        keys[i]=target.aivs[i].checksum;
                        states[i]=(int)Enum.Parse(typeof(AivCandidateStatus),fit.Status.ToString());
                        scores[i]=AivPracticePresentation.BestPossiblePercentage(fit.Rotations,fit.RelevantRotationIndexes,fit.Status)??-1;
                        tips[i]=AivPracticePresentation.FormatRotationLine(fit.Rotations,
                            degrees=>degrees+"°",Label("PracticeRotations"),Label("PracticeEstimateRotations"),Label("PracticeUnknown"));
                    }
                    AivCandidateStatusApi.ReplaceStatuses(target,keys,states,tips,scores);
                }
                catch(Exception e){StopFit();Plugin.Log.LogWarning("AIV result: "+e.Message);}
            }

            // Resolve built-in entries on the UI thread, before copying the snapshot.
            // Custom means an explicit ordered candidate list in the offline request only.
            static string LordName(int lord)=>((Enums.AILords)(lord+1)).ToString();
            static LobbyAivCandidateInput Candidate(Castle castle)
            {
                short[] raw=castle.data;
                if(castle.builtIn && (raw==null || raw.Length==0))
                {
                    var n=castle.checksum;
                    if(n>=1 && n<=8)raw=AIVLoader.getAIVData(castle.lordType,(int)n-1,false,false);
                    else if(n>=51 && n<=58)raw=AIVLoader.getAIVData(castle.lordType,(int)n-51,true,false);
                    else if(n==61)raw=AIVLoader.getAIVData(castle.lordType,0,false,true);
                }
                if(raw==null || raw.Length==0)throw new InvalidOperationException("No local AIV data");
                return new LobbyAivCandidateInput(castle.AIVName,"",castle.checksum,false,LordName(castle.lordType),raw);
            }

            static LobbyStateCapture CaptureLobby(Slot selected,out int id)
            {
                id=0;
                var front=MainViewModel.Instance.FRONTMultiplayer;
                if(front==null || !Host(front) || !(mapHeader?.GetValue(front) is FileHeader header) ||
                   !(setupField?.GetValue(front) is EngineInterface.MultiplayerSetupData setup) ||
                   setup.start_keep_location_order==null || string.IsNullOrEmpty(header.filePath))return null;
                var lobby=front.currentLobby;
                var slots=new List<LobbyAiSlotInput>();
                var humans=new List<int>();
                var teams=new Dictionary<int,int>();
                foreach(var member in lobby.members)
                {
                    if(member==null || !member.SkirmishMember)continue;
                    int pid=lobby.getThisPlayerFromSteamID(member.GetSteamID());
                    if(pid<1 || pid>front.AIVs.Length || teams.ContainsKey(pid))return null;
                    teams.Add(pid,lobby.getTeam(member));
                    if(member.SkirmishHumanMember){humans.Add(pid);continue;}
                    var slot=front.AIVs[pid-1];
                    if(slot==null)return null;
                    if(ReferenceEquals(slot,selected))id=pid;
                    int lord=member.GetLordType();
                    var candidates=new List<LobbyAivCandidateInput>();
                    if(!slot.builtIn && !slot.community && !slot.historical && slot.aivs?.Count>0)
                    {
                        foreach(var item in slot.aivs)candidates.Add(Candidate(item));
                    }
                    else
                    {
                        bool preset=slot.aivs?.Count>0 && !slot.builtIn;
                        bool historical=preset && slot.historical && !slot.community;
                        if(ReferenceEquals(slot,selected) && slot.aivs.Count!=(historical?1:8))return null;
                        for(int i=0;i<(historical?1:8);i++)
                        {
                            var raw=AIVLoader.getAIVData(lord,i,preset && slot.community,historical);
                            if(raw==null || raw.Length==0)return null;
                            if(ReferenceEquals(slot,selected))
                            {
                                var actual=Candidate(slot.aivs[i]);
                                if(!raw.SequenceEqual(actual.RawData))return null;
                                candidates.Add(actual);
                            }
                            else candidates.Add(new LobbyAivCandidateInput(LordName(lord)+i,"",0,false,LordName(lord),raw));
                        }
                    }
                    slots.Add(new LobbyAiSlotInput(pid,lord,LordName(lord),member.customLordName,
                        LobbyAivMode.Custom,slot.rotation,candidates));
                }
                if(id==0)return null;
                return new LobbyStateCapture(header.filePath,header.display_filename??header.fileName,
                    header.builtinMap?"BuiltIn":header.workshopMap?"Workshop":"User",true,setup.advopt_pre_build,
                    (int[])setup.start_keep_location_order.Clone(),slots,Array.Empty<string>(),humans,
                    new KeepRangeSnapshot(false,KeepRangeSnapshot.Vanilla.Ranges,teams));
            }
        }
    }
}
