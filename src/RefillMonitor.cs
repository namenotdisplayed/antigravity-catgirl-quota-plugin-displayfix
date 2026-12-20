using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

internal sealed class RefillEvent {
    internal Quota.Period Period;
    internal string Id;
    internal string Label;
    internal DateTimeOffset? ResetTime;
    internal bool IsEarlyReset;
    internal decimal PreviousFraction;
    internal decimal NewFraction=1m;
    internal TimeSpan SavedTime;
}

internal sealed class RefillMonitor {
    internal const decimal FullThreshold=0.9999m;
    internal const decimal EarlyJumpThreshold=0.05m;
    internal const decimal PartialWeeklyJumpThreshold=0.15m;
    internal const decimal PartialWeeklyFloor=0.70m;
    internal const decimal NewCycleMinJump=0.02m;
    internal static readonly TimeSpan EarlyResetMargin=TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan SameResetTolerance=TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan NewCycleResetJump=TimeSpan.FromHours(12);
    internal static readonly TimeSpan WeeklyPatrolInterval=TimeSpan.FromMinutes(15);
    static readonly int[] ProbeBackoffSeconds=new[]{8,30,60,120,300,600};
    static readonly int[] WeeklyFailureBackoffSeconds=new[]{30,60,120};

    static bool SameResetWindow(string aIso,DateTimeOffset b){
        DateTimeOffset a;
        if(string.IsNullOrEmpty(aIso) || !Quota.TryReset(aIso,out a))return false;
        return Math.Abs((a-b).TotalMinutes)<=SameResetTolerance.TotalMinutes;
    }

    public sealed class TrackedBucket {
        public string Key,Id,Window,GroupName,Label,ResetUtc,LastNotifiedReset;
        public bool Depleted;
        public decimal LastFraction;
        public int PeriodCode;
        public string NextProbeUtc;
        public int ProbeCount;
    }

    readonly string statePath;
    readonly object sync=new object();
    readonly Dictionary<string,TrackedBucket> buckets=new Dictionary<string,TrackedBucket>(StringComparer.OrdinalIgnoreCase);
    bool loaded;
    DateTimeOffset? cachedNextProbeGemini;
    DateTimeOffset? cachedNextProbeAll;
    bool hasDepletedWeeklyGemini,hasDepletedWeeklyAll;
    DateTimeOffset nextWeeklyCheckUtc=DateTimeOffset.MinValue;
    DateTimeOffset lastObserveUtc=DateTimeOffset.MinValue;
    int weeklyFailureCount;

    internal RefillMonitor(string statePath=null){
        this.statePath=statePath;
    }

    static bool IsThirdParty(TrackedBucket item){
        return item!=null && Quota.IsThirdPartyBucket(item.GroupName,item.Id,item.Label);
    }

    void RefreshNextProbeLocked(){
        DateTimeOffset? earliestAll=null;
        DateTimeOffset? earliestGemini=null;
        bool weeklyAll=false,weeklyGemini=false;
        foreach(var item in buckets.Values){
            if(item.Depleted && item.PeriodCode==(int)Quota.Period.Weekly){
                weeklyAll=true;
                if(!IsThirdParty(item))weeklyGemini=true;
            }
            DateTimeOffset due;
            if(!item.Depleted || string.IsNullOrEmpty(item.NextProbeUtc) || !Quota.TryReset(item.NextProbeUtc,out due))continue;
            if(!earliestAll.HasValue || due<earliestAll.Value)earliestAll=due;
            if(!IsThirdParty(item) && (!earliestGemini.HasValue || due<earliestGemini.Value))earliestGemini=due;
        }
        cachedNextProbeAll=earliestAll;
        cachedNextProbeGemini=earliestGemini;
        hasDepletedWeeklyAll=weeklyAll;
        hasDepletedWeeklyGemini=weeklyGemini;
    }

    static string KeyOf(Quota.Entry entry){
        string id=string.IsNullOrEmpty(entry.Id)?entry.Label:entry.Id;
        return (id??"")+"|"+(entry.Window??"");
    }

