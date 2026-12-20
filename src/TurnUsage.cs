using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class TurnUsage {
    static readonly Regex StateName=new Regex(@"^(?:[a-f0-9]{32}\.turn|[0-9]{19}-[a-f0-9]{32}\.(?:notice|say))(?:\.[a-f0-9]{32}\.tmp)?\z",RegexOptions.CultureInvariant);
    public sealed class SayRequest {
        public string Message;
        public bool Sound,Toast;
        public int DurationSeconds;
    }
    public sealed class Bucket {
        public string Id,Window,Label,Reset,GroupName;
        public bool Percent;
        public decimal Value;
    }
    public sealed class Sample {
        public int HostPid;
        public List<Bucket> Buckets=new List<Bucket>();
    }
    public sealed class Turn {
        public Sample Before;
        public bool Shared,Waiting,Closed;
        public int StartStep=-1;
        public int ServerPid;
    }
    static readonly TimeSpan PeerActiveWindow=TimeSpan.FromMinutes(5);
    static readonly TimeSpan WaitingActiveWindow=TimeSpan.FromMinutes(15);
    static readonly TimeSpan StartupGraceWindow=TimeSpan.FromSeconds(2.5);
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuotaBuddy","turns-"+Process.GetCurrentProcess().SessionId);
    static readonly string MutexName=@"Local\QuotaBuddyTurns-"+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
    internal static readonly string BalanceChangedName=MutexName+"-BalanceChanged";
    internal const string ResetPrefix="重置时间 ";
    internal const string RemainingPrefix="剩余 ";

    static string FormatValue(decimal value,bool percent){
        if(!percent)return value.ToString("G29",CultureInfo.InvariantCulture)+" 额度单位";
        if(value>0 && value<0.01m)return "<0.01%";
        if(value<100 && value>99.99m)return ">99.99%";
        return value.ToString("0.##",CultureInfo.InvariantCulture)+"%";
    }

    internal static Sample Parse(string json,int pid){ return Parse(json,pid,false); }
    internal static Sample Parse(string json,int pid,bool includeAllModels){
        var sample=new Sample{HostPid=pid};
        foreach(var entry in Quota.Groups(json,includeAllModels).SelectMany(group=>group.Entries)){
            if(entry.Id=="" || sample.Buckets.Any(b=>b.Id==entry.Id && b.Window==entry.Window))continue;
            sample.Buckets.Add(new Bucket{Id=entry.Id,Window=entry.Window,Label=entry.Label,Reset=entry.RawReset,
                GroupName=entry.GroupName??"",Percent=entry.Fraction.HasValue,Value=entry.Remaining});
        }
        return sample;
    }
    static Sample Capture(){
        try{
            bool includeAll=AlertSettings.Load(AlertSettings.DefaultPath).ShowAllModels;
            using(var self=Process.GetCurrentProcess()){
                Sample sample=null;
                Quota.ReadForSession(self.SessionId,7500,(json,serverPid)=>{sample=Parse(json,serverPid,includeAll);return "";});
                return sample;
            }
        }catch(Exception){return null;}
    }
    static bool HasBuckets(Sample sample){
        return sample!=null && sample.Buckets!=null && sample.Buckets.Count>0;
    }
    static bool SameReset(string first,string second){
        if(first==second)return true;
        DateTimeOffset a,b;
        return Quota.TryReset(first,out a) && Quota.TryReset(second,out b) && a==b;
    }
    static bool CompatibleReset(Bucket before,Bucket after){
        if(SameReset(before.Reset,after.Reset))return true;
        // Rolling 5h/weekly buckets omit resetTime while completely unused (100%);
        // the server begins returning resetTime on the first turn that spends from them.
        return string.IsNullOrEmpty(before.Reset) && before.Percent && before.Value>=100m;
    }
    internal static string Difference(Turn turn,Sample after){
        string status;
        List<UsageHistory.BucketDelta> deltas;
        return Analyze(turn,after,out status,out deltas);
    }
    internal static string Analyze(Turn turn,Sample after,out string status,out List<UsageHistory.BucketDelta> deltas){
        deltas=new List<UsageHistory.BucketDelta>();
        if(turn.Shared){status="parallel";return "有对话并行，无法单独计算本轮消耗。";}
        var before=turn.Before;
        if(!HasBuckets(before) || !HasBuckets(after) || after.HostPid!=before.HostPid){
            status="missing";
            return "缺少可比较的余额，无法计算本轮消耗。";
        }
        var changes=new List<string>();bool skipped=after.Buckets.Count!=before.Buckets.Count;
        foreach(var item in before.Buckets.Select(b=>new {Bucket=b,Cycle=Quota.PeriodOf(b.Window,b.Label,b.Id)}).OrderBy(x=>x.Cycle)){
            var b=item.Bucket;
            var end=after.Buckets.Find(x=>x.Id==b.Id && x.Window==b.Window);
            if(end==null || b.Percent!=end.Percent || !CompatibleReset(b,end) || end.Value>b.Value){skipped=true;continue;}
            decimal used=b.Value-end.Value;
            if(used==0)continue;
            string label=Quota.FriendlyBucketLabel(item.Cycle,b.GroupName,b.Id,b.Label);
            changes.Add(label+" · "+(used<0.01m?"<0.01":used.ToString("0.##",CultureInfo.InvariantCulture))+(b.Percent?"%":" 额度单位"));
            changes.Add(RemainingPrefix+FormatValue(end.Value,b.Percent));
            DateTimeOffset reset;
            if(Quota.TryReset(end.Reset,out reset))changes.Add(ResetPrefix+reset.ToString("o",CultureInfo.InvariantCulture));
            deltas.Add(new UsageHistory.BucketDelta{
                Id=b.Id??"",Group=b.GroupName??"",Label=label,PeriodCode=(int)item.Cycle,
                Percent=b.Percent,Used=used,Remaining=end.Value
            });
        }
        if(changes.Count==0){
            status=skipped?"reset":"zero";
            return skipped?"额度已刷新或分组有变化，无法计算本轮消耗。":"本轮额度暂未观察到扣减。";
        }
        status="ok";
        return "本轮消耗\n"+string.Join("\n",changes)+(skipped?"\n部分额度无法比较。":"");
    }
    static string ExpandHome(string path,string userProfile){
        if(string.IsNullOrWhiteSpace(path))return "";
        if(path.StartsWith("~/") || path.StartsWith(@"~\"))
            path=Path.Combine(userProfile,path.Substring(2));
        try{return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);}
        catch(ArgumentException){return "";}
        catch(NotSupportedException){return "";}
        catch(PathTooLongException){return "";}
    }
    internal static bool IsDesktopConversation(IDictionary<string,object> meta,Guid id,string userProfile){
        string brainDir=Path.GetFullPath(Path.Combine(userProfile,@".gemini\antigravity\brain",id.ToString("D")))
            .TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        string brainPrefix=brainDir+Path.DirectorySeparatorChar;
        string rawTranscript=Quota.Text(meta,"transcriptPath");
        if(!string.IsNullOrWhiteSpace(rawTranscript)){
            string transcript=ExpandHome(rawTranscript,userProfile);
            return transcript!="" &&
                   transcript.StartsWith(brainPrefix,StringComparison.OrdinalIgnoreCase) &&
                   transcript.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase);
        }
        string artifacts=ExpandHome(Quota.Text(meta,"artifactDirectoryPath"),userProfile);
        return artifacts!="" &&
               (string.Equals(artifacts,brainDir,StringComparison.OrdinalIgnoreCase) ||
                artifacts.StartsWith(brainPrefix,StringComparison.OrdinalIgnoreCase));
    }
    static bool TryIntField(IDictionary<string,object> meta,string key,int omittedDefault,out int value){
        object raw;
        if(meta==null || !meta.TryGetValue(key,out raw) || raw==null){
            value=omittedDefault;
            return true;
        }
        return int.TryParse(Convert.ToString(raw,CultureInfo.InvariantCulture),NumberStyles.Integer,CultureInfo.InvariantCulture,out value);
    }
    internal static bool WithHistoryLock(Func<bool> action){return WithMutex(action);}
    static bool WithMutex(Func<bool> action){
        using(var gate=new Mutex(false,MutexName)){
            try{if(!gate.WaitOne(7000))return false;}catch(AbandonedMutexException){}
            try{return action();}
            finally{gate.ReleaseMutex();}
        }
    }
    static void SignalBalanceChanged(){
        EventWaitHandle signal;
        if(EventWaitHandle.TryOpenExisting(BalanceChangedName,out signal))using(signal)signal.Set();
    }
    static readonly object ServerPidLock=new object();
    static int cachedServerPid;
    static DateTime cachedServerPidAt;
    static int CurrentServerPid(bool allowCache){
        if(allowCache){
            lock(ServerPidLock){
                if(DateTime.UtcNow-cachedServerPidAt<TimeSpan.FromSeconds(15))return cachedServerPid;
            }
        }
        int pid=0;
        try{using(var self=Process.GetCurrentProcess())pid=Quota.FindActiveServerPid(self.SessionId);}
        catch(Exception){pid=0;}
        lock(ServerPidLock){cachedServerPid=pid;cachedServerPidAt=DateTime.UtcNow;}
        return pid;
    }
    internal static bool IsTurnActive(Turn turn,DateTime fileLastWriteUtc,DateTime nowUtc,int currentServerPid){
        if(turn==null || turn.Closed)return false;
        if(currentServerPid>0 && turn.ServerPid>0 && turn.ServerPid!=currentServerPid)return false;
        var window=turn.Waiting?WaitingActiveWindow:PeerActiveWindow;
        return nowUtc-fileLastWriteUtc<=window;
    }
    static Quota.ConversationInfo DefaultProbeConversationInfo(Guid id){
        try{
            using(var self=Process.GetCurrentProcess())return Quota.QueryConversationInfo(self.SessionId,id,800);
        }catch(Exception){return new Quota.ConversationInfo();}
    }
    static bool TryParseTurnId(string path,out Guid id){
        id=Guid.Empty;
        string name=Path.GetFileNameWithoutExtension(path);
        return !string.IsNullOrEmpty(name) && Guid.TryParseExact(name,"N",out id);
    }
    static bool ShouldAutoCloseByServerInfo(Turn turn,DateTime fileLastWriteUtc,DateTime nowUtc,Quota.ConversationInfo info){
        if(turn==null || turn.Closed || info==null)return false;
        if(info.IsSubagent)return true;
        if(info.RunState==Quota.ConversationRunState.CanceledOrMissing)return true;
        if(info.RunState==Quota.ConversationRunState.Idle && !turn.Waiting && nowUtc-fileLastWriteUtc>=StartupGraceWindow)return true;
        return false;
    }
    static readonly Regex TranscriptSender=new Regex(@"\bsender=([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})(?=\s|$)",RegexOptions.CultureInvariant);
    static bool IsMetaSubagent(IDictionary<string,object> meta,Guid id,out Guid rootId){
        rootId=Guid.Empty;
        if(meta==null)return false;
        string parentRaw=Quota.Text(meta,"parentConversationId");
        string rootRaw=Quota.Text(meta,"rootConversationId");
        Guid parsedParent=Guid.Empty;
        bool hasParentGuid=!string.IsNullOrWhiteSpace(parentRaw) && Guid.TryParse(parentRaw,out parsedParent);
        bool hasValidParent=(hasParentGuid && parsedParent!=Guid.Empty && parsedParent!=id) ||
            (!hasParentGuid && !string.IsNullOrWhiteSpace(parentRaw));
        if(!string.IsNullOrWhiteSpace(rootRaw))Guid.TryParse(rootRaw,out rootId);
        if(rootId==Guid.Empty && hasParentGuid && parsedParent!=Guid.Empty)rootId=parsedParent;
        if(hasValidParent)return true;
        if(rootId!=Guid.Empty && id!=Guid.Empty && rootId!=id)return true;
        return object.Equals(Quota.Get(meta,"isSubagent"),true);
    }
    static bool TryReadTranscriptSubagent(IDictionary<string,object> meta,Guid id,string userProfile,out Guid parentId){
        parentId=Guid.Empty;
        string transcript=ExpandHome(Quota.Text(meta,"transcriptPath"),userProfile);
        if(string.IsNullOrEmpty(transcript)){
            string artifacts=ExpandHome(Quota.Text(meta,"artifactDirectoryPath"),userProfile);
            if(!string.IsNullOrEmpty(artifacts))transcript=Path.Combine(artifacts,@".system_generated\logs\transcript.jsonl");
        }
        if(string.IsNullOrEmpty(transcript) || !File.Exists(transcript))return false;
        try{
            string firstLine;
            using(var stream=new FileStream(transcript,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream))
                firstLine=reader.ReadLine();
            if(string.IsNullOrWhiteSpace(firstLine) ||
               firstLine.IndexOf("\"SYSTEM_MESSAGE\"",StringComparison.OrdinalIgnoreCase)<0)return false;
            var step=new JavaScriptSerializer{MaxJsonLength=Math.Max(2097152,firstLine.Length*2)}.Deserialize<Dictionary<string,object>>(firstLine);
            if(step==null)return false;
            int idx;
            if(!TryIntField(step,"step_index",0,out idx) || idx!=0)return false;
            if(!Quota.Text(step,"source").Equals("SYSTEM",StringComparison.OrdinalIgnoreCase))return false;
            if(!Quota.Text(step,"type").Equals("SYSTEM_MESSAGE",StringComparison.OrdinalIgnoreCase))return false;
            var match=TranscriptSender.Match(Quota.Text(step,"content"));
            if(!match.Success)return false;
            Guid sender;
            if(!Guid.TryParse(match.Groups[1].Value,out sender) || sender==Guid.Empty || sender==id)return false;
            parentId=sender;
            return true;
        }catch(Exception){return false;}
    }
    static void TouchOpenRootTurn(string folder,Guid rootId){
        if(string.IsNullOrEmpty(folder) || rootId==Guid.Empty)return;
        try{
            string rootPath=Path.Combine(folder,rootId.ToString("N")+".turn");
            if(!File.Exists(rootPath))return;
            var turn=ReadTurn(rootPath,new JavaScriptSerializer());
            if(turn!=null && !turn.Closed)File.SetLastWriteTimeUtc(rootPath,DateTime.UtcNow);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void CloseStraySubagentTurn(string folder,Guid subagentId){
        if(string.IsNullOrEmpty(folder) || subagentId==Guid.Empty)return;
        try{
            string subPath=Path.Combine(folder,subagentId.ToString("N")+".turn");
            if(!File.Exists(subPath))return;
            var json=new JavaScriptSerializer();
            var turn=ReadTurn(subPath,json);
            if(turn==null || turn.Closed)return;
            turn.Waiting=false;turn.Closed=true;turn.Before=null;
            Write(subPath,json.Serialize(turn));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void TryCloseStaleTurn(string path,DateTime expectedMtimeUtc,JavaScriptSerializer json,bool alreadyLocked){
        Action close=()=>{
            try{
                if(!File.Exists(path))return;
                if(File.GetLastWriteTimeUtc(path)!=expectedMtimeUtc)return;
                var latest=ReadTurn(path,json);
                if(latest==null || latest.Closed)return;
                latest.Waiting=false;
                latest.Closed=true;
                latest.Before=null;
                Write(path,json.Serialize(latest));
            }catch(IOException){}catch(UnauthorizedAccessException){}
        };
        if(alreadyLocked)close();
        else WithMutex(()=>{close();return true;});
    }
    static bool IsTerminalCancelReason(string reason){
        if(string.IsNullOrWhiteSpace(reason))return false;
        return reason.Equals("USER_CANCELED",StringComparison.OrdinalIgnoreCase) ||
               reason.Equals("USER_CANCELLED",StringComparison.OrdinalIgnoreCase) ||
               reason.Equals("TERMINAL_CUSTOM_HOOK",StringComparison.OrdinalIgnoreCase);
    }
    internal static void HandleHook(string input,bool end){
        ProcessHook(input,end,Folder,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),Capture,WithMutex,SignalBalanceChanged,CurrentServerPid(false),UsageHistory.DefaultPath,null,DefaultProbeConversationInfo);
    }
    static Func<Guid,Quota.ConversationInfo> WrapProbe(Func<Guid,Quota.ConversationRunState> probeState,Func<Guid,Quota.ConversationInfo> probeInfo){
        if(probeInfo!=null)return probeInfo;
        if(probeState==null)return null;
        return cid=>new Quota.ConversationInfo{RunState=probeState(cid)};
    }
    internal static bool ProcessHook(string input,bool end,string folder,string userProfile,Func<Sample> capture,
        Func<Func<bool>,bool> locked,Action onSettled,int serverPid=0,string historyPath=null,Func<Guid,Quota.ConversationRunState> probeConversation=null,Func<Guid,Quota.ConversationInfo> probeConversationInfo=null){
        if(string.IsNullOrWhiteSpace(input))return false;
        var meta=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(input);
        Guid id;
        if(meta==null || !Guid.TryParse(Quota.Text(meta,"conversationId"),out id))return false;
        if(!IsDesktopConversation(meta,id,userProfile))return false;
        var probe=WrapProbe(probeConversation,probeConversationInfo);
        Guid subagentRoot;
        bool isSubagent=IsMetaSubagent(meta,id,out subagentRoot);
        bool confirmedRoot=false;
        if(!isSubagent && probe!=null){
            var selfInfo=probe(id);
            if(selfInfo!=null && selfInfo.IsSubagent){
                isSubagent=true;
                subagentRoot=selfInfo.RootConversationId;
            }else if(selfInfo!=null && selfInfo.RootConversationId!=Guid.Empty && selfInfo.RootConversationId==id){
                confirmedRoot=true;
            }
        }
        if(!isSubagent && !confirmedRoot){
            isSubagent=TryReadTranscriptSubagent(meta,id,userProfile,out subagentRoot);
        }
        if(isSubagent){
            // Child subagents (image-generator, research, browser, etc.) run as part of their parent
            // conversation's single turn; never let them create peer .turn files or mark the root Shared.
            bool hasStray=!string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder,id.ToString("N")+".turn"));
            if(subagentRoot!=Guid.Empty || hasStray){
                locked(()=>{
                    if(subagentRoot!=Guid.Empty)TouchOpenRootTurn(folder,subagentRoot);
                    if(hasStray)CloseStraySubagentTurn(folder,id);
                    return false;
                });
            }
            return false;
        }
        return locked(()=>{
            int startStep=-1,invocation,step;
            bool firstInvocation=!end && TryIntField(meta,"invocationNum",0,out invocation) && invocation==0;
            if(firstInvocation && TryIntField(meta,"initialNumSteps",0,out step) && step>=0)startStep=step;
            string reason=Quota.Text(meta,"terminationReason");
            bool canceled=end && IsTerminalCancelReason(reason);
            bool idle=!end || canceled || ((meta.ContainsKey("fullyIdle") && meta["fullyIdle"]!=null)
                ?!Equals(meta["fullyIdle"],false)
                :!(meta.ContainsKey("terminationReason") || meta.ContainsKey("executionNum")));
            string modelName=null;
            if(end && idle && !string.IsNullOrEmpty(historyPath)){
                string rawModel=Quota.Text(meta,"model");
                if(string.IsNullOrWhiteSpace(rawModel))rawModel=Quota.Text(meta,"modelName");
                if(string.IsNullOrWhiteSpace(rawModel))rawModel=Quota.Text(meta,"modelId");
                if(!string.IsNullOrWhiteSpace(rawModel)){
                    modelName=UsageHistory.FormatModelName(rawModel);
                }else{
                    string transcript=ExpandHome(Quota.Text(meta,"transcriptPath"),userProfile);
                    string artifacts=ExpandHome(Quota.Text(meta,"artifactDirectoryPath"),userProfile);
                    modelName=UsageHistory.ReadModelFromTranscript(transcript,artifacts);
                }
            }
            if(!RecordCore(folder,id,end,idle,capture,startStep,firstInvocation,serverPid,historyPath,modelName,canceled,probe))return false;
            if(onSettled!=null)onSettled();
            return true;
        });
    }
    static string ReadTextShared(string path){
        for(int attempt=0;attempt<3;attempt++){
            try{
                using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var sr=new StreamReader(fs,System.Text.Encoding.UTF8))
                    return sr.ReadToEnd();
            }catch(IOException){
                if(attempt==2)throw;
                System.Threading.Thread.Sleep(10);
            }
        }
        return null;
    }
    static void Write(string path,string contents){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,contents);
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    static bool AlreadyHandled(Turn turn,bool end,bool idle,int startStep,bool firstInvocation){
        if(turn==null)return false;
        if(end)return turn.Closed || (turn.Waiting && !idle);
        if(turn.Closed)return firstInvocation && startStep>=0 && turn.StartStep==startStep;
        return !firstInvocation || startStep<0 || turn.StartStep==startStep;
    }
    static Turn ReadTurn(string path,JavaScriptSerializer json){
        string contents;
        try{contents=ReadTextShared(path);}
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
        if(contents==null)return null;
        try{return json.Deserialize<Turn>(contents);}
        catch(ArgumentException){return null;}
        catch(InvalidOperationException){return null;}
        catch(FormatException){return null;}
        catch(OverflowException){return null;}
    }
    // True when this hook commits a new settlement (pending or final).
    internal static bool Record(string folder,Guid id,bool end,bool idle,Func<Sample> capture,int startStep=-1,bool firstInvocation=true,int serverPid=0,string historyPath=null,string modelName=null,bool canceled=false,Func<Guid,Quota.ConversationRunState> probeConversation=null){
        return RecordCore(folder,id,end,idle,capture,startStep,firstInvocation,serverPid,historyPath,modelName,canceled,WrapProbe(probeConversation,null));
    }
    static bool RecordCore(string folder,Guid id,bool end,bool idle,Func<Sample> capture,int startStep,bool firstInvocation,int serverPid,string historyPath,string modelName,bool canceled,Func<Guid,Quota.ConversationInfo> probeConversation){
        var now=DateTime.UtcNow;
        var cutoff=now.AddDays(-1);
        var json=new JavaScriptSerializer();
        string path=Path.Combine(folder,id.ToString("N")+".turn");
        var current=new FileInfo(path);
        var turn=current.Exists && current.LastWriteTimeUtc>=cutoff?ReadTurn(path,json):null;
        if(turn!=null && !end){
            bool restarted=serverPid>0 && turn.ServerPid>0 && turn.ServerPid!=serverPid;
            // Discard an abandoned unclosed turn only when a fresh invocation begins;
            // a mid-turn continuation after a long (>5m) tool/thinking step must keep its baseline.
            if(restarted || (firstInvocation && !turn.Closed && !IsTurnActive(turn,current.LastWriteTimeUtc,now,serverPid)))turn=null;
        }
        if(AlreadyHandled(turn,end,idle,startStep,firstInvocation)){
            // Heartbeat only genuinely open turns on continuation invocations; never extend a closed turn's mtime.
            if(!end && turn!=null && !turn.Closed){
                try{File.SetLastWriteTimeUtc(path,now);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return false;
        }

        var directory=Directory.CreateDirectory(folder);
        foreach(var file in directory.EnumerateFiles()){
            if(!StateName.IsMatch(file.Name) || file.LastWriteTimeUtc>=cutoff)continue;
            try{file.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        if(!end){
            bool resumingWaiting=turn!=null && turn.Waiting && IsTurnActive(turn,current.LastWriteTimeUtc,now,serverPid);
            var fresh=resumingWaiting
                ?new Turn{Before=turn.Before,Shared=turn.Shared,StartStep=startStep,ServerPid=turn.ServerPid!=0?turn.ServerPid:serverPid}
                :new Turn{StartStep=startStep,ServerPid=serverPid};
            bool unknownPeer=false;
            var corruptCutoff=now.Subtract(PeerActiveWindow);
            var activeScanCutoff=now.Subtract(WaitingActiveWindow);
            foreach(var other in Directory.EnumerateFiles(folder,"*.turn")){
                if(string.Equals(other,path,StringComparison.OrdinalIgnoreCase) || !StateName.IsMatch(Path.GetFileName(other)))continue;
                DateTime peerMtime;
                try{peerMtime=File.GetLastWriteTimeUtc(other);}
                catch(IOException){continue;}
                catch(UnauthorizedAccessException){continue;}
                if(peerMtime<activeScanCutoff)continue;
                var peer=ReadTurn(other,json);
                if(peer==null){
                    if(peerMtime>=corruptCutoff)unknownPeer=true;
                    continue;
                }
                if(!IsTurnActive(peer,peerMtime,now,serverPid))continue;
                Guid peerId;
                if(probeConversation!=null && TryParseTurnId(other,out peerId)){
                    var peerInfo=probeConversation(peerId);
                    if(ShouldAutoCloseByServerInfo(peer,peerMtime,now,peerInfo)){
                        TryCloseStaleTurn(other,peerMtime,json,true);
                        continue;
                    }
                }
                fresh.Shared=true;
                if(!peer.Shared){
                    peer.Shared=true;
                    Write(other,json.Serialize(peer));
                    // Marking a peer shared must never refresh its own activity clock.
                    try{File.SetLastWriteTimeUtc(other,peerMtime);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
            if(fresh.Shared)fresh.Before=null;
            // A continuation first observed mid-turn has no valid starting balance;
            // resuming a waiting turn on the same conversation keeps its original baseline.
            if(!resumingWaiting && firstInvocation && !fresh.Shared && !unknownPeer){
                fresh.Before=capture();
                if(fresh.ServerPid==0 && fresh.Before!=null)fresh.ServerPid=fresh.Before.HostPid;
            }
            Write(path,json.Serialize(fresh));return false;
        }
        if(turn==null)turn=new Turn();
        if(!idle){
            // Do not emit an interim notice while background tasks are still running;
            // keep the original baseline and notify once when the turn actually finishes.
            turn.Waiting=true;turn.Closed=false;
            if(turn.ServerPid==0)turn.ServerPid=serverPid!=0?serverPid:(turn.Before!=null?turn.Before.HostPid:0);
            Write(path,json.Serialize(turn));
            return false;
        }
        var after=!turn.Shared && HasBuckets(turn.Before)?capture():null;
        string status;
        List<UsageHistory.BucketDelta> deltas;
        string result=Analyze(turn,after,out status,out deltas);
        turn.Waiting=false;turn.Closed=true;
        if(turn.ServerPid==0)turn.ServerPid=serverPid!=0?serverPid:(after!=null?after.HostPid:0);
        turn.Before=null;
        Write(path,json.Serialize(turn));
        // When user explicitly canceled before any quota spend occurred, close cleanly and wake
        // the widget immediately without popping a noisy "no spend observed" card.
        if(canceled && status!="ok")return true;
        string shortId=id.ToString("N").Substring(0,8);
        string sessionTag="\n会话 "+shortId;
        foreach(string existing in Directory.EnumerateFiles(folder,"*.notice")){
            if(!StateName.IsMatch(Path.GetFileName(existing)))continue;
            try{
                if(File.ReadAllText(existing).EndsWith(sessionTag,StringComparison.Ordinal))File.Delete(existing);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        Write(Path.Combine(folder,now.Ticks.ToString("D19")+"-"+Guid.NewGuid().ToString("N")+".notice"),
            result+sessionTag);
        if(!string.IsNullOrEmpty(historyPath)){
            UsageHistory.Append(historyPath,new UsageHistory.Entry{
                TimestampUtc=now.ToString("o",CultureInfo.InvariantCulture),
                SessionId=shortId,
                Model=modelName??"",
                Status=status,
                Deltas=deltas
            });
        }
        return true;
    }
    internal static string NextNotice(){
        try{
            if(!Directory.Exists(Folder))return null;
            foreach(string path in Directory.EnumerateFiles(Folder,"*.notice").OrderBy(x=>x,StringComparer.Ordinal)){
                if(!StateName.IsMatch(Path.GetFileName(path)))continue;
                try{
                    if(File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddHours(-1)){File.Delete(path);continue;}
                    string text=File.ReadAllText(path);File.Delete(path);return text;
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal static bool HasActiveTurn(){return CountActiveTurnsCore(Folder,DateTime.UtcNow,-1,DefaultProbeConversationInfo,null)>0;}
    internal static bool HasActiveTurn(string folder,DateTime utcNow,int currentServerPid=0){return CountActiveTurnsCore(folder,utcNow,currentServerPid,null,null)>0;}
    internal static int CountActiveTurns(){return CountActiveTurnsCore(Folder,DateTime.UtcNow,-1,DefaultProbeConversationInfo,null);}
    internal static int CountActiveTurns(string folder,DateTime utcNow,int currentServerPid=0){return CountActiveTurnsCore(folder,utcNow,currentServerPid,null,null);}
    internal static int CountActiveTurns(string folder,DateTime utcNow,int currentServerPid,Func<Guid,Quota.ConversationRunState> probeConversation,Func<int> resolveServerPid=null){
        return CountActiveTurnsCore(folder,utcNow,currentServerPid,WrapProbe(probeConversation,null),resolveServerPid);
    }
    internal static int CountActiveTurnsCore(string folder,DateTime utcNow,int currentServerPid,Func<Guid,Quota.ConversationInfo> probeConversation,Func<int> resolveServerPid){
        int count=0;
        try{
            if(!Directory.Exists(folder))return 0;
            var maxCutoff=utcNow.Subtract(WaitingActiveWindow);
            JavaScriptSerializer json=null;
            int resolvedPid=currentServerPid;
            foreach(string path in Directory.EnumerateFiles(folder,"*.turn")){
                if(!StateName.IsMatch(Path.GetFileName(path)))continue;
                try{
                    var mtime=File.GetLastWriteTimeUtc(path);
                    if(mtime<maxCutoff)continue;
                    if(json==null)json=new JavaScriptSerializer();
                    var turn=ReadTurn(path,json);
                    if(turn==null || turn.Closed)continue;
                    if(turn.ServerPid>0 && resolvedPid<0)resolvedPid=resolveServerPid!=null?resolveServerPid():CurrentServerPid(true);
                    if(!IsTurnActive(turn,mtime,utcNow,resolvedPid>0?resolvedPid:0))continue;
                    Guid convId;
                    if(probeConversation!=null && TryParseTurnId(path,out convId)){
                        var info=probeConversation(convId);
                        if(ShouldAutoCloseByServerInfo(turn,mtime,utcNow,info)){
                            TryCloseStaleTurn(path,mtime,json,false);
                            continue;
                        }
                    }
                    count++;
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return count;
    }
    internal static void EnqueueSay(SayRequest request){EnqueueSay(Folder,request);}
    internal static void EnqueueSay(string folder,SayRequest request){
        if(request==null || string.IsNullOrWhiteSpace(request.Message))return;
        try{
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,DateTime.UtcNow.Ticks.ToString("D19")+"-"+Guid.NewGuid().ToString("N")+".say");
            Write(file,new JavaScriptSerializer().Serialize(request));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static SayRequest NextSay(){return NextSay(Folder);}
    internal static SayRequest NextSay(string folder){
        try{
            if(!Directory.Exists(folder))return null;
            JavaScriptSerializer json=null;
            foreach(string path in Directory.EnumerateFiles(folder,"*.say").OrderBy(x=>x,StringComparer.Ordinal)){
                if(!StateName.IsMatch(Path.GetFileName(path)))continue;
                string raw;
                try{
                    if(File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddMinutes(-2)){File.Delete(path);continue;}
                    raw=File.ReadAllText(path);File.Delete(path);
                }catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                if(json==null)json=new JavaScriptSerializer();
                try{
                    var req=json.Deserialize<SayRequest>(raw);
                    if(req!=null && !string.IsNullOrWhiteSpace(req.Message))return req;
                }catch(ArgumentException){}catch(InvalidOperationException){}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
}
