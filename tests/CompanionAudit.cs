using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

internal static class CompanionAudit {
    const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;

    static void Check(bool condition,string label){
        if(!condition)throw new Exception(label);
    }

    static List<Quota.Group> MakeGroups(decimal fiveHour,string fiveReset,decimal weekly,string weekReset){
        var group=new Quota.Group{Name="Gemini Models"};
        group.Entries.Add(new Quota.Entry{
            Id="gemini-5h",Window="5h",Label="Five Hour Limit Remaining 5h",
            Fraction=fiveHour,Remaining=fiveHour*100m,Value=(fiveHour*100m).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+"%",
            RawReset=fiveReset
        });
        group.Entries.Add(new Quota.Entry{
            Id="gemini-weekly",Window="weekly",Label="Weekly Limit Remaining",
            Fraction=weekly,Remaining=weekly*100m,Value=(weekly*100m).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+"%",
            RawReset=weekReset
        });
        return new List<Quota.Group>{group};
    }

    internal static void Run(){
        TestToastXmlAndChime();
        TestAlertSettings();
        TestRefillMonitor();
        TestMcpTools();
        TestTurnActiveAndSayRelay();
        TestUsageCardVisualLayout();
        TestWidgetIntegration();
    }

    static void TestUsageCardVisualLayout(){
        var now=DateTimeOffset.UtcNow;
        string r5h=now.AddHours(3).AddMinutes(14).ToString("o");
        string rWk=now.AddDays(6).AddHours(3).ToString("o");
        string twoBuckets="本轮消耗\n五小时额度 · 3.12%\n剩余 72.19%\n重置时间 "+r5h+"\n每周额度 · 0.84%\n剩余 91.21%\n重置时间 "+rWk+"\n会话 800cf4a9";
        var card=BalanceCard.ForNotice(twoBuckets);
        Check(card!=null && card.Children.Count==6 && Equals(card.ToolTip,"会话 800cf4a9"),
            "option A2 2-bucket card renders header, 2 rows + meta, hairline divider, and session tooltip");
        card.Measure(new Size(BalanceCard.ContentWidth,double.PositiveInfinity));
        Check(card.DesiredSize.Height<=83.01,"2-bucket option A2 card fits at 1:1 height without Viewbox shrinking");
        var firstRow=(DockPanel)((Border)card.Children[1]).Child;
        var dualRing=(Grid)firstRow.Children[0];
        var deltaText=(TextBlock)firstRow.Children[1];
        Check(dualRing.Children.Count==3 && ((System.Windows.Shapes.Path)dualRing.Children[1]).Stroke.ToString()=="#FF22A06B" &&
              ((System.Windows.Shapes.Path)dualRing.Children[2]).Stroke.ToString()=="#FFF05A66",
            "dual-color ring draws green remaining arc plus warm coral spend arc");
        Check(deltaText.Text=="-3.12%" && deltaText.Foreground.ToString()=="#FFD94150",
            "option A2 renders warm coral spend delta");

        string lowSpend="本轮消耗\n五小时额度 · 12.4%\n剩余 11.2%\n重置时间 "+r5h+"\n会话 800cf4a9";
        var lowCard=BalanceCard.ForNotice(lowSpend);
        var lowRing=(Grid)((DockPanel)((Border)lowCard.Children[1]).Child).Children[0];
        Check(lowRing.Children.Count==3 && ((System.Windows.Shapes.Path)lowRing.Children[1]).Stroke.ToString()=="#FFE5484D" &&
              ((System.Windows.Shapes.Path)lowRing.Children[2]).Stroke.ToString()=="#FFFF8A93",
            "low (<15%) remaining arc uses distinct lighter coral for spend segment");

        foreach(string status in new[]{
            "本轮额度暂未观察到扣减。\n会话 800cf4a9",
            "有对话并行，无法单独计算本轮消耗。\n会话 800cf4a9",
            "缺少可比较的余额，无法计算本轮消耗。\n后台仍在运行，最终额度待结算。\n会话 800cf4a9"
        }){
            var sc=BalanceCard.ForNotice(status);
            Check(sc!=null && Equals(sc.ToolTip,"会话 800cf4a9"),"turn status notice renders styled Option A2 BalanceCard");
            sc.Measure(new Size(BalanceCard.ContentWidth,double.PositiveInfinity));
            Check(sc.DesiredSize.Height<=83.01,"status notice card fits at 1:1 inside bubble");
        }
        Check(BalanceCard.ForNotice("通知")==null && BalanceCard.ForNotice("请求老大批准中...")==null,
            "non-turn plain notices continue returning null");
    }

