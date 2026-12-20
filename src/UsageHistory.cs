using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class UsageHistory {
    internal static readonly string DefaultPath=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QuotaBuddy","history.jsonl");
    const long CompactThresholdBytes=512*1024;
    const long CompactTargetBytes=384*1024;
    const int MaxRetainedEntries=1500;
    const int RetentionDays=60;
    static readonly UTF8Encoding Utf8NoBom=new UTF8Encoding(false);
    static readonly Regex ModelJsonPattern=new Regex("(?<!\\\\)\"model\"\\s*:\\s*\"([^\"\\\\]+)\"",RegexOptions.CultureInvariant);

    public sealed class BucketDelta {
        public string Id,Group,Label;
        public int PeriodCode;
        public bool Percent;
        public decimal Used,Remaining;
    }

    public sealed class Entry {
        public string TimestampUtc,SessionId,Model,Status;
        public List<BucketDelta> Deltas;
    }

    internal enum RangeKind { Today, Week, All }

    internal sealed class DayStat {
        internal DateTime LocalDate;
        internal decimal FiveHourUsed,WeeklyUsed;
        internal int Turns;
    }

    internal sealed class ModelStat {
        internal string Name;
        internal int Turns,MeasurableTurns;
        internal decimal FiveHourUsed,WeeklyUsed;
        internal decimal AvgFiveHour { get { return MeasurableTurns>0?FiveHourUsed/MeasurableTurns:0m; } }
    }

    internal sealed class Summary {
        internal int TotalTurns,OkTurns,ZeroTurns,SkippedTurns;
        internal decimal FiveHourUsed,WeeklyUsed;
        internal decimal GeminiFiveHourUsed,GeminiWeeklyUsed;
        internal decimal ThirdPartyFiveHourUsed,ThirdPartyWeeklyUsed;
        internal decimal AvgFiveHourPerTurn { get { int n=OkTurns+ZeroTurns; return n>0?FiveHourUsed/n:0m; } }
        internal readonly List<DayStat> DailyTrend=new List<DayStat>();
        internal readonly List<ModelStat> Models=new List<ModelStat>();
        internal readonly List<Entry> Recent=new List<Entry>();
    }

    internal static string FormatModelName(string raw){
        if(string.IsNullOrWhiteSpace(raw))return "";
        string s=raw.Trim();
        if(s.StartsWith("models/",StringComparison.OrdinalIgnoreCase))s=s.Substring(7).Trim();
        if(s=="")return "";
        if(s.IndexOf(' ')>=0 && s!=s.ToLowerInvariant())return s;
        var parts=s.Split(new[]{'-','_',' '},StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length==0)return "";
        var tokens=new List<string>(parts.Length);
        for(int i=0;i<parts.Length;i++){
            string p=parts[i];
            string low=p.ToLowerInvariant();
            if(low=="xhigh")tokens.Add("XHigh");
            else if(low=="gpt")tokens.Add("GPT");
            else if(low=="api")tokens.Add("API");
            else if(low.Length==1 && char.IsDigit(low[0]) && i+1<parts.Length && parts[i+1].Length==1 && char.IsDigit(parts[i+1][0]) &&
                    tokens.Count>0 && !char.IsDigit(tokens[tokens.Count-1][0])){
                tokens.Add(p+"."+parts[i+1]);
                i++;
            }else if(char.IsDigit(low[0])){
                tokens.Add(p);
            }else{
                tokens.Add(char.ToUpperInvariant(low[0])+low.Substring(1));
            }
        }
        return string.Join(" ",tokens.ToArray());
    }

    static string ScanFileTailForModel(string path){
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path))return null;
        try{
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long len=fs.Length;
                if(len<=0)return null;
                int take=(int)Math.Min(65536,len);
                fs.Seek(len-take,SeekOrigin.Begin);
                var buf=new byte[take];
                int read=0;
                while(read<take){
                    int n=fs.Read(buf,read,take-read);
                    if(n<=0)break;
                    read+=n;
                }
                if(read<=0)return null;
                int skip=0;
                if(len>take){
                    // Avoid splitting a multi-byte UTF-8 character at the seek boundary.
                    while(skip<read && skip<4 && (buf[skip]&0xC0)==0x80)skip++;
                }
                string chunk=Encoding.UTF8.GetString(buf,skip,read-skip);
                var matches=ModelJsonPattern.Matches(chunk);
                if(matches.Count>0)return FormatModelName(matches[matches.Count-1].Groups[1].Value);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
        return null;
    }

    internal static string ReadModelFromTranscript(string transcriptPath,string artifactDir){
        string found=ScanFileTailForModel(transcriptPath);
        if(!string.IsNullOrEmpty(found))return found;
        try{
            if(!string.IsNullOrWhiteSpace(transcriptPath)){
                string dir=Path.GetDirectoryName(transcriptPath);
                if(!string.IsNullOrEmpty(dir)){
                    string compact=Path.Combine(dir,"transcript.jsonl");
                    if(!string.Equals(compact,transcriptPath,StringComparison.OrdinalIgnoreCase)){
                        found=ScanFileTailForModel(compact);
                        if(!string.IsNullOrEmpty(found))return found;
                    }
                }
            }
            if(!string.IsNullOrWhiteSpace(artifactDir)){
                string fallback=Path.Combine(artifactDir,@".system_generated\logs\transcript.jsonl");
                found=ScanFileTailForModel(fallback);
                if(!string.IsNullOrEmpty(found))return found;
            }
        }catch(ArgumentException){}
        return "";
    }

    internal static void Append(string path,Entry entry){
        if(string.IsNullOrEmpty(path) || entry==null)return;
        try{
            string dir=Path.GetDirectoryName(path);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            string line=new JavaScriptSerializer().Serialize(entry).Replace("\r"," ").Replace("\n"," ");
            bool needsLeadingNewline=false;
            if(File.Exists(path)){
                using(var check=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    if(check.Length>0){
                        check.Seek(-1,SeekOrigin.End);
                        int last=check.ReadByte();
                        needsLeadingNewline=last!='\n' && last>=0;
                    }
                }
            }
            File.AppendAllText(path,(needsLeadingNewline?"\r\n":"")+line+"\r\n",Utf8NoBom);
            var info=new FileInfo(path);
            if(info.Exists && info.Length>CompactThresholdBytes)Compact(path,DateTimeOffset.UtcNow);
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}catch(InvalidOperationException){}
    }

    internal static void Compact(string path,DateTimeOffset utcNow){
        if(string.IsNullOrEmpty(path) || !File.Exists(path))return;
        try{
            List<Entry> all;
            if(!TryLoad(path,out all))return; // Never replace the ledger with empty data on a transient read error.
            var cutoff=utcNow.AddDays(-RetentionDays);
            var kept=new List<Entry>(Math.Min(all.Count,MaxRetainedEntries));
            foreach(var item in all){
                DateTimeOffset ts;
                if(Quota.TryReset(item.TimestampUtc,out ts) && ts<cutoff)continue;
                kept.Add(item);
            }
            if(kept.Count>MaxRetainedEntries)kept=kept.Skip(kept.Count-MaxRetainedEntries).ToList();
            var json=new JavaScriptSerializer();
            var lines=new List<string>(kept.Count);
            var byteCounts=new int[kept.Count];
            long totalBytes=0;
            for(int i=0;i<kept.Count;i++){
                string serialized=json.Serialize(kept[i]).Replace("\r"," ").Replace("\n"," ")+"\r\n";
                int bc=Utf8NoBom.GetByteCount(serialized);
                lines.Add(serialized);
                byteCounts[i]=bc;
                totalBytes+=bc;
            }
            int drop=0;
            while(drop<lines.Count-1 && totalBytes>CompactTargetBytes){
                totalBytes-=byteCounts[drop];
                drop++;
            }
            var sb=new StringBuilder((int)Math.Min(int.MaxValue,Math.Max(0L,totalBytes)));
            for(int i=drop;i<lines.Count;i++)sb.Append(lines[i]);
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,sb.ToString(),Utf8NoBom);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{
                try{if(File.Exists(tmp))File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}catch(InvalidOperationException){}
    }

    internal static bool TryLoad(string path,out List<Entry> entries){
        entries=new List<Entry>();
        if(string.IsNullOrEmpty(path) || !File.Exists(path))return true;
        try{
            var json=new JavaScriptSerializer();
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(fs,Encoding.UTF8)){
                string line;
                while((line=reader.ReadLine())!=null){
                    if(string.IsNullOrWhiteSpace(line))continue;
                    try{
                        var item=json.Deserialize<Entry>(line);
                        if(item!=null && !string.IsNullOrEmpty(item.TimestampUtc))entries.Add(item);
                    }catch(ArgumentException){}catch(InvalidOperationException){}
                }
            }
            return true;
        }catch(IOException){entries=new List<Entry>();return false;}
        catch(UnauthorizedAccessException){entries=new List<Entry>();return false;}
        catch(ArgumentException){entries=new List<Entry>();return false;}
        catch(NotSupportedException){entries=new List<Entry>();return false;}
    }

    internal static List<Entry> Load(string path){
        List<Entry> list;
        TryLoad(path,out list);
        return list;
    }

    internal static bool Clear(string path){
        if(string.IsNullOrEmpty(path))return true;
        Func<bool> remove=()=>{
            try{
                if(File.Exists(path))File.Delete(path);
                return true;
            }catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
        };
        try{
            if(string.Equals(Path.GetFullPath(path),Path.GetFullPath(DefaultPath),StringComparison.OrdinalIgnoreCase))
                return TurnUsage.WithHistoryLock(remove);
        }catch(ArgumentException){return false;}
        catch(NotSupportedException){return false;}
        catch(PathTooLongException){return false;}
        return remove();
    }

    internal static Summary Summarize(List<Entry> entries,RangeKind range,DateTimeOffset nowLocal){
        var summary=new Summary();
        DateTime today=nowLocal.Date;
        DateTime weekStart=today.AddDays(-6);
        var dayMap=new Dictionary<DateTime,DayStat>();
        for(int i=6;i>=0;i--){
            var d=today.AddDays(-i);
            var stat=new DayStat{LocalDate=d};
            summary.DailyTrend.Add(stat);
            dayMap[d]=stat;
        }
        if(entries==null || entries.Count==0)return summary;

        var modelMap=new Dictionary<string,ModelStat>(StringComparer.OrdinalIgnoreCase);
        var matched=new List<Entry>();
        foreach(var entry in entries){
            if(entry==null)continue;
            DateTimeOffset ts;
            if(!Quota.TryReset(entry.TimestampUtc,out ts))continue;
            DateTime localDay;
            try{localDay=TimeZoneInfo.ConvertTime(ts,TimeZoneInfo.Local).Date;}
            catch(ArgumentOutOfRangeException){continue;}

            decimal entry5h=0m,entryWk=0m;
            decimal gem5h=0m,gemWk=0m,tp5h=0m,tpWk=0m;
            if(entry.Deltas!=null){
                foreach(var d in entry.Deltas){
                    if(d==null || !d.Percent || d.Used<=0m)continue;
                    bool isTp=Quota.IsThirdPartyBucket(d.Group,d.Id,d.Label);
                    if(d.PeriodCode==(int)Quota.Period.FiveHours){
                        entry5h+=d.Used;
                        if(isTp)tp5h+=d.Used;else gem5h+=d.Used;
                    }else if(d.PeriodCode==(int)Quota.Period.Weekly){
                        entryWk+=d.Used;
                        if(isTp)tpWk+=d.Used;else gemWk+=d.Used;
                    }
                }
            }

            DayStat dayStat;
            if(dayMap.TryGetValue(localDay,out dayStat)){
                dayStat.Turns++;
                dayStat.FiveHourUsed+=entry5h;
                dayStat.WeeklyUsed+=entryWk;
            }

            bool inRange=range==RangeKind.All || (range==RangeKind.Today?localDay==today:localDay>=weekStart && localDay<=today);
            if(!inRange)continue;

            matched.Add(entry);
            summary.TotalTurns++;
            bool measurable=false;
            if(string.Equals(entry.Status,"ok",StringComparison.OrdinalIgnoreCase)){summary.OkTurns++;measurable=true;}
            else if(string.Equals(entry.Status,"zero",StringComparison.OrdinalIgnoreCase)){summary.ZeroTurns++;measurable=true;}
            else summary.SkippedTurns++;

            summary.FiveHourUsed+=entry5h;
            summary.WeeklyUsed+=entryWk;
            summary.GeminiFiveHourUsed+=gem5h;
            summary.GeminiWeeklyUsed+=gemWk;
            summary.ThirdPartyFiveHourUsed+=tp5h;
            summary.ThirdPartyWeeklyUsed+=tpWk;

            string modelName=string.IsNullOrWhiteSpace(entry.Model)?"未知模型":entry.Model.Trim();
            ModelStat ms;
            if(!modelMap.TryGetValue(modelName,out ms)){
                ms=new ModelStat{Name=modelName};
                modelMap[modelName]=ms;
            }
            ms.Turns++;
            if(measurable)ms.MeasurableTurns++;
            ms.FiveHourUsed+=entry5h;
            ms.WeeklyUsed+=entryWk;
        }

        summary.Models.AddRange(modelMap.Values
            .OrderByDescending(m=>m.FiveHourUsed)
            .ThenByDescending(m=>m.WeeklyUsed)
            .ThenByDescending(m=>m.Turns));
        matched.Reverse();
        summary.Recent.AddRange(matched);
        return summary;
    }

    internal static string FormatPercent(decimal value){
        if(value<=0m)return "0%";
        if(value<0.01m)return "<0.01%";
        return value.ToString("0.##",CultureInfo.InvariantCulture)+"%";
    }
}
