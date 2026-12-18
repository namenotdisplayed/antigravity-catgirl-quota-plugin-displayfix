using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Runtime.InteropServices;

class Regression {
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr child);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w,uint relation);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w,int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int width,int height,uint flags);
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static void TestDock(){
        var client=new System.Windows.Size(800,600);
        var mascot=new System.Windows.Size(130,128);
        var travel=EdgeDock.Travel(client,mascot);
        var dock=new EdgeDock();
        Check(dock.Position(travel)==travel.BottomRight,"initial bottom right");
        foreach(var pair in new[]{
            new[]{new System.Windows.Point(-40,120),new System.Windows.Point(8,120)},
            new[]{new System.Windows.Point(650,240),new System.Windows.Point(travel.Right,240)},
            new[]{new System.Windows.Point(300,13),new System.Windows.Point(300,8)},
            new[]{new System.Windows.Point(250,800),new System.Windows.Point(250,travel.Bottom)}}){
            dock.Snap(pair[0],travel);var actual=dock.Position(travel);
            Check((actual-pair[1]).Length<0.00001,"nearest edge");
            var size=new System.Windows.Size(224,162);
            var rect=new System.Windows.Rect(EdgeDock.Bubble(actual,client,mascot,size),size);
            Check(new System.Windows.Rect(client).Contains(rect),"bubble fits on every edge");
        }
        var large=EdgeDock.Travel(new System.Windows.Size(1200,700),mascot);
        Check(dock.Position(large).Y==large.Bottom && dock.Position(large).X>250,"restore relative dock after resize");
        var shortClient=new System.Windows.Size(800,200);
        var speechSize=new System.Windows.Size(224,162);
        foreach(double zoom in new[]{0.5,1.0,2.0}){
            var previewClient=new System.Windows.Size(320*zoom,350*zoom);
            var previewMascot=new System.Windows.Size(130*zoom,128*zoom);
            var previewSpeech=new System.Windows.Size(224*zoom,162*zoom);
            var anchor=new System.Windows.Point(182*zoom,214*zoom);
            Check(EdgeDock.Bubble(anchor,previewClient,previewMascot,previewSpeech)==new System.Windows.Point(96*zoom,84*zoom),"compact bubble matches approved preview at every zoom");
            var left=new System.Windows.Point(8*zoom,anchor.Y);
            dock.Snap(left,EdgeDock.Travel(previewClient,previewMascot));
            EdgeDock.BubbleTail tail;
            var pos=dock.PlaceBubble(left,previewClient,previewMascot,previewSpeech,out tail);
            Check(tail==EdgeDock.BubbleTail.BottomLeft && pos.X==left.X && pos.Y+previewSpeech.Height==left.Y+5*zoom,"left bubble points to the head and clears the ears");
            left.Y=8*zoom;
            pos=dock.PlaceBubble(left,previewClient,previewMascot,previewSpeech,out tail);
            Check(tail==EdgeDock.BubbleTail.TopLeft && pos.Y==left.Y+previewMascot.Height,"bubble below the left portrait points up");
        }
        foreach(var p in new[]{new System.Windows.Point(8,36),new System.Windows.Point(660,36)}){
            dock.Snap(p,EdgeDock.Travel(shortClient,mascot));
            EdgeDock.BubbleTail tail;
            var speech=new System.Windows.Rect(dock.PlaceBubble(p,shortClient,mascot,speechSize,out tail),speechSize);
            Check(tail==(dock.IsLeft?EdgeDock.BubbleTail.Left:EdgeDock.BubbleTail.Original),"side bubble faces the left portrait");
            var overlap=System.Windows.Rect.Intersect(speech,new System.Windows.Rect(p,mascot));
            Check(new System.Windows.Rect(shortClient).Contains(speech) && (overlap.IsEmpty || overlap.Width==0),"use free space beside the portrait in a short window");
        }
        Check(Widget.IsMainSurface("Chrome_WidgetWin_1",0x14c70000,0x200100,false,false),"desktop frame");
        Check(!Widget.IsMainSurface("#32768",unchecked((int)0x90000000),0,false,false),"native tray menu");
        Check(!Widget.IsMainSurface("Chrome_WidgetWin_1",0x14c70000,0x200100,false,true),"active menu on main thread");
        Check(!Widget.IsMainSurface("Chrome_WidgetWin_1",0x14c70000,0,true,false),"owned popup");
    }
    static string RowsAsText(string json){
        var groups=Quota.Groups(json);
        return groups.Count==0?"未返回":string.Join("\n",groups.SelectMany(g=>g.Entries).Select(b=>b.Label+" · "+b.Value));
    }
    static void TestQuota(){
        const string response=@"{""response"":{""groups"":[{""displayName"":""Gemini Models"",""buckets"":[{""bucketId"":""gemini-weekly"",""displayName"":""Weekly Limit Remaining"",""remainingFraction"":1},{""displayName"":""Five Hour Limit Remaining"",""remainingFraction"":0.4},{""displayName"":""Daily"",""remainingFraction"":0}]},{""displayName"":""Claude and GPT models"",""buckets"":[{""bucketId"":""shared-weekly"",""remainingFraction"":0.7}]}],""buckets"":[{""bucketId"":""shared-weekly"",""remainingFraction"":0.7},{""bucketId"":""GPT-5"",""remainingFraction"":1},{""displayName"":""cLaUdE"",""remainingAmount"":9},{""bucketId"":""extra"",""remainingAmount"":12}]}}";
        var cardGroups=Quota.Groups(response);
        var sample=TurnUsage.Parse(response,42);
        Check(sample.Buckets.Select(b=>b.Id).SequenceEqual(new[]{"gemini-weekly","extra"}),"hidden buckets excluded from turn consumption");
        var list=BalanceCard.Build(cardGroups);
        Check(list.Children.Count==2 && list.GroupCount==2 && list.SelectedGroupIndex==0 && list.Children[0] is Viewbox,
            "multi-group balance card uses compact capsule tab bar above active group body");
        var periods=(StackPanel)list.Children[1];
        var periodRows=periods.Children.OfType<DockPanel>().ToArray();
        var fiveHour=periodRows[0];
        var weekly=periodRows[1];
        var partial=(Grid)fiveHour.Children[0];
        Check(((TextBlock)fiveHour.Children[2]).Text=="五小时剩余" && ((TextBlock)weekly.Children[2]).Text=="每周剩余" &&
              ((TextBlock)fiveHour.Children[1]).Text=="40%","localized periods, five-hour balance above weekly balance");
        Check(periods.Children.OfType<TextBlock>().Any(t=>t.Text=="满额 · 使用后开始计时"),
            "100% rolling bucket without resetTime shows friendly unstarted-timer hint");
        var empty=(Grid)periodRows[2].Children[0];
        Check(((TextBlock)weekly.Children[1]).Text=="100%" && partial.Children[1] is System.Windows.Shapes.Path && empty.Children.Count==1,"full, partial and empty quota rings");
        list.SelectGroup(1);
        var amount=(DockPanel)periods.Children[0];
        Check(list.SelectedGroupIndex==1 && periods.Children.Count==1 && amount.Children.Count==2 && ((TextBlock)amount.Children[0]).Text=="12",
            "switching balance card tab renders second group cleanly with no percentage ring on absolute counts");
        // Verify traffic-light quota colors (<15% coral pill + red ring, 15%-40% amber, >=40% green) and rounded arc caps.
        var warningGroups=Quota.Groups(@"{""response"":{""groups"":[{""displayName"":""Gemini Models"",""buckets"":[{""bucketId"":""5h"",""displayName"":""Five Hour"",""remainingFraction"":0.12},{""bucketId"":""week"",""displayName"":""Weekly"",""remainingFraction"":0.34}]}]}}");
        var warningCard=BalanceCard.Build(warningGroups);
        var warnRows=(StackPanel)warningCard.Children[1];
        var lowRow=(DockPanel)warnRows.Children[0];
        var midRow=(DockPanel)warnRows.Children[1];
        var lowArc=(System.Windows.Shapes.Path)((Grid)lowRow.Children[0]).Children[1];
        var midArc=(System.Windows.Shapes.Path)((Grid)midRow.Children[0]).Children[1];
        Check(lowRow.Children[1] is Border && ((TextBlock)((Border)lowRow.Children[1]).Child).Text=="12%","low quota (<15%) highlights value in coral pill");
        Check(lowArc.Stroke.ToString()=="#FFE5484D" && midArc.Stroke.ToString()=="#FFE59400" &&
              lowArc.StrokeStartLineCap==System.Windows.Media.PenLineCap.Round,"traffic-light rounded quota rings");
        foreach(string variant in new[]{"5-Hour Limit Remaining","Five-Hour Limit Remaining","5 hours","5h","FIVE_HOUR","五小时剩余"})
            Check(Quota.PeriodOf(null,variant,null)==Quota.Period.FiveHours,"recognize "+variant);
        Check(Quota.PeriodOf(null,"15-hour limit",null)==Quota.Period.Other,"do not misclassify 15-hour quota");
        Check(Quota.PeriodOf("QUOTA_WINDOW_5_HOURS","Limit Remaining",null)==Quota.Period.FiveHours,"window metadata supplies period");
        var start=new TurnUsage.Sample();
        start.Buckets.Add(new TurnUsage.Bucket{Id="weekly",Label="Weekly Limit Remaining",Value=80});
        start.Buckets.Add(new TurnUsage.Bucket{Id="five",Label="5-Hour Limit Remaining",Value=40,Percent=true});
        var finish=new TurnUsage.Sample();
        finish.Buckets.Add(new TurnUsage.Bucket{Id="weekly",Value=79});
        finish.Buckets.Add(new TurnUsage.Bucket{Id="five",Value=38,Percent=true});
        var notice=TurnUsage.Difference(new TurnUsage.Turn{Before=start},finish);
        Check(notice=="本轮消耗\n五小时额度 · 2%\n剩余 38%\n每周额度 · 1 额度单位\n剩余 79 额度单位","localized settlement order, units and remaining balance");
        var now=DateTimeOffset.UtcNow.AddMinutes(1);
        var reset=now.AddHours(3).AddMinutes(12);
        start.Buckets[1].Reset=finish.Buckets[1].Reset=reset.ToString("o");
        var settlement=BalanceCard.ForNotice(TurnUsage.Difference(new TurnUsage.Turn{Before=start},finish));
        Check(settlement.Children[1] is Border,"settlement renders highlighted usage pill");
        settlement.UpdateCountdowns(now);
        Check(((TextBlock)settlement.Children[2]).Text=="剩余 38% · 3 小时 12 分钟后重置","settlement countdown is calculated at display time with remaining balance");
        settlement.UpdateCountdowns(reset.AddSeconds(-30));
        Check(((TextBlock)settlement.Children[2]).Text=="剩余 38% · 不到 1 分钟后重置","sub-minute reset countdown");
        settlement.UpdateCountdowns(reset);
        Check(((TextBlock)settlement.Children[2]).Text=="剩余 38% · 已到重置时间","expired reset never displays negative time");
        var approvalCard=BalanceCard.BuildApproval();
        Check(approvalCard!=null && approvalCard.Children[0] is Border && ((TextBlock)approvalCard.Children[1]).Text=="请求老大批准中...","approval notice renders styled badge card");
        Check(BalanceCard.ForNotice("请求老大批准中...")==null,"plain notice text must not hijack approval card");
        var mixed=RowsAsText(@"{""response"":{""groups"":[{""displayName"":""A"",""buckets"":[{""bucketId"":""weekly"",""remainingFraction"":0}]}],""buckets"":[{""bucketId"":""weekly"",""remainingFraction"":0},{""bucketId"":""extra"",""remainingAmount"":""12""}]}}");
        Check(mixed.Contains("extra · 12") && mixed.IndexOf("weekly")==mixed.LastIndexOf("weekly"),"mixed quota buckets");
        Check(mixed.Contains("weekly · 0%"),"zero balance");
        var disabled=RowsAsText(@"{""response"":{""groups"":[{""buckets"":[{""bucketId"":""inactive"",""disabled"":true}]}],""buckets"":[{""bucketId"":""inactive"",""remainingFraction"":1},{""bucketId"":""valid"",""remainingAmount"":2},{""bucketId"":""valid"",""remainingAmount"":2}]}}");
        Check(disabled=="valid · 2","disabled grouped entry and duplicate flat entries must not reappear");
        var windows=RowsAsText(@"{""response"":{""groups"":[{""buckets"":[{""bucketId"":""model"",""window"":""daily"",""remainingFraction"":0.25}]}],""buckets"":[{""bucketId"":""model"",""window"":""daily"",""remainingFraction"":0.25},{""bucketId"":""model"",""window"":""weekly"",""remainingFraction"":0.75}]}}");
        Check(windows.Contains("model weekly · 75%") && windows.IndexOf("model daily")==windows.LastIndexOf("model daily"),"distinct quota windows with the same bucket ID");
        var edges=RowsAsText(@"{""response"":{""buckets"":[{""remainingFraction"":0.000001},{""remainingFraction"":0.999999}]}}");
        Check(edges.Contains("<0.01%") && edges.Contains(">99.99%"),"fraction boundaries");
        Check(RowsAsText(@"{""response"":{""buckets"":[{""disabled"":true,""remainingFraction"":0.7},{""remainingFraction"":-1}]}}").Contains("未返回"),"unavailable data");
    }
    static void TestMascotMedia(){
        string folder=Path.Combine(Path.GetTempPath(),"quota-buddy-media-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try{
            string assets=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\assets"));
            File.Copy(Path.Combine(assets,"character-sheet.png"),Path.Combine(folder,"test.png"));
            File.Copy(Path.Combine(assets,"carbon.png"),Path.Combine(folder,"second.png"));
            File.WriteAllBytes(Path.Combine(folder,"bad.png"),new byte[]{1,2,3});
            foreach(string file in new[]{"base.wav","model.wav"})File.WriteAllBytes(Path.Combine(folder,file),new byte[0]);
            File.WriteAllText(Path.Combine(folder,"mascots.json"),@"{""default"":{""clickSound"":""base.wav""},""models"":{""Second"":{""image"":""second.png""},""Test"":{""image"":""test.png"",""clickSound"":""model.wav""},""Broken"":{""image"":""bad.png""},""Audio"":{""clickSound"":""model.wav""}}}");
            var fallback=new System.Windows.Media.DrawingImage();
            var portrait=new Image{Source=fallback,Stretch=System.Windows.Media.Stretch.Fill};
            var media=new MascotMedia(folder,portrait);
            Check(portrait.Source==fallback && Path.GetFileName(media.ClickSoundPath)=="base.wav","default mascot and click binding");
            media.Select("test");
            Check(portrait.Source!=fallback && portrait.Stretch==System.Windows.Media.Stretch.Uniform && Path.GetFileName(media.ClickSoundPath)=="model.wav","select model portrait and click sound");
            var decoded=portrait.Source;
            media.Select("Second");
            Check(portrait.Source!=decoded && portrait.Source!=fallback,"switch to a second decoded portrait");
            media.Select("unknown");media.Select("test Medium");
            Check(portrait.Source==decoded,"reuse decoded art when switching back");
            File.Delete(Path.Combine(folder,"test.png"));
            media.Select("Broken");
            Check(portrait.Source==fallback && Path.GetFileName(media.ClickSoundPath)=="base.wav","broken portrait and absent sound inherit defaults");
            media.Select("Audio");
            Check(portrait.Source==fallback && Path.GetFileName(media.ClickSoundPath)=="model.wav","sound-only override");
            media.Select("unknown");
            Check(portrait.Source==fallback && portrait.Stretch==System.Windows.Media.Stretch.Fill && Path.GetFileName(media.ClickSoundPath)=="base.wav","unknown model restores defaults");
        }finally{
            foreach(string file in Directory.GetFiles(folder))File.Delete(file);
            Directory.Delete(folder);
        }
    }
    static void TestLeftFlip(){
        var widget=new Widget(null,Quota.Read);
        try{
            var layout=(Canvas)widget.Child;
            var button=(Button)layout.Children[0];
            var portrait=(Image)button.Content;
            var transforms=(System.Windows.Media.TransformGroup)portrait.RenderTransform;
            var facing=(System.Windows.Media.ScaleTransform)transforms.Children[0];
            var travel=new System.Windows.Rect(8,8,640,440);
            var left=new System.Windows.Point(travel.Left,120);
            Check(facing.Value.IsIdentity && portrait.RenderTransformOrigin==new System.Windows.Point(.5,1),"bottom-centered portrait origin");
            foreach(var other in new[]{new System.Windows.Point(travel.Right,120),new System.Windows.Point(240,travel.Top),new System.Windows.Point(240,travel.Bottom)}){
                widget.SnapToEdge(left,travel);
                widget.SnapToEdge(left,travel);
                Check(facing.ScaleX==-1 && facing.ScaleY==1,"repeated left snap keeps portrait mirrored");
                Check(button.RenderTransform.Value.IsIdentity && layout.RenderTransform.Value.IsIdentity,"button and bubble layout stay upright");
                widget.SnapToEdge(other,travel);
                Check(facing.Value.IsIdentity,"other edge restores original portrait");
            }
        }finally{widget.Dispose();}
    }
    static void TestBubble(bool reopen){
        // Supply an incomplete quota read and an isolated event handle so live host turns cannot flake this test.
        var widget=new Widget(null,Quota.Read);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=typeof(Widget);
        var read=new TaskCompletionSource<Quota.Balance>();
        try{
            ((DispatcherTimer)type.GetField("tick",flags).GetValue(widget)).Stop();
            type.GetField("inFlight",flags).SetValue(widget,read.Task);
            var message=(TextBlock)type.GetField("message",flags).GetValue(widget);
            type.GetMethod("Query",flags).Invoke(widget,null);
            type.GetMethod("Collapse",flags).Invoke(widget,null);
            if(reopen)type.GetMethod("Query",flags).Invoke(widget,null);
            Check(message.Text==(reopen?"我看看……":""),"rapid reopen");
            var groups=Quota.Groups(@"{""response"":{""groups"":[{""displayName"":""Gemini Models"",""buckets"":[{""bucketId"":""weekly"",""remainingFraction"":0.5},{""bucketId"":""5h"",""remainingFraction"":0.95}]}]}}");
            var now=DateTimeOffset.UtcNow.AddMinutes(1);
            groups[0].Entries[0].RawReset=now.AddDays(3).AddHours(4).ToString("o");
            groups[0].Entries[1].RawReset=now.AddMinutes(17).ToString("o");
            read.SetResult(new Quota.Balance{Groups=groups});
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
            var content=(Viewbox)type.GetField("bubbleContent",flags).GetValue(widget);
            var bubble=(Grid)type.GetField("bubble",flags).GetValue(widget);
            Check(message.Text=="" && (content.Child is StackPanel)==reopen && bubble.Children.Count==1 && (bubble.Visibility==System.Windows.Visibility.Visible)==reopen,"only the current query shows quota in the original speech bubble");
            type.GetMethod("Collapse",flags).Invoke(widget,null);
            type.GetMethod("Query",flags).Invoke(widget,null);
            Check(content.Child is StackPanel && type.GetField("inFlight",flags).GetValue(widget)==read.Task,"recent balance renders synchronously without a second read");
            var card=(BalanceCard)content.Child;
            card.UpdateCountdowns(now);
            var rows=(StackPanel)card.Children[1];
            Check(((TextBlock)rows.Children[1]).Text=="17 分钟后重置" && ((TextBlock)rows.Children[3]).Text=="3 天 4 小时后重置","each quota has its own countdown");
            foreach(double zoom in new[]{0.5,1.0,2.0}){
                var size=new System.Windows.Size(224*zoom,162*zoom);
                bubble.Width=size.Width;bubble.Height=size.Height;
                bubble.Measure(size);bubble.Arrange(new System.Windows.Rect(size));
                var bounds=card.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(card.RenderSize));
                Check(bounds.Height>0 && bounds.Height<=83.01 && bounds.Width<=166.01 && bounds.Y>=-0.01 && bounds.X>=-0.01,"entire quota card fits without scrolling");
            }
            type.GetMethod("ShowNotice",flags).Invoke(widget,new object[]{"通知"});
            Check(content.Child==message && message.Text=="通知","notifications reuse the same bubble after displaying quota");
        }finally{widget.Dispose();}
    }
    static void TestMcp(string exe){
        var info=new ProcessStartInfo(exe,"--mcp"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
        using(var p=Process.Start(info)){
            p.StandardInput.WriteLine("{bad json}");
            p.StandardInput.WriteLine("[]");
            p.StandardInput.WriteLine(@"{""jsonrpc"":""2.0"",""method"":""notifications/initialized""}");
            p.StandardInput.WriteLine(@"{""jsonrpc"":""2.0"",""id"":47,""method"":""ping""}");
            p.StandardInput.WriteLine(@"{""jsonrpc"":""2.0"",""id"":48,""method"":""tools/list""}");
            p.StandardInput.Close();
            Check(p.WaitForExit(8000) && p.ExitCode==0,"MCP exit");
            var j=new JavaScriptSerializer();
            foreach(int code in new[]{-32700,-32600}){
                var error=j.Deserialize<Dictionary<string,object>>(p.StandardOutput.ReadLine());
                Check(Convert.ToInt32(((Dictionary<string,object>)error["error"])["code"])==code,"MCP error response");
            }
            var ping=j.Deserialize<Dictionary<string,object>>(p.StandardOutput.ReadLine());
            Check(Convert.ToInt32(ping["id"])==47 && ping.ContainsKey("result"),"MCP recovery");
            var list=j.Deserialize<Dictionary<string,object>>(p.StandardOutput.ReadLine());
            var tools=(System.Collections.ArrayList)((Dictionary<string,object>)list["result"])["tools"];
            var toolNames=tools.Cast<Dictionary<string,object>>().Select(t=>(string)t["name"]).ToArray();
            Check(Convert.ToInt32(list["id"])==48 && toolNames.Contains("mascot_say") && toolNames.Contains("get_quota_summary") &&
                  p.StandardOutput.ReadLine()==null,"MCP tools/list exposes companion tools");
        }
    }
    static void TestApprovalControls(){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(new Button{Content="Allow once"});
        var deny=new Button{Content="Deny"};
        row.Children.Add(deny);
        var window=new System.Windows.Window{Content=row,Title="Quota Buddy UI test",ShowInTaskbar=false,ShowActivated=false,
            Width=250,Height=90,WindowStartupLocation=System.Windows.WindowStartupLocation.CenterScreen};
        try{
            window.Show();window.UpdateLayout();
            var handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            foreach(bool expected in new[]{true,false}){
                deny.IsEnabled=expected;
                var check=Task.Run(()=>ApprovalPrompt.IsWaiting(handle));
                var wait=Stopwatch.StartNew();
                while(!check.IsCompleted && wait.ElapsedMilliseconds<5000)PumpFor(30);
                Check(check.IsCompleted && check.GetAwaiter().GetResult()==expected,"visible actionable approval controls via UI Automation");
            }
        }finally{window.Close();}
    }
    static void TestTurnEvents(){
        string folder=Path.Combine(Path.GetTempPath(),"quota-buddy-turn-test-"+Guid.NewGuid().ToString("N"));
        Guid one=Guid.NewGuid(),two=Guid.NewGuid();
        int calls=0;
        Func<TurnUsage.Sample> read=()=>{
            string fraction=(++calls==1)?"0.97":"0.94";
            return TurnUsage.Parse("{\"response\":{\"buckets\":[{\"bucketId\":\"weekly\",\"remainingFraction\":"+fraction+"}]}}",42);
        };
        try{
            TurnUsage.Record(folder,one,false,true,read,10);
            TurnUsage.Record(folder,one,false,true,read);
            TurnUsage.Record(folder,one,true,true,read);
            TurnUsage.Record(folder,one,true,true,read);
            var first=Directory.GetFiles(folder,"*.notice").Single();
            Check(calls==2 && File.ReadAllText(first).Contains("每周额度 · 3%"),"one baseline per turn, net quota and idempotent stop");
            File.Delete(first);
            TurnUsage.Record(folder,one,false,true,read,18);
            TurnUsage.Record(folder,two,false,true,read);
            TurnUsage.Record(folder,one,true,false,read);
            TurnUsage.Record(folder,one,true,true,read);
            TurnUsage.Record(folder,two,true,true,read);
            var notes=Directory.GetFiles(folder,"*.notice").Select(File.ReadAllText).ToArray();
            Check(notes.Length==2 && notes.Count(x=>x.Contains("并行"))==2 && !notes.Any(x=>x.Contains("待结算")),"overlapping conversations emit one final notice each");
            var sample=read();var after=read();
            after.Buckets[0].Reset="changed";
            Check(TurnUsage.Difference(new TurnUsage.Turn{Before=sample},after).Contains("刷新"),"do not charge across reset");
            Check(TurnUsage.Difference(new TurnUsage.Turn(),after).Contains("无法计算本轮消耗"),"missing baseline");
            Check(ApprovalPrompt.ActionKind("Allow once")==1 && ApprovalPrompt.ActionKind("允许一次")==1 &&
                ApprovalPrompt.ActionKind("Reject")==-1 && ApprovalPrompt.ActionKind("Always allow in Settings")==0,"approval controls");
            var widget=new Widget(null,Quota.Read);
            try{
                var flags=BindingFlags.NonPublic|BindingFlags.Instance;
                var method=typeof(Widget).GetMethod("ApprovalChanged",flags);
                var message=(TextBlock)typeof(Widget).GetField("message",flags).GetValue(widget);
                method.Invoke(widget,new object[]{true});
                Check(message.Text=="请求老大批准中...","approval bubble exact text");
                method.Invoke(widget,new object[]{false});Check(message.Text=="","approval removed");
            }finally{widget.Dispose();}
        }finally{
            if(Directory.Exists(folder)){
                foreach(string file in Directory.GetFiles(folder))File.Delete(file);
                Directory.Delete(folder);
            }
        }
    }
    static byte[] PortraitPixels(Canvas layout,Button button){
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(layout.ActualWidth),
            (int)Math.Ceiling(layout.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(layout);
        var region=new System.Windows.Int32Rect((int)Math.Ceiling(Canvas.GetLeft(button)),(int)Math.Ceiling(Canvas.GetTop(button)),
            (int)button.Width-1,(int)button.Height-1);
        var pixels=new byte[region.Width*region.Height*4];
        bitmap.CopyPixels(region,pixels,region.Width*4,0);
        return pixels;
    }
    static void PumpFor(int milliseconds){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void TestPressFeedback(Widget widget,Button button){
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var portrait=(Image)button.Content;
        var transforms=(System.Windows.Media.TransformGroup)portrait.RenderTransform;
        var scale=(System.Windows.Media.ScaleTransform)transforms.Children[1];
        var type=typeof(Widget);
        var press=type.GetMethod("CompressPortrait",flags);
        var rebound=type.GetMethod("ReboundPortrait",flags);
        var travel=new System.Windows.Rect(8,8,640,440);
        var size=button.RenderSize;
        var bottom=new System.Windows.Point(portrait.ActualWidth/2,portrait.ActualHeight);
        foreach(var edge in new[]{travel.TopLeft,travel.BottomRight}){
            widget.SnapToEdge(edge,travel,false);
            var rest=portrait.TransformToAncestor(button);
            var head=rest.Transform(new System.Windows.Point());
            var foot=rest.Transform(bottom);
            press.Invoke(widget,null);PumpFor(150);
            var held=portrait.TransformToAncestor(button);
            var pressedHead=held.Transform(new System.Windows.Point());
            Check((held.Transform(bottom)-foot).Length<.001,"press fixes bottom center on both edges");
            Check(Math.Abs((pressedHead.X-foot.X)-1.06*(head.X-foot.X))<.001,"press widens symmetrically around the base");
            Check(Math.Abs(pressedHead.Y-head.Y-.16*portrait.ActualHeight)<.001 && pressedHead.Y>head.Y,"head moves down by 16% of portrait height");
            rebound.Invoke(widget,null);PumpFor(320);
            Check(scale.Value.IsIdentity && button.RenderSize==size,"release settles without resizing button");
        }
        press.Invoke(widget,null);rebound.Invoke(widget,null);press.Invoke(widget,null);
        PumpFor(150);
        Check(Math.Abs(scale.ScaleX-1.06)<.001 && Math.Abs(scale.ScaleY-.84)<.001,"second press restores full squash and bulge");
        type.GetMethod("UpdateDrag",flags).Invoke(widget,new object[]{travel.BottomRight,travel});
        Check(scale.Value.IsIdentity,"drag cancels press animation");
        type.GetField("dragging",flags).SetValue(widget,false);
    }
    static void TestPaperFlip(Widget widget,Button button){
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=typeof(Widget);
        var portrait=(Image)button.Content;
        var transforms=(System.Windows.Media.TransformGroup)portrait.RenderTransform;
        var facing=(System.Windows.Media.ScaleTransform)transforms.Children[0];
        var travel=new System.Windows.Rect(8,8,640,440);
        var bottom=new System.Windows.Point(portrait.ActualWidth/2,portrait.ActualHeight);
        widget.SnapToEdge(travel.BottomRight,travel,false);
        var foot=portrait.TransformToAncestor(button).Transform(bottom);
        // Right -> Left triggers 2D vertical paper-turn flip (+1 -> 0 -> -1) around bottom-center axis.
        widget.SnapToEdge(travel.TopLeft,travel);
        PumpFor(130);
        double midLeft=facing.ScaleX;
        Check(Math.Abs(midLeft)<0.92 && facing.ScaleY==1,"right-to-left flip actively rotates portrait via ScaleX");
        Check((portrait.TransformToAncestor(button).Transform(bottom)-foot).Length<.001,"paper flip stays anchored on vertical center axis");
        PumpFor(260);
        Check(facing.ScaleX==-1 && facing.ScaleY==1,"right-to-left flip settles cleanly at ScaleX=-1");
        // Staying on left edge does not replay the flip.
        widget.SnapToEdge(travel.BottomLeft,travel);
        PumpFor(130);
        Check(facing.ScaleX==-1,"same-side edge move does not replay flip");
        // Left -> Right flips smoothly back (-1 -> 0 -> +1).
        widget.SnapToEdge(travel.BottomRight,travel);
        PumpFor(130);
        Check(Math.Abs(facing.ScaleX)<0.92 && facing.ScaleY==1,"left-to-right flip actively rotates portrait via ScaleX");
        PumpFor(260);
        Check(facing.ScaleX==1 && facing.ScaleY==1,"left-to-right flip settles cleanly at ScaleX=+1");
        // Rapid reversal mid-flip cleanly turns back and settles at +1.
        widget.SnapToEdge(travel.TopLeft,travel);
        PumpFor(110);
        widget.SnapToEdge(travel.BottomRight,travel);
        PumpFor(320);
        Check(facing.ScaleX==1 && facing.ScaleY==1,"mid-flip reversal settles cleanly on final edge");
        // HideChild mid-flip cancels animation and rests cleanly at target facing.
        widget.SnapToEdge(travel.TopLeft,travel);
        PumpFor(90);
        type.GetMethod("HideChild",flags).Invoke(widget,null);
        Check(facing.ScaleX==-1 && facing.ScaleY==1,"hiding child cancels flip animation cleanly");
        type.GetMethod("Place",flags).Invoke(widget,new object[]{true});
        widget.SnapToEdge(travel.BottomRight,travel,false);
    }
    static void TestStablePortrait(){
        var widget=new Widget(null,Quota.Read);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=typeof(Widget);
        var hostParams=new System.Windows.Interop.HwndSourceParameters("quota-buddy-offscreen-test");
        hostParams.SetPosition(-8000,-8000);
        hostParams.SetSize(800,600);
        hostParams.WindowStyle=unchecked((int)0x90000000);
        using(var host=new System.Windows.Interop.HwndSource(hostParams)){
            try{
                ((DispatcherTimer)type.GetField("tick",flags).GetValue(widget)).Stop();
                widget.Attach(host.Handle);
                type.GetField("queryHost",flags).SetValue(widget,host.Handle);
                type.GetField("inFlight",flags).SetValue(widget,new TaskCompletionSource<Quota.Balance>().Task);
                var layout=(Canvas)widget.Child;
                var button=(Button)layout.Children[0];
                var portrait=(Image)button.Content;
                widget.SetSelectedModel("Gemini 4 Hydrogen Medium");
                var hydrogen=portrait.Source;
                var applyModel=type.GetMethod("ApplyModelSnapshot",flags);
                int revision=(int)type.GetField("modelRevision",flags).GetValue(widget);
                applyModel.Invoke(widget,new object[]{null,revision});
                applyModel.Invoke(widget,new object[]{"another model",revision-1});
                Check(ReferenceEquals(portrait.Source,hydrogen),"missing or older model snapshots preserve selection");
                applyModel.Invoke(widget,new object[]{"another model",revision});
                Check(!ReferenceEquals(portrait.Source,hydrogen),"a confirmed unmapped model restores the default");
                var bubble=(Grid)type.GetField("bubble",flags).GetValue(widget);
                var place=type.GetMethod("Place",flags);
                place.Invoke(widget,new object[]{true});
                var child=(System.Windows.Interop.HwndSource)System.Windows.PresentationSource.FromVisual(widget);
                Check(GetWindow(child.Handle,4)==host.Handle
                    && (GetWindowLong(child.Handle,-16)&unchecked((int)0x80000000))!=0
                    && (GetWindowLong(child.Handle,-16)&0x40000000)==0
                    && (GetWindowLong(child.Handle,-20)&0x08080080)==0x08080080,
                    "owned top-level layered popup owner and styles");
                Check(child.CompositionTarget.UsesPerPixelOpacity,"per-pixel transparency enabled on popup");
                var before=widget.PointToScreen(new System.Windows.Point());
                Check(SetWindowPos(host.Handle,IntPtr.Zero,-7877,-7921,0,0,0x15),"move parent");
                PumpFor(40);
                var delta=widget.PointToScreen(new System.Windows.Point())-before;
                Check(delta.X==123 && delta.Y==79,"owned popup should move immediately via WinEvent hook while timer is stopped");
                widget.UpdateLayout();TestPressFeedback(widget,button);TestPaperFlip(widget,button);
                var message=(TextBlock)type.GetField("message",flags).GetValue(widget);
                type.GetMethod("ShowNotice",flags).Invoke(widget,new object[]{"usage test"});
                type.GetField("usageBubble",flags).SetValue(widget,true);
                type.GetMethod("HideChild",flags).Invoke(widget,null);
                Check(Equals(type.GetField("interruptedUsage",flags).GetValue(widget),"usage test"),"preserve the visible usage notice during an app switch");
                place.Invoke(widget,new object[]{true});
                type.GetField("checkingApproval",flags).SetValue(widget,true);
                type.GetMethod("CheckActivity",flags).Invoke(widget,null);
                Check(message.Text=="usage test","resume usage notice after showing child again");
                type.GetMethod("Collapse",flags).Invoke(widget,null);
                Check(type.GetField("interruptedUsage",flags).GetValue(widget)==null,"explicit dismissal does not replay a notice");
                var menu=button.ContextMenu;
                menu.PlacementTarget=button;menu.IsOpen=true;PumpFor(60);
                var appearances=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"角色形象"));
                appearances.IsSubmenuOpen=true;PumpFor(80);
                var choice=(MenuItem)appearances.Items[0];
                Check(choice.ActualWidth>0 && System.Windows.PresentationSource.FromVisual(choice)!=null,"appearance submenu renders in a popup");
                foreach(MenuItem skinItem in appearances.Items){
                    var img=skinItem.Icon as Image;
                    var bmp=img==null?null:img.Source as System.Windows.Media.Imaging.BitmapSource;
                    Check(bmp!=null && bmp.PixelWidth==36 && bmp.PixelHeight==36,"appearance submenu items use compact 36x36 rasterized avatar icons");
                }
                Check(menu.Items.OfType<Separator>().Count()==2,"context menu includes section dividers");
                if(!System.Windows.SystemParameters.HighContrast){
                    var check=(System.Windows.Shapes.Path)choice.Template.FindName("Check",choice);
                    Check(check.IsVisible==choice.IsChecked && check.Stroke!=null && choice.Foreground!=null,"submenu selection and theme resolve inside popup");
                }
                appearances.IsSubmenuOpen=false;
                var settingsItem=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"设置中心…"));
                settingsItem.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));PumpFor(60);
                var sw=(SettingsWindow)type.GetField("settingsWindow",flags).GetValue(widget);
                Check(sw!=null && sw.IsVisible,"settings center opens from context menu");
                var slider=(Slider)typeof(SettingsWindow).GetField("zoomSlider",flags).GetValue(sw);
                var readout=(TextBlock)typeof(SettingsWindow).GetField("zoomLabel",flags).GetValue(sw);
                var track=(System.Windows.Controls.Primitives.Track)slider.Template.FindName("PART_Track",slider);
                // Drag toward 107% to check that the thumb settles on 105%.
                var deltaEvent=new System.Windows.Controls.Primitives.DragDeltaEventArgs(7/track.ValueFromDistance(1,0),0);
                deltaEvent.RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent;
                track.Thumb.RaiseEvent(deltaEvent);
                Check(slider.Value==105 && Math.Abs(button.Width-1.3*slider.Value)<.001,"drag snaps to five-point increments with live preview");
                Slider.DecreaseSmall.Execute(null,slider);
                Check(slider.Value==100,"keyboard adjusts zoom by five points");
                Slider.IncreaseSmall.Execute(null,slider);
                double dragged=slider.Value;
                sw.Close();PumpFor(30);
                settingsItem.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));PumpFor(60);
                sw=(SettingsWindow)type.GetField("settingsWindow",flags).GetValue(widget);
                slider=(Slider)typeof(SettingsWindow).GetField("zoomSlider",flags).GetValue(sw);
                readout=(TextBlock)typeof(SettingsWindow).GetField("zoomLabel",flags).GetValue(sw);
                Check(slider.Value==dragged && readout.Text==dragged+"%","reopen retains zoom");
                foreach(var percent in new[]{205,135,45,85,100}){
                    slider.Value=percent;
                    int expected=Math.Min(200,Math.Max(50,percent));
                    Check(Math.Abs(button.Width-130*expected/100.0)<.001 && Math.Abs(bubble.Width-224*expected/100.0)<.001,"settings center scales mascot and bubble");
                    Check(readout.Text==expected+"%","zoom label and limits");
                    Check(!bubble.IsVisible,"zoom opened the quota bubble");
                }
                sw.Close();menu.IsOpen=false;
                var travel=EdgeDock.Travel(new System.Windows.Size(800,600),new System.Windows.Size(130,128));
                foreach(var snap in new[]{travel.BottomRight,travel.TopLeft,new System.Windows.Point(300,8),new System.Windows.Point(300,travel.Bottom)}){
                    widget.SnapToEdge(snap,travel,false);
                    place.Invoke(widget,new object[]{true});widget.UpdateLayout();
                    var start=portrait.PointToScreen(new System.Windows.Point());
                    var window=widget.PointToScreen(new System.Windows.Point());
                    var size=widget.RenderSize;
                    var idle=PortraitPixels(layout,button);
                    Check(idle.Any(b=>b!=0),"empty portrait in baseline frame");
                    foreach(string action in new[]{"Query","Collapse","Query","Collapse"}){
                        type.GetMethod(action,flags).Invoke(widget,null);
                        place.Invoke(widget,new object[]{false});widget.UpdateLayout();
                        Check(widget.RenderSize==size && widget.PointToScreen(new System.Windows.Point())==window,"bubble changed native window geometry");
                        Check(portrait.IsVisible && portrait.PointToScreen(new System.Windows.Point())==start,"bubble moved or hid the portrait");
                        var frame=PortraitPixels(layout,button);
                        int stride=4*((int)button.Width-1);
                        double overlap=Canvas.GetTop(bubble)+bubble.Height-Canvas.GetTop(button);
                        bool compact=action=="Query" && Panel.GetZIndex(button)>Panel.GetZIndex(bubble);
                        bool testedHair=false;
                        for(int i=0;i<idle.Length;i+=4){
                            int pixelRow=i/stride;
                            // The tail is now visible through transparent pixels at the top of the sprite.
                            if(compact && pixelRow<Math.Ceiling(overlap) && idle[i+3]!=255)continue;
                            Check(idle[i]==frame[i] && idle[i+1]==frame[i+1] && idle[i+2]==frame[i+2] && idle[i+3]==frame[i+3],"portrait pixels changed on bubble toggle");
                            if(compact && !testedHair && pixelRow<overlap && idle[i+3]==255){
                                var point=new System.Windows.Point(Math.Ceiling(Canvas.GetLeft(button))+(i%stride)/4+0.5,Math.Ceiling(Canvas.GetTop(button))+pixelRow+0.5);
                                var hit=layout.InputHitTest(point) as System.Windows.DependencyObject;
                                Check(hit==button || (hit!=null && button.IsAncestorOf(hit)),"bubble blocks clicks on the portrait");
                                testedHair=true;
                            }
                        }
                        Check(!compact || testedHair,"no overlapping hair pixel was tested");
                        if(action=="Collapse"){
                            var center=new System.Windows.Point(Canvas.GetLeft(bubble)+bubble.Width/2,Canvas.GetTop(bubble)+bubble.Height/2);
                            Check(layout.InputHitTest(center)==null,"hidden bubble intercepts clicks");
                        }
                    }
                }
                using(var secondHost=new System.Windows.Interop.HwndSource(hostParams)){
                    int parentPid;
                    using(var process=Process.GetCurrentProcess())parentPid=process.Id;
                    widget.Attach(secondHost.Handle,parentPid);
                    Check(Equals(type.GetField("hostPid",flags).GetValue(widget),parentPid),"attach binds verified identity to current host");
                    place.Invoke(widget,new object[]{true});widget.UpdateLayout();
                    var attached=(System.Windows.Interop.HwndSource)System.Windows.PresentationSource.FromVisual(widget);
                    Check(GetWindow(attached.Handle,4)==secondHost.Handle && child.IsDisposed,"switching hosts replaces the owned popup");
                    menu.PlacementTarget=button;
                    menu.IsOpen=true;PumpFor(60);
                    Check(menu.IsOpen && System.Windows.PresentationSource.FromVisual(menu)!=null,"context menu opens on child surface");
                    type.GetField("inFlight",flags).SetValue(widget,new TaskCompletionSource<Quota.Balance>().Task);
                }
                PumpFor(60);
                widget.Attach(host.Handle);
                Check(Equals(type.GetField("hostPid",flags).GetValue(widget),0),"new host must not inherit another frame's verified identity");
                Check(!menu.IsOpen && type.GetField("inFlight",flags).GetValue(widget)==null,"release popup and pending query when replacing host");
                place.Invoke(widget,new object[]{true});widget.UpdateLayout();
                var restored=(System.Windows.Interop.HwndSource)System.Windows.PresentationSource.FromVisual(widget);
                Check(GetWindow(restored.Handle,4)==host.Handle,"reattach after previous owner closes");
                menu.IsOpen=true;PumpFor(60);
                var close=(MenuItem)menu.Items[menu.Items.Count-1];
                Check(Equals(close.Header,"关闭猫猫"),"close action at the bottom of the menu");
                if(!System.Windows.SystemParameters.HighContrast){
                    var ink=(System.Windows.Media.SolidColorBrush)close.Foreground;
                    Check(ink.Color.R>ink.Color.G && ink.Color.R>ink.Color.B,"close action in red");
                }
                close.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                widget.FollowWindow(host.Handle);PumpFor(240);
                Check(!menu.IsOpen && restored.IsDisposed && System.Windows.PresentationSource.FromVisual(widget)==null,"session close detaches the native widget and menu");
                Check(!((System.Windows.Threading.DispatcherTimer)type.GetField("tick",flags).GetValue(widget)).IsEnabled,"closed widget does not poll for a host");
                using(var restarted=new Widget(null,w=>new Quota.Balance{Error="test"})){
                    restarted.Attach(host.Handle);
                    place.Invoke(restarted,new object[]{true});
                    Check((bool)type.GetField("shown",flags).GetValue(restarted),"fresh session shows the mascot again");
                }
                // Verify zoom and dock edge persistence via layout.txt in an isolated folder.
                string layoutDir=Path.Combine(Path.GetTempPath(),"qb-layout-test-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(layoutDir);
                try{
                    string pref=Path.Combine(layoutDir,"appearance.txt");
                    string layoutFile=Path.Combine(layoutDir,"layout.txt");
                    using(var first=new Widget(null,w=>new Quota.Balance{Error="test"},pref)){
                        ((DispatcherTimer)type.GetField("tick",flags).GetValue(first)).Stop();
                        type.GetMethod("LoadLayout",flags).Invoke(first,null);
                        ((Slider)type.GetField("zoomSlider",flags).GetValue(first)).Value=135;
                        first.SnapToEdge(new System.Windows.Point(8,180),travel);
                        type.GetMethod("SaveLayout",flags).Invoke(first,null);
                    }
                    Check(File.Exists(layoutFile),"layout.txt must be persisted");
                    using(var second=new Widget(null,w=>new Quota.Balance{Error="test"},pref)){
                        ((DispatcherTimer)type.GetField("tick",flags).GetValue(second)).Stop();
                        type.GetMethod("LoadLayout",flags).Invoke(second,null);
                        var secondZoom=(Slider)type.GetField("zoomSlider",flags).GetValue(second);
                        var secondDock=(EdgeDock)type.GetField("dock",flags).GetValue(second);
                        var secondFacing=(System.Windows.Media.ScaleTransform)type.GetField("portraitFacing",flags).GetValue(second);
                        Check(secondZoom.Value==135 && secondDock.IsLeft && secondFacing.ScaleX==-1 &&
                              Math.Abs(secondDock.Fraction-(180.0-8.0)/travel.Height)<0.001,"zoom, dock edge, fraction and left flip must restore across restarts");
                    }
                    File.WriteAllText(layoutFile,"zoom=2147483647\nedge=Bogus\nfraction=NaN");
                    using(var corrupt=new Widget(null,w=>new Quota.Balance{Error="test"},pref)){
                        ((DispatcherTimer)type.GetField("tick",flags).GetValue(corrupt)).Stop();
                        type.GetMethod("LoadLayout",flags).Invoke(corrupt,null);
                        var z=(Slider)type.GetField("zoomSlider",flags).GetValue(corrupt);
                        var d=(EdgeDock)type.GetField("dock",flags).GetValue(corrupt);
                        Check(z.Value==200 && !d.IsLeft,"extreme zoom clamps cleanly without int overflow and invalid dock falls back to default");
                    }
                }finally{if(Directory.Exists(layoutDir))Directory.Delete(layoutDir,true);}
            }catch(Exception e){Console.Error.WriteLine("Portrait test: "+e.GetBaseException().Message);throw;}
            finally{widget.Dispose();}
        }
    }
    static void TestQuotaPost(bool redirect){
        var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        server.Start();
        try{
            int port=((System.Net.IPEndPoint)server.LocalEndpoint).Port;
            var peer=Task.Run(()=>{
                using(var client=server.AcceptTcpClient())
                using(var stream=client.GetStream())
                using(var reader=new StreamReader(stream,System.Text.Encoding.ASCII)){
                    string line;int length=0;bool expectContinue=false;
                    while(!String.IsNullOrEmpty(line=reader.ReadLine())){
                        if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(line.Substring(15));
                        if(line.StartsWith("Expect:",StringComparison.OrdinalIgnoreCase))expectContinue=true;
                    }
                    var body=new char[length];
                    int count=reader.ReadBlock(body,0,length);
                    var response=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 "+(redirect?"302 Found":"200 OK")+"\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
                    stream.Write(response,0,response.Length);
                    return !expectContinue && new string(body,0,count)=="{\"forceRefresh\":true}";
                }
            });
            var request=typeof(Quota).GetMethod("Request",BindingFlags.NonPublic|BindingFlags.Static);
            var result=request.Invoke(null,new object[]{port,"test-only",3000,new Func<string,string>(json=>json)});
            Check(Equals(result,redirect?"额度服务返回了意外的响应。":"{}") && peer.GetAwaiter().GetResult(),"handle local response status and send refresh without 100 Continue");
        }finally{server.Stop();}
    }
    static void TestSlowBody(string status){
        var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        server.Start();
        try{
            int port=((System.Net.IPEndPoint)server.LocalEndpoint).Port;
            var peer=Task.Run(()=>{
                using(var client=server.AcceptTcpClient())
                using(var stream=client.GetStream()){
                    var reader=new StreamReader(stream);string line;
                    while((line=reader.ReadLine())!=null && line.Length>0){}
                    var headers=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Length: 100\r\nConnection: close\r\n\r\n{");
                    stream.Write(headers,0,headers.Length);
                    System.Threading.Thread.Sleep(9500);
                }
            });
            var clock=Stopwatch.StartNew();
            var request=typeof(Quota).GetMethod("Request",BindingFlags.NonPublic|BindingFlags.Static);
            var result=(string)request.Invoke(null,new object[]{port,"test-only",8000,new Func<string,string>(RowsAsText)});
            Check(result.Contains("超时") && clock.ElapsedMilliseconds<9400,"response body timeout for "+status);
            peer.GetAwaiter().GetResult();
        }finally{server.Stop();}
    }
    [STAThread] static int Main(string[] args){
        try{
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
            // Globally mute real OS desktop toasts and chimes across all regression tests so no
            // unit test can ever fire a false notification popup on the developer's desktop.
            DesktopAlert.TestToastSink=(t,b,s,tag)=>{};
            DesktopAlert.TestChimeSink=kind=>{};
            TestDock();TestLeftFlip();TestQuota();TestMascotMedia();
            // WPF async event handlers resume on the UI dispatcher.
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            TestBubble(false);TestBubble(true);TestStablePortrait();TestMcp(args[0]);TestTurnEvents();TestApprovalControls();TurnAudit.Run();MediaAudit.Run();ApprovalAudit.Run();
            BubbleIdleAudit.Run();QuoteAudit.Run();SoundAudit.Run();
            BackgroundHostAudit.Run();
            CompanionAudit.Run();
            LedgerAudit.Run();
            V07Audit.Run();
            WindowsCompatAudit.Run();
            TestQuotaPost(false);TestQuotaPost(true);
            Task.WaitAll(Task.Run(()=>TestSlowBody("200 OK")),Task.Run(()=>TestSlowBody("503 Service Unavailable")));
            Console.WriteLine("PASS approval controls, turn estimation and concurrency, native child and movement, press/rebound, zoom, dock/flip, quota, reopen, MCP and timeout");
            return 0;
        }catch(Exception ex){
            Console.Error.WriteLine("TEST_FAIL: "+ex);
            return 1;
        }
    }
}