    static void TestToastXmlAndChime(){
        string xml=DesktopAlert.BuildToastXml("标题 <A&B>","正文 \"测试\" & 100%",null,true);
        Check(xml.Contains("标题 &lt;A&amp;B&gt;") && xml.Contains("&quot;测试&quot; &amp; 100%") && xml.Contains("<audio silent=\"true\"/>"),
            "toast XML escapes special characters and honors silent flag");
        string ctrlXml=DesktopAlert.BuildToastXml("A\0B\u0007C","D\u001FE",null,true);
        Check(ctrlXml.Contains("<text>ABC</text>") && ctrlXml.Contains("<text>DE</text>"),
            "toast XML strips illegal XML control characters");
        string surrogateXml=DesktopAlert.BuildToastXml("Hi\uD83D!\uFFFE","🎉\uDC00ok\uFFFF",null,true);
        Check(surrogateXml.Contains("<text>Hi!</text>") && surrogateXml.Contains("<text>🎉ok</text>"),
            "toast XML strips unpaired surrogates and non-characters while keeping valid emoji pairs");
        var nearFull=BalanceCard.Build(MakeGroups(0.99999m,"",0.50m,""));
        var nearFullRing=(Grid)((DockPanel)((StackPanel)nearFull.Children[1]).Children[0]).Children[0];
        Check(nearFullRing.Children.Count==2 && nearFullRing.Children[1] is System.Windows.Shapes.Ellipse,
            "near-100% quota ring renders crisp full Ellipse instead of degenerate ArcTo");
        string loudXml=DesktopAlert.BuildToastXml("标题","正文",null,false);
        Check(!loudXml.Contains("silent=\"true\""),"non-silent toast omits silent audio override");
        foreach(ChimeKind kind in new[]{ChimeKind.Approval,ChimeKind.Refill,ChimeKind.Mascot}){
            byte[] wav=DesktopAlert.BuildChimeWav(kind);
            Check(wav.Length>44 && wav[0]=='R' && wav[1]=='I' && wav[8]=='W' && wav[9]=='A' &&
                  BitConverter.ToInt32(wav,24)==48000 && BitConverter.ToInt16(wav,22)==2 &&
                  BitConverter.ToInt16(wav,34)==16,"valid 48kHz stereo 16-bit WAV header for "+kind);
            bool nonZero=false;
            for(int i=44;i<wav.Length;i+=2){
                if(BitConverter.ToInt16(wav,i)!=0){nonZero=true;break;}
            }
            Check(nonZero,"chime audio must contain non-zero samples for "+kind);
        }
    }