    void EnsureLoaded(){
        if(loaded)return;
        loaded=true;
        if(string.IsNullOrEmpty(statePath) || !File.Exists(statePath))return;
        try{
            var saved=new JavaScriptSerializer().Deserialize<List<TrackedBucket>>(File.ReadAllText(statePath));
            if(saved==null)return;
            foreach(var item in saved){
                if(item==null || string.IsNullOrWhiteSpace(item.Key))continue;
                buckets[item.Key]=item;
            }
        }catch(Exception){}
        RefreshNextProbeLocked();
    }

    void SaveLocked(){
        if(string.IsNullOrEmpty(statePath))return;
        string tmp=statePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            string dir=Path.GetDirectoryName(statePath);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            string json=new JavaScriptSerializer().Serialize(buckets.Values.ToList());
            try{
                File.WriteAllText(tmp,json);
                if(File.Exists(statePath))File.Replace(tmp,statePath,null);else File.Move(tmp,statePath);
            }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
    }

    internal List<RefillEvent> Observe(List<Quota.Group> groups,DateTimeOffset now){
        var events=new List<RefillEvent>();
        if(groups==null || groups.Count==0)return events;
        lock(sync){
            EnsureLoaded();
            if(now>lastObserveUtc)lastObserveUtc=now;
            weeklyFailureCount=0;
            var nextPatrol=now.Add(WeeklyPatrolInterval);
            if(nextPatrol>nextWeeklyCheckUtc)nextWeeklyCheckUtc=nextPatrol;
            bool dirty=false;
            foreach(var group in groups){
                if(group==null || group.Entries==null)continue;
                foreach(var entry in group.Entries){
                    if(entry==null || !entry.Fraction.HasValue)continue;
                    decimal fraction=entry.Fraction.Value;
                    string key=KeyOf(entry);
                    if(key=="|")continue;
                    var period=Quota.PeriodOf(entry.Window,entry.Label,entry.Id);
                    string label=Quota.FriendlyBucketLabel(period,entry.GroupName,entry.Id,entry.Label);
                    DateTimeOffset parsedReset;
                    bool hasReset=Quota.TryReset(entry.RawReset,out parsedReset);
                    string resetIso=hasReset?parsedReset.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture):"";
                    TrackedBucket state;
                    if(!buckets.TryGetValue(key,out state)){
                        state=new TrackedBucket{Key=key};
                        buckets[key]=state;
                        dirty=true;
                    }
                    DateTimeOffset prevReset;
                    bool hasPrevReset=Quota.TryReset(state.ResetUtc,out prevReset);
                    bool isEarlyWindow=period==Quota.Period.Weekly && hasPrevReset && now<prevReset.Subtract(EarlyResetMargin);
                    TimeSpan savedTime=isEarlyWindow?(prevReset-now):TimeSpan.Zero;
                    decimal prevFraction=state.LastFraction;

                    state.Id=entry.Id??"";
                    state.Window=entry.Window??"";
                    state.GroupName=entry.GroupName??"";
                    state.Label=label;
                    state.PeriodCode=(int)period;
                    if(fraction<FullThreshold){
                        bool resetTextChanged=!string.Equals(state.ResetUtc,resetIso,StringComparison.Ordinal);
                        bool resetChanged=hasReset?!SameResetWindow(state.ResetUtc,parsedReset):!string.IsNullOrEmpty(state.ResetUtc);
                        bool newlyDepleted=!state.Depleted;
                        // Detect a weekly quota reset even when the user already spent a little after reset
                        // (e.g., weekly quota jumped from 25% -> 96%, or 88% -> 98% with resetTime advancing >=12h).
                        // Mid-cycle rolling-window drip recovery (same reset window, <15% jump or <70% floor) stays silent.
                        bool newCycleResetJump=hasReset && hasPrevReset && (parsedReset-prevReset)>=NewCycleResetJump;
                        bool partialWeeklyReset=period==Quota.Period.Weekly && state.Depleted && fraction>=PartialWeeklyFloor &&
                            (fraction-prevFraction>=PartialWeeklyJumpThreshold || (newCycleResetJump && fraction-prevFraction>=NewCycleMinJump));
                        if(partialWeeklyReset){
                            events.Add(new RefillEvent{
                                Period=period,
                                Id=state.Id,
                                Label=label,
                                ResetTime=hasReset?(DateTimeOffset?)parsedReset:null,
                                IsEarlyReset=isEarlyWindow,
                                PreviousFraction=prevFraction,
                                NewFraction=fraction,
                                SavedTime=savedTime
                            });
                            if(resetIso!="")state.LastNotifiedReset=resetIso;
                            dirty=true;
                        }
                        if(newlyDepleted || state.LastFraction!=fraction || resetTextChanged)dirty=true;
                        state.Depleted=true;
                        state.LastFraction=fraction;
                        state.ResetUtc=resetIso;
                        if(hasReset){
                            // Only (re)schedule probes on a new reset window or fresh depletion; never restart an exhausted probe sequence for the same reset.
                            if(resetChanged || newlyDepleted || (string.IsNullOrEmpty(state.NextProbeUtc) && state.ProbeCount==0)){
                                var target=parsedReset>now?parsedReset.AddSeconds(ProbeBackoffSeconds[0]):now.AddSeconds(ProbeBackoffSeconds[0]);
                                state.NextProbeUtc=target.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture);
                                state.ProbeCount=0;
                                dirty=true;
                            }
                        }else if(state.NextProbeUtc!=null || state.ProbeCount!=0){
                            state.NextProbeUtc=null;
                            state.ProbeCount=0;
                            dirty=true;
                        }
                    }else{
                        // Suppress intra-window jitter (including ±15m server resetTime drift) before the already-notified
                        // reset boundary; a real >=5% jump back to 100% (e.g., an in-place Google bonus reset) or a new/cleared resetTime always notifies.
                        bool significantJump=fraction-prevFraction>=EarlyJumpThreshold;
                        bool sameNotifiedCycle=hasReset && now<parsedReset && SameResetWindow(state.LastNotifiedReset,parsedReset);
                        bool duplicate=sameNotifiedCycle && !significantJump;
                        if(state.Depleted && !duplicate){
                            events.Add(new RefillEvent{
                                Period=period,
                                Id=state.Id,
                                Label=label,
                                ResetTime=hasReset?(DateTimeOffset?)parsedReset:null,
                                IsEarlyReset=isEarlyWindow,
                                PreviousFraction=prevFraction,
                                NewFraction=fraction,
                                SavedTime=savedTime
                            });
                            if(resetIso!="")state.LastNotifiedReset=resetIso;
                            dirty=true;
                        }
                        if(state.Depleted || state.LastFraction!=fraction || state.NextProbeUtc!=null || state.ProbeCount!=0 || !string.Equals(state.ResetUtc,resetIso,StringComparison.Ordinal)){
                            state.Depleted=false;
                            state.LastFraction=fraction;
                            state.ResetUtc=resetIso;
                            state.NextProbeUtc=null;
                            state.ProbeCount=0;
                            dirty=true;
                        }
                    }
                }
            }
            if(dirty){RefreshNextProbeLocked();SaveLocked();}
        }
        return events.OrderBy(e=>e.Period).ToList();
    }

    internal bool ShouldProbe(DateTimeOffset now,bool includeAllModels=true){
        lock(sync){
            EnsureLoaded();
            var next=includeAllModels?cachedNextProbeAll:cachedNextProbeGemini;
            return next.HasValue && now>=next.Value;
        }
    }

    internal void MarkProbeStarted(DateTimeOffset now,bool includeAllModels=true){
        lock(sync){
            EnsureLoaded();
            bool dirty=false;
            foreach(var item in buckets.Values){
                if(!includeAllModels && IsThirdParty(item))continue;
                DateTimeOffset due;
                if(!item.Depleted || string.IsNullOrEmpty(item.NextProbeUtc) ||
                   !Quota.TryReset(item.NextProbeUtc,out due) || now<due)continue;
                item.ProbeCount++;
                if(item.ProbeCount<ProbeBackoffSeconds.Length){
                    item.NextProbeUtc=now.AddSeconds(ProbeBackoffSeconds[item.ProbeCount]).ToUniversalTime().ToString("o",CultureInfo.InvariantCulture);
                }else{
                    item.NextProbeUtc=null;
                }
                dirty=true;
            }
            if(dirty){RefreshNextProbeLocked();SaveLocked();}
        }
    }

    internal bool ShouldProbeWeeklyReset(DateTimeOffset now,bool includeAllModels=true){
        lock(sync){
            EnsureLoaded();
            bool hasWeekly=includeAllModels?hasDepletedWeeklyAll:hasDepletedWeeklyGemini;
            if(!hasWeekly)return false;
            return nextWeeklyCheckUtc==DateTimeOffset.MinValue || now>=nextWeeklyCheckUtc;
        }
    }

    internal void MarkWeeklyProbeStarted(DateTimeOffset now){
        lock(sync){
            var next=now.Add(WeeklyPatrolInterval);
            if(next>nextWeeklyCheckUtc)nextWeeklyCheckUtc=next;
        }
    }

    internal void MarkWeeklyProbeFailed(DateTimeOffset startedAt,DateTimeOffset now){
        lock(sync){
            // If a real observation succeeded while this probe was in flight, keep its 15-minute schedule.
            if(lastObserveUtc>=startedAt)return;
            if(weeklyFailureCount<WeeklyFailureBackoffSeconds.Length){
                nextWeeklyCheckUtc=now.AddSeconds(WeeklyFailureBackoffSeconds[weeklyFailureCount]);
                weeklyFailureCount++;
            }else{
                nextWeeklyCheckUtc=now.Add(WeeklyPatrolInterval);
            }
        }
    }

    internal static string FormatPercentValue(decimal fraction){
        decimal pct=Math.Max(0m,Math.Min(100m,fraction*100m));
        if(pct>0m && pct<0.01m)return "<0.01%";
        if(pct<100m && pct>99.99m)return ">99.99%";
        return pct.ToString("0.##",CultureInfo.InvariantCulture)+"%";
    }

    internal static string FormatSavedSpan(TimeSpan saved){
        if(saved<TimeSpan.FromHours(1))return "";
        long hours=(long)Math.Floor(saved.TotalHours);
        long days=hours/24;
        long remHours=hours%24;
        if(days>0)return remHours>0?(days+" 天 "+remHours+" 小时"):(days+" 天");
        return hours+" 小时";
    }

    internal static string FormatWeeklyResetToastTitle(List<RefillEvent> events){
        bool early=events!=null && events.Any(e=>e.IsEarlyReset);
        return early?"反重力猫猫 · 收到每周额度重置！":"反重力猫猫 · 每周额度已重置！";
    }

    internal static string FormatWeeklyResetToastBody(List<RefillEvent> events){
        if(events==null || events.Count==0)return "收到每周额度重置，快回来火力全开吧～";
        bool early=events.Any(e=>e.IsEarlyReset);
        if(events.Count==1){
            var e=events[0];
            string jump=FormatPercentValue(e.PreviousFraction)+" → "+FormatPercentValue(e.NewFraction);
            string saved=e.IsEarlyReset?FormatSavedSpan(e.SavedTime):"";
            string extra=saved!=""?("，比原计划提前 "+saved):"";
            return e.Label+(early?"已提前重置":"已重置")+"（"+jump+extra+"），快回来火力全开吧～";
        }
        string names=string.Join("、",events.Select(e=>e.Label).Distinct().ToArray());
        return names+(early?"已收到官方提前重置，快回来火力全开吧～":"已重置恢复，快回来火力全开吧～");
    }

    internal static string FormatWeeklyResetBubbleText(List<RefillEvent> events){
        bool early=events!=null && events.Any(e=>e.IsEarlyReset);
        string title=early?"收到每周额度重置！":"每周额度已重置！";
        if(events==null || events.Count==0)return title;
        if(events.Count==1){
            var e=events[0];
            return title+"\n"+e.Label+" "+FormatPercentValue(e.PreviousFraction)+" → "+FormatPercentValue(e.NewFraction);
        }
        string names=string.Join("、",events.Select(e=>e.Label).Distinct().ToArray());
        return title+"\n"+names+"已重置恢复";
    }

    internal static string FormatToastTitle(List<RefillEvent> events){
        return "反重力猫猫 · 额度回满啦！";
    }

    internal static string FormatToastBody(List<RefillEvent> events){
        if(events==null || events.Count==0)return "套餐额度已满血回满（100%），可以继续火力全开啦～";
        string names=string.Join("、",events.Select(e=>e.Label).Distinct().ToArray());
        return names+"已满血回满（100%），可以继续火力全开啦～";
    }

    internal static string FormatBubbleText(List<RefillEvent> events){
        if(events==null || events.Count==0)return "额度回满啦！\n已恢复至 100%";
        string names=string.Join("、",events.Select(e=>e.Label).Distinct().ToArray());
        return "额度回满啦！\n"+names+"已恢复至 100%";
    }
}
