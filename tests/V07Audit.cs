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
                Check(Math.Abs(wZoom.Value-125)<0.1,"changing zoom inside SettingsWindow syncs Widget zoom");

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
        Console.WriteLine("PASS v0.8.0 custom skins auto-Alpha crop, bottom-ear mini peek, multi-session concurrency, cancel self-healing, weekly reset alert, low-weekly derp, subagent isolation, audit hardening, micro-animations & SettingsWindow");
    }
}