    static void TestAlertSettings(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-alerts-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(dir,"alerts.txt");
        try{
            var defaults=AlertSettings.Load(file);
            Check(defaults.RefillToast && defaults.ApprovalAlert && defaults.WorkingPulse,"alert settings default to enabled");
            defaults.RefillToast=false;defaults.WorkingPulse=false;
            defaults.Save(file);
            var loaded=AlertSettings.Load(file);
            Check(!loaded.RefillToast && loaded.ApprovalAlert && !loaded.WorkingPulse,"alert settings persist cleanly");
            File.WriteAllText(file,"refillToast=false\r\napprovalAlert=0\r\nworkingPulse=true\r\n");
            var parsed=AlertSettings.Load(file);
            Check(!parsed.RefillToast && !parsed.ApprovalAlert && parsed.WorkingPulse,"alert settings accept bool and numeric flags");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestRefillMonitor(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-refill-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(dir,"refill-watch.txt");
        try{
            var t0=new DateTimeOffset(2030,1,2,10,0,0,TimeSpan.Zero);
            string reset5h=t0.AddHours(2).ToString("o");
            string resetWeek=t0.AddDays(5).ToString("o");
            var mon=new RefillMonitor(file);
            // Initial full balance must never false-alarm.
            Check(mon.Observe(MakeGroups(1.0m,reset5h,1.0m,resetWeek),t0).Count==0,"initial 100% must not trigger refill alert");
            Check(!mon.ShouldProbe(t0.AddHours(3)),"full buckets do not schedule background probes");

            // Drop 5h to 82%: should schedule probe shortly after reset5h.
            Check(mon.Observe(MakeGroups(0.82m,reset5h,0.95m,resetWeek),t0.AddMinutes(5)).Count==0,"depletion does not trigger refill");
            Check(!mon.ShouldProbe(t0.AddHours(2)),"do not probe before reset buffer elapses");
            Check(mon.ShouldProbe(t0.AddHours(2).AddSeconds(10)),"probe becomes due right after reset window");

            // Backoff advances NextProbeUtc and stops after max retries.
            var probeTime=t0.AddHours(2).AddSeconds(10);
            mon.MarkProbeStarted(probeTime);
            Check(!mon.ShouldProbe(probeTime.AddSeconds(5)),"probe backs off immediately after starting");
            Check(mon.ShouldProbe(probeTime.AddSeconds(35)),"second probe fires after 30s backoff");

            // Reload from disk (simulating restart during wait) and observe 100% refill.
            var restarted=new RefillMonitor(file);
            string next5hReset=t0.AddHours(7).ToString("o");
            var events=restarted.Observe(MakeGroups(1.0m,next5hReset,0.95m,resetWeek),t0.AddHours(2).AddSeconds(45));
            Check(events.Count==1 && events[0].Period==Quota.Period.FiveHours && events[0].Label=="五小时额度","refill detected across restart");
            Check(RefillMonitor.FormatToastBody(events).Contains("五小时额度已满血回满"),"friendly toast copy for 5h refill");

            // Repeated 100% reads with the same reset timestamp must be deduplicated.
            Check(restarted.Observe(MakeGroups(1.0m,next5hReset,0.95m,resetWeek),t0.AddHours(2).AddMinutes(1)).Count==0,
                "repeat 100% observation must not double-notify");

            // Both 5h and weekly refilling together produce a single combined event list.
            restarted.Observe(MakeGroups(0.70m,next5hReset,0.80m,resetWeek),t0.AddHours(3));
            var both=restarted.Observe(MakeGroups(1.0m,t0.AddHours(12).ToString("o"),1.0m,t0.AddDays(12).ToString("o")),t0.AddDays(5).AddMinutes(1));
            Check(both.Count==2 && RefillMonitor.FormatToastBody(both).Contains("五小时额度、每周额度"),
                "combined 5h + weekly refill merges cleanly");

            // Exhausted backoff probes for an unchanged reset window must NOT restart on subsequent Observe calls.
            var stuckTime=t0.AddDays(15);
            string stuckReset=stuckTime.AddMinutes(-5).ToString("o");
            var probeMon=new RefillMonitor();
            probeMon.Observe(MakeGroups(0.50m,stuckReset,1.0m,t0.AddDays(20).ToString("o")),stuckTime);
            var cursor=stuckTime.AddSeconds(10);
            for(int attempt=0;attempt<6;attempt++){
                Check(probeMon.ShouldProbe(cursor),"backoff probe "+attempt+" must fire");
                probeMon.MarkProbeStarted(cursor);
                cursor=cursor.AddMinutes(15);
            }
            Check(!probeMon.ShouldProbe(cursor.AddHours(1)),"probes stop once backoff schedule is exhausted");
            probeMon.Observe(MakeGroups(0.50m,stuckReset,1.0m,t0.AddDays(20).ToString("o")),cursor.AddHours(2));
            Check(!probeMon.ShouldProbe(cursor.AddHours(3)),"same unchanged reset window must not restart exhausted probe loop");

            // Buckets without a resetTime must still notify on subsequent Depleted -> Full cycles (never permanently locked to 'full').
            var noResetMon=new RefillMonitor();
            noResetMon.Observe(MakeGroups(0.60m,"",1.0m,""),t0);
            Check(noResetMon.Observe(MakeGroups(1.0m,"",1.0m,""),t0.AddMinutes(1)).Count==1,"first no-reset refill fires");
            Check(noResetMon.Observe(MakeGroups(1.0m,"",1.0m,""),t0.AddMinutes(2)).Count==0,"steady full does not repeat");
            noResetMon.Observe(MakeGroups(0.40m,"",1.0m,""),t0.AddMinutes(3));
            Check(noResetMon.Observe(MakeGroups(1.0m,"",1.0m,""),t0.AddMinutes(4)).Count==1,"second no-reset refill cycle must still notify");

            // When a previous refill recorded LastNotifiedReset = R2, depleting inside cycle R2 and later refilling
            // with either cleared resetTime ("") or at/after R2 must still fire the new refill notification.
            var cycleMon=new RefillMonitor();
            var r2=t0.AddHours(5);
            string r2Iso=r2.ToString("o");
            cycleMon.Observe(MakeGroups(0.50m,t0.ToString("o"),1.0m,resetWeek),t0.AddMinutes(-10));
            Check(cycleMon.Observe(MakeGroups(1.0m,r2Iso,1.0m,resetWeek),t0.AddSeconds(10)).Count==1,"cycle 1 refill records R2");
            cycleMon.Observe(MakeGroups(0.65m,r2Iso,1.0m,resetWeek),t0.AddHours(1));
            Check(cycleMon.Observe(MakeGroups(1.0m,"",1.0m,resetWeek),r2.AddSeconds(10)).Count==1,
                "cycle 2 refill with omitted resetTime must not collide with prior cycle LastNotifiedReset");
            cycleMon.Observe(MakeGroups(0.55m,r2Iso,1.0m,resetWeek),r2.AddMinutes(1));
            Check(cycleMon.Observe(MakeGroups(1.0m,r2Iso,1.0m,resetWeek),r2.AddMinutes(2)).Count==1,
                "refill at/after expired reset timestamp must still notify");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestMcpTools(){
        var ser=new System.Web.Script.Serialization.JavaScriptSerializer();
        var listObj=ser.Deserialize<Dictionary<string,object>>(ser.Serialize(Program.ListTools()));
        var tools=(System.Collections.ArrayList)listObj["tools"];
        var names=tools.Cast<Dictionary<string,object>>().Select(t=>(string)t["name"]).ToArray();
        Check(names.Contains("mascot_say") && names.Contains("get_quota_summary"),"tools/list exposes mascot_say and get_quota_summary");

        TurnUsage.SayRequest captured=null;
        int code;string err;
        var okSay=ser.Deserialize<Dictionary<string,object>>(ser.Serialize(Program.HandleToolCall(
            new Dictionary<string,object>{
                {"name","mascot_say"},
                {"arguments",new Dictionary<string,object>{{"message","  打包完成啦！  "},{"sound",true},{"toast",true},{"durationSeconds",99}}}
            },
            req=>{captured=req;},null,out code,out err)));
        Check(code==0 && Equals(okSay["isError"],false) && captured!=null &&
              captured.Message=="打包完成啦！" && captured.Sound && captured.Toast && captured.DurationSeconds==20,
            "mascot_say parses arguments and clamps durationSeconds");

        var emptySay=ser.Deserialize<Dictionary<string,object>>(ser.Serialize(Program.HandleToolCall(
            new Dictionary<string,object>{{"name","mascot_say"},{"arguments",new Dictionary<string,object>{{"message","   "}}}},
            req=>{throw new Exception("should not fire");},null,out code,out err)));
        Check(code==0 && Equals(emptySay["isError"],true),"empty mascot_say returns tool error");

        var nonStringSay=ser.Deserialize<Dictionary<string,object>>(ser.Serialize(Program.HandleToolCall(
            new Dictionary<string,object>{{"name","mascot_say"},{"arguments",new Dictionary<string,object>{{"message",new object[]{"bad"}}}}},
            req=>{throw new Exception("should not fire");},null,out code,out err)));
        Check(code==0 && Equals(nonStringSay["isError"],true),"non-string mascot_say message must return tool error");

        TurnUsage.SayRequest emojiTrunc=null;
        Program.HandleToolCall(
            new Dictionary<string,object>{{"name","mascot_say"},{"arguments",new Dictionary<string,object>{{"message",new string('a',158)+"\uD83C\uDF89tail"}}}},
            req=>{emojiTrunc=req;},null,out code,out err);
        Check(code==0 && emojiTrunc!=null && emojiTrunc.Message.Length==159 && emojiTrunc.Message.EndsWith("…") &&
              !char.IsHighSurrogate(emojiTrunc.Message[157]),
            "mascot_say 160-char truncation never splits a UTF-16 emoji surrogate pair");

        var reset=DateTimeOffset.UtcNow.AddHours(3);
        var quotaRes=ser.Deserialize<Dictionary<string,object>>(ser.Serialize(Program.HandleToolCall(
            new Dictionary<string,object>{{"name","get_quota_summary"}},
            null,()=>new Quota.Balance{Groups=MakeGroups(0.85m,reset.ToString("o"),0.93m,reset.AddDays(5).ToString("o"))},
            out code,out err)));
        var content=(System.Collections.ArrayList)quotaRes["content"];
        string text=(string)((Dictionary<string,object>)content[0])["text"];
        Check(code==0 && Equals(quotaRes["isError"],false) && text.Contains("五小时额度: 85%") && text.Contains("每周额度: 93%"),
            "get_quota_summary formats 5h and weekly remaining balances");

        Program.HandleToolCall(new Dictionary<string,object>{{"name","nonexistent_tool"}},null,null,out code,out err);
        Check(code==-32602,"unknown MCP tool returns -32602");
    }

    static void TestTurnActiveAndSayRelay(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-active-"+Guid.NewGuid().ToString("N"));
        Guid id=Guid.NewGuid();
        try{
            Check(!TurnUsage.HasActiveTurn(dir,DateTime.UtcNow),"missing directory has no active turn");
            TurnUsage.Record(dir,id,false,true,()=>new TurnUsage.Sample{HostPid=1},10);
            Check(TurnUsage.HasActiveTurn(dir,DateTime.UtcNow),"open recent turn reports active");
            string turnFile=Path.Combine(dir,id.ToString("N")+".turn");
            File.SetLastWriteTimeUtc(turnFile,DateTime.UtcNow.AddMinutes(-20));
            Check(!TurnUsage.HasActiveTurn(dir,DateTime.UtcNow),"stale unclosed turn older than 10 min does not pulse forever");
            File.SetLastWriteTimeUtc(turnFile,DateTime.UtcNow);
            TurnUsage.Record(dir,id,true,true,()=>new TurnUsage.Sample{HostPid=1});
            Check(!TurnUsage.HasActiveTurn(dir,DateTime.UtcNow),"closed turn is no longer active");

            TurnUsage.EnqueueSay(dir,new TurnUsage.SayRequest{Message="测试中继",Sound=true,Toast=false,DurationSeconds=8});
            var dequeued=TurnUsage.NextSay(dir);
            Check(dequeued!=null && dequeued.Message=="测试中继" && dequeued.Sound && dequeued.DurationSeconds==8 &&
                  TurnUsage.NextSay(dir)==null,"say relay enqueues and consumes once");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestWidgetIntegration(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-widget-companion-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var toasts=new List<Tuple<string,string,bool,string>>();
        var chimes=new List<ChimeKind>();
        var prevToastSink=DesktopAlert.TestToastSink;
        var prevChimeSink=DesktopAlert.TestChimeSink;
        DesktopAlert.TestToastSink=(title,body,silent,tag)=>toasts.Add(Tuple.Create(title,body,silent,tag));
        DesktopAlert.TestChimeSink=kind=>chimes.Add(kind);
        try{
            string pref=Path.Combine(dir,"appearance.txt");
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},pref)){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                type.GetField("leader",Private).SetValue(widget,true);
                type.GetField("shown",Private).SetValue(widget,true);

                // 1. Agent working pulse shows badge and resets cleanly when done.
                var badge=(Border)type.GetField("workingBadge",Private).GetValue(widget);
                var breath=(ScaleTransform)type.GetField("breathScale",Private).GetValue(widget);
                Check(badge.Visibility==Visibility.Collapsed,"working badge hidden while idle");
                widget.SetAgentWorking(true);
                Check(badge.Visibility==Visibility.Visible,"working badge visible when agent is active");
                widget.SetAgentWorking(false);
                Check(badge.Visibility==Visibility.Collapsed && breath.ScaleX==1.0 && breath.ScaleY==1.0,
                    "working badge hides and breathing transform resets when idle");

                // 1b. Closing host surface while agent is working stops breathing animations (no CPU leak).
                var hostParams=new System.Windows.Interop.HwndSourceParameters("qb-breath-dispose-test");
                hostParams.SetPosition(-8000,-8000);hostParams.SetSize(400,300);
                hostParams.WindowStyle=unchecked((int)0x90000000);
                using(var tempHost=new System.Windows.Interop.HwndSource(hostParams)){
                    widget.Attach(tempHost.Handle);
                    type.GetField("shown",Private).SetValue(widget,true);
                    widget.SetAgentWorking(true);
                    Check((bool)type.GetField("breathingActive",Private).GetValue(widget) && badge.Visibility==Visibility.Visible,
                        "breathing active on attached host");
                }
                Check(!(bool)type.GetField("breathingActive",Private).GetValue(widget) && badge.Visibility==Visibility.Collapsed,
                    "disposing host surface stops breathing timelines cleanly");
                widget.SetAgentWorking(false);
                type.GetField("shown",Private).SetValue(widget,true);

                // 2. mascot_say updates bubble card, plays chime, and optionally toasts.
                var content=(Viewbox)type.GetField("bubbleContent",Private).GetValue(widget);
                widget.SayFromAgent(new TurnUsage.SayRequest{Message="构建全绿啦！",Sound=true,Toast=false,DurationSeconds=7});
                Check(content.Child is BalanceCard && chimes.Contains(ChimeKind.Mascot) && toasts.Count==0,
                    "mascot_say renders BalanceCard and plays mascot chime");
                widget.SayFromAgent(new TurnUsage.SayRequest{Message="后台提醒测试",Sound=false,Toast=true,DurationSeconds=5});
                Check(toasts.Count==1 && toasts[0].Item4=="mascot" && toasts[0].Item3,"mascot_say toast respects silent flag");

                // 3. Refill monitor fires Windows toast when transitioning <100% -> 100%.
                toasts.Clear();
                var now=DateTimeOffset.UtcNow;
                widget.HandleQuotaGroups(MakeGroups(0.65m,now.AddHours(1).ToString("o"),0.90m,now.AddDays(3).ToString("o")));
                Check(toasts.Count==0,"depletion triggers no toast");
                widget.HandleQuotaGroups(MakeGroups(1.0m,now.AddHours(6).ToString("o"),0.90m,now.AddDays(3).ToString("o")));
                Check(toasts.Count==1 && toasts[0].Item4=="refill" && toasts[0].Item2.Contains("五小时额度"),
                    "full refill fires native Windows toast");

                // 4. Background approval triggers Windows toast once and resets when cleared.
                toasts.Clear();chimes.Clear();
                var approval=type.GetMethod("ApprovalChanged",Private);
                approval.Invoke(widget,new object[]{true});
                Check(toasts.Count==1 && toasts[0].Item4=="approval","background approval fires Windows toast once");
                approval.Invoke(widget,new object[]{true});
                Check(toasts.Count==1,"duplicate approval event does not spam toast");
                approval.Invoke(widget,new object[]{false});
                approval.Invoke(widget,new object[]{true});
                Check(toasts.Count==2,"clearing approval rearms alert for next prompt");

                // 5. Slimmed context menu exposes 设置中心… and keeps 关闭猫猫 at bottom.
                var menu=(ContextMenu)type.GetField("sizeMenu",Private).GetValue(widget);
                var settingsItem=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"设置中心…"));
                var miniPeekMenu=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"边缘迷你探头"));
                Check(settingsItem!=null && miniPeekMenu.IsCheckable && Equals(((MenuItem)menu.Items[menu.Items.Count-1]).Header,"关闭猫猫"),
                    "slimmed menu exposes Settings Center and Mini Peek cleanly above close item");
                type.GetField("leader",Private).SetValue(widget,false);
            }
        }finally{
            DesktopAlert.TestToastSink=prevToastSink;
            DesktopAlert.TestChimeSink=prevChimeSink;
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }
}
