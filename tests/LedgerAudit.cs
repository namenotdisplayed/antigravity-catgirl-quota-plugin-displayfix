using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class LedgerAudit {
    const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;

    static void Check(bool condition,string message){
        if(!condition)throw new Exception(message);
    }

    internal static void Run(){
        TestMultiModelGroupsAndToggle();
        TestModelFormattingAndTranscriptTail();
        TestTurnHookToLedgerAndSummary();
        TestUsageWindowAndWidgetMenu();
    }

    static void TestMultiModelGroupsAndToggle(){
        const string payload=@"{""response"":{""groups"":[
            {""displayName"":""Gemini Models"",""buckets"":[
                {""bucketId"":""gemini-5h"",""displayName"":""Five Hour Limit Remaining"",""window"":""5h"",""remainingFraction"":0.88,""resetTime"":""2030-01-02T15:00:00Z""},
                {""bucketId"":""gemini-weekly"",""displayName"":""Weekly Limit Remaining"",""window"":""weekly"",""remainingFraction"":0.76,""resetTime"":""2030-01-08T13:00:00Z""}
            ]},
            {""displayName"":""Claude and GPT models"",""buckets"":[
                {""bucketId"":""3p-5h"",""displayName"":""Five Hour Limit Remaining"",""window"":""5h"",""remainingFraction"":0.62,""resetTime"":""2030-01-02T16:00:00Z""},
                {""bucketId"":""3p-weekly"",""displayName"":""Weekly Limit Remaining"",""window"":""weekly"",""remainingFraction"":0.91,""resetTime"":""2030-01-08T13:00:00Z""}
            ]}
        ]}}";

        var geminiOnly=Quota.Groups(payload,false);
        Check(geminiOnly.Count==1 && geminiOnly[0].Name=="Gemini Models","default mode keeps only Gemini group");

        var all=Quota.Groups(payload,true);
        Check(all.Count==2 && all[1].Name=="Claude and GPT models" && all[1].Entries.Count==2,
            "includeAllModels=true exposes Claude and GPT group");
        Check(all[1].Entries[0].GroupName=="Claude and GPT models","entries carry parent GroupName");

        // Plan A: Multi-group BalanceCard renders capsule tab bar + single full-size active group body (never shrunk).
        string picked=null;
        var card=BalanceCard.Build(all,"Claude Opus 5.5",null,name=>picked=name);
        Check(card.Children.Count==2 && card.GroupCount==2 && card.SelectedGroupIndex==1 && picked==null,
            "multi-group BalanceCard pre-selects active model's group (Claude/GPT) without dirtying manual preference");
        Check(BalanceCard.ShortGroupTabName("Gemini Models")=="Gemini" &&
              BalanceCard.ShortGroupTabName("Claude and GPT models")=="Claude/GPT",
            "group tab names stay crisp and concise");
        card.SelectGroup(0);
        Check(card.SelectedGroupIndex==0 && picked=="Gemini Models",
            "selecting tab switches active group and notifies preference callback");
        card.Measure(new Size(BalanceCard.ContentWidth,double.PositiveInfinity));
        Check(card.DesiredSize.Height<=86,"tabbed multi-group card stays compact for crisp unscaled typography");

        // Third-party refill label clearly distinguishes Claude/GPT from Gemini,
        // and disabling showAllModels skips background probes for third-party buckets.
        var mon=new RefillMonitor();
        var t0=new DateTimeOffset(2030,1,2,10,0,0,TimeSpan.Zero);
        mon.Observe(all,t0);
        // Only 3p-5h is due at 16:00:10Z if Gemini 5h already refilled; verify includeAllModels=false skips 3p-only probe.
        var probeOnly3p=new RefillMonitor();
        const string only3pDepleted=@"{""response"":{""groups"":[
            {""displayName"":""Gemini Models"",""buckets"":[
                {""bucketId"":""gemini-5h"",""displayName"":""Five Hour Limit Remaining"",""window"":""5h"",""remainingFraction"":1.0,""resetTime"":""2030-01-02T15:00:00Z""}
            ]},
            {""displayName"":""Claude and GPT models"",""buckets"":[
                {""bucketId"":""3p-5h"",""displayName"":""Five Hour Limit Remaining"",""window"":""5h"",""remainingFraction"":0.50,""resetTime"":""2030-01-02T16:00:00Z""},
                {""bucketId"":""shared-daily"",""displayName"":""Daily"",""remainingFraction"":0.40,""resetTime"":""2030-01-02T16:00:00Z""}
            ]}
        ]}}";
        probeOnly3p.Observe(Quota.Groups(only3pDepleted,true),t0);
        Check(!probeOnly3p.ShouldProbe(t0.AddHours(6).AddSeconds(20),false) &&
              probeOnly3p.ShouldProbe(t0.AddHours(6).AddSeconds(20),true),
            "RefillMonitor must skip all 3p probes (including Period.Other buckets) when showAllModels is disabled");
        const string refilledPayload=@"{""response"":{""groups"":[
            {""displayName"":""Gemini Models"",""buckets"":[
                {""bucketId"":""gemini-5h"",""displayName"":""Five Hour Limit Remaining"",""window"":""5h"",""remainingFraction"":0.88,""resetTime"":""2030-01-02T15:00:00Z""}
            ]},
            {""displayName"":""Claude and GPT models"",""buckets"":[
                {""bucketId"":""3p-5h"",""displayName"":""Five Hour Limit Remaining"",""window"":""5h"",""remainingFraction"":1.0}
            ]}
        ]}}";
        var events=mon.Observe(Quota.Groups(refilledPayload,true),t0.AddHours(6));
        Check(events.Count==1 && events[0].Label=="Claude/GPT 五小时",
            "third-party refill event uses distinct Claude/GPT label");

        // Third-party turn consumption labels & dual ring card render cleanly.
        var before=TurnUsage.Parse(payload,55,true);
        var after=TurnUsage.Parse(payload.Replace("0.62","0.59"),55,true);
        string status;
        List<UsageHistory.BucketDelta> deltas;
        string notice=TurnUsage.Analyze(new TurnUsage.Turn{Before=before},after,out status,out deltas);
        Check(status=="ok" && notice.Contains("Claude/GPT 五小时 · 3%") && deltas.Count==1 && deltas[0].Used==3m,
            "third-party spend calculates exact delta with Claude/GPT label");
        var usageCard=BalanceCard.ForNotice(notice+"\n会话 12345678");
        Check(usageCard!=null,"third-party usage notice builds Option A2 card");

        // AlertSettings persists showAllModels flag.
        string dir=Path.Combine(Path.GetTempPath(),"qb-allmodels-"+Guid.NewGuid().ToString("N"));
        string alertsFile=Path.Combine(dir,"alerts.txt");
        try{
            var s=AlertSettings.Load(alertsFile);
            Check(!s.ShowAllModels,"showAllModels defaults to false");
            s.ShowAllModels=true;
            s.Save(alertsFile);
            Check(AlertSettings.Load(alertsFile).ShowAllModels,"showAllModels persists across reload");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}

        // MCP get_quota_summary passes includeAllModels argument through.
        bool? receivedFlag=null;
        int code;string err;
        Program.HandleToolCallWithOptions(
            new Dictionary<string,object>{{"name","get_quota_summary"},{"arguments",new Dictionary<string,object>{{"includeAllModels",true}}}},
            null,
            flag=>{receivedFlag=flag;return new Quota.Balance{Groups=all};},
            out code,out err);
        Check(code==0 && receivedFlag==true,"MCP get_quota_summary forwards includeAllModels=true");
    }

    static void TestModelFormattingAndTranscriptTail(){
        Check(UsageHistory.FormatModelName("gemini-4-neon-xhigh")=="Gemini 4 Neon XHigh","format gemini slug with xhigh");
        Check(UsageHistory.FormatModelName("models/gemini-4-neon-xhigh")=="Gemini 4 Neon XHigh","strip models/ prefix");
        Check(UsageHistory.FormatModelName("claude-opus-5-5")=="Claude Opus 5.5","format claude version pair");
        Check(UsageHistory.FormatModelName("Gemini 4 Carbon High")=="Gemini 4 Carbon High","preserve already formatted display name");

        string dir=Path.Combine(Path.GetTempPath(),"qb-transcript-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            string fullLog=Path.Combine(dir,"transcript_full.jsonl");
            var sb=new StringBuilder();
            sb.AppendLine("{\"model\":\"gemini-4-hydrogen-medium\",\"content\":\"old\"}");
            // Pad > 80 KB so only the tail window is scanned.
            sb.AppendLine("{\"padding\":\""+new string('x',80000)+"\"}");
            sb.AppendLine("{\"model\":\"gemini-4-neon-xhigh\",\"content\":\"latest\"}");
            sb.AppendLine("{\"toolOutput\":\"sample json: {\\\"model\\\":\\\"fake-tool-model\\\"}\"}");
            File.WriteAllText(fullLog,sb.ToString(),new UTF8Encoding(false));
            Check(UsageHistory.ReadModelFromTranscript(fullLog,null)=="Gemini 4 Neon XHigh",
                "tail reader ignores escaped model strings inside tool output and extracts real model");

            // Fallback to compact transcript.jsonl when full transcript tail has no model field.
            string compactLog=Path.Combine(dir,"transcript.jsonl");
            File.WriteAllText(fullLog,"{\"bigToolOutput\":\""+new string('a',80000)+"\"}",new UTF8Encoding(false));
            File.WriteAllText(compactLog,"{\"model\":\"claude-opus-5-5\"}",new UTF8Encoding(false));
            Check(UsageHistory.ReadModelFromTranscript(fullLog,null)=="Claude Opus 5.5",
                "fallback to sibling compact transcript.jsonl when full tail omits model");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestTurnHookToLedgerAndSummary(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-ledger-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string turnsDir=Path.Combine(dir,"turns");
        string historyPath=Path.Combine(dir,"history.jsonl");
        string home=Path.Combine(dir,"home");
        Guid convId=Guid.NewGuid();
        string logsDir=Path.Combine(home,@".gemini\antigravity\brain",convId.ToString("D"),@".system_generated\logs");
        Directory.CreateDirectory(logsDir);
        string transcript=Path.Combine(logsDir,"transcript_full.jsonl");
        File.WriteAllText(transcript,"{\"step_index\":1,\"model\":\"gemini-4-neon-xhigh\"}\n",new UTF8Encoding(false));
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        Func<Func<bool>,bool> unlocked=fn=>fn();

        try{
            int calls=0;
            Func<TurnUsage.Sample> capture=()=>{
                calls++;
                decimal five=calls==1?90m:85.5m;
                decimal week=calls==1?95m:94m;
                var s=new TurnUsage.Sample{HostPid=9001};
                s.Buckets.Add(new TurnUsage.Bucket{Id="gemini-5h",Window="5h",Label="Five Hour",GroupName="Gemini Models",Percent=true,Value=five,Reset="2030-01-02T15:00:00Z"});
                s.Buckets.Add(new TurnUsage.Bucket{Id="gemini-weekly",Window="weekly",Label="Weekly",GroupName="Gemini Models",Percent=true,Value=week,Reset="2030-01-08T13:00:00Z"});
                return s;
            };

            string start=json.Serialize(new{conversationId=convId.ToString("D"),transcriptPath=transcript});
            string pendingStop=json.Serialize(new{conversationId=convId.ToString("D"),transcriptPath=transcript,terminationReason="NO_TOOL_CALL"});
            string finalStop=json.Serialize(new{conversationId=convId.ToString("D"),transcriptPath=transcript,terminationReason="NO_TOOL_CALL",fullyIdle=true});

            TurnUsage.ProcessHook(start,false,turnsDir,home,capture,unlocked,null,9001,historyPath);
            TurnUsage.ProcessHook(pendingStop,true,turnsDir,home,capture,unlocked,null,9001,historyPath);
            Check(!File.Exists(historyPath),"pending waiting stop must not append duplicate history entry");

            TurnUsage.ProcessHook(finalStop,true,turnsDir,home,capture,unlocked,null,9001,historyPath);
            var loaded=UsageHistory.Load(historyPath);
            Check(loaded.Count==1 && loaded[0].Status=="ok" && loaded[0].Model=="Gemini 4 Neon XHigh" &&
                  loaded[0].SessionId==convId.ToString("N").Substring(0,8) && loaded[0].Deltas.Count==2 &&
                  loaded[0].Deltas[0].Used==4.5m && loaded[0].Deltas[1].Used==1.0m,
                "final stop records single ledger entry with transcript model and cumulative deltas");

            // Corrupt line tolerance + multi-day / multi-model aggregation.
            File.AppendAllText(historyPath,"{not valid json}\r\n",new UTF8Encoding(false));
            var nowLocal=DateTimeOffset.Now;
            UsageHistory.Append(historyPath,new UsageHistory.Entry{
                TimestampUtc=nowLocal.AddDays(-2).ToUniversalTime().ToString("o",CultureInfo.InvariantCulture),
                SessionId="aaaaaaaa",Model="Claude Opus 5.5",Status="ok",
                Deltas=new List<UsageHistory.BucketDelta>{
                    new UsageHistory.BucketDelta{Id="3p-5h",Group="Claude and GPT models",Label="Claude/GPT 五小时",PeriodCode=0,Percent=true,Used=6.0m,Remaining=94m},
                    new UsageHistory.BucketDelta{Id="3p-weekly",Group="Claude and GPT models",Label="Claude/GPT 每周",PeriodCode=1,Percent=true,Used=1.5m,Remaining=98.5m}
                }
            });
            UsageHistory.Append(historyPath,new UsageHistory.Entry{
                TimestampUtc=nowLocal.AddDays(-12).ToUniversalTime().ToString("o",CultureInfo.InvariantCulture),
                SessionId="bbbbbbbb",Model="Gemini 4 Carbon High",Status="zero",
                Deltas=new List<UsageHistory.BucketDelta>()
            });
            UsageHistory.Append(historyPath,new UsageHistory.Entry{
                TimestampUtc=nowLocal.AddDays(-80).ToUniversalTime().ToString("o",CultureInfo.InvariantCulture),
                SessionId="cccccccc",Model="Old Model",Status="parallel",
                Deltas=new List<UsageHistory.BucketDelta>()
            });

            var allEntries=UsageHistory.Load(historyPath);
            Check(allEntries.Count==4,"corrupt JSONL line is skipped without breaking valid records");

            var todaySum=UsageHistory.Summarize(allEntries,UsageHistory.RangeKind.Today,nowLocal);
            Check(todaySum.TotalTurns==1 && todaySum.FiveHourUsed==4.5m && todaySum.WeeklyUsed==1.0m && todaySum.DailyTrend.Count==7,
                "Today summary isolates today's turns while keeping 7-day trend buckets");

            var weekSum=UsageHistory.Summarize(allEntries,UsageHistory.RangeKind.Week,nowLocal);
            Check(weekSum.TotalTurns==2 && weekSum.FiveHourUsed==10.5m && weekSum.GeminiFiveHourUsed==4.5m &&
                  weekSum.ThirdPartyFiveHourUsed==6.0m && weekSum.Models.Count==2 && weekSum.Models[0].Name=="Claude Opus 5.5",
                "Week summary separates Gemini/3P totals and ranks models by 5h spend");

            var allSum=UsageHistory.Summarize(allEntries,UsageHistory.RangeKind.All,nowLocal);
            Check(allSum.TotalTurns==4 && allSum.ZeroTurns==1 && allSum.SkippedTurns==1,
                "All summary counts zero-spend and skipped turns");

            UsageHistory.Compact(historyPath,nowLocal.ToUniversalTime());
            var compacted=UsageHistory.Load(historyPath);
            Check(compacted.Count==3 && !compacted.Any(e=>e.SessionId=="cccccccc"),
                "Compact prunes entries older than 60-day retention");

            // Oversized recent ledger (>512KB with <1500 entries) must compact below 384KB target to prevent per-turn thrashing.
            string bigHistory=Path.Combine(dir,"big-history.jsonl");
            var bigLines=new StringBuilder();
            string padModel=new string('M',400);
            for(int i=0;i<1200;i++){
                bigLines.AppendLine(json.Serialize(new UsageHistory.Entry{
                    TimestampUtc=nowLocal.AddMinutes(-1200+i).ToUniversalTime().ToString("o",CultureInfo.InvariantCulture),
                    SessionId=i.ToString("x8",CultureInfo.InvariantCulture),Model=padModel,Status="ok",
                    Deltas=new List<UsageHistory.BucketDelta>{new UsageHistory.BucketDelta{Id="g5",Group="Gemini Models",Label="五小时额度",PeriodCode=0,Percent=true,Used=1m,Remaining=90m}}
                }));
            }
            File.WriteAllText(bigHistory,bigLines.ToString(),new UTF8Encoding(false));
            Check(new FileInfo(bigHistory).Length>512*1024,"oversized ledger fixture exceeds 512KB threshold");
            UsageHistory.Compact(bigHistory,nowLocal.ToUniversalTime());
            Check(new FileInfo(bigHistory).Length<=384*1024 && UsageHistory.Load(bigHistory).Count>0,
                "Compact reduces oversized ledger below 384KB watermark");

            Check(!UsageHistory.Clear("bad\0path"),"Clear handles illegal path characters without throwing");
            Check(UsageHistory.Clear(historyPath) && !File.Exists(historyPath),"Clear removes history file");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestUsageWindowAndWidgetMenu(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-usage-ui-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string pref=Path.Combine(dir,"appearance.txt");
        string history=Path.Combine(dir,"history.jsonl");
        try{
            // Keep both fixture timestamps strictly inside today's local date even right after 00:00.
            var localNow=DateTimeOffset.Now;
            var dayStart=new DateTimeOffset(localNow.Date,localNow.Offset);
            var t1=dayStart.AddSeconds(Math.Min(Math.Max(10,(int)localNow.TimeOfDay.TotalSeconds),86390)).ToUniversalTime();
            var t2=t1.AddSeconds(-5);
            UsageHistory.Append(history,new UsageHistory.Entry{
                TimestampUtc=t1.ToString("o",CultureInfo.InvariantCulture),
                SessionId="800cf4a9",Model="Gemini 4 Neon XHigh",Status="ok",
                Deltas=new List<UsageHistory.BucketDelta>{
                    new UsageHistory.BucketDelta{Id="gemini-5h",Group="Gemini Models",Label="五小时额度",PeriodCode=0,Percent=true,Used=3.12m,Remaining=72.19m},
                    new UsageHistory.BucketDelta{Id="gemini-weekly",Group="Gemini Models",Label="每周额度",PeriodCode=1,Percent=true,Used=0.84m,Remaining=91.21m}
                }
            });
            UsageHistory.Append(history,new UsageHistory.Entry{
                TimestampUtc=t2.ToString("o",CultureInfo.InvariantCulture),
                SessionId="99887766",Model="Weekly Only Model",Status="ok",
                Deltas=new List<UsageHistory.BucketDelta>{
                    new UsageHistory.BucketDelta{Id="gemini-5h",Group="Gemini Models",Label="五小时额度",PeriodCode=0,Percent=true,Used=0m,Remaining=100m},
                    new UsageHistory.BucketDelta{Id="gemini-weekly",Group="Gemini Models",Label="每周额度",PeriodCode=1,Percent=true,Used=1.2m,Remaining=95m}
                }
            });

            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},pref)){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var menu=(ContextMenu)type.GetField("sizeMenu",Private).GetValue(widget);
                Check(menu.Items.OfType<Separator>().Count()==3,"menu preserves section dividers");

                var allModelsItem=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"显示全部模型额度"));
                Check(allModelsItem.IsCheckable && !allModelsItem.IsChecked,"showAllModels menu item defaults unchecked");
                allModelsItem.IsChecked=true;
                allModelsItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(AlertSettings.Load(Path.Combine(dir,"alerts.txt")).ShowAllModels,"toggling showAllModels persists to alerts.txt");

                var ledgerItem=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"用量账本与趋势"));
                ledgerItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var win=(UsageWindow)type.GetField("usageWindow",Private).GetValue(widget);
                Check(win!=null && win.IsVisible,"clicking menu item opens UsageWindow");
                var trendPeak=(TextBlock)typeof(UsageWindow).GetField("trendPeak",Private).GetValue(win);
                var btnTrendWeekly=(Button)typeof(UsageWindow).GetField("btnTrendWeekly",Private).GetValue(win);
                var btnTrend5h=(Button)typeof(UsageWindow).GetField("btnTrend5h",Private).GetValue(win);
                Check(trendPeak.Text=="单日峰值 -2.04%","7-day trend defaults to weekly spend (0.84% + 1.2%)");
                btnTrend5h.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(trendPeak.Text=="单日峰值 -3.12%","toggling 7-day trend to 5h switches bars and peak to 5h spend");
                btnTrendWeekly.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(trendPeak.Text=="单日峰值 -2.04%","toggling 7-day trend back restores weekly spend");
                win.Reload(false);
                win.Reload(true);
                if(!SystemParameters.HighContrast){
                    var applyTheme=type.GetMethod("ApplyMenuTheme",Private);
                    applyTheme.Invoke(widget,new object[]{true});
                    Check(menu.Resources["UsageSpendInk"].ToString()=="#FFFF7B86","dark theme sets UsageSpendInk token");
                    applyTheme.Invoke(widget,new object[]{false});
                    Check(menu.Resources["UsageSpendInk"].ToString()=="#FFD94150","light theme dynamically updates UsageSpendInk token");
                }
                // Switch ranges and verify layout passes without throwing in both light and dark themes.
                var root=(DockPanel)win.Content;
                var header=(DockPanel)root.Children[0];
                var rangeBar=(StackPanel)header.Children[0];
                foreach(Button b in rangeBar.Children){
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    win.UpdateLayout();
                }
                // Verify 3P-only spend never formats "-0%" for Gemini, and InvalidateSettledBalance live-reloads UsageWindow.
                UsageHistory.Clear(history);
                UsageHistory.Append(history,new UsageHistory.Entry{
                    TimestampUtc=t1.ToString("o",CultureInfo.InvariantCulture),
                    SessionId="3p000001",Model="Claude Opus 5.5",Status="ok",
                    Deltas=new List<UsageHistory.BucketDelta>{
                        new UsageHistory.BucketDelta{Id="3p-5h",Group="Claude and GPT models",Label="Claude/GPT 五小时",PeriodCode=0,Percent=true,Used=4m,Remaining=96m}
                    }
                });
                var signal=(System.Threading.EventWaitHandle)type.GetField("balanceChanged",Private).GetValue(widget);
                signal.Set();
                Check((bool)type.GetMethod("InvalidateSettledBalance",Private).Invoke(widget,null),"InvalidateSettledBalance consumes balanceChanged");
                var kpi5hSub=(TextBlock)typeof(UsageWindow).GetField("kpi5hSub",Private).GetValue(win);
                Check(kpi5hSub.Text=="Gemini 0% · 3P -4%","3P-only KPI subtext refreshes via InvalidateSettledBalance without -0%");
                win.Close();
                Check(type.GetField("usageWindow",Private).GetValue(widget)==null,"closing UsageWindow clears reference");
            }
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
