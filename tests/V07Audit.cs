using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

internal static class V07Audit {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;

    static void Check(bool condition,string message){
        if(!condition)throw new Exception("V07Audit failed: "+message);
    }

    static string WritePaddedPng(string path,int w,int h,int x0,int y0,int x1,int y1,Color fill){
        int stride=w*4;
        byte[] pixels=new byte[stride*h];
        for(int y=y0;y<=y1;y++){
            for(int x=x0;x<=x1;x++){
                int idx=y*stride+x*4;
                pixels[idx]=fill.B;pixels[idx+1]=fill.G;pixels[idx+2]=fill.R;pixels[idx+3]=fill.A;
            }
        }
        var wb=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,stride);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(wb));
        using(var fs=File.Create(path))enc.Save(fs);
        return path;
    }

    static void TestCustomSkinsAutoCropAndLifecycle(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-skins-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            string srcIdle=WritePaddedPng(System.IO.Path.Combine(dir,"raw.png"),64,64,10,12,41,49,Colors.Orange);
            string srcPressed=WritePaddedPng(System.IO.Path.Combine(dir,"raw.pressed.png"),64,64,12,16,39,47,Colors.DeepPink);
            string skinsDir=System.IO.Path.Combine(dir,"skins");
            string err;
            var imported=CustomSkins.ImportPng(skinsDir,"橘猫测试",srcIdle,srcPressed,"*",out err);
            Check(imported!=null && err==null,"import valid transparent PNG succeeds");
            Check(imported.SourceWidth==64 && imported.SourceHeight==64,"records source dimensions");
            Check(imported.CroppedWidth==32 && imported.CroppedHeight==38,"auto Alpha crop trims transparent margins exactly (32x38)");
            Check(File.Exists(System.IO.Path.Combine(imported.FolderPath,"skin.json")),"generates skin.json manifest");

            var loaded=CustomSkins.LoadAll(skinsDir);
            Check(loaded.Count==1 && loaded[0].Name=="橘猫测试" && loaded[0].PressedPath!=null,"LoadAll discovers imported skin pack with pressed frame");

            string assets=System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\assets"));
            var img=new Image();
            var media=new MascotMedia(assets,img);
            media.ReloadCustomSkins(skinsDir);
            Check(media.HasCustomSkin(imported.Key),"MascotMedia indexes custom skin key");
            media.Select(null,imported.Key);
            var idleSrc=img.Source as BitmapSource;
            Check(idleSrc!=null && idleSrc.PixelWidth==32 && idleSrc.PixelHeight==38,"selecting custom skin renders auto-cropped idle bitmap");
            media.SetPressed(true);
            var pressSrc=img.Source as BitmapSource;
            Check(pressSrc!=null && pressSrc.PixelWidth==32 && pressSrc.PixelHeight==38,"same-canvas pressed frame aligns to union Alpha bounds (zero jitter)");
            media.SetPressed(false);
            Check(ReferenceEquals(img.Source,idleSrc),"releasing restores custom idle bitmap");

            // Loose Chinese-named PNG dropped directly into skinsDir
            string looseCn=WritePaddedPng(System.IO.Path.Combine(skinsDir,"小橘猫.png"),48,48,8,8,31,39,Colors.Gold);
            var withCn=CustomSkins.LoadAll(skinsDir);
            Check(withCn.Any(s=>s.Name=="小橘猫" && s.IdlePath==looseCn),"LoadAll discovers loose Unicode/Chinese PNG directly in skins folder");
            Check(CustomSkins.Remove(skinsDir,"小橘猫") && !File.Exists(looseCn),"Remove deletes loose Unicode skin cleanly");

            // Invalid inputs and traversal rejection
            string badErr;
            File.WriteAllText(System.IO.Path.Combine(dir,"corrupt.png"),"not-a-png");
            Check(CustomSkins.ImportPng(skinsDir,"坏图",System.IO.Path.Combine(dir,"corrupt.png"),null,"",out badErr)==null && badErr!=null,"rejects corrupt PNG");
            Check(!CustomSkins.Remove(skinsDir,"../escape"),"rejects path traversal on Remove");
            Check(CustomSkins.Remove(skinsDir,imported.Id),"removes imported skin pack cleanly");
            Check(CustomSkins.LoadAll(skinsDir).Count==0,"skin list is empty after removal");
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestMultiSessionAndBoard(){
        Check(MultiSession.ShortTitle("catgirl-plugin — Google Antigravity")=="catgirl-plugin","ShortTitle strips Google Antigravity suffix");
        Check(MultiSession.ShortTitle("my-app - Antigravity")=="my-app","ShortTitle strips Antigravity suffix");
        Check(MultiSession.ShortTitle("   ")=="Antigravity 窗口","ShortTitle handles blank title");

        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-turns-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            var now=DateTime.UtcNow;
            string t1=System.IO.Path.Combine(dir,Guid.NewGuid().ToString("N")+".turn");
            string t2=System.IO.Path.Combine(dir,Guid.NewGuid().ToString("N")+".turn");
            string tClosed=System.IO.Path.Combine(dir,Guid.NewGuid().ToString("N")+".turn");
            File.WriteAllText(t1,"{\"Closed\":false,\"Waiting\":false,\"ServerPid\":0}");
            File.WriteAllText(t2,"{\"Closed\":false,\"Waiting\":true,\"ServerPid\":0}");
            File.WriteAllText(tClosed,"{\"Closed\":true,\"Waiting\":false,\"ServerPid\":0}");
            Check(TurnUsage.CountActiveTurns(dir,now,0)==2,"CountActiveTurns counts active open/waiting turns and ignores closed turn");
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }

        // Session board activation callback test
        IntPtr activated=IntPtr.Zero;
        var wins=new List<MultiSession.WindowEntry>{
            new MultiSession.WindowEntry{Handle=new IntPtr(101),Title="refactor-auth",WaitingApproval=true,IsCurrent=false},
            new MultiSession.WindowEntry{Handle=new IntPtr(202),Title="main-chat",WaitingApproval=false,IsCurrent=true}
        };
        var board=BalanceCard.BuildSessionBoard(2,wins,h=>activated=h);
        Check(board.Children.Count>=3,"SessionBoard renders header and window rows");
        var firstRow=board.Children[1] as Border;
        Check(firstRow!=null,"first window row is clickable Border");
        firstRow.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){
            RoutedEvent=UIElement.MouseLeftButtonUpEvent
        });
        Check(activated==new IntPtr(101),"clicking approval row triggers window activation callback with target HWND");
    }

    static void TestMiniPeekAndSettingsWindow(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-ui-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            // Default MiniPeek must be off for fresh installs and legacy alerts.txt without miniPeek key
            string alertsFile=System.IO.Path.Combine(dir,"alerts.txt");
            Check(!AlertSettings.Load(alertsFile).MiniPeek,"MiniPeek defaults to false on fresh install");
            File.WriteAllText(alertsFile,"refillToast=1\r\napprovalAlert=1\r\nworkingPulse=1\r\nshowAllModels=0\r\n");
            Check(!AlertSettings.Load(alertsFile).MiniPeek,"MiniPeek defaults to false when upgrading legacy alerts.txt");

            // Persist new AlertSettings fields
            var cfg=new AlertSettings{MiniPeek=true,MultiSession=false,ShowAllModels=true};
            cfg.Save(alertsFile);
            var reloaded=AlertSettings.Load(alertsFile);
            Check(reloaded.MiniPeek && !reloaded.MultiSession && reloaded.ShowAllModels,"AlertSettings persists MiniPeek and MultiSession cleanly");

            string pref=System.IO.Path.Combine(dir,"appearance.txt");
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},pref)){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                type.GetField("shown",Private).SetValue(widget,true);

                // Enable Mini Peek via context menu item
                var menu=(ContextMenu)type.GetField("sizeMenu",Private).GetValue(widget);
                var miniItem=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"边缘迷你探头"));
                miniItem.IsChecked=true;
                miniItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

                var peek=(TranslateTransform)type.GetField("portraitPeek",Private).GetValue(widget);
                var badgeOffset=(TranslateTransform)type.GetField("workingBadgeOffset",Private).GetValue(widget);
                var btn=(Button)type.GetField("button",Private).GetValue(widget);
                var pill=(Border)type.GetField("miniQuotaPill",Private).GetValue(widget);
                var pillText=(TextBlock)type.GetField("miniQuotaText",Private).GetValue(widget);
                Check(widget.ShouldCollapseMiniPeek(),"MiniPeek collapses when idle and shown");
                Check(peek.Y>40 && badgeOffset.Y>20 && btn.ClipToBounds && pill.Visibility==Visibility.Visible,
                    "bottom-ear peek shifts portrait and working badge down with bottom clip and shows micro quota pill");

                // Top-edge dock must not flat-clip in mid-air
                var dock=(EdgeDock)type.GetField("dock",Private).GetValue(widget);
                dock.Restore("Top",0.5);
                Check(!widget.ShouldCollapseMiniPeek(),"top-edge dock suppresses bottom-ear clipping");
                dock.Restore("Right",1.0);
                Check(widget.ShouldCollapseMiniPeek(),"bottom-right dock restores mini peek");

                // Disabling MultiSession clears stale otherWaitingCount so MiniPeek isn't stuck open
                type.GetField("otherWaitingCount",Private).SetValue(widget,1);
                Check(!widget.ShouldCollapseMiniPeek(),"other window waiting approval temporarily keeps mascot visible");

                // Feed low quota -> updates micro quota pill text
                var g=new Quota.Group{Name="Gemini"};
                g.Entries.Add(new Quota.Entry{Id="5h",Window="FIVE_HOURS",Label="Five hour",Value="12%",Fraction=0.12m});
                g.Entries.Add(new Quota.Entry{Id="wk",Window="WEEKLY",Label="Weekly",Value="88%",Fraction=0.88m});
                widget.HandleQuotaGroups(new List<Quota.Group>{g});
                Check(pillText.Text=="12% | 88%","mini quota pill updates with live 5h/weekly percentages");

                // Hovering expands smoothly back to Y=0
                type.GetMethod("SetMiniHover",Private).Invoke(widget,new object[]{true});
                Check(!widget.ShouldCollapseMiniPeek() && Math.Abs(peek.Y)<0.5 && !btn.ClipToBounds && pill.Visibility==Visibility.Collapsed,
                    "hovering expands full portrait flush to corner and hides micro pill");

                // Multi-session badge updates with concurrent turn count
                widget.SetActiveTurnCount(3);
                var countTxt=(TextBlock)type.GetField("workingCountText",Private).GetValue(widget);
                var badge=(Border)type.GetField("workingBadge",Private).GetValue(widget);
                Check(countTxt.Visibility==Visibility.Visible && countTxt.Text=="3 任务" && badge.IsHitTestVisible,
                    "multi-session badge displays active count and becomes clickable");

                // Open Settings Center via context menu and test all 4 tabs + live sync
                var settingsItem=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"设置中心…"));
                settingsItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var sw=(SettingsWindow)type.GetField("settingsWindow",Private).GetValue(widget);
                Check(sw!=null && sw.IsVisible,"clicking 设置中心… opens SettingsWindow");
                for(int i=0;i<4;i++)sw.SelectTab(i);

                var chkMulti=(CheckBox)typeof(SettingsWindow).GetField("chkMultiSession",Private).GetValue(sw);
                chkMulti.IsChecked=false;
                Check((int)type.GetField("otherWaitingCount",Private).GetValue(widget)==0,"disabling MultiSession clears otherWaitingCount");

                var chkMini=(CheckBox)typeof(SettingsWindow).GetField("chkMiniPeek",Private).GetValue(sw);
                chkMini.IsChecked=false;
                Check(!AlertSettings.Load(alertsFile).MiniPeek && !miniItem.IsChecked,"toggling MiniPeek inside SettingsWindow persists and syncs menu");

                var zoom=(Slider)typeof(SettingsWindow).GetField("zoomSlider",Private).GetValue(sw);
                zoom.Value=125;
                var wZoom=(Slider)type.GetField("zoomSlider",Private).GetValue(widget);
                var zoomItem=(MenuItem)type.GetField("zoomMenuItem",Private).GetValue(widget);
                Check(zoomItem!=null && menu.Items.Contains(zoomItem) && zoomItem.StaysOpenOnClick,
                    "top-level right-click menu exposes stay-open 调整大小 slider item");
                Check(Math.Abs(wZoom.Value-125)<0.1,"changing zoom inside SettingsWindow syncs Widget zoom");
                wZoom.Value=140;
                Check(Math.Abs(zoom.Value-140)<0.1,"changing top-level menu zoom slider syncs open SettingsWindow");

                sw.Close();
                Check(type.GetField("settingsWindow",Private).GetValue(widget)==null,"closing SettingsWindow clears reference");
            }
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestCancelTurnAndSelfHealing(){
        // 1. ParseConversationRunState handles all official run states cleanly.
        Check(Quota.ParseConversationRunState("{\"state\":{\"runState\":\"RUN_STATE_RUNNING\"}}")==Quota.ConversationRunState.Running,"parses RUN_STATE_RUNNING");
        Check(Quota.ParseConversationRunState("{\"state\":{\"runState\":\"RUN_STATE_IDLE\"}}")==Quota.ConversationRunState.Idle,"parses RUN_STATE_IDLE");
        Check(Quota.ParseConversationRunState("{\"conversation\":{\"state\":{\"runState\":\"RUN_STATE_CANCELLING\"}}}")==Quota.ConversationRunState.CanceledOrMissing,"parses nested RUN_STATE_CANCELLING");
        Check(Quota.ParseConversationRunState("{\"state\":{}}")==Quota.ConversationRunState.Unknown,"missing runState returns Unknown");

        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-cancel-"+Guid.NewGuid().ToString("N"));
        string fakeHome=System.IO.Path.Combine(dir,"home");
        string turnsDir=System.IO.Path.Combine(dir,"turns");
        Directory.CreateDirectory(turnsDir);
        try{
            var id1=Guid.NewGuid();
            string transcript1=System.IO.Path.Combine(fakeHome,".gemini","antigravity","brain",id1.ToString("D"),"transcript.jsonl");
            Func<TurnUsage.Sample> makeSample=()=>{
                var s=new TurnUsage.Sample{HostPid=1234};
                s.Buckets.Add(new TurnUsage.Bucket{Id="gemini-5h",Window="5h",Label="Five hour",Reset="2026-12-08T00:00:00Z",GroupName="Gemini",Percent=true,Value=90m});
                return s;
            };
            int settled=0;
            // Start turn
            string startJson=string.Format("{{\"conversationId\":\"{0}\",\"transcriptPath\":\"{1}\",\"invocationNum\":0,\"initialNumSteps\":1}}",
                id1.ToString("D"),transcript1.Replace("\\","\\\\"));
            TurnUsage.ProcessHook(startJson,false,turnsDir,fakeHome,makeSample,fn=>fn(),()=>{settled++;},1234,null,null);
            Check(TurnUsage.CountActiveTurns(turnsDir,DateTime.UtcNow,1234,null)==1,"started turn is active");

            // 2. Stop hook with USER_CANCELED (even with fullyIdle:false) immediately closes turn and suppresses empty noise notice.
            string cancelJson=string.Format("{{\"conversationId\":\"{0}\",\"transcriptPath\":\"{1}\",\"terminationReason\":\"USER_CANCELED\",\"fullyIdle\":false}}",
                id1.ToString("D"),transcript1.Replace("\\","\\\\"));
            bool committed=TurnUsage.ProcessHook(cancelJson,true,turnsDir,fakeHome,makeSample,fn=>fn(),()=>{settled++;},1234,null,null);
            Check(committed && settled==1,"USER_CANCELED signals settlement immediately to clear working state");
            Check(TurnUsage.CountActiveTurns(turnsDir,DateTime.UtcNow,1234,null)==0,"USER_CANCELED closes turn immediately");
            Check(Directory.GetFiles(turnsDir,"*.notice").Length==0,"zero-spend USER_CANCELED suppresses noisy empty notice");

            // 3. Orphaned turn when Stop hook never fired (user clicked stop mid-generation):
            //    Within 2.5s startup grace, Idle does not prematurely close; after grace, Idle auto-closes!
            var id2=Guid.NewGuid();
            string t2Path=System.IO.Path.Combine(turnsDir,id2.ToString("N")+".turn");
            File.WriteAllText(t2Path,"{\"Before\":null,\"Shared\":false,\"Waiting\":false,\"Closed\":false,\"StartStep\":1,\"ServerPid\":1234}");
            var mtime=File.GetLastWriteTimeUtc(t2Path);
            Check(TurnUsage.CountActiveTurns(turnsDir,mtime.AddSeconds(1.0),1234,cid=>Quota.ConversationRunState.Idle)==1,
                "within startup grace window, Idle does not prematurely close fresh turn");
            Check(TurnUsage.CountActiveTurns(turnsDir,mtime.AddSeconds(4.0),1234,cid=>Quota.ConversationRunState.Idle)==0,
                "after startup grace window, Idle auto-closes orphaned canceled turn");
            Check(File.ReadAllText(t2Path).Contains("\"Closed\":true"),"orphaned turn file is persisted as Closed:true");

            // 4. Waiting=true turn (legitimately awaiting background task) is NOT closed on Idle, but IS closed on CanceledOrMissing (404/CANCELLING).
            var id3=Guid.NewGuid();
            string t3Path=System.IO.Path.Combine(turnsDir,id3.ToString("N")+".turn");
            File.WriteAllText(t3Path,"{\"Before\":null,\"Shared\":false,\"Waiting\":true,\"Closed\":false,\"StartStep\":1,\"ServerPid\":1234}");
            var m3=File.GetLastWriteTimeUtc(t3Path);
            Check(TurnUsage.CountActiveTurns(turnsDir,m3.AddSeconds(10.0),1234,cid=>Quota.ConversationRunState.Idle)==1,
                "Waiting=true turn survives Idle while background task runs");
            Check(TurnUsage.CountActiveTurns(turnsDir,m3.AddSeconds(10.0),1234,cid=>Quota.ConversationRunState.CanceledOrMissing)==0,
                "Waiting=true turn auto-closes on CanceledOrMissing (404 / CANCELLING)");

            // 5. Orphaned canceled peer turn does NOT poison a newly started conversation as Shared (false parallel).
            var deadPeer=Guid.NewGuid();
            var freshConv=Guid.NewGuid();
            string deadPath=System.IO.Path.Combine(turnsDir,deadPeer.ToString("N")+".turn");
            File.WriteAllText(deadPath,"{\"Before\":null,\"Shared\":false,\"Waiting\":false,\"Closed\":false,\"StartStep\":1,\"ServerPid\":1234}");
            File.SetLastWriteTimeUtc(deadPath,DateTime.UtcNow.AddSeconds(-15));
            TurnUsage.Record(turnsDir,freshConv,false,true,makeSample,1,true,1234,null,null,false,
                cid=>cid==deadPeer?Quota.ConversationRunState.CanceledOrMissing:Quota.ConversationRunState.Running);
            string freshJson=File.ReadAllText(System.IO.Path.Combine(turnsDir,freshConv.ToString("N")+".turn"));
            Check(freshJson.Contains("\"Shared\":false") && freshJson.Contains("gemini-5h"),
                "starting a new conversation after a canceled orphan peer keeps clean baseline instead of false Shared=true");
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestAuditHardening(){
        // 1. First spend on a 100% unstarted rolling bucket (RawReset "" -> timestamp) must compute exact spend, not false "reset".
        var fullBefore=new TurnUsage.Sample{HostPid=77};
        fullBefore.Buckets.Add(new TurnUsage.Bucket{Id="3p-5h",Window="5h",Label="Five Hour",GroupName="Claude and GPT models",Percent=true,Value=100m,Reset=""});
        fullBefore.Buckets.Add(new TurnUsage.Bucket{Id="3p-weekly",Window="weekly",Label="Weekly",GroupName="Claude and GPT models",Percent=true,Value=100m,Reset=""});
        var afterFirstUse=new TurnUsage.Sample{HostPid=77};
        afterFirstUse.Buckets.Add(new TurnUsage.Bucket{Id="3p-5h",Window="5h",Label="Five Hour",GroupName="Claude and GPT models",Percent=true,Value=96m,Reset="2030-01-02T15:00:00Z"});
        afterFirstUse.Buckets.Add(new TurnUsage.Bucket{Id="3p-weekly",Window="weekly",Label="Weekly",GroupName="Claude and GPT models",Percent=true,Value=99m,Reset="2030-01-08T15:00:00Z"});
        string st;List<UsageHistory.BucketDelta> deltas;
        string diff=TurnUsage.Analyze(new TurnUsage.Turn{Before=fullBefore},afterFirstUse,out st,out deltas);
        Check(st=="ok" && deltas.Count==2 && deltas[0].Used==4m && deltas[1].Used==1m && diff.Contains("Claude/GPT 五小时 · 4%"),
            "first spend on 100% unstarted bucket computes exact delta instead of false reset");
        // Non-full bucket without prior resetTime must still reject unexpected new resetTime.
        fullBefore.Buckets[0].Value=80m;
        afterFirstUse.Buckets[0].Value=76m;
        string st2;List<UsageHistory.BucketDelta> deltas2;
        TurnUsage.Analyze(new TurnUsage.Turn{Before=fullBefore},afterFirstUse,out st2,out deltas2);
        Check(deltas2.Count==1 && deltas2[0].Id=="3p-weekly","partial bucket without prior resetTime still guards against reset mismatch");

        // 2. BalanceCard renders "满额 · 使用后开始计时" for 100% Claude buckets without resetTime while staying <= 86px tall.
        var gGem=new Quota.Group{Name="Gemini Models"};
        gGem.Entries.Add(new Quota.Entry{Id="gemini-5h",Window="5h",Label="Five Hour",GroupName="Gemini Models",Value="94%",Remaining=94m,Fraction=0.94m,RawReset="2030-01-02T15:00:00Z"});
        gGem.Entries.Add(new Quota.Entry{Id="gemini-weekly",Window="weekly",Label="Weekly",GroupName="Gemini Models",Value="88%",Remaining=88m,Fraction=0.88m,RawReset="2030-01-08T15:00:00Z"});
        var gClaude=new Quota.Group{Name="Claude and GPT models"};
        gClaude.Entries.Add(new Quota.Entry{Id="3p-5h",Window="5h",Label="Five Hour",GroupName="Claude and GPT models",Value="100%",Remaining=100m,Fraction=1m,RawReset=""});
        gClaude.Entries.Add(new Quota.Entry{Id="3p-weekly",Window="weekly",Label="Weekly",GroupName="Claude and GPT models",Value="100%",Remaining=100m,Fraction=1m,RawReset=""});
        var both=new List<Quota.Group>{gGem,gClaude};
        var claudeCard=BalanceCard.Build(both,"Claude Opus 5.5");
        Check(claudeCard.SelectedGroupIndex==1,"Claude active model selects Claude tab");
        var claudeBody=(StackPanel)claudeCard.Children[1];
        Check(claudeBody.Children.OfType<TextBlock>().Count(t=>t.Text=="满额 · 使用后开始计时")==2,
            "100% 5h and weekly Claude buckets without resetTime display friendly unstarted hint");
        claudeCard.Measure(new Size(BalanceCard.ContentWidth,double.PositiveInfinity));
        Check(claudeCard.DesiredSize.Height<=86,"full-hint Claude card stays compact (<=86px)");
        string mcpSummary=Program.FormatQuotaSummary(both,DateTimeOffset.UtcNow);
        Check(mcpSummary.Contains("100% (满额，使用后开始计时)"),"MCP summary annotates unstarted 100% rolling buckets");

        // 3. CountActiveTurns lazily resolves ServerPid and filters dead ServerPid even when an earlier .turn file has ServerPid=0.
        string turnDir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-pidorder-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(turnDir);
        try{
            string firstZero=System.IO.Path.Combine(turnDir,"00000000000000000000000000000001.turn");
            string secondDead=System.IO.Path.Combine(turnDir,"00000000000000000000000000000002.turn");
            File.WriteAllText(firstZero,"{\"Closed\":false,\"Waiting\":false,\"ServerPid\":0}");
            File.WriteAllText(secondDead,"{\"Closed\":false,\"Waiting\":false,\"ServerPid\":999999}");
            int resolveCalls=0;
            int activeCount=TurnUsage.CountActiveTurns(turnDir,DateTime.UtcNow,-1,null,()=>{resolveCalls++;return 12345;});
            Check(activeCount==1 && resolveCalls==1,
                "dead ServerPid turn after a ServerPid=0 turn lazily resolves live PID once and filters out stale turn");
        }finally{if(Directory.Exists(turnDir))Directory.Delete(turnDir,true);}

        // 4. Widget.Query resets stale quoteBubble 23pt Bold font & approval/usage flags, and mini pill follows active model.
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-query-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            using(var widget=new Widget(null,w=>new Quota.Balance{Groups=both},System.IO.Path.Combine(dir,"appearance.txt"))){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                type.GetField("shown",Private).SetValue(widget,true);

                // Show an auto-fit bold quote, then invoke Query() directly -> font, bounds & flags must reset cleanly.
                type.GetMethod("ShowQuote",Private).Invoke(widget,new object[]{"测试台词"});
                var msg=(TextBlock)type.GetField("message",Private).GetValue(widget);
                Check(msg.FontSize>28 && msg.FontFamily==BalanceCard.QuoteFont && (bool)type.GetField("quoteBubble",Private).GetValue(widget),"ShowQuote sets enlarged bold quoteBubble");
                type.GetField("usageBubble",Private).SetValue(widget,true);
                type.GetField("approvalBubble",Private).SetValue(widget,true);
                type.GetMethod("Query",Private).Invoke(widget,null);
                Check(Math.Abs(msg.FontSize-14)<0.1 && msg.FontFamily==BalanceCard.BubbleFont && msg.FontWeight==FontWeights.Normal &&
                      !(bool)type.GetField("quoteBubble",Private).GetValue(widget) &&
                      !(bool)type.GetField("usageBubble",Private).GetValue(widget) &&
                      !(bool)type.GetField("approvalBubble",Private).GetValue(widget),
                    "Query() resets quoteBubble typography and clears stale usage/approval bubble flags");

                // Mini quota pill tracks active model group when ShowAllModels returns multiple groups.
                var pillText=(TextBlock)type.GetField("miniQuotaText",Private).GetValue(widget);
                widget.HandleQuotaGroups(both);
                Check(pillText.Text=="94% | 88%","mini pill defaults to Gemini group");
                widget.SetSelectedModel("Claude Opus 5.5");
                Check(pillText.Text=="100% | 100%","mini pill switches to Claude group when active model changes to Claude");
                widget.SetSelectedModel("Gemini 4 Neon XHigh");
                Check(pillText.Text=="94% | 88%","mini pill switches back to Gemini when active model changes to Gemini");
            }
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}

        // 5. Large PNG (>1024px) imports safely via WIC downscaled decode while reporting true original dimensions.
        string bigDir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-bigpng-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bigDir);
        try{
            string bigPng=WritePaddedPng(System.IO.Path.Combine(bigDir,"big.png"),1400,1200,200,100,1199,1099,Colors.CornflowerBlue);
            string err;
            var imported=CustomSkins.ImportPng(System.IO.Path.Combine(bigDir,"skins"),"大图测试",bigPng,null,"",out err);
            Check(imported!=null && err==null && imported.SourceWidth==1400 && imported.SourceHeight==1200 &&
                  imported.CroppedWidth<=512 && imported.CroppedHeight<=512,
                "large PNG downscales during decode while recording exact original source dimensions");
        }finally{if(Directory.Exists(bigDir))Directory.Delete(bigDir,true);}
    }

    static List<Quota.Group> MakeQuotaPair(decimal fiveHour,string fiveReset,decimal weekly,string weekReset,bool include3p=false,decimal tpWeekly=1m,string tpWeekReset=""){
        var g=new Quota.Group{Name="Gemini Models"};
        g.Entries.Add(new Quota.Entry{Id="gemini-5h",Window="5h",Label="Five Hour",GroupName="Gemini Models",Value=RefillMonitor.FormatPercentValue(fiveHour),Remaining=fiveHour*100m,Fraction=fiveHour,RawReset=fiveReset});
        g.Entries.Add(new Quota.Entry{Id="gemini-weekly",Window="weekly",Label="Weekly",GroupName="Gemini Models",Value=RefillMonitor.FormatPercentValue(weekly),Remaining=weekly*100m,Fraction=weekly,RawReset=weekReset});
        var list=new List<Quota.Group>{g};
        if(include3p){
            var tp=new Quota.Group{Name="Claude and GPT models"};
            tp.Entries.Add(new Quota.Entry{Id="3p-weekly",Window="weekly",Label="Weekly",GroupName="Claude and GPT models",Value=RefillMonitor.FormatPercentValue(tpWeekly),Remaining=tpWeekly*100m,Fraction=tpWeekly,RawReset=tpWeekReset});
            list.Add(tp);
        }
        return list;
    }

    static void TestWeeklyQuotaResetAlert(){
        var t0=new DateTimeOffset(2030,5,1,10,0,0,TimeSpan.Zero);
        string r5h=t0.AddHours(3).ToString("o");
        string rWk=t0.AddDays(5).ToString("o");

        // 1. Surprise global early weekly reset (35% -> 100%, omitted resetTime) 4+ days before scheduled reset.
        var mon=new RefillMonitor();
        Check(mon.Observe(MakeQuotaPair(0.80m,r5h,0.35m,rWk),t0).Count==0,"depletion records baseline");
        Check(!mon.ShouldProbeWeeklyReset(t0.AddMinutes(10),false),"weekly patrol waits 15 min after recent Observe");
        Check(mon.ShouldProbeWeeklyReset(t0.AddMinutes(16),false),"weekly patrol triggers after 15 min when weekly < 100%");
        mon.MarkWeeklyProbeStarted(t0.AddMinutes(16));
        Check(!mon.ShouldProbeWeeklyReset(t0.AddMinutes(25),false),"MarkWeeklyProbeStarted backs off patrol another 15 min");

        var earlyFull=mon.Observe(MakeQuotaPair(0.80m,r5h,1.0m,""),t0.AddHours(2));
        Check(earlyFull.Count==1 && earlyFull[0].Period==Quota.Period.Weekly && earlyFull[0].IsEarlyReset &&
              earlyFull[0].PreviousFraction==0.35m && earlyFull[0].NewFraction==1m && earlyFull[0].SavedTime.TotalDays>=4.0,
            "early global weekly reset to 100% sets IsEarlyReset, jump fractions, and SavedTime");
        string toastTitle=RefillMonitor.FormatWeeklyResetToastTitle(earlyFull);
        string toastBody=RefillMonitor.FormatWeeklyResetToastBody(earlyFull);
        Check(toastTitle.Contains("收到每周额度重置") && toastBody.Contains("35% → 100%") && toastBody.Contains("提前 4 天"),
            "early weekly reset toast highlights jump and saved time");
        Check(mon.Observe(MakeQuotaPair(0.80m,r5h,1.0m,""),t0.AddHours(2).AddMinutes(1)).Count==0,
            "repeat 100% read does not double-notify");
        Check(!mon.ShouldProbeWeeklyReset(t0.AddHours(3),false),"full weekly bucket stops 15-min patrol");

        // 2. Early weekly reset caught after user already spent a little (25% -> 96% with new resetTime).
        var mon2=new RefillMonitor();
        mon2.Observe(MakeQuotaPair(0.70m,r5h,0.25m,rWk),t0);
        var partialJump=mon2.Observe(MakeQuotaPair(0.65m,r5h,0.96m,t0.AddDays(7).ToString("o")),t0.AddHours(4));
        Check(partialJump.Count==1 && partialJump[0].IsEarlyReset && partialJump[0].PreviousFraction==0.25m && partialJump[0].NewFraction==0.96m,
            "early weekly reset detected even when observed at 96% after slight usage");
        Check(mon2.Observe(MakeQuotaPair(0.60m,r5h,0.94m,t0.AddDays(7).ToString("o")),t0.AddHours(4).AddMinutes(5)).Count==0,
            "subsequent spend after partial-jump detection never re-triggers");
        // Small noise jitter (+0.3%) and mid-cycle rolling recovery (+6% at 30%->36% or 70%->76%) must NOT trigger false alarm.
        Check(mon2.Observe(MakeQuotaPair(0.60m,r5h,0.943m,t0.AddDays(7).ToString("o")),t0.AddHours(4).AddMinutes(6)).Count==0,
            "tiny upward rounding jitter does not trigger false weekly reset");
        var monDrift=new RefillMonitor();
        monDrift.Observe(MakeQuotaPair(0.90m,r5h,0.30m,rWk),t0);
        Check(monDrift.Observe(MakeQuotaPair(0.90m,r5h,0.36m,t0.AddDays(5).AddMinutes(3).ToString("o")),t0.AddHours(1)).Count==0,
            "mid-cycle rolling recovery (+6% below floor) does not trigger false weekly reset");
        monDrift.Observe(MakeQuotaPair(0.90m,r5h,0.70m,rWk),t0.AddHours(2));
        Check(monDrift.Observe(MakeQuotaPair(0.90m,r5h,0.76m,t0.AddDays(5).AddMinutes(4).ToString("o")),t0.AddHours(3)).Count==0,
            "mid-cycle rolling recovery (+6% below 15% partial jump threshold) does not trigger false weekly reset");
        // Same-cycle server resetTime drift (±3 min) with small 99.5% -> 100% jitter must NOT fire duplicate refill toast.
        var monSameCycle=new RefillMonitor();
        monSameCycle.Observe(MakeQuotaPair(0.70m,t0.AddMinutes(-5).ToString("o"),0.80m,rWk),t0.AddMinutes(-10));
        Check(monSameCycle.Observe(MakeQuotaPair(1.0m,t0.AddHours(5).ToString("o"),0.80m,rWk),t0).Count==1,
            "initial 5h refill notifies once");
        monSameCycle.Observe(MakeQuotaPair(0.995m,t0.AddHours(5).AddMinutes(3).ToString("o"),0.80m,rWk),t0.AddMinutes(5));
        Check(monSameCycle.Observe(MakeQuotaPair(1.0m,t0.AddHours(5).AddMinutes(4).ToString("o"),0.80m,rWk),t0.AddMinutes(6)).Count==0,
            "small 99.5%->100% jitter with drifted resetTime within ±15m does not duplicate refill toast");

        // High-balance partial weekly reset (88% -> 98%, +10% < 15%) STILL triggers when resetTime advances >=12h (new cycle confirmed).
        var monHigh=new RefillMonitor();
        monHigh.Observe(MakeQuotaPair(0.90m,r5h,0.88m,rWk),t0);
        var highReset=monHigh.Observe(MakeQuotaPair(0.90m,r5h,0.98m,t0.AddDays(7).ToString("o")),t0.AddHours(1));
        Check(highReset.Count==1 && highReset[0].IsEarlyReset && highReset[0].PreviousFraction==0.88m && highReset[0].NewFraction==0.98m,
            "high-balance partial weekly reset triggers when resetTime advances into a new cycle");
        // Downward spend with shifted resetTime must NOT trigger.
        Check(monHigh.Observe(MakeQuotaPair(0.90m,r5h,0.95m,t0.AddDays(9).ToString("o")),t0.AddHours(2)).Count==0,
            "downward spend never triggers weekly reset even if resetTime advances");

        // Cold-start / transient daemon failure retries at 30s -> 60s -> 120s, then settles back to 15-min patrol.
        var monBackoff=new RefillMonitor();
        monBackoff.Observe(MakeQuotaPair(0.90m,r5h,0.40m,rWk),t0);
        var p1=t0.AddMinutes(16);
        Check(monBackoff.ShouldProbeWeeklyReset(p1,false),"weekly patrol due at +16m");
        monBackoff.MarkWeeklyProbeStarted(p1);
        monBackoff.MarkWeeklyProbeFailed(p1,p1.AddSeconds(2));
        Check(!monBackoff.ShouldProbeWeeklyReset(p1.AddSeconds(25),false) && monBackoff.ShouldProbeWeeklyReset(p1.AddSeconds(33),false),
            "first failed weekly probe retries after 30s");
        var p2=p1.AddSeconds(33);
        monBackoff.MarkWeeklyProbeStarted(p2);
        monBackoff.MarkWeeklyProbeFailed(p2,p2.AddSeconds(2));
        Check(!monBackoff.ShouldProbeWeeklyReset(p2.AddSeconds(50),false) && monBackoff.ShouldProbeWeeklyReset(p2.AddSeconds(63),false),
            "second failed weekly probe retries after 60s");
        var p3=p2.AddSeconds(63);
        monBackoff.MarkWeeklyProbeStarted(p3);
        monBackoff.MarkWeeklyProbeFailed(p3,p3.AddSeconds(2));
        Check(!monBackoff.ShouldProbeWeeklyReset(p3.AddSeconds(110),false) && monBackoff.ShouldProbeWeeklyReset(p3.AddSeconds(123),false),
            "third failed weekly probe retries after 120s");
        var p4=p3.AddSeconds(123);
        monBackoff.MarkWeeklyProbeStarted(p4);
        monBackoff.MarkWeeklyProbeFailed(p4,p4.AddSeconds(2));
        Check(!monBackoff.ShouldProbeWeeklyReset(p4.AddMinutes(10),false) && monBackoff.ShouldProbeWeeklyReset(p4.AddMinutes(16),false),
            "after 3 consecutive failures, patrol settles calmly back to 15-minute interval");
        // Race guard: a newer Observe during an in-flight failed probe keeps its 15-min schedule.
        var p5=p4.AddMinutes(16);
        monBackoff.MarkWeeklyProbeStarted(p5);
        monBackoff.Observe(MakeQuotaPair(0.90m,r5h,0.38m,rWk),p5.AddSeconds(1));
        monBackoff.MarkWeeklyProbeFailed(p5,p5.AddSeconds(3));
        Check(!monBackoff.ShouldProbeWeeklyReset(p5.AddMinutes(5),false),
            "stale failed probe never shortens patrol after a newer Observe succeeded");

        // 3. In-place bonus reset back to 100% with identical resetTime still notifies if real >=5% jump occurred.
        var mon3=new RefillMonitor();
        string sameCycle=t0.AddDays(6).ToString("o");
        mon3.Observe(MakeQuotaPair(0.90m,r5h,0.50m,t0.AddMinutes(-5).ToString("o")),t0.AddMinutes(-10));
        Check(mon3.Observe(MakeQuotaPair(0.90m,r5h,1.0m,sameCycle),t0).Count==1,"cycle refill records LastNotifiedReset");
        mon3.Observe(MakeQuotaPair(0.90m,r5h,0.40m,sameCycle),t0.AddHours(3));
        var inPlace=mon3.Observe(MakeQuotaPair(0.90m,r5h,1.0m,sameCycle),t0.AddHours(5));
        Check(inPlace.Count==1 && inPlace[0].IsEarlyReset,"in-place early bonus reset (>=5% jump) overrides intra-window dedup");

        // 4. 3P-only weekly depletion respects includeAllModels=false on patrol.
        var mon3p=new RefillMonitor();
        mon3p.Observe(MakeQuotaPair(1.0m,"",1.0m,"",true,0.40m,rWk),t0);
        Check(!mon3p.ShouldProbeWeeklyReset(t0.AddMinutes(30),false) && mon3p.ShouldProbeWeeklyReset(t0.AddMinutes(30),true),
            "weekly patrol ignores 3p-only depletion when showAllModels is off");

        // 5. Card layout fits 1:1 (<=83px), chime WAV is valid, and AlertSettings persists WeeklyResetAlert (default true).
        var card=BalanceCard.BuildWeeklyReset(earlyFull);
        card.Measure(new Size(BalanceCard.ContentWidth,double.PositiveInfinity));
        Check(card.DesiredSize.Height<=83.01,"weekly reset card fits inside speech bubble at 1:1 scale");
        byte[] wav=DesktopAlert.BuildChimeWav(ChimeKind.WeeklyReset);
        Check(wav.Length>44 && wav[0]=='R' && wav[8]=='W',"ChimeKind.WeeklyReset builds valid WAV audio");

        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-weekly-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var toasts=new List<Tuple<string,string,bool,string>>();
        var prevToastSink=DesktopAlert.TestToastSink;
        DesktopAlert.TestToastSink=(title,body,silent,tag)=>toasts.Add(Tuple.Create(title,body,silent,tag));
        try{
            string alertsFile=System.IO.Path.Combine(dir,"alerts.txt");
            File.WriteAllText(alertsFile,"refillToast=1\r\napprovalAlert=1\r\n");
            Check(AlertSettings.Load(alertsFile).WeeklyResetAlert,"WeeklyResetAlert defaults true on legacy alerts.txt");
            var cfg=new AlertSettings{RefillToast=false,WeeklyResetAlert=true};
            cfg.Save(alertsFile);
            var loaded=AlertSettings.Load(alertsFile);
            Check(!loaded.RefillToast && loaded.WeeklyResetAlert,"WeeklyResetAlert persists independently from RefillToast");

            // 6. Widget integration: RefillToast=false + WeeklyResetAlert=true ignores 5h refill, fires weeklyreset toast,
            //    and queues deferred bubble when Antigravity is not foreground!
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},System.IO.Path.Combine(dir,"appearance.txt"))){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                type.GetField("leader",Private).SetValue(widget,true);
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetField("alerts",Private).SetValue(widget,new AlertSettings{RefillToast=false,WeeklyResetAlert=true});

                var now=DateTimeOffset.UtcNow;
                widget.HandleQuotaGroups(MakeQuotaPair(0.50m,now.AddHours(2).ToString("o"),0.30m,now.AddDays(4).ToString("o")));
                // 5h refills to 100% -> RefillToast is false so must stay silent.
                widget.HandleQuotaGroups(MakeQuotaPair(1.0m,now.AddHours(7).ToString("o"),0.30m,now.AddDays(4).ToString("o")));
                Check(toasts.Count==0,"5h refill stays quiet when RefillToast=false");
                // Google pushes early weekly reset (30% -> 100%) while widget is not foreground -> fires weeklyreset toast + queues deferred bubble.
                widget.HandleQuotaGroups(MakeQuotaPair(1.0m,now.AddHours(7).ToString("o"),1.0m,""));
                Check(toasts.Count==1 && toasts[0].Item4=="weeklyreset" && toasts[0].Item1.Contains("收到每周额度重置"),
                    "early weekly reset fires weeklyreset toast even when RefillToast=false");
                Check(type.GetField("pendingWeeklyReset",Private).GetValue(widget)!=null,
                    "background early weekly reset queues celebratory bubble for foreground return");
                var until=(DateTime)type.GetField("pendingWeeklyResetUntil",Private).GetValue(widget);
                Check(until>DateTime.UtcNow.AddHours(20),
                    "deferred weekly reset celebration stays valid for 24h while away from Antigravity");

                // Simulate foreground CheckActivity delivering the queued bubble once.
                type.GetField("checkingApproval",Private).SetValue(widget,true);
                type.GetField("nextCheck",Private).SetValue(widget,DateTime.MinValue);
                type.GetMethod("CheckActivity",Private).Invoke(widget,null);
                var content=(Viewbox)type.GetField("bubbleContent",Private).GetValue(widget);
                Check(content.Child is BalanceCard && type.GetField("pendingWeeklyReset",Private).GetValue(widget)==null,
                    "returning to foreground renders deferred weekly reset BalanceCard and clears queue");

                // 7. Scheduled (non-early) weekly reset ALSO routes to weeklyreset toast + deferred bubble even when RefillToast=true.
                toasts.Clear();
                type.GetField("alerts",Private).SetValue(widget,new AlertSettings{RefillToast=true,WeeklyResetAlert=true});
                widget.HandleQuotaGroups(MakeQuotaPair(1.0m,"",0.20m,now.AddMinutes(-5).ToString("o")));
                widget.HandleQuotaGroups(MakeQuotaPair(1.0m,"",1.0m,""));
                Check(toasts.Count==1 && toasts[0].Item4=="weeklyreset" && toasts[0].Item1.Contains("每周额度已重置") &&
                      type.GetField("pendingWeeklyReset",Private).GetValue(widget)!=null,
                    "scheduled weekly reset routes to dedicated weeklyreset toast and deferred bubble even when RefillToast=true");
                type.GetField("leader",Private).SetValue(widget,false);
            }
        }finally{
            DesktopAlert.TestToastSink=prevToastSink;
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestLowWeeklyDerpExpression(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-lowweekly-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},System.IO.Path.Combine(dir,"appearance.txt"))){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var media=(MascotMedia)type.GetField("media",Private).GetValue(widget);
                var button=(Button)type.GetField("button",Private).GetValue(widget);
                var portrait=(Image)button.Content;

                // 1. All 4 built-in catgirls have matching-bounds .low.png sprites and preserve press > < priority.
                foreach(string model in new string[]{null,"Gemini 4 Hydrogen High","Gemini 4 Carbon High","Gemini 4 Argon High"}){
                    widget.SetSelectedModel(model);
                    media.SetLowWeekly(false);
                    var idle=portrait.Source;
                    media.SetLowWeekly(true);
                    var derp=portrait.Source;
                    Check(derp!=null && !ReferenceEquals(derp,idle) &&
                          Math.Abs(derp.Width-idle.Width)<0.1 && Math.Abs(derp.Height-idle.Height)<0.1,
                        "built-in mascot "+(model??"Gemini")+" renders matching-bounds low-weekly derp portrait");
                    media.SetPressed(true);
                    var pressed=portrait.Source;
                    Check(!ReferenceEquals(pressed,derp) && !ReferenceEquals(pressed,idle),
                        "pressing while derpified still shows > < pressed expression");
                    media.SetPressed(false);
                    Check(ReferenceEquals(portrait.Source,derp),
                        "releasing press returns directly to low-weekly derp expression");
                }

                // 2. Threshold checks: strictly weekly < 15% (0.15m); 5h < 15% alone or weekly == 15% stays normal.
                widget.SetSelectedModel("Gemini 4 Neon XHigh");
                media.SetLowWeekly(false);
                var normalSrc=portrait.Source;
                widget.HandleQuotaGroups(MakeQuotaPair(0.05m,"",0.15m,""));
                Check(!media.IsLowWeekly && ReferenceEquals(portrait.Source,normalSrc),
                    "5h=5% and weekly=15% boundary must stay normal");
                widget.HandleQuotaGroups(MakeQuotaPair(0.80m,"",0.149m,""));
                Check(media.IsLowWeekly && !ReferenceEquals(portrait.Source,normalSrc),
                    "weekly=14.9% (<15%) triggers derpified expression");

                // 3. Multi-model group switching follows active model's weekly quota.
                widget.HandleQuotaGroups(MakeQuotaPair(0.80m,"",0.85m,"",true,0.10m,""));
                Check(!media.IsLowWeekly,"Gemini weekly=85% restores normal while on Gemini model");
                widget.SetSelectedModel("Claude Opus 5.5");
                Check(media.IsLowWeekly,"switching to Claude (weekly=10%) triggers derpified expression");
                widget.SetSelectedModel("Gemini 4 Carbon High");
                Check(!media.IsLowWeekly,"switching back to Gemini (weekly=85%) restores normal expression");
            }
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static TurnUsage.Sample MakeTurnSample(int pid,decimal fiveHour,string reset5h,decimal weekly,string resetWeekly){
        return new TurnUsage.Sample{
            HostPid=pid,
            Buckets=new List<TurnUsage.Bucket>{
                new TurnUsage.Bucket{Id="gemini-5h",Window="5h",Label="Five Hour Limit Remaining 5h",Reset=reset5h,GroupName="Gemini Models",Percent=true,Value=fiveHour},
                new TurnUsage.Bucket{Id="gemini-weekly",Window="weekly",Label="Weekly Limit Remaining",Reset=resetWeekly,GroupName="Gemini Models",Percent=true,Value=weekly}
            }
        };
    }

    static string HookJson(Guid id,string userProfile,string extra){
        string artifacts=System.IO.Path.Combine(userProfile,@".gemini\antigravity\brain",id.ToString("D"));
        string esc=artifacts.Replace("\\","\\\\");
        return "{\"conversationId\":\""+id.ToString("D")+"\",\"artifactDirectoryPath\":\""+esc+"\""+(string.IsNullOrEmpty(extra)?"":","+extra)+"}";
    }

    static void TestSubagentDoesNotPoisonParallel(){
        Guid rootId=Guid.NewGuid();
        Guid root2Id=Guid.NewGuid();
        Guid subRpcId=Guid.NewGuid();
        Guid subMetaId=Guid.NewGuid();
        Guid subTranscriptId=Guid.NewGuid();
        Guid subGrandchildId=Guid.NewGuid();

        // 1. ParseConversationInfo distinguishes root, direct child, nested conversation envelope, and grandchild subagents.
        var rootInfo=Quota.ParseConversationInfo(
            "{\"id\":\""+rootId.ToString("D")+"\",\"metadata\":{\"rootConversationId\":\""+rootId.ToString("D")+"\"},\"state\":{\"runState\":\"RUN_STATE_RUNNING\"}}",
            rootId);
        Check(!rootInfo.IsSubagent && rootInfo.RunState==Quota.ConversationRunState.Running && rootInfo.RootConversationId==rootId,
            "root conversation metadata parses as non-subagent Running");

        var childInfo=Quota.ParseConversationInfo(
            "{\"id\":\""+subRpcId.ToString("D")+"\",\"metadata\":{\"parentConversationId\":\""+rootId.ToString("D")+"\",\"rootConversationId\":\""+rootId.ToString("D")+"\"},\"state\":{\"runState\":\"RUN_STATE_IDLE\"}}",
            subRpcId);
        Check(childInfo.IsSubagent && childInfo.RunState==Quota.ConversationRunState.Idle && childInfo.RootConversationId==rootId,
            "subagent metadata parses IsSubagent=true with parent rootConversationId");

        var nestedInfo=Quota.ParseConversationInfo(
            "{\"conversation\":{\"metadata\":{\"parentConversationId\":\""+subRpcId.ToString("D")+"\",\"rootConversationId\":\""+rootId.ToString("D")+"\"},\"state\":{\"runState\":\"RUN_STATE_RUNNING\"}}}",
            subGrandchildId);
        Check(nestedInfo.IsSubagent && nestedInfo.RunState==Quota.ConversationRunState.Running && nestedInfo.RootConversationId==rootId,
            "nested grandchild metadata resolves top-level rootConversationId");

        // 2. End-to-end hook flow: root turn + 3 subagents (RPC, hook metadata, transcript fallback) must NOT mark Shared/parallel.
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-subagent-"+Guid.NewGuid().ToString("N"));
        string turnsDir=System.IO.Path.Combine(dir,"turns");
        string profileDir=System.IO.Path.Combine(dir,"profile");
        string historyPath=System.IO.Path.Combine(dir,"history.jsonl");
        Directory.CreateDirectory(turnsDir);
        Directory.CreateDirectory(profileDir);
        try{
            string reset5h="2026-12-10T05:00:00Z",resetW="2026-12-15T00:00:00Z";
            var samples=new Queue<TurnUsage.Sample>(new[]{
                MakeTurnSample(4242,90m,reset5h,80m,resetW),
                MakeTurnSample(4242,84m,reset5h,78.5m,resetW)
            });
            Func<TurnUsage.Sample> nextSample=()=>samples.Count>0?samples.Dequeue():MakeTurnSample(4242,84m,reset5h,78.5m,resetW);
            Func<Func<bool>,bool> noLock=a=>a();
            Func<Guid,Quota.ConversationInfo> probe=cid=>{
                if(cid==rootId)return new Quota.ConversationInfo{RunState=Quota.ConversationRunState.Running,IsSubagent=false,RootConversationId=rootId};
                if(cid==subRpcId)return new Quota.ConversationInfo{RunState=Quota.ConversationRunState.Running,IsSubagent=true,RootConversationId=rootId};
                return new Quota.ConversationInfo(); // Unknown (tests transcript fallback for subTranscriptId)
            };

            // Seed real step-0 transcript for subTranscriptId (subagent) and rootId (normal user prompt).
            string subLogDir=System.IO.Path.Combine(profileDir,@".gemini\antigravity\brain",subTranscriptId.ToString("D"),@".system_generated\logs");
            Directory.CreateDirectory(subLogDir);
            File.WriteAllText(System.IO.Path.Combine(subLogDir,"transcript.jsonl"),
                "{\"step_index\":0,\"source\":\"SYSTEM\",\"type\":\"SYSTEM_MESSAGE\",\"content\":\"[Message] timestamp=2026-12-09T08:00:00Z sender="+rootId.ToString("D")+" priority=HIGH content=draw\"}\n");
            string rootLogDir=System.IO.Path.Combine(profileDir,@".gemini\antigravity\brain",rootId.ToString("D"),@".system_generated\logs");
            Directory.CreateDirectory(rootLogDir);
            File.WriteAllText(System.IO.Path.Combine(rootLogDir,"transcript.jsonl"),
                "{\"step_index\":0,\"source\":\"USER_EXPLICIT\",\"type\":\"USER_INPUT\",\"content\":\"hello\"}\n");

            int settled=0;
            // Root starts -> captures Before=90%
            TurnUsage.ProcessHook(HookJson(rootId,profileDir,"\"invocationNum\":0,\"initialNumSteps\":10"),false,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            // Root pauses waiting for subagents (fullyIdle=false)
            TurnUsage.ProcessHook(HookJson(rootId,profileDir,"\"fullyIdle\":false"),true,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            string rootTurnPath=System.IO.Path.Combine(turnsDir,rootId.ToString("N")+".turn");
            DateTime aged=DateTime.UtcNow.AddSeconds(-30);
            File.SetLastWriteTimeUtc(rootTurnPath,aged);

            // Subagent 1 (detected via GetConversation RPC): PreInvocation + Stop
            TurnUsage.ProcessHook(HookJson(subRpcId,profileDir,"\"invocationNum\":0,\"initialNumSteps\":0"),false,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            TurnUsage.ProcessHook(HookJson(subRpcId,profileDir,"\"fullyIdle\":true"),true,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            Check(!File.Exists(System.IO.Path.Combine(turnsDir,subRpcId.ToString("N")+".turn")),
                "RPC-identified subagent never creates a peer .turn file");
            Check(File.GetLastWriteTimeUtc(rootTurnPath)>aged,
                "subagent hook heartbeats parent root .turn mtime");

            // Subagent 2 (detected via hook payload parentConversationId without RPC)
            TurnUsage.ProcessHook(HookJson(subMetaId,profileDir,"\"parentConversationId\":\""+rootId.ToString("D")+"\",\"invocationNum\":0"),false,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,null);
            TurnUsage.ProcessHook(HookJson(subMetaId,profileDir,"\"parentConversationId\":\""+rootId.ToString("D")+"\",\"fullyIdle\":true"),true,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,null);
            Check(!File.Exists(System.IO.Path.Combine(turnsDir,subMetaId.ToString("N")+".turn")),
                "payload-identified subagent never creates a peer .turn file");

            // Subagent 3 (detected via transcript step-0 fallback when RPC returns Unknown)
            TurnUsage.ProcessHook(HookJson(subTranscriptId,profileDir,"\"invocationNum\":0"),false,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            TurnUsage.ProcessHook(HookJson(subTranscriptId,profileDir,"\"fullyIdle\":true"),true,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            Check(!File.Exists(System.IO.Path.Combine(turnsDir,subTranscriptId.ToString("N")+".turn")),
                "transcript-fallback subagent never creates a peer .turn file");
            Check(settled==0 && Directory.GetFiles(turnsDir,"*.notice").Length==0,
                "no interim or parallel notices emitted while subagents run and finish");

            // Root resumes from Waiting and finishes -> measures combined 6% / 1.5% spend cleanly!
            TurnUsage.ProcessHook(HookJson(rootId,profileDir,"\"invocationNum\":0,\"initialNumSteps\":15"),false,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            TurnUsage.ProcessHook(HookJson(rootId,profileDir,"\"fullyIdle\":true,\"model\":\"gemini-4-neon-xhigh\""),true,turnsDir,profileDir,nextSample,noLock,()=>settled++,4242,historyPath,null,probe);
            Check(settled==1,"root completion settles exactly once");
            string[] notices=Directory.GetFiles(turnsDir,"*.notice");
            Check(notices.Length==1,"exactly one usage notice written");
            string noticeText=File.ReadAllText(notices[0]);
            Check(noticeText.Contains("本轮消耗") && noticeText.Contains("6%") && !noticeText.Contains("并行"),
                "root notice shows combined 6% spend without false parallel warning: "+noticeText);
            var history=UsageHistory.Load(historyPath);
            Check(history.Count==1 && history[0].Status=="ok" && history[0].Deltas.Any(d=>d.Id=="gemini-5h" && d.Used==6m),
                "history.jsonl records single clean ok turn with 6% delta");

            // 3. Stray pre-existing subagent .turn on disk self-heals in CountActiveTurnsCore, RecordCore peer-scan, and subagent Stop.
            string straySubPath=System.IO.Path.Combine(turnsDir,subRpcId.ToString("N")+".turn");
            File.WriteAllText(straySubPath,"{\"Before\":null,\"Shared\":false,\"Waiting\":false,\"Closed\":false,\"StartStep\":0,\"ServerPid\":4242}");
            File.WriteAllText(rootTurnPath,"{\"Before\":null,\"Shared\":false,\"Waiting\":false,\"Closed\":false,\"StartStep\":20,\"ServerPid\":4242}");
            int active=TurnUsage.CountActiveTurnsCore(turnsDir,DateTime.UtcNow,4242,probe,null);
            Check(active==1,"CountActiveTurnsCore ignores and auto-closes stray subagent .turn (count=1)");
            Check(File.ReadAllText(straySubPath).Contains("\"Closed\":true"),"stray subagent .turn auto-closed by CountActiveTurnsCore");

            // Re-seed stray subagent .turn and start a fresh root2 -> peer-scan auto-closes subagent without marking root2 Shared.
            File.Delete(rootTurnPath);
            File.WriteAllText(straySubPath,"{\"Before\":null,\"Shared\":false,\"Waiting\":false,\"Closed\":false,\"StartStep\":0,\"ServerPid\":4242}");
            var r2Samples=new Queue<TurnUsage.Sample>(new[]{MakeTurnSample(4242,50m,reset5h,60m,resetW),MakeTurnSample(4242,48m,reset5h,59m,resetW)});
            Func<Guid,Quota.ConversationInfo> probe2=cid=>{
                if(cid==subRpcId)return new Quota.ConversationInfo{RunState=Quota.ConversationRunState.Running,IsSubagent=true,RootConversationId=rootId};
                return new Quota.ConversationInfo{RunState=Quota.ConversationRunState.Running,IsSubagent=false,RootConversationId=cid};
            };
            TurnUsage.ProcessHook(HookJson(root2Id,profileDir,"\"invocationNum\":0,\"initialNumSteps\":0"),false,turnsDir,profileDir,()=>r2Samples.Dequeue(),noLock,null,4242,null,null,probe2);
            Check(File.ReadAllText(straySubPath).Contains("\"Closed\":true"),"RecordCore peer-scan auto-closes stray subagent .turn");
            Check(!File.ReadAllText(System.IO.Path.Combine(turnsDir,root2Id.ToString("N")+".turn")).Contains("\"Shared\":true"),
                "stray subagent .turn does not poison new root conversation as Shared");

            // Stray subagent .turn also closed when subagent Stop arrives.
            File.WriteAllText(straySubPath,"{\"Before\":null,\"Shared\":false,\"Waiting\":false,\"Closed\":false,\"StartStep\":0,\"ServerPid\":4242}");
            TurnUsage.ProcessHook(HookJson(subRpcId,profileDir,"\"fullyIdle\":true"),true,turnsDir,profileDir,()=>MakeTurnSample(4242,48m,reset5h,59m,resetW),noLock,null,4242,null,null,probe2);
            Check(File.ReadAllText(straySubPath).Contains("\"Closed\":true"),"subagent Stop closes pre-existing stray .turn");

            // 4. Two genuinely independent root conversations STILL mark each other Shared/parallel.
            TurnUsage.ProcessHook(HookJson(rootId,profileDir,"\"invocationNum\":0,\"initialNumSteps\":25"),false,turnsDir,profileDir,()=>MakeTurnSample(4242,48m,reset5h,59m,resetW),noLock,null,4242,null,null,probe2);
            Check(File.ReadAllText(rootTurnPath).Contains("\"Shared\":true") &&
                  File.ReadAllText(System.IO.Path.Combine(turnsDir,root2Id.ToString("N")+".turn")).Contains("\"Shared\":true"),
                "two genuinely concurrent root conversations still mark both Shared");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestSecondAuditHardening(){
        // 1. All-zero or self parentConversationId must NOT falsely mark root conversations as subagents.
        Guid cid=Guid.NewGuid();
        var zeroParent=Quota.ParseConversationInfo(
            "{\"id\":\""+cid.ToString("D")+"\",\"metadata\":{\"parentConversationId\":\"00000000-0000-0000-0000-000000000000\",\"rootConversationId\":\""+cid.ToString("D")+"\"},\"state\":{\"runState\":\"RUN_STATE_RUNNING\"}}",
            cid);
        Check(!zeroParent.IsSubagent && zeroParent.RootConversationId==cid,
            "all-zero parentConversationId must not classify root conversation as subagent");
        var selfParent=Quota.ParseConversationInfo(
            "{\"id\":\""+cid.ToString("D")+"\",\"metadata\":{\"parentConversationId\":\""+cid.ToString("D")+"\",\"rootConversationId\":\""+cid.ToString("D")+"\"},\"state\":{\"runState\":\"RUN_STATE_RUNNING\"}}",
            cid);
        Check(!selfParent.IsSubagent,"self-referential parentConversationId must not classify as subagent");

        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-v07-audit2-"+Guid.NewGuid().ToString("N"));
        string turnsDir=System.IO.Path.Combine(dir,"turns");
        string profileDir=System.IO.Path.Combine(dir,"profile");
        Directory.CreateDirectory(turnsDir);
        Directory.CreateDirectory(profileDir);
        var toasts=new List<Tuple<string,string,bool,string>>();
        var prevToastSink=DesktopAlert.TestToastSink;
        DesktopAlert.TestToastSink=(t,b,s,tag)=>toasts.Add(Tuple.Create(t,b,s,tag));
        try{
            // Verify TurnUsage.IsMetaSubagent also ignores all-zero parentConversationId.
            string r5="2026-12-10T05:00:00Z",rw="2026-12-15T00:00:00Z";
            TurnUsage.ProcessHook(HookJson(cid,profileDir,"\"parentConversationId\":\"00000000-0000-0000-0000-000000000000\",\"invocationNum\":0"),
                false,turnsDir,profileDir,()=>MakeTurnSample(100,90m,r5,80m,rw),a=>a(),null,100);
            Check(File.Exists(System.IO.Path.Combine(turnsDir,cid.ToString("N")+".turn")),
                "all-zero parentConversationId in hook payload still tracks root conversation");

            using(var widget=new Widget(null,w=>null,System.IO.Path.Combine(dir,"appearance.txt"))){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var alerts=(AlertSettings)type.GetField("alerts",Private).GetValue(widget);
                var media=(MascotMedia)type.GetField("media",Private).GetValue(widget);
                var now=DateTimeOffset.UtcNow;

                // 2. Scope isolation: out-of-scope MCP/stale quota results must not overwrite latestQuotaGroups or trigger alerts.
                alerts.ShowAllModels=false;
                widget.SetSelectedModel("Claude Opus 5.5");
                widget.HandleQuotaGroups(MakeQuotaPair(0.80m,now.AddHours(2).ToString("o"),0.85m,now.AddDays(4).ToString("o")),false);
                Check(!media.IsLowWeekly,"Gemini-only baseline stays normal");
                widget.HandleQuotaGroups(MakeQuotaPair(0.80m,now.AddHours(2).ToString("o"),0.85m,now.AddDays(4).ToString("o"),true,0.05m,now.AddDays(4).ToString("o")),true);
                Check(!media.IsLowWeekly,"out-of-scope sourceIncludeAll=true must be ignored when ShowAllModels=false");

                // 3. Sequential background weekly resets merge into pendingWeeklyReset instead of overwriting.
                alerts.ShowAllModels=true;
                alerts.WeeklyResetAlert=true;
                alerts.RefillToast=false;
                widget.HandleQuotaGroups(MakeQuotaPair(0.50m,now.AddHours(2).ToString("o"),0.25m,now.AddDays(4).ToString("o"),true,0.30m,now.AddDays(4).ToString("o")),true);
                widget.HandleQuotaGroups(MakeQuotaPair(0.50m,now.AddHours(2).ToString("o"),1.0m,"",true,0.30m,now.AddDays(4).ToString("o")),true);
                widget.HandleQuotaGroups(MakeQuotaPair(0.50m,now.AddHours(2).ToString("o"),1.0m,"",true,1.0m,""),true);
                var pending=(List<RefillEvent>)type.GetField("pendingWeeklyReset",Private).GetValue(widget);
                Check(pending!=null && pending.Count==2,"sequential background weekly resets merge both Gemini and Claude into pendingWeeklyReset");

                // 4. Dynamic workingBadge re-clamping + instant ApprovalChanged badge/mini-peek sync.
                var dock=(EdgeDock)type.GetField("dock",Private).GetValue(widget);
                dock.Restore("Left",1.0);
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetField("placedZoom",Private).SetValue(widget,1.0);
                type.GetField("placedBoundsWidth",Private).SetValue(widget,140.0);
                type.GetField("placedMascotLocalX",Private).SetValue(widget,5.0);
                type.GetField("placedMascotLocalY",Private).SetValue(widget,10.0);
                type.GetField("placedMascotWidth",Private).SetValue(widget,130.0);
                var workingBadge=(Border)type.GetField("workingBadge",Private).GetValue(widget);
                var approvalPill=(Border)type.GetField("approvalBadgePill",Private).GetValue(widget);
                widget.SetActiveTurnCount(1);
                double singleLeft=Canvas.GetLeft(workingBadge);
                widget.SetActiveTurnCount(2);
                double multiLeft=Canvas.GetLeft(workingBadge);
                Check(singleLeft>80 && multiLeft<=38.5,
                    "expanding workingBadge from 1 to 2 tasks immediately re-clamps X inside layered bounds");
                type.GetMethod("ApprovalChanged",Private).Invoke(widget,new object[]{true});
                Check(approvalPill.Visibility==Visibility.Visible,
                    "ApprovalChanged(true) immediately reveals approvalBadgePill");
                type.GetMethod("ApprovalChanged",Private).Invoke(widget,new object[]{false});
                Check(approvalPill.Visibility==Visibility.Collapsed,
                    "ApprovalChanged(false) immediately hides approvalBadgePill");
            }
        }finally{
            DesktopAlert.TestToastSink=prevToastSink;
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestMicroAnimationsAndDoze(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-micro-anim-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            // 1. AlertSettings.MicroAnim default & persistence
            string cfg=System.IO.Path.Combine(dir,"alerts.txt");
            var def=AlertSettings.Load(cfg);
            Check(def.MicroAnim,"MicroAnim defaults to true");
            def.MicroAnim=false;
            def.Save(cfg);
            var reloaded=AlertSettings.Load(cfg);
            Check(!reloaded.MicroAnim,"MicroAnim=false persists and reloads cleanly");

            // 2. MascotMedia doze image loading & expression priority (pressed > lowWeekly > blink/doze > idle)
            using(var widget=new Widget(null,w=>null,System.IO.Path.Combine(dir,"appearance.txt"))){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var media=(MascotMedia)type.GetField("media",Private).GetValue(widget);
                var portrait=(Image)type.GetField("portrait",Private).GetValue(widget);
                var alerts=(AlertSettings)type.GetField("alerts",Private).GetValue(widget);
                var zzzOverlay=(Canvas)type.GetField("zzzOverlay",Private).GetValue(widget);

                var idleSrc=portrait.Source;
                Check(media.HasDozeImage(),"Gemini .doze.png loads cleanly");
                media.SetDozing(true);
                var dozeSrc=portrait.Source;
                Check(!ReferenceEquals(dozeSrc,idleSrc),"SetDozing(true) swaps portrait to sleeping sprite");

                // Low weekly derp expression overrides dozing so warning is never hidden
                media.SetLowWeekly(true);
                Check(!ReferenceEquals(portrait.Source,dozeSrc),"low weekly expression takes priority over dozing");
                media.SetLowWeekly(false);
                Check(ReferenceEquals(portrait.Source,dozeSrc),"clearing low weekly restores dozing sprite");

                // Pressed overrides dozing
                media.SetPressed(true);
                Check(!ReferenceEquals(portrait.Source,dozeSrc),"pressed expression takes priority over dozing");
                media.SetPressed(false);
                media.SetDozing(false);
                Check(ReferenceEquals(portrait.Source,idleSrc),"SetDozing(false) restores idle sprite");

                // Dedicated ear-still .blink.png loads for Gemini and is distinct from both idle and drooped-ear doze
                Check(media.HasBlinkImage(),"Gemini dedicated .blink.png loads cleanly");
                media.SetBlinking(true);
                var blinkSrc=portrait.Source;
                Check(!ReferenceEquals(blinkSrc,idleSrc) && !ReferenceEquals(blinkSrc,dozeSrc),
                    "SetBlinking(true) uses dedicated ear-still .blink.png rather than drooped-ear .doze.png");
                media.SetBlinking(false);
                Check(ReferenceEquals(portrait.Source,idleSrc),"SetBlinking(false) restores idle sprite");

                // Verify Carbon, Argon, Hydrogen, Claude娘 .doze.png assets also load
                foreach(string model in new[]{"Carbon","Argon","Hydrogen","Claude娘"}){
                    media.Select(model,model);
                    Check(media.HasDozeImage(),model+" .doze.png loads cleanly");
                }
                // Verify switching to any Claude model automatically selects Claude娘 with all 4 expressions
                media.Select("Claude Sonnet 4.5",null);
                var claudeIdle=portrait.Source;
                Check(!ReferenceEquals(claudeIdle,idleSrc),"Claude Sonnet 4.5 automatically switches to Claude娘 idle sprite");
                media.SetPressed(true);
                var claudePressed=portrait.Source;
                Check(!ReferenceEquals(claudePressed,claudeIdle),"Claude娘 loads .pressed.png");
                media.SetPressed(false);
                media.SetLowWeekly(true);
                var claudeLow=portrait.Source;
                Check(!ReferenceEquals(claudeLow,claudeIdle) && !ReferenceEquals(claudeLow,claudePressed),"Claude娘 loads .low.png");
                media.SetLowWeekly(false);
                media.SetDozing(true);
                var claudeDoze=portrait.Source;
                Check(!ReferenceEquals(claudeDoze,claudeIdle) && !ReferenceEquals(claudeDoze,claudeLow),"Claude娘 loads .doze.png");
                media.SetDozing(false);
                media.Select(null,"Gemini");

                // 3. 10-minute idle enters dozing visual + Zzz, NoteActivity wakes cleanly, MicroAnim=false stops it
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetField("placedZoom",Private).SetValue(widget,1.0);
                type.GetField("placedBoundsWidth",Private).SetValue(widget,180.0);
                type.GetField("placedMascotLocalX",Private).SetValue(widget,20.0);
                type.GetField("placedMascotLocalY",Private).SetValue(widget,30.0);
                type.GetField("placedMascotWidth",Private).SetValue(widget,130.0);
                alerts.MicroAnim=true;
                widget.NoteActivity(false);
                var lastAct=(TimeSpan)type.GetField("lastActivityAt",Private).GetValue(widget);

                widget.StepMicroAnimations(lastAct+TimeSpan.FromMinutes(4));
                Check(!widget.IsDozingVisual && !media.IsDozing,"does not doze before 5-minute idle timeout");

                widget.StepMicroAnimations(lastAct+Widget.DozeIdleTimeout);
                Check(widget.IsDozingVisual && media.IsDozing && zzzOverlay.Visibility==Visibility.Visible,
                    "enters dozing visual with Zzz after 5 minutes idle");

                widget.NoteActivity(false);
                Check(!widget.IsDozingVisual && !media.IsDozing && zzzOverlay.Visibility==Visibility.Collapsed,
                    "NoteActivity immediately wakes mascot and hides Zzz");

                widget.StepMicroAnimations(lastAct+Widget.DozeIdleTimeout+TimeSpan.FromMinutes(15));
                Check(widget.IsDozingVisual,"re-enters dozing after prolonged idle");
                alerts.MicroAnim=false;
                widget.StepMicroAnimations(lastAct+Widget.DozeIdleTimeout+TimeSpan.FromMinutes(16));
                Check(!widget.IsDozingVisual && !media.IsDozing && zzzOverlay.Visibility==Visibility.Collapsed,
                    "disabling MicroAnim immediately stops dozing and hides Zzz");
            }
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestAnimatedPatrolSkin(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-patrol-skin-"+Guid.NewGuid().ToString("N"));
        string skinsDir=System.IO.Path.Combine(dir,"skins");
        string packDir=System.IO.Path.Combine(skinsDir,"fam-test");
        Directory.CreateDirectory(packDir);
        try{
            // Create 3-frame horizontal sprite sheet (180x60 -> 3 cells of 60x60) with distinct colors per frame
            WriteSpriteSheet(System.IO.Path.Combine(packDir,"idle.png"),60,60,new[]{
                Color.FromRgb(235,110,145),Color.FromRgb(220,95,130),Color.FromRgb(205,80,115)
            });
            WriteSpriteSheet(System.IO.Path.Combine(packDir,"low.png"),50,60,new[]{
                Color.FromRgb(160,80,100),Color.FromRgb(145,70,90),Color.FromRgb(130,60,80)
            });
            WriteSpriteSheet(System.IO.Path.Combine(packDir,"working.png"),54,60,new[]{
                Color.FromRgb(250,150,180),Color.FromRgb(240,140,170),Color.FromRgb(230,130,160),Color.FromRgb(220,120,150)
            });
            WriteSpriteSheet(System.IO.Path.Combine(packDir,"show_dance.png"),90,60,new[]{
                Color.FromRgb(255,120,170),Color.FromRgb(255,100,150),Color.FromRgb(255,80,130)
            });
            File.WriteAllText(System.IO.Path.Combine(packDir,"skin.json"),
                "{\"name\":\"梵醺儿测试\",\"idle\":\"idle.png\",\"frames\":3,\"fps\":12,\"working\":\"working.png\",\"workingFrames\":4,\"workingFps\":8,\"low\":\"low.png\",\"lowFrames\":3,\"patrol\":true,\"patrolSpeed\":80,\"facesLeft\":true,\"shows\":[{\"id\":\"dance\",\"name\":\"醉酒摇摆舞\",\"file\":\"show_dance.png\",\"frames\":3,\"fps\":12,\"scale\":1.7,\"hitboxInset\":0.14},{\"id\":\"DANCE\",\"name\":\"重复ID\",\"file\":\"show_dance.png\",\"frames\":3,\"fps\":12}]}",
                new System.Text.UTF8Encoding(false));

            var loaded=CustomSkins.LoadAll(skinsDir);
            Check(loaded.Count==1 && loaded[0].Patrol && loaded[0].IdleFrames==3 && loaded[0].WorkingFrames==4 && loaded[0].WorkingFps==8 && loaded[0].LowFrames==3 && loaded[0].FacesLeft && loaded[0].Shows!=null && loaded[0].Shows.Count==1 && Math.Abs(loaded[0].Shows[0].Scale-1.7)<0.001 && Math.Abs(loaded[0].Shows[0].HitboxInset-0.14)<0.001,
                "CustomSkins.LoadAll parses animated patrol skin.json fields, deduplicates show IDs, and parses show scale & hitboxInset");
            var materialized=CustomSkins.LoadSpriteFrames(loaded[0].IdlePath,loaded[0].IdleFrames);
            var matBmp=materialized!=null && materialized.Length==3?materialized[0] as BitmapSource:null;
            Check(matBmp!=null && matBmp.IsFrozen && !(matBmp is CroppedBitmap) && !(matBmp is TransformedBitmap) && Math.Abs(matBmp.DpiX-96)<0.1,
                "LoadSpriteFrames materializes flat 96-DPI frozen bitmaps so raw strip is eligible for GC");
            Check(CustomSkins.BuildThumbnailFromPath(loaded[0].IdlePath,loaded[0].IdleFrames)!=null,
                "BuildThumbnailFromPath slices frame 0 cleanly for multi-frame sprite sheet");

            using(var widget=new Widget(null,w=>null,System.IO.Path.Combine(dir,"appearance.txt"))){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var media=(MascotMedia)type.GetField("media",Private).GetValue(widget);
                var portrait=(Image)type.GetField("portrait",Private).GetValue(widget);
                var patrolPause=(MenuItem)type.GetField("patrolPauseItem",Private).GetValue(widget);
                var patrolSpeed=(MenuItem)type.GetField("patrolSpeedMenu",Private).GetValue(widget);
                var miniPeek=(MenuItem)type.GetField("miniPeekItem",Private).GetValue(widget);

                media.ReloadCustomSkins(skinsDir);
                type.GetMethod("ApplyAppearance",Private).Invoke(widget,new object[]{loaded[0].Key});
                Check(media.IsPatrolSkin && media.HasSpriteAnimation && media.SpriteAnimationFps==12,
                    "selecting patrol skin activates patrol and 12fps sprite animation");
                Check(portrait.CacheMode==null,
                    "animated sprite skin disables BitmapCache to avoid 24fps offscreen render-target churn");
                var sizeMenu=(ContextMenu)type.GetField("sizeMenu",Private).GetValue(widget);
                Check(patrolSpeed.Items.Contains(patrolPause) && !sizeMenu.Items.Contains(patrolPause),
                    "patrolPauseItem is nested inside patrolSpeedMenu instead of top-level context menu");
                Check(patrolSpeed.Visibility==Visibility.Visible && miniPeek.Visibility==Visibility.Collapsed,
                    "patrol context menu controls appear and miniPeek hides when patrol skin is active");
                patrolPause.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check((bool)type.GetField("patrolPaused",Private).GetValue(widget) && patrolPause.IsChecked,
                    "clicking nested 暂停巡逻 pauses patrol");
                var fastItem=(MenuItem)patrolSpeed.Items[4];
                fastItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(!(bool)type.GetField("patrolPaused",Private).GetValue(widget) && !patrolPause.IsChecked && fastItem.IsChecked,
                    "clicking a patrol speed while paused resumes patrol and checks selected speed");
                ((MenuItem)patrolSpeed.Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

                var f0=portrait.Source;
                media.AdvanceSpriteFrame();
                var f1=portrait.Source;
                Check(!ReferenceEquals(f0,f1),"AdvanceSpriteFrame cycles sprite frames");

                media.SetLowWeekly(true);
                var low0=portrait.Source;
                Check(!ReferenceEquals(low0,f0) && !ReferenceEquals(low0,f1),"low weekly switches patrol skin to low.png frames");
                media.SetLowWeekly(false);

                // Working state switches to working.png frames at workingFps=8, and restores idle frames at 12fps on completion
                widget.SetActiveTurnCount(1);
                var work0=portrait.Source;
                Check(media.IsWorking && media.HasWorkingSprite && media.SpriteAnimationFps==8 &&
                    !ReferenceEquals(work0,f0) && !ReferenceEquals(work0,low0),
                    "active agent turn switches patrol skin to working.png at workingFps");
                media.AdvanceSpriteFrame();
                Check(!ReferenceEquals(portrait.Source,work0),"AdvanceSpriteFrame cycles working.png frames");
                widget.SetActiveTurnCount(0);
                Check(!media.IsWorking && media.SpriteAnimationFps==12 && ReferenceEquals(portrait.Source,f0),
                    "ending agent turn restores idle patrol frames and 12fps");

                var showMenu=(MenuItem)type.GetField("showAnimMenu",Private).GetValue(widget);
                var workBadge=(Border)type.GetField("workingBadge",Private).GetValue(widget);
                Check(showMenu.Visibility==Visibility.Visible,"showAnimMenu appears when skin defines showcase animations");
                widget.ChooseShowAnimation("dance");
                var show0=portrait.Source;
                Check(media.IsPlayingShow && media.ActiveShowId=="dance" && !ReferenceEquals(show0,f0) &&
                      Math.Abs(media.ActiveShowScale-1.7)<0.001 && Math.Abs(media.ActiveShowAspect-1.5)<0.01 &&
                      Math.Abs(media.ActiveShowHitboxInset-0.14)<0.001,
                    "ChooseShowAnimation activates continuous scaled showcase loop with true aspect ratio and hitboxInset");

                // End-to-end real HwndSource + Place(true) test:
                // 1) Center position: full uncropped artwork overflows unclipped past inner button hitbox, outer strip is click-through.
                // 2) Far-right edge: inner hitbox reaches right up to host border while overflowing hair clips cleanly to host rect.
                var hostWin=new Window{Width=800,Height=600,Left=-32000,Top=-32000,WindowStyle=WindowStyle.None,ShowInTaskbar=false,ShowActivated=false};
                hostWin.Show();
                try{
                    var hostHwnd=new System.Windows.Interop.WindowInteropHelper(hostWin).Handle;
                    var btn=(Button)type.GetField("button",Private).GetValue(widget);
                    var lay=(Canvas)type.GetField("layout",Private).GetValue(widget);
                    var dockRef=(EdgeDock)type.GetField("dock",Private).GetValue(widget);
                    widget.Attach(hostHwnd);
                    dockRef.Restore("Bottom",0.5);
                    type.GetMethod("Place",Private).Invoke(widget,new object[]{true});
                    widget.UpdateLayout();
                    double expectedVisualH=128*1.7;
                    double expectedVisualW=expectedVisualH*1.5;
                    double expectedInset=expectedVisualW*0.14;
                    double expectedHitW=expectedVisualW-2*expectedInset;
                    Check(Math.Abs(btn.Width-expectedHitW)<0.5 && Math.Abs(portrait.Width-expectedVisualW)<0.5 && Math.Abs(portrait.Margin.Left+expectedInset)<0.5,
                        "Place(true) sets inner button hitbox width while keeping full uncropped portrait width via negative margin");
                    double btnLeft=Canvas.GetLeft(btn),btnTop=Canvas.GetTop(btn);
                    var hitOuter=lay.InputHitTest(new Point(btnLeft-expectedInset*0.5,btnTop+expectedVisualH*0.5));
                    var hitInner=lay.InputHitTest(new Point(btnLeft+expectedHitW*0.5,btnTop+expectedVisualH*0.5)) as DependencyObject;
                    Check(hitOuter==null && hitInner!=null && btn.IsAncestorOf(hitInner),
                        "hitboxInset makes outer overflowing artwork click-through while inner arm-reach box stays clickable");
                    var pBounds=portrait.TransformToAncestor(lay).TransformBounds(new Rect(0,0,portrait.ActualWidth,portrait.ActualHeight));
                    Check(pBounds.Left<btnLeft-expectedInset*0.8 && pBounds.Right>btnLeft+expectedHitW+expectedInset*0.8,
                        string.Format("portrait visual bounds overflow symmetrically past button hitbox (pBounds={0}, btnLeft={1}, hitW={2})",pBounds,btnLeft,expectedHitW));
                    var rtb=new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(lay.ActualWidth)),Math.Max(1,(int)Math.Ceiling(lay.ActualHeight)),96,96,PixelFormats.Pbgra32);
                    rtb.Render(lay);
                    byte[] outerPx=new byte[4];
                    // Sample 8px outside the left button hitbox (solidly inside the overflowing artwork strip, > 8/90*visW ink edge)
                    int sampleX=Math.Max(0,(int)Math.Round(btnLeft-8));
                    int sampleY=Math.Max(0,(int)Math.Round(btnTop+expectedVisualH*0.5));
                    rtb.CopyPixels(new Int32Rect(sampleX,sampleY,1,1),outerPx,4,0);
                    Check(outerPx[3]>200,
                        string.Format("full animation renders unclipped past button hitbox into the outer overflow area (alpha={0} at {1},{2}, pBounds={3}, lay={4}x{5})",
                            outerPx[3],sampleX,sampleY,pBounds,lay.ActualWidth,lay.ActualHeight));

                    // Dragged/docked all the way to right edge: inner hitbox sits 8px from host right border, HWND clips overflow strictly to client width
                    dockRef.Restore("Bottom",1.0);
                    type.GetMethod("Place",Private).Invoke(widget,new object[]{true});
                    var atRight=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                    var clientSz=(Size)type.GetField("placedClient",Private).GetValue(widget);
                    double boundsW=(double)type.GetField("placedBoundsWidth",Private).GetValue(widget);
                    double mascotLocalX=(double)type.GetField("placedMascotLocalX",Private).GetValue(widget);
                    Check(Math.Abs((atRight.X+btn.Width)-(clientSz.Width-8.0))<0.5,
                        "right-edge position lets inner hitbox reach 8px from host border while outer hair overflows edge");
                    Check((atRight.X-mascotLocalX)+boundsW<=clientSz.Width+0.5,
                        "layered HWND bounds stay clipped strictly inside host client rect so overflow past edge is hidden");
                }finally{
                    type.GetMethod("HideChild",Private).Invoke(widget,null);
                    var surf=(System.Windows.Interop.HwndSource)type.GetField("surface",Private).GetValue(widget);
                    if(surf!=null)surf.Dispose();
                    hostWin.Close();
                }

                media.SetPressed(true);
                Check(ReferenceEquals(portrait.Source,show0),"pressing showcase skin without pressed.png keeps showcase frame without flashing idle");
                media.SetPressed(false);
                // Showcase loop pauses patrol in place until turned off, and does not show fake working badge when idle
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetMethod("UpdateBreathingVisual",Private).Invoke(widget,null);
                Check(workBadge.Visibility==Visibility.Collapsed,"idle showcase loop does not display working badge");
                type.GetField("placedClient",Private).SetValue(widget,new Size(800,600));
                type.GetField("placedZoom",Private).SetValue(widget,1.0);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(400,472));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.1);
                Check(Math.Abs(((Point)type.GetField("mascotAt",Private).GetValue(widget)).X-400)<0.01,
                    "active showcase animation pauses horizontal patrol in place");
                widget.ChooseShowAnimation(null);
                Check(!media.IsPlayingShow && Math.Abs(media.ActiveShowScale-1.0)<0.001 && media.ActiveShowAspect==0 && media.ActiveShowHitboxInset==0 && ReferenceEquals(portrait.Source,f0),
                    "ChooseShowAnimation(null) stops showcase and restores normal patrol sprite, 1.0 scale and 0 hitboxInset");

                // Patrol movement along bottom edge, instant brake on expanded bubble, edge turnaround
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetField("placedClient",Private).SetValue(widget,new Size(800,600));
                type.GetField("placedZoom",Private).SetValue(widget,1.0);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(400,472));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                type.GetField("patrolDir",Private).SetValue(widget,-1);
                widget.StepPatrol(0.1);
                var posAfter=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                Check(posAfter.X<395 && Math.Abs(posAfter.Y-472)<0.5,"StepPatrol glides horizontally along bottom edge with zero vertical bounce");

                // Brake immediately when quota bubble is expanded
                type.GetField("expanded",Private).SetValue(widget,true);
                widget.StepPatrol(0.1);
                var posBraked=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                Check(Math.Abs(posBraked.X-posAfter.X)<0.01,"expanding quota bubble brakes patrol immediately");
                type.GetField("expanded",Private).SetValue(widget,false);

                // Edge turnaround flips patrolDir from -1 to +1
                type.GetField("mascotAt",Private).SetValue(widget,new Point(10,472));
                widget.StepPatrol(0.2);
                Check((int)type.GetField("patrolDir",Private).GetValue(widget)==1,"hitting left edge reverses patrolDir to +1");

                // Settings dock edge toggle attaches patrol skin to requested wall (4-edge support)
                type.GetMethod("SetDockEdgeFromSettings",Private).Invoke(widget,new object[]{true});
                var dockObj=(EdgeDock)type.GetField("dock",Private).GetValue(widget);
                var edgeRot=(RotateTransform)type.GetField("patrolEdgeRotate",Private).GetValue(widget);
                Check(dockObj.EdgeName=="Left" && Math.Abs(edgeRot.Angle-90.0)<0.01,
                    "SetDockEdgeFromSettings attaches patrol skin to Left wall rotated +90 deg");

                // Switching from patrol custom skin to Gemini while in crawler mode stays in built-in crawler mode
                type.GetMethod("ApplyAppearance",Private).Invoke(widget,new object[]{"Gemini"});
                Check(media.IsPatrolSkin && media.SpriteAnimationFps==12 && showMenu.Visibility==Visibility.Collapsed,
                    "selecting Gemini in crawler mode switches to built-in 12fps Gemini crawler");

                // Switching form back to good-girl disables patrol mode, restores miniPeek, BitmapCache, and resets wall rotation
                widget.SwitchForm(false);
                var edgeShift=(TranslateTransform)type.GetField("patrolEdgeShift",Private).GetValue(widget);
                Check(!media.IsPatrolSkin && portrait.CacheMode!=null && patrolSpeed.Visibility==Visibility.Collapsed &&
                      miniPeek.Visibility==Visibility.Visible && Math.Abs(edgeRot.Angle)<0.01 &&
                      Math.Abs(edgeShift.X)<0.01 && Math.Abs(edgeShift.Y)<0.01,
                    "switching back to good-girl form disables patrol mode, restores BitmapCache/miniPeek, and clears wall transform");
            }
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestCrawlerFormSwitch(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-form-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            // Verify AlertSettings.CrawlerMode persistence round-trip
            string alertsFile=System.IO.Path.Combine(dir,"alerts.txt");
            var aOut=new AlertSettings{CrawlerMode=true};
            aOut.Save(alertsFile);
            var aIn=AlertSettings.Load(alertsFile);
            Check(aIn.CrawlerMode,"AlertSettings persists crawlerMode=1");
            aOut.CrawlerMode=false;
            aOut.Save(alertsFile);
            Check(!AlertSettings.Load(alertsFile).CrawlerMode,"AlertSettings persists crawlerMode=0");

            // Create both a patrol skin (Fam-like) and a static good-girl custom skin
            string skinsDir=System.IO.Path.Combine(dir,"skins");
            string famDir=System.IO.Path.Combine(skinsDir,"fam-crawler");
            Directory.CreateDirectory(famDir);
            WriteSpriteSheet(System.IO.Path.Combine(famDir,"idle.png"),64,48,new[]{Colors.HotPink,Colors.DeepPink,Colors.Pink});
            File.WriteAllText(System.IO.Path.Combine(famDir,"skin.json"),
                "{\"name\":\"梵醺儿\",\"idle\":\"idle.png\",\"frames\":3,\"fps\":12,\"patrol\":true,\"facesLeft\":true}",
                new System.Text.UTF8Encoding(false));

            string staticDir=System.IO.Path.Combine(skinsDir,"my-static");
            Directory.CreateDirectory(staticDir);
            WriteSpriteSheet(System.IO.Path.Combine(staticDir,"idle.png"),64,64,new[]{Colors.SkyBlue});
            File.WriteAllText(System.IO.Path.Combine(staticDir,"skin.json"),
                "{\"name\":\"普通静态皮\",\"idle\":\"idle.png\",\"frames\":1,\"patrol\":false}",
                new System.Text.UTF8Encoding(false));

            string appearancePath=System.IO.Path.Combine(dir,"appearance.txt");
            using(var widget=new Widget("Local\\QBFormTest_"+Guid.NewGuid().ToString("N"),h=>null,appearancePath)){
                var type=typeof(Widget);
                var sizeMenu=(ContextMenu)type.GetField("sizeMenu",Private).GetValue(widget);
                var formMenu=(MenuItem)type.GetField("formMenu",Private).GetValue(widget);
                var appearanceMenu=(MenuItem)type.GetField("appearanceMenu",Private).GetValue(widget);
                var media=(MascotMedia)type.GetField("media",Private).GetValue(widget);
                var portrait=(Image)type.GetField("portrait",Private).GetValue(widget);

                // Top item of context menu MUST be 切换形态 with 好女孩 & ！？区区？！
                Check(ReferenceEquals(sizeMenu.Items[0],formMenu),"切换形态 is the very first item in the right-click context menu");
                Check(formMenu.Items.Count==2 && (string)((MenuItem)formMenu.Items[0]).Header=="好女孩" && (string)((MenuItem)formMenu.Items[1]).Header=="！？区区？！",
                    "切换形态 contains 好女孩 and ！？区区？！");

                // Bundled assets\skins\fam-crawler loads automatically when user skinsDir is empty,
                // and is cleanly overridden without duplication when user skinsDir provides same ID.
                media.ReloadCustomSkins(null);
                var bundledFam=media.CustomSkinList.FirstOrDefault(s=>s.Id=="fam-crawler");
                Check(bundledFam!=null && bundledFam.IsBundled && bundledFam.Name=="梵醺儿" && bundledFam.Patrol && bundledFam.Shows.Count==2,
                    "bundled assets\\skins\\fam-crawler loads automatically with IsBundled=true and 2 shows");

                media.ReloadCustomSkins(skinsDir);
                Check(media.CustomSkinList.Count(s=>s.Id=="fam-crawler")==1 && !media.CustomSkinList.Single(s=>s.Id=="fam-crawler").IsBundled,
                    "user skinsDir fam-crawler cleanly overrides bundled pack without duplicate entries");
                type.GetMethod("RebuildAppearanceMenu",Private).Invoke(widget,null);

                Func<List<string>> menuHeaders=()=>{
                    var list=new List<string>();
                    foreach(var entry in appearanceMenu.Items){
                        var mi=entry as MenuItem;
                        if(mi!=null)list.Add((string)mi.Header);
                    }
                    return list;
                };

                // Good-girl form shows original catgirls + Claude娘 + static custom skin, hides patrol Fam skin
                var goodHeaders=menuHeaders();
                Check(goodHeaders.Contains("Gemini") && goodHeaders.Contains("Claude娘") && goodHeaders.Contains("普通静态皮"),
                    "good-girl form lists original catgirls, Claude娘, and static custom skin");
                Check(!goodHeaders.Contains("梵醺儿"),"good-girl form hides patrol Fam skin");

                // Switch to crawler form: shows only Gemini built-in crawler + Fam, hides Hydrogen/Carbon/Argon/Claude娘 and static custom skin
                widget.SwitchForm(true);
                var crawlerHeaders=menuHeaders();
                Check(crawlerHeaders.Contains("跟随模型") && crawlerHeaders.Contains("Gemini") && crawlerHeaders.Contains("梵醺儿"),
                    "crawler form lists Gemini crawler and Fam");
                Check(!crawlerHeaders.Contains("Hydrogen") && !crawlerHeaders.Contains("Carbon") && !crawlerHeaders.Contains("Argon") &&
                      !crawlerHeaders.Contains("Claude娘") && !crawlerHeaders.Contains("普通静态皮"),
                    "crawler form hides shelved catgirl crawlers, Claude娘, and static non-patrol skins");

                // Verify all models load Gemini's 3-frame 12fps left-facing patrol crawler cleanly and advance frames
                ImageSource gemCrawler0=null;
                foreach(string model in new[]{"Gemini","Hydrogen","Carbon","Argon","Claude"}){
                    widget.SetSelectedModel(model);
                    Check(media.IsPatrolSkin && media.PatrolFacesLeft && media.SpriteAnimationFps==12 && media.HasSpriteAnimation,
                        model+" in crawler mode uses 12fps left-facing Gemini crawler patrol");
                    var s0=portrait.Source;
                    Check(s0!=null,model+" crawler loads artwork");
                    if(gemCrawler0==null)gemCrawler0=s0;
                    media.AdvanceSpriteFrame();
                    Check(!ReferenceEquals(s0,portrait.Source),model+" crawler advances across distinct frames");
                }

                // Switching Gemini (crawler) -> good-girl preserves Gemini in good-girl form
                type.GetMethod("ChooseAppearance",Private).Invoke(widget,new object[]{"Gemini"});
                Check(media.IsPatrolSkin,"pinned Gemini in crawler mode is patrol");
                widget.SwitchForm(false);
                Check(!media.IsPatrolSkin && (string)type.GetField("pinnedName",Private).GetValue(widget)=="Gemini",
                    "switching from Gemini crawler to good-girl preserves Gemini");

                // Selecting Argon in good-girl -> switching to crawler resets cleanly to auto (Gemini crawler)
                type.GetMethod("ChooseAppearance",Private).Invoke(widget,new object[]{"Argon"});
                Check(!media.IsPatrolSkin,"pinned Argon in good-girl mode is static");
                widget.SwitchForm(true);
                Check(media.IsPatrolSkin && type.GetField("pinnedName",Private).GetValue(widget)==null,
                    "switching from Argon good-girl to crawler resets to Gemini crawler");

                // Selecting Fam -> switching to good-girl resets cleanly to 跟随模型 (null) in good-girl form,
                // and switching back to crawler reuses cached custom skin thumbnail (zero redundant disk decode)
                Func<ImageSource> findFamIcon=()=>{
                    foreach(var entry in appearanceMenu.Items){
                        var mi=entry as MenuItem;
                        if(mi!=null && Equals(mi.Header,"梵醺儿")){
                            var img=mi.Icon as Image;
                            if(img!=null)return img.Source;
                        }
                    }
                    return null;
                };
                var famThumbBefore=findFamIcon();
                Check(famThumbBefore!=null,"custom skin menu thumbnail is created and cached");
                type.GetMethod("ChooseAppearance",Private).Invoke(widget,new object[]{"custom:fam-crawler"});
                Check(media.IsPatrolSkin,"Fam patrol active in crawler mode");
                widget.SwitchForm(false);
                Check(!media.IsPatrolSkin && type.GetField("pinnedName",Private).GetValue(widget)==null,
                    "switching from Fam to good-girl returns to original auto-model catgirl");
                widget.SwitchForm(true);
                Check(ReferenceEquals(famThumbBefore,findFamIcon()),
                    "toggling forms reuses cached custom skin thumbnail without re-decoding PNG from disk");
                widget.SwitchForm(false);
            }
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void WriteSpriteSheet(string path,int cellW,int cellH,Color[] colors){
        int w=cellW*colors.Length,h=cellH;
        byte[] px=new byte[w*h*4];
        for(int i=0;i<colors.Length;i++){
            var c=colors[i];
            for(int y=8;y<h-4;y++){
                for(int x=8;x<cellW-8;x++){
                    int o=(y*w+(i*cellW+x))*4;
                    px[o]=c.B;px[o+1]=c.G;px[o+2]=c.R;px[o+3]=255;
                }
            }
        }
        var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,px,w*4);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var fs=File.Create(path))enc.Save(fs);
    }

    static void TestCrawlerFourEdgePatrol(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-4edge-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            string appearancePath=System.IO.Path.Combine(dir,"appearance.txt");
            using(var widget=new Widget("Local\\QB4EdgeTest_"+Guid.NewGuid().ToString("N"),h=>null,appearancePath)){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var media=(MascotMedia)type.GetField("media",Private).GetValue(widget);
                var dock=(EdgeDock)type.GetField("dock",Private).GetValue(widget);
                var portrait=(Image)type.GetField("portrait",Private).GetValue(widget);
                var btn=(Button)type.GetField("button",Private).GetValue(widget);
                var lay=(Canvas)type.GetField("layout",Private).GetValue(widget);
                var facing=(ScaleTransform)type.GetField("portraitFacing",Private).GetValue(widget);
                var edgeRot=(RotateTransform)type.GetField("patrolEdgeRotate",Private).GetValue(widget);
                var edgeShift=(TranslateTransform)type.GetField("patrolEdgeShift",Private).GetValue(widget);
                var patrolEdgeMenu=(MenuItem)type.GetField("patrolEdgeMenu",Private).GetValue(widget);
                var patrolFacingMethod=type.GetMethod("PatrolFacingScale",Private);

                // Good-girl mode hides patrolEdgeMenu and leaves wall transform identity
                Check(patrolEdgeMenu.Visibility==Visibility.Collapsed && Math.Abs(edgeRot.Angle)<0.01,
                    "patrolEdgeMenu hidden and wall transform identity in good-girl mode");

                // Switch to built-in Gemini crawler mode
                widget.SwitchForm(true);
                Check(media.IsPatrolSkin && media.PatrolFacesLeft && patrolEdgeMenu.Visibility==Visibility.Visible && patrolEdgeMenu.Items.Count==6,
                    "crawler mode reveals 附着边缘 submenu with nested perimeter loop + separator + 4 edges");

                // 1) SnapToEdge snaps to all 4 walls with exact wall rotation
                var travel=new Rect(8,8,654,456);
                widget.SnapToEdge(new Point(320,8),travel);
                Check(dock.EdgeName=="Top" && Math.Abs(edgeRot.Angle-180.0)<0.01,"SnapToEdge top attaches to Top (180 deg)");
                widget.SnapToEdge(new Point(8,220),travel);
                Check(dock.EdgeName=="Left" && Math.Abs(edgeRot.Angle-90.0)<0.01,"SnapToEdge left attaches to Left (+90 deg)");
                widget.SnapToEdge(new Point(662,220),travel);
                Check(dock.EdgeName=="Right" && Math.Abs(edgeRot.Angle+90.0)<0.01,"SnapToEdge right attaches to Right (-90 deg)");
                widget.SnapToEdge(new Point(320,464),travel);
                Check(dock.EdgeName=="Bottom" && Math.Abs(edgeRot.Angle)<0.01,"SnapToEdge bottom attaches to Bottom (0 deg)");

                // 2) Verify all 8 edge x direction combinations for PatrolFacingScale (left-facing sprite)
                var expectedFacing=new[]{
                    Tuple.Create("Bottom",-1, 1.0),Tuple.Create("Bottom", 1,-1.0),
                    Tuple.Create("Top",   -1,-1.0),Tuple.Create("Top",    1, 1.0),
                    Tuple.Create("Left",  -1, 1.0),Tuple.Create("Left",   1,-1.0),
                    Tuple.Create("Right", -1,-1.0),Tuple.Create("Right",  1, 1.0)
                };
                foreach(var c in expectedFacing){
                    dock.Restore(c.Item1,0.5);
                    type.GetField("patrolDir",Private).SetValue(widget,c.Item2);
                    double actual=(double)patrolFacingMethod.Invoke(widget,null);
                    Check(Math.Abs(actual-c.Item3)<0.001,
                        string.Format("PatrolFacingScale({0}, dir={1}) expected {2} got {3}",c.Item1,c.Item2,c.Item3,actual));
                }

                // 3) Verify StepPatrol horizontal crawling on Top and vertical crawling on Left & Right with turnaround
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetField("placedClient",Private).SetValue(widget,new Size(800,600));
                type.GetField("placedZoom",Private).SetValue(widget,1.0);
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);

                // Top edge horizontal crawl + left corner turnaround
                dock.Restore("Top",0.5);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(340,0));
                type.GetField("patrolDir",Private).SetValue(widget,-1);
                widget.StepPatrol(0.1);
                var topPos=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                Check(dock.EdgeName=="Top" && topPos.X<339 && Math.Abs(topPos.Y)<0.01,
                    "StepPatrol on Top moves horizontally flush at Y=0");
                type.GetField("mascotAt",Private).SetValue(widget,new Point(9,0));
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Top" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1 && Math.Abs(facing.ScaleX-1.0)<0.01,
                    "StepPatrol on Top reverses at left end and flips facing to +1");

                // Left edge vertical crawl + top/bottom turnaround
                dock.Restore("Left",0.5);
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(0,240));
                type.GetField("patrolDir",Private).SetValue(widget,-1);
                widget.StepPatrol(0.1);
                var leftPos=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                Check(dock.EdgeName=="Left" && Math.Abs(leftPos.X)<0.01 && leftPos.Y<239,
                    "StepPatrol on Left moves vertically up flush at X=0");
                type.GetField("mascotAt",Private).SetValue(widget,new Point(0,9));
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Left" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1 && Math.Abs(facing.ScaleX+1.0)<0.01,
                    "StepPatrol on Left reverses at top end to crawl down with ScaleX=-1");

                // Right edge vertical crawl + bottom turnaround
                dock.Restore("Right",0.5);
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(670,240));
                type.GetField("patrolDir",Private).SetValue(widget,1);
                widget.StepPatrol(0.1);
                var rightPos=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                Check(dock.EdgeName=="Right" && Math.Abs(rightPos.X-670)<0.01 && rightPos.Y>241,
                    "StepPatrol on Right moves vertically down flush at X=client.Width-130");
                type.GetField("mascotAt",Private).SetValue(widget,new Point(670,461));
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Right" && (int)type.GetField("patrolDir",Private).GetValue(widget)==-1 && Math.Abs(facing.ScaleX+1.0)<0.01,
                    "StepPatrol on Right reverses at bottom end to crawl up with ScaleX=-1");

                // 4) Real HwndSource + Place(true) sub-pixel wall-flush verification across all 4 walls
                var hostWin=new Window{Width=800,Height=600,Left=-32000,Top=-32000,WindowStyle=WindowStyle.None,ShowInTaskbar=false,ShowActivated=false};
                hostWin.Show();
                try{
                    var hostHwnd=new System.Windows.Interop.WindowInteropHelper(hostWin).Handle;
                    widget.Attach(hostHwnd);
                    type.GetMethod("Place",Private).Invoke(widget,new object[]{true});

                    // Top wall: feet flush at y=0, rotated 180 deg, bubble tail points up (TopLeft)
                    ((MenuItem)patrolEdgeMenu.Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); // 顶边
                    widget.UpdateLayout();
                    var atTop=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                    var topTail=(EdgeDock.BubbleTail)type.GetField("bubbleTail",Private).GetValue(widget);
                    var pTop=portrait.TransformToAncestor(lay).TransformBounds(new Rect(0,0,portrait.ActualWidth,portrait.ActualHeight));
                    Check(dock.EdgeName=="Top" && Math.Abs(atTop.Y)<0.5 && Math.Abs(edgeRot.Angle-180.0)<0.01 &&
                          Math.Abs(pTop.Top-Canvas.GetTop(btn))<0.5 && topTail==EdgeDock.BubbleTail.TopLeft &&
                          ((MenuItem)patrolEdgeMenu.Items[3]).IsChecked,
                        string.Format("Top wall Place(true) aligns sprite flush at y=0 (atTop={0}, pTop={1}, btnTop={2}, tail={3})",atTop,pTop,Canvas.GetTop(btn),topTail));

                    // Left wall: feet flush at x=0, square 130x130 hitbox, rotated +90 deg
                    ((MenuItem)patrolEdgeMenu.Items[4]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); // 左边
                    widget.UpdateLayout();
                    var atLeft=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                    var pLeft=portrait.TransformToAncestor(lay).TransformBounds(new Rect(0,0,portrait.ActualWidth,portrait.ActualHeight));
                    Check(dock.EdgeName=="Left" && Math.Abs(atLeft.X)<0.5 && Math.Abs(btn.Width-btn.Height)<0.5 &&
                          Math.Abs(edgeRot.Angle-90.0)<0.01 && Math.Abs(pLeft.Left-Canvas.GetLeft(btn))<0.5 &&
                          ((MenuItem)patrolEdgeMenu.Items[4]).IsChecked,
                        string.Format("Left wall Place(true) aligns sprite flush at x=0 (atLeft={0}, pLeft={1}, btnLeft={2})",atLeft,pLeft,Canvas.GetLeft(btn)));

                    // Right wall: feet flush at x=client.Width, square 130x130 hitbox, rotated -90 deg
                    ((MenuItem)patrolEdgeMenu.Items[5]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); // 右边
                    widget.UpdateLayout();
                    var atRight=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                    var clientSz=(Size)type.GetField("placedClient",Private).GetValue(widget);
                    var pRight=portrait.TransformToAncestor(lay).TransformBounds(new Rect(0,0,portrait.ActualWidth,portrait.ActualHeight));
                    Check(dock.EdgeName=="Right" && Math.Abs((atRight.X+btn.Width)-clientSz.Width)<0.5 &&
                          Math.Abs(btn.Width-btn.Height)<0.5 && Math.Abs(edgeRot.Angle+90.0)<0.01 &&
                          Math.Abs(pRight.Right-(Canvas.GetLeft(btn)+btn.Width))<0.5 &&
                          ((MenuItem)patrolEdgeMenu.Items[5]).IsChecked,
                        string.Format("Right wall Place(true) aligns sprite flush at x=client.Width (atRight={0}, pRight={1}, btnRight={2})",atRight,pRight,Canvas.GetLeft(btn)+btn.Width));

                    // Mid-drag unrotates upright (0 deg) while carried
                    type.GetField("dragging",Private).SetValue(widget,true);
                    type.GetMethod("Place",Private).Invoke(widget,new object[]{false});
                    Check(Math.Abs(edgeRot.Angle)<0.01 && Math.Abs(edgeShift.X)<0.01 && Math.Abs(edgeShift.Y)<0.01,
                        "dragging crawler unrotates upright (0 deg)");
                    type.GetField("dragging",Private).SetValue(widget,false);

                    // Bottom wall: feet flush at y=client.Height, rotated 0 deg
                    ((MenuItem)patrolEdgeMenu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); // 底边
                    widget.UpdateLayout();
                    var atBottom=(Point)type.GetField("mascotAt",Private).GetValue(widget);
                    var pBottom=portrait.TransformToAncestor(lay).TransformBounds(new Rect(0,0,portrait.ActualWidth,portrait.ActualHeight));
                    Check(dock.EdgeName=="Bottom" && Math.Abs((atBottom.Y+btn.Height)-clientSz.Height)<0.5 &&
                          Math.Abs(edgeRot.Angle)<0.01 && Math.Abs(pBottom.Bottom-(Canvas.GetTop(btn)+btn.Height))<0.5 &&
                          ((MenuItem)patrolEdgeMenu.Items[2]).IsChecked,
                        string.Format("Bottom wall Place(true) aligns sprite flush at y=client.Height (atBottom={0}, pBottom={1})",atBottom,pBottom));

                    // Persist Top edge to layout.txt and verify restart preserves Top instead of resetting to Bottom
                    type.GetMethod("LoadLayout",Private).Invoke(widget,null);
                    widget.SetDockEdge("Top");
                    type.GetMethod("SaveLayout",Private).Invoke(widget,null);
                }finally{
                    type.GetMethod("HideChild",Private).Invoke(widget,null);
                    var surf=(System.Windows.Interop.HwndSource)type.GetField("surface",Private).GetValue(widget);
                    if(surf!=null)surf.Dispose();
                    hostWin.Close();
                }
            }

            // Fresh instance loads saved layout + crawlerMode=1 and preserves Top edge
            using(var restored=new Widget("Local\\QB4EdgeRestore_"+Guid.NewGuid().ToString("N"),h=>null,appearancePath)){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(restored)).Stop();
                type.GetMethod("LoadAlerts",Private).Invoke(restored,null);
                type.GetMethod("LoadLayout",Private).Invoke(restored,null);
                type.GetMethod("LoadAppearance",Private).Invoke(restored,null);
                var rDock=(EdgeDock)type.GetField("dock",Private).GetValue(restored);
                var rRot=(RotateTransform)type.GetField("patrolEdgeRotate",Private).GetValue(restored);
                Check(rDock.EdgeName=="Top" && Math.Abs(rRot.Angle-180.0)<0.01,
                    string.Format("restarting in crawler mode preserves persisted Top wall instead of resetting to Bottom (edge={0}, angle={1})",rDock.EdgeName,rRot.Angle));
            }
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    static void TestCrawlerPerimeterLoop(){
        string dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"qb-loop-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            string alertsFile=System.IO.Path.Combine(dir,"alerts.txt");
            Check(!new AlertSettings().PatrolLoop,"PatrolLoop defaults to false");
            var aOut=new AlertSettings{CrawlerMode=true,PatrolLoop=true};
            aOut.Save(alertsFile);
            Check(AlertSettings.Load(alertsFile).PatrolLoop,"AlertSettings persists patrolLoop=1");
            aOut.PatrolLoop=false;
            aOut.Save(alertsFile);
            Check(!AlertSettings.Load(alertsFile).PatrolLoop,"AlertSettings persists patrolLoop=0");

            string appearancePath=System.IO.Path.Combine(dir,"appearance.txt");
            using(var widget=new Widget("Local\\QBLoop_"+Guid.NewGuid().ToString("N"),h=>null,appearancePath)){
                var type=typeof(Widget);
                ((DispatcherTimer)type.GetField("tick",Private).GetValue(widget)).Stop();
                var sizeMenu=(ContextMenu)type.GetField("sizeMenu",Private).GetValue(widget);
                var edgeMenu=(MenuItem)type.GetField("patrolEdgeMenu",Private).GetValue(widget);
                var loopItem=(MenuItem)type.GetField("patrolLoopItem",Private).GetValue(widget);
                var pauseItem=(MenuItem)type.GetField("patrolPauseItem",Private).GetValue(widget);
                var dock=(EdgeDock)type.GetField("dock",Private).GetValue(widget);
                var facing=(ScaleTransform)type.GetField("portraitFacing",Private).GetValue(widget);
                var edgeRot=(RotateTransform)type.GetField("patrolEdgeRotate",Private).GetValue(widget);

                // Nested inside 附着边缘 instead of top-level context menu; defaults unchecked
                Check(edgeMenu.Items.Contains(loopItem) && !sizeMenu.Items.Contains(loopItem),
                    "绕窗口整圈爬行 is nested inside 附着边缘 instead of top-level context menu");
                Check(edgeMenu.Visibility==Visibility.Collapsed && !loopItem.IsChecked,
                    "附着边缘 submenu is hidden in good-girl mode and 绕窗口整圈爬行 defaults unchecked");

                // Visible in crawler mode, still unchecked by default
                widget.SwitchForm(true);
                Check(edgeMenu.Visibility==Visibility.Visible && !loopItem.IsChecked,
                    "附着边缘 submenu appears in crawler mode and 绕窗口整圈爬行 stays unchecked by default");

                // Enabling loop while paused automatically resumes patrol, unchecks single edges, and persists patrolLoop=1
                pauseItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check((bool)type.GetField("patrolPaused",Private).GetValue(widget),"patrol paused before enabling loop");
                loopItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(!(bool)type.GetField("patrolPaused",Private).GetValue(widget) && !pauseItem.IsChecked && loopItem.IsChecked &&
                      !((MenuItem)edgeMenu.Items[2]).IsChecked,
                    "enabling nested 绕窗口整圈爬行 resumes patrol, checks loop item and unchecks single edges");
                Check(AlertSettings.Load(alertsFile).PatrolLoop,"enabling 绕窗口整圈爬行 persists patrolLoop=1");

                // Set up headless 800x600 geometry and verify full 4-corner CLOCKWISE loop (Bottom->Left->Top->Right->Bottom)
                type.GetField("shown",Private).SetValue(widget,true);
                type.GetField("placedClient",Private).SetValue(widget,new Size(800,600));
                type.GetField("placedZoom",Private).SetValue(widget,1.0);

                // 1) Bottom moving left -> hits bottom-left -> climbs UP Left wall (90 deg, ScaleX=+1)
                dock.Restore("Bottom",0.0);
                type.GetField("patrolDir",Private).SetValue(widget,-1);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(10,472));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Left" && (int)type.GetField("patrolDir",Private).GetValue(widget)==-1 &&
                      Math.Abs(edgeRot.Angle-90.0)<0.01 && Math.Abs(facing.ScaleX-1.0)<0.01,
                    "CW corner 1: Bottom-left turns onto Left wall climbing up (90 deg, ScaleX=+1)");

                // 2) Left moving up -> hits top-left -> crawls RIGHT on Top wall (180 deg, ScaleX=+1)
                type.GetField("mascotAt",Private).SetValue(widget,new Point(0,10));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Top" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1 &&
                      Math.Abs(edgeRot.Angle-180.0)<0.01 && Math.Abs(facing.ScaleX-1.0)<0.01,
                    "CW corner 2: Top-left turns onto Top wall crawling right (180 deg, ScaleX=+1)");

                // 3) Top moving right -> hits top-right -> climbs DOWN Right wall (-90 deg, ScaleX=+1)
                type.GetField("mascotAt",Private).SetValue(widget,new Point(660,0));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Right" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1 &&
                      Math.Abs(edgeRot.Angle+90.0)<0.01 && Math.Abs(facing.ScaleX-1.0)<0.01,
                    "CW corner 3: Top-right turns onto Right wall climbing down (-90 deg, ScaleX=+1)");

                // 4) Right moving down -> hits bottom-right -> crawls LEFT on Bottom wall (0 deg, ScaleX=+1)
                type.GetField("mascotAt",Private).SetValue(widget,new Point(670,460));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Bottom" && (int)type.GetField("patrolDir",Private).GetValue(widget)==-1 &&
                      Math.Abs(edgeRot.Angle)<0.01 && Math.Abs(facing.ScaleX-1.0)<0.01,
                    "CW corner 4: Bottom-right completes full CW loop back onto Bottom crawling left (0 deg, ScaleX=+1)");

                // Verify full 4-corner COUNTER-CLOCKWISE loop (Bottom->Right->Top->Left->Bottom, ScaleX=-1 throughout)
                dock.Restore("Bottom",1.0);
                type.GetField("patrolDir",Private).SetValue(widget,1);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(660,472));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Right" && (int)type.GetField("patrolDir",Private).GetValue(widget)==-1 &&
                      Math.Abs(edgeRot.Angle+90.0)<0.01 && Math.Abs(facing.ScaleX+1.0)<0.01,
                    "CCW corner 1: Bottom-right turns onto Right wall climbing up (-90 deg, ScaleX=-1)");

                type.GetField("mascotAt",Private).SetValue(widget,new Point(670,10));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Top" && (int)type.GetField("patrolDir",Private).GetValue(widget)==-1 &&
                      Math.Abs(edgeRot.Angle-180.0)<0.01 && Math.Abs(facing.ScaleX+1.0)<0.01,
                    "CCW corner 2: Top-right turns onto Top wall crawling left (180 deg, ScaleX=-1)");

                type.GetField("mascotAt",Private).SetValue(widget,new Point(10,0));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Left" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1 &&
                      Math.Abs(edgeRot.Angle-90.0)<0.01 && Math.Abs(facing.ScaleX+1.0)<0.01,
                    "CCW corner 3: Top-left turns onto Left wall climbing down (90 deg, ScaleX=-1)");

                type.GetField("mascotAt",Private).SetValue(widget,new Point(0,460));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Bottom" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1 &&
                      Math.Abs(edgeRot.Angle)<0.01 && Math.Abs(facing.ScaleX+1.0)<0.01,
                    "CCW corner 4: Bottom-left completes full CCW loop back onto Bottom crawling right (0 deg, ScaleX=-1)");

                // Tiny-height window: perimeter loop safely falls back to bouncing on Bottom when vertical wall has <=1px travel
                type.GetField("placedClient",Private).SetValue(widget,new Size(800,130));
                dock.Restore("Bottom",0.0);
                type.GetField("patrolDir",Private).SetValue(widget,-1);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(10,2));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Bottom" && (int)type.GetField("patrolDir",Private).GetValue(widget)==1,
                    "perimeter loop safely bounces on horizontal edge when perpendicular vertical wall has no travel room");
                type.GetField("placedClient",Private).SetValue(widget,new Size(800,600));

                // Picking an explicit single edge while looping exits perimeter loop and restores single-edge bounce
                ((MenuItem)edgeMenu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); // 底边
                Check(!loopItem.IsChecked && ((MenuItem)edgeMenu.Items[2]).IsChecked && !AlertSettings.Load(alertsFile).PatrolLoop,
                    "selecting a specific edge exits 绕窗口整圈爬行 and checks that edge");
                type.GetField("placedZoom",Private).SetValue(widget,1.0);
                type.GetField("patrolDir",Private).SetValue(widget,1);
                type.GetField("mascotAt",Private).SetValue(widget,new Point(660,472));
                type.GetField("patrolResumeAt",Private).SetValue(widget,TimeSpan.Zero);
                widget.StepPatrol(0.2);
                Check(dock.EdgeName=="Bottom" && (int)type.GetField("patrolDir",Private).GetValue(widget)==-1,
                    "exiting 绕窗口整圈爬行 restores single-edge bounce turnaround");

                // Switching back to good-girl mode hides 附着边缘 submenu
                widget.SwitchForm(false);
                Check(edgeMenu.Visibility==Visibility.Collapsed,"switching to good-girl mode hides 附着边缘 submenu");
            }
        }finally{
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    internal static void Run(){
        TestCustomSkinsAutoCropAndLifecycle();
        TestMultiSessionAndBoard();
        TestMiniPeekAndSettingsWindow();
        TestCancelTurnAndSelfHealing();
        TestAuditHardening();
        TestWeeklyQuotaResetAlert();
        TestLowWeeklyDerpExpression();
        TestSubagentDoesNotPoisonParallel();
        TestSecondAuditHardening();
        TestMicroAnimationsAndDoze();
        TestAnimatedPatrolSkin();
        TestCrawlerFormSwitch();
        TestCrawlerFourEdgePatrol();
        TestCrawlerPerimeterLoop();
        Console.WriteLine("PASS v0.8.0 custom skins auto-Alpha crop, bottom-ear mini peek, multi-session concurrency, cancel self-healing, weekly reset alert, low-weekly derp, subagent isolation, audit hardening, micro-animations, patrol skins, crawler form switch, 4-edge crawler patrol, perimeter loop & SettingsWindow");
    }
}
