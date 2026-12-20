using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed class Widget : Decorator, IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT {public int X,Y;}
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w,out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w,ref POINT p);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr w,ref POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    delegate bool EnumWindowCallback(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowCallback callback,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w,int index);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w,int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w,IntPtr z,int x,int y,int cx,int cy,uint flags);
    [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo {
        public int size,flags;
        public IntPtr active,focus,capture,menuOwner,moveSize,caret;
        public RECT caretRect;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr w,bool enable);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w,uint relation);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder text,int capacity);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    delegate void WinEventDelegate(IntPtr hook,uint eventType,IntPtr hwnd,int idObject,int idChild,uint eventThread,uint eventTime);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint eventMin,uint eventMax,IntPtr module,WinEventDelegate callback,uint processId,uint threadId,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    static bool hostDpiSupported=true;
    readonly EdgeDock dock=new EdgeDock();
    readonly Button button;
    readonly Image portrait;
    readonly MascotMedia media;
    readonly GestureAudio audio=new GestureAudio();
    readonly PointerSounds pointerSounds;
    readonly ContextMenu sizeMenu=new ContextMenu();
    readonly MenuItem formMenu=new MenuItem{Header="切换形态"};
    readonly MenuItem goodGirlFormItem=new MenuItem{Header="好女孩",IsCheckable=true,IsChecked=true};
    readonly MenuItem crawlerFormItem=new MenuItem{Header="！？区区？！",IsCheckable=true,IsChecked=false};
    readonly MenuItem appearanceMenu=new MenuItem{Header="角色形象"};
    readonly MenuItem miniPeekItem=new MenuItem{Header="边缘迷你探头",IsCheckable=true,IsChecked=false};
    readonly MenuItem showAllModelsItem=new MenuItem{Header="显示全部模型额度",IsCheckable=true,IsChecked=false};
    readonly MenuItem patrolPauseItem=new MenuItem{Header="暂停巡逻",IsCheckable=true,IsChecked=false};
    readonly MenuItem patrolSpeedMenu=new MenuItem{Header="巡逻速度",Visibility=Visibility.Collapsed};
    readonly MenuItem patrolEdgeMenu=new MenuItem{Header="附着边缘",Visibility=Visibility.Collapsed};
    readonly MenuItem patrolLoopItem=new MenuItem{Header="绕窗口整圈爬行",IsCheckable=true,IsChecked=false};
    readonly MenuItem showAnimMenu=new MenuItem{Header="表演动画",Visibility=Visibility.Collapsed};
    readonly string appearancePath,layoutPath,alertsPath,refillPath,historyPath,logoPath,skinsDir,assetsDir;
    readonly BitmapSource defaultSheet;
    AlertSettings alerts=new AlertSettings();
    readonly RefillMonitor refillMonitor;
    readonly QuoteBook quotes,claudeQuotes;
    QuoteEditor quoteEditor,claudeQuoteEditor;
    readonly CustomSounds customSounds;
    SoundEditor soundEditor;
    UsageWindow usageWindow;
    SettingsWindow settingsWindow;
    TimeSpan quoteDeadline;
    bool quoteBubble,loadingLayout,updatingZoomFromSettings;
    string pinnedName,currentModel,savedAppearance,savedLayout,preferredQuotaGroup,quoteRawText;
    List<Quota.Group> latestQuotaGroups;
    List<RefillEvent> pendingWeeklyReset;
    DateTime pendingWeeklyResetUntil;
    readonly Dictionary<string,ImageSource> builtInIconCache=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> customIconCache=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Slider zoomSlider=new Slider{
        Minimum=50,Maximum=200,Value=100,Width=105,TickFrequency=5,SmallChange=5,LargeChange=10,
        IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center
    };
    MenuItem zoomMenuItem;
    readonly ScaleTransform dpiCompScale=new ScaleTransform(1,1);
    readonly ScaleTransform portraitFacing=new ScaleTransform(1,1);
    readonly ScaleTransform pressScale=new ScaleTransform(1,1);
    readonly ScaleTransform breathScale=new ScaleTransform(1,1);
    readonly RotateTransform twitchRotate=new RotateTransform(0);
    readonly TranslateTransform portraitPeek=new TranslateTransform(0,0);
    readonly RotateTransform patrolEdgeRotate=new RotateTransform(0);
    readonly TranslateTransform patrolEdgeShift=new TranslateTransform(0,0);
    readonly ScaleTransform bubbleScale=new ScaleTransform(1,1);
    readonly ScaleTransform workingBadgeScale=new ScaleTransform(1,1);
    readonly TranslateTransform workingBadgeOffset=new TranslateTransform(0,0);
    readonly ScaleTransform miniQuotaScale=new ScaleTransform(1,1);
    readonly ScaleTransform zzzOverlayScale=new ScaleTransform(1,1);
    readonly Canvas zzzOverlay;
    readonly TextBlock[] zzzLetters;
    readonly TranslateTransform[] zzzShifts;
    readonly DispatcherTimer blinkEndTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
    readonly Random microRng=new Random();
    internal static readonly TimeSpan DozeIdleTimeout=TimeSpan.FromMinutes(5);
    TimeSpan lastActivityAt,nextBlinkAt,nextTwitchAt,patrolResumeAt,lastPatrolElapsed,spriteAnimOriginElapsed;
    int patrolDir=-1;
    bool patrolPaused,patrolRenderHooked;
    double patrolSpeedMultiplier=1.0;
    bool dozingVisual,zzzAnimActive;
    readonly Border workingBadge;
    readonly TextBlock workingCountText;
    readonly Border approvalBadgePill;
    readonly TextBlock approvalBadgeText;
    readonly Border miniQuotaPill;
    readonly System.Windows.Shapes.Ellipse miniQuotaDot;
    readonly TextBlock miniQuotaText;
    readonly DispatcherTimer miniLeaveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(240)};
    bool miniHovered,miniCollapsedVisual;
    double miniTargetY;
    int activeTurnCount,otherWaitingCount;
    bool otherWaitingNotified;
    List<MultiSession.WindowEntry> latestWindows=new List<MultiSession.WindowEntry>();
    DateTime nextMultiScan;
    const double PressedHeight=0.84, ReboundHeight=1.025, WidthGainPerHeightLost=0.375;
    const int FlipDurationMs=280, FlipSteps=24;
    internal const decimal LowWeeklyThreshold=0.15m;
    static readonly DependencyProperty PortraitHeightScaleProperty=DependencyProperty.Register(
        "PortraitHeightScale",typeof(double),typeof(Widget),new PropertyMetadata(1.0,OnPortraitHeightChanged));
    static void OnPortraitHeightChanged(DependencyObject sender,DependencyPropertyChangedEventArgs args) {
        var scale=((Widget)sender).pressScale;
        double height=(double)args.NewValue;
        scale.ScaleX=1+(1-height)*WidthGainPerHeightLost;
        scale.ScaleY=height;
    }
    Point pressAt,grab,mascotAt;
    bool pressed,dragging;
    readonly DispatcherTimer tick=new DispatcherTimer();
    static readonly TimeSpan IdleTimeout=TimeSpan.FromSeconds(5);
    readonly DispatcherTimer bubbleIdle=new DispatcherTimer { Interval=IdleTimeout };
    readonly Stopwatch lifetime=Stopwatch.StartNew();
    TimeSpan idleDeadline,interruptedDeadline;
    readonly EventWaitHandle balanceChanged;
    readonly Func<IntPtr,Quota.Balance> readQuota;
    readonly bool useBuiltInQuotaReader;
    readonly Mutex singleton=new Mutex(false,@"Local\AntigravityQuotaBuddy_v1");
    readonly Canvas layout=new Canvas();
    readonly Grid bubble=new Grid { Width=224, Height=162, HorizontalAlignment=HorizontalAlignment.Right,
        VerticalAlignment=VerticalAlignment.Bottom,Visibility=Visibility.Collapsed};
    readonly TextBlock message=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=14,Width=BalanceCard.ContentWidth,
        FontFamily=BalanceCard.BubbleFont,Foreground=BalanceCard.Indigo,TextAlignment=TextAlignment.Center};
    readonly Viewbox bubbleContent;
    readonly Image bubbleOutline;
    readonly Grid textArea=new Grid{Height=118,VerticalAlignment=VerticalAlignment.Top};
    EdgeDock.BubbleTail bubbleTail;
    HwndSource surface;
    IntPtr host;
    int hostPid;
    volatile bool leader,closedForSession;
    bool expanded,retry,shown;
    bool disposed;
    Task<Quota.Balance> inFlight;
    IntPtr queryHost;
    readonly Stopwatch queryAge=new Stopwatch();
    int lastX,lastY,lastWidth,lastHeight,placedLocalX,placedLocalY;
    readonly WinEventDelegate hostEventCallback;
    IntPtr hostStateHook,hostObjectHook,hostMoveHook;
    Size placedClient;
    double placedHostScale;
    Matrix placedSurfaceScale;
    Point placedAt;
    double placedZoom,placedShowScale,placedShowAspect,placedShowInset,placedBoundsWidth,placedBoundsHeight,placedMascotLocalX,placedMascotLocalY,placedMascotWidth,placedMascotHeight,placedBubbleHeight,placedPatrolAngle;
    string placedEdgeName;
    bool placedDragging,placedBubbleAbove;
    int generation;
    bool approvalPending,checkingApproval,approvalNotified;
    bool approvalBubble,usageBubble,balanceBubble;
    bool agentWorking,breathingActive,checkingRefill,checkingActive;
    volatile bool reattachNeeded;
    bool envSubscribed;
    string interruptedUsage;
    DateTime nextCheck,nextUiaCheck,nextActiveCheck,nextBgApprovalCheck,nextSayCheck,nextRefillCheck;
    int lastCheckedPid;
    bool lastCheckedIsAntigravity;
    TimeSpan lastPidCheckAt;
    internal bool IsLeader { get { return leader; } }
    static SolidColorBrush ColorOf(string value){
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }
    static readonly SolidColorBrush MiniDotHigh=ColorOf("#22A06B");
    static readonly SolidColorBrush MiniDotMid=ColorOf("#E59400");
    static readonly SolidColorBrush MiniDotLow=ColorOf("#E5484D");
    static readonly SolidColorBrush ZzzInkDark=ColorOf("#9EC0FF");
    static readonly SolidColorBrush ZzzInkLight=ColorOf("#3B66D4");
    static Border BuildWorkingBadge(out TextBlock countText,out Border approvalPill,out TextBlock approvalText){
        var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        string[] hexes=new[]{"#2B6EF3","#5B90FF","#8BB9FE"};
        for(int i=0;i<hexes.Length;i++){
            panel.Children.Add(new System.Windows.Shapes.Ellipse{
                Width=4.5,Height=4.5,Fill=ColorOf(hexes[i]),Margin=new Thickness(i==0?0:2.5,0,0,0),
                VerticalAlignment=VerticalAlignment.Center
            });
        }
        countText=new TextBlock{
            FontSize=9.5,FontWeight=FontWeights.Bold,Foreground=ColorOf("#1E2452"),
            Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center,
            Visibility=Visibility.Collapsed
        };
        panel.Children.Add(countText);
        approvalText=new TextBlock{
            FontSize=9,FontWeight=FontWeights.Bold,Foreground=ColorOf("#FFFFFF"),
            VerticalAlignment=VerticalAlignment.Center
        };
        approvalPill=new Border{
            Background=ColorOf("#E58A00"),CornerRadius=new CornerRadius(5),
            Padding=new Thickness(4,0.5,4,0.5),Margin=new Thickness(4,0,0,0),
            VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed,
            Child=approvalText
        };
        panel.Children.Add(approvalPill);
        return new Border{
            Background=ColorOf("#F4FFFFFF"),BorderBrush=ColorOf("#7AB3FF"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(5.5,2.5,5.5,2.5),
            IsHitTestVisible=false,Visibility=Visibility.Collapsed,Child=panel
        };
    }
    static Canvas BuildZzzOverlay(out TextBlock[] letters,out TranslateTransform[] shifts){
        var canvas=new Canvas{Width=46,Height=56,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
        string[] glyphs=new[]{"z","Z","Z"};
        double[] sizes=new[]{11.0,13.5,16.5};
        letters=new TextBlock[3];
        shifts=new TranslateTransform[3];
        var fg=ZzzInkDark;
        for(int i=0;i<3;i++){
            var tr=new TranslateTransform(0,0);
            var tb=new TextBlock{
                Text=glyphs[i],FontSize=sizes[i],FontWeight=FontWeights.ExtraBold,
                Foreground=fg,FontFamily=BalanceCard.NumberFont,Opacity=0,
                RenderTransform=tr,IsHitTestVisible=false
            };
            Canvas.SetLeft(tb,6);
            Canvas.SetTop(tb,38);
            canvas.Children.Add(tb);
            letters[i]=tb;
            shifts[i]=tr;
        }
        return canvas;
    }
    static Border BuildMiniQuotaPill(out System.Windows.Shapes.Ellipse dot,out TextBlock label){
        dot=new System.Windows.Shapes.Ellipse{
            Width=6,Height=6,Fill=ColorOf("#22A06B"),Margin=new Thickness(0,0,4,0),
            VerticalAlignment=VerticalAlignment.Center
        };
        label=new TextBlock{
            Text="猫猫",FontSize=10,FontWeight=FontWeights.Bold,Foreground=ColorOf("#F2F5FF"),
            FontFamily=BalanceCard.NumberFont,VerticalAlignment=VerticalAlignment.Center
        };
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(dot);row.Children.Add(label);
        return new Border{
            Background=ColorOf("#E81B1E28"),BorderBrush=ColorOf("#7AB3FF"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(9),Padding=new Thickness(6,2.5,7,2.5),
            Cursor=System.Windows.Input.Cursors.Hand,Visibility=Visibility.Collapsed,Child=row
        };
    }
    public Widget():this(TurnUsage.BalanceChangedName,null,Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QuotaBuddy","appearance.txt")){}
    internal Widget(string signalName,Func<IntPtr,Quota.Balance> readQuota,string appearancePath=null) {
        hostEventCallback=OnHostWinEvent;
        this.appearancePath=appearancePath;
        string dataDir=appearancePath==null?null:Path.GetDirectoryName(appearancePath);
        layoutPath=dataDir==null?null:Path.Combine(dataDir,"layout.txt");
        alertsPath=dataDir==null?null:Path.Combine(dataDir,"alerts.txt");
        refillPath=dataDir==null?null:Path.Combine(dataDir,"refill-watch.txt");
        historyPath=dataDir==null?null:Path.Combine(dataDir,"history.jsonl");
        skinsDir=dataDir==null?null:Path.Combine(dataDir,"skins");
        refillMonitor=new RefillMonitor(refillPath);
        quotes=new QuoteBook(dataDir==null?null:Path.Combine(dataDir,"quotes.txt"));
        claudeQuotes=new QuoteBook(dataDir==null?null:Path.Combine(dataDir,"claude-quotes.txt"),QuoteBook.ClaudeDefaultLines);
        balanceChanged=new EventWaitHandle(false,EventResetMode.AutoReset,signalName);
        useBuiltInQuotaReader=readQuota==null;
        this.readQuota=readQuota??Quota.Read;
        Focusable=false;
        var assets=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\assets"));
        assetsDir=assets;
        logoPath=Path.Combine(assets,"logo.png");
        var sheet=new BitmapImage();
        sheet.BeginInit();sheet.CacheOption=BitmapCacheOption.OnLoad;
        sheet.UriSource=new Uri(Path.Combine(assets,"character-sheet.png"));sheet.EndInit();sheet.Freeze();
        defaultSheet=sheet;
        RenderOptions.SetBitmapScalingMode(layout,BitmapScalingMode.HighQuality);
        var bubbleArt=new Grid{Width=224,Height=162};
        bubbleOutline=new Image{Source=BuildVectorBubble(),Stretch=Stretch.Fill};
        bubbleArt.Children.Add(bubbleOutline);
        bubbleContent=new Viewbox{Width=BalanceCard.ContentWidth,MaxHeight=83,VerticalAlignment=VerticalAlignment.Center,
            Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Child=message};
        textArea.Children.Add(bubbleContent);bubbleArt.Children.Add(textArea);
        bubble.RenderTransformOrigin=new Point(0.5,0.85);
        bubble.RenderTransform=bubbleScale;
        bubble.Children.Add(new Viewbox{Child=bubbleArt,Stretch=Stretch.Uniform});
        portrait=ArtPart(sheet,assets,"character");
        portrait.VerticalAlignment=VerticalAlignment.Bottom;
        portrait.HorizontalAlignment=HorizontalAlignment.Center;
        media=new MascotMedia(assets,portrait);
        customSounds=new CustomSounds(dataDir==null?null:Path.Combine(dataDir,"sounds"));
        pointerSounds=new PointerSounds(media,audio.Enqueue,customSounds);
        portrait.RenderTransformOrigin=new Point(0.5,1);
        var transforms=new TransformGroup();
        transforms.Children.Add(portraitFacing);
        transforms.Children.Add(pressScale);
        transforms.Children.Add(breathScale);
        transforms.Children.Add(twitchRotate);
        transforms.Children.Add(portraitPeek);
        transforms.Children.Add(patrolEdgeRotate);
        transforms.Children.Add(patrolEdgeShift);
        portrait.RenderTransform=transforms;
        portrait.CacheMode=new BitmapCache(2.0);
        zzzOverlay=BuildZzzOverlay(out zzzLetters,out zzzShifts);
        zzzOverlay.RenderTransform=zzzOverlayScale;
        blinkEndTimer.Tick+=(s,e)=>{blinkEndTimer.Stop();media.SetBlinking(false);};
        workingBadge=BuildWorkingBadge(out workingCountText,out approvalBadgePill,out approvalBadgeText);
        var badgeTransforms=new TransformGroup();
        badgeTransforms.Children.Add(workingBadgeScale);
        badgeTransforms.Children.Add(workingBadgeOffset);
        workingBadge.RenderTransform=badgeTransforms;
        workingBadge.MouseLeftButtonUp+=(s,e)=>{
            e.Handled=true;
            ShowSessionBoardBubble();
        };
        miniQuotaPill=BuildMiniQuotaPill(out miniQuotaDot,out miniQuotaText);
        miniQuotaPill.RenderTransform=miniQuotaScale;
        miniQuotaPill.MouseEnter+=(s,e)=>SetMiniHover(true);
        miniQuotaPill.MouseLeave+=(s,e)=>ScheduleMiniLeave();
        miniQuotaPill.MouseLeftButtonUp+=(s,e)=>{
            e.Handled=true;
            SetMiniHover(true);
            Query();
        };
        miniLeaveTimer.Tick+=(s,e)=>{
            miniLeaveTimer.Stop();
            if(!button.IsMouseOver && !miniQuotaPill.IsMouseOver)SetMiniHover(false);
        };
        button=new Button{Content=portrait,BorderThickness=new Thickness(0),Padding=new Thickness(0),
            Width=130,Height=128,VerticalAlignment=VerticalAlignment.Bottom,Focusable=false,
            Cursor=System.Windows.Input.Cursors.Hand,HorizontalAlignment=HorizontalAlignment.Right};
        var template=new ControlTemplate(typeof(Button));
        var hitRoot=new FrameworkElementFactory(typeof(Border));
        hitRoot.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        hitRoot.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree=hitRoot;
        button.Template=template;
        System.Windows.Automation.AutomationProperties.SetName(button,"点击查询套餐余额");
        zoomSlider.ValueChanged+=(s,e)=>{
            if(shown)Place(false);
            if(!updatingZoomFromSettings)SyncSettingsWindow();
        };
        zoomSlider.PreviewMouseLeftButtonUp+=(s,e)=>SaveLayout();
        zoomSlider.KeyUp+=(s,e)=>SaveLayout();
        RebuildAppearanceMenu();
        goodGirlFormItem.Click+=(s,e)=>SwitchForm(false);
        crawlerFormItem.Click+=(s,e)=>SwitchForm(true);
        formMenu.Items.Add(goodGirlFormItem);
        formMenu.Items.Add(crawlerFormItem);
        sizeMenu.Items.Add(formMenu);
        sizeMenu.Items.Add(new Separator());
        zoomMenuItem=CreateZoomMenuItem();
        sizeMenu.Items.Add(zoomMenuItem);
        var openUsage=new MenuItem{Header="用量账本与趋势"};
        openUsage.Click+=(s,e)=>OpenUsageWindow();
        sizeMenu.Items.Add(openUsage);
        miniPeekItem.Click+=(s,e)=>{
            alerts.MiniPeek=miniPeekItem.IsChecked;
            alerts.Save(alertsPath);
            SyncSettingsWindow();
            if(shown && surface!=null && !surface.IsDisposed){placedZoom=0;Place(true);}
            UpdateMiniPeekVisual(true);
        };
        sizeMenu.Items.Add(miniPeekItem);
        showAllModelsItem.Click+=(s,e)=>ApplyShowAllModels(showAllModelsItem.IsChecked);
        sizeMenu.Items.Add(showAllModelsItem);
        sizeMenu.Items.Add(appearanceMenu);
        Action syncPatrolSpeedChecks=()=>{
            patrolPauseItem.IsChecked=patrolPaused;
            foreach(var entry in patrolSpeedMenu.Items){
                var mi=entry as MenuItem;
                if(mi==null || ReferenceEquals(mi,patrolPauseItem))continue;
                mi.IsChecked=!patrolPaused && mi.Tag is double && Math.Abs((double)mi.Tag-patrolSpeedMultiplier)<0.01;
            }
        };
        patrolPauseItem.Click+=(s,e)=>{
            patrolPaused=!patrolPaused;
            lastPatrolElapsed=lifetime.Elapsed;
            syncPatrolSpeedChecks();
        };
        patrolSpeedMenu.Items.Add(patrolPauseItem);
        patrolSpeedMenu.Items.Add(new Separator());
        foreach(var sp in new[]{Tuple.Create("慢",0.6),Tuple.Create("中",1.0),Tuple.Create("快",1.6)}){
            var speedVal=sp.Item2;
            var spItem=new MenuItem{Header=sp.Item1,Tag=speedVal,IsCheckable=true,IsChecked=Math.Abs(speedVal-1.0)<0.01};
            spItem.Click+=(s,e)=>{
                patrolPaused=false;
                patrolSpeedMultiplier=speedVal;
                lastPatrolElapsed=lifetime.Elapsed;
                syncPatrolSpeedChecks();
            };
            patrolSpeedMenu.Items.Add(spItem);
        }
        sizeMenu.Items.Add(patrolSpeedMenu);
        patrolLoopItem.Click+=(s,e)=>{
            alerts.PatrolLoop=!alerts.PatrolLoop;
            alerts.Save(alertsPath);
            if(alerts.PatrolLoop && patrolPaused){
                patrolPaused=false;
                lastPatrolElapsed=lifetime.Elapsed;
                syncPatrolSpeedChecks();
            }
            SyncPatrolEdgeChecks();
            SyncSettingsWindow();
        };
        patrolEdgeMenu.Items.Add(patrolLoopItem);
        patrolEdgeMenu.Items.Add(new Separator());
        foreach(var ed in new[]{Tuple.Create("底边","Bottom"),Tuple.Create("顶边","Top"),Tuple.Create("左边","Left"),Tuple.Create("右边","Right")}){
            var edgeName=ed.Item2;
            var edItem=new MenuItem{Header=ed.Item1,Tag=edgeName,IsCheckable=true,IsChecked=string.Equals(dock.EdgeName,edgeName,StringComparison.OrdinalIgnoreCase)};
            edItem.Click+=(s,e)=>SetDockEdge(edgeName);
            patrolEdgeMenu.Items.Add(edItem);
        }
        sizeMenu.Items.Add(patrolEdgeMenu);
        sizeMenu.Items.Add(showAnimMenu);
        sizeMenu.Items.Add(new Separator());
        var openSettings=new MenuItem{Header="设置中心…"};
        openSettings.Click+=(s,e)=>OpenSettingsWindow();
        sizeMenu.Items.Add(openSettings);
        sizeMenu.Items.Add(new Separator());
        var closeItem=new MenuItem{Header="关闭猫猫"};
        if(!SystemParameters.HighContrast)closeItem.SetResourceReference(Control.ForegroundProperty,"MenuCloseInk");
        closeItem.Click+=(s,e)=>CloseForSession();
        sizeMenu.Items.Add(closeItem);
        ConfigureMenu();
        button.ContextMenu=sizeMenu;
        button.PreviewMouseLeftButtonDown+=Press;
        button.PreviewMouseMove+=Move;
        button.PreviewMouseLeftButtonUp+=Release;
        button.LostMouseCapture+=(s,e)=>CancelPressState();
        button.Click+=(s,e)=>ClickMascot();
        button.MouseEnter+=(s,e)=>{NoteActivity(true);SetMiniHover(true);if(shown && !expanded)ReadBalance();};
        button.MouseLeave+=(s,e)=>ScheduleMiniLeave();
        bubble.MouseLeftButtonUp+=(s,e)=>{if(retry) Query();};
        bubbleIdle.Tick+=(s,e)=>{
            var remaining=idleDeadline-lifetime.Elapsed;
            if(remaining<=TimeSpan.Zero)Collapse();
            else ArmBubbleIdle(remaining);
        };
        foreach(UIElement area in new UIElement[]{this,sizeMenu}){
            area.PreviewMouseMove+=(s,e)=>ResetBubbleIdle();
            area.PreviewMouseDown+=(s,e)=>ResetBubbleIdle();
            area.PreviewMouseUp+=(s,e)=>ResetBubbleIdle();
            area.PreviewMouseWheel+=(s,e)=>ResetBubbleIdle();
            area.PreviewKeyDown+=(s,e)=>ResetBubbleIdle();
        }
        Panel.SetZIndex(bubble,1);Panel.SetZIndex(zzzOverlay,2);Panel.SetZIndex(workingBadge,3);Panel.SetZIndex(miniQuotaPill,4);
        layout.Children.Add(button);layout.Children.Add(bubble);layout.Children.Add(zzzOverlay);layout.Children.Add(workingBadge);layout.Children.Add(miniQuotaPill);Child=layout;
        sizeMenu.Closed+=(s,e)=>{SaveLayout();UpdateMiniPeekVisual(true);};
        tick.Interval=TimeSpan.FromMilliseconds(220);tick.Tick+=(s,e)=>Follow();tick.Start();
    }
    void SubscribeEnvironmentEvents(){
        if(envSubscribed)return;
        try{
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=OnEnvironmentChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged+=OnPowerModeChanged;
            Microsoft.Win32.SystemEvents.SessionSwitch+=OnSessionSwitch;
            envSubscribed=true;
        }catch(Exception){}
    }
    void UnsubscribeEnvironmentEvents(){
        if(!envSubscribed)return;
        envSubscribed=false;
        try{
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=OnEnvironmentChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged-=OnPowerModeChanged;
            Microsoft.Win32.SystemEvents.SessionSwitch-=OnSessionSwitch;
        }catch(Exception){}
    }
    void OnEnvironmentChanged(object sender,EventArgs e){reattachNeeded=true;}
    void OnPowerModeChanged(object sender,Microsoft.Win32.PowerModeChangedEventArgs e){
        if(e.Mode==Microsoft.Win32.PowerModes.Resume)reattachNeeded=true;
    }
    void OnSessionSwitch(object sender,Microsoft.Win32.SessionSwitchEventArgs e){
        if(e.Reason==Microsoft.Win32.SessionSwitchReason.SessionUnlock)reattachNeeded=true;
    }
    void CancelPressState(){
        bool wasPressed=pressed,wasDragging=dragging;
        media.SetPressed(false);
        pointerSounds.Cancel();
        if(!wasPressed && !wasDragging)return;
        AnimatePortrait(null);
        pressed=false;dragging=false;
        SyncPatrolWallTransform(button.Width,button.Height);
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(true);
        if(wasDragging && shown && surface!=null && !surface.IsDisposed){placedZoom=0;Place(false);}
    }
    static bool IsPrimaryButtonDown(){
        int vk=GetSystemMetrics(23)!=0?0x02:0x01; // SM_SWAPBUTTON: VK_RBUTTON vs VK_LBUTTON
        return (GetAsyncKeyState(vk)&0x8000)!=0;
    }
    static bool IsCloaked(IntPtr window){
        int cloaked;
        return DwmGetWindowAttribute(window,14,out cloaked,sizeof(int))==0 && cloaked!=0;
    }
    static readonly Func<IntPtr,IntPtr> GetPrevWindow=w=>GetWindow(w,3);
    static readonly Func<IntPtr,bool> CheckWindowVisible=IsWindowVisible;
    static readonly Func<IntPtr,bool> CheckWindowTopmost=w=>(GetWindowLong(w,-20)&0x00000008)!=0;
    static readonly Func<IntPtr,bool> CheckWindowCloaked=IsCloaked;
    internal static IntPtr SelectInsertAfter(IntPtr hostWindow,IntPtr overlayWindow,bool hostTopmost,
        Func<IntPtr,IntPtr> getPrev,Func<IntPtr,bool> isVisible,Func<IntPtr,bool> isTopmost,Func<IntPtr,bool> isCloaked,
        out bool alreadyPlaced){
        IntPtr firstVisibleAbove=IntPtr.Zero;
        int steps=0;
        for(IntPtr prev=getPrev(hostWindow);prev!=IntPtr.Zero && prev!=hostWindow && steps<1024;prev=getPrev(prev),steps++){
            if(prev==overlayWindow){
                alreadyPlaced=firstVisibleAbove==IntPtr.Zero;
                return alreadyPlaced?IntPtr.Zero:firstVisibleAbove;
            }
            if(!isVisible(prev))continue;
            // Win32 places all WS_EX_TOPMOST windows strictly above non-topmost windows; once a
            // non-topmost scan reaches a topmost window we have exited the host's Z-band.
            if(!hostTopmost && isTopmost(prev))break;
            // Skip DWM-cloaked windows (other virtual desktops, suspended UWP/Shell hosts) so they
            // never cause false Z-order churn or cross-band SetWindowPos placement.
            if(firstVisibleAbove==IntPtr.Zero && !isCloaked(prev))firstVisibleAbove=prev;
        }
        alreadyPlaced=false;
        if(firstVisibleAbove!=IntPtr.Zero)return firstVisibleAbove;
        return hostTopmost?new IntPtr(-1):IntPtr.Zero; // HWND_TOPMOST : HWND_TOP
    }
    static IntPtr InsertAfterForHost(IntPtr hostWindow,IntPtr overlayWindow,out bool alreadyPlaced){
        bool hostTopmost=CheckWindowTopmost(hostWindow);
        bool overlayTopmost=CheckWindowTopmost(overlayWindow);
        if(overlayTopmost!=hostTopmost){
            // Win32 only toggles WS_EX_TOPMOST when passed the HWND_TOPMOST (-1) / HWND_NOTOPMOST (-2) sentinel.
            // SWP_NOOWNERZORDER (0x0200) guarantees we never disturb the host window's own Z-order.
            SetWindowPos(overlayWindow,hostTopmost?new IntPtr(-1):new IntPtr(-2),0,0,0,0,0x0213);
        }
        return SelectInsertAfter(hostWindow,overlayWindow,hostTopmost,
            GetPrevWindow,CheckWindowVisible,CheckWindowTopmost,CheckWindowCloaked,out alreadyPlaced);
    }
    void HookHostEvents(IntPtr target){
        UnhookHostEvents();
        if(target==IntPtr.Zero)return;
        int pid;
        uint thread=GetWindowThreadProcessId(target,out pid);
        if(thread==0 || pid==0)return;
        // WINEVENT_OUTOFCONTEXT (0): dispatched on this WPF UI thread with zero cross-thread contention.
        hostStateHook=SetWinEventHook(0x0016,0x0017,IntPtr.Zero,hostEventCallback,(uint)pid,thread,0); // MINIMIZESTART..MINIMIZEEND
        hostObjectHook=SetWinEventHook(0x8001,0x8003,IntPtr.Zero,hostEventCallback,(uint)pid,thread,0); // DESTROY..HIDE
        hostMoveHook=SetWinEventHook(0x800B,0x800B,IntPtr.Zero,hostEventCallback,(uint)pid,thread,0); // LOCATIONCHANGE
    }
    void UnhookHostEvents(){
        if(hostMoveHook!=IntPtr.Zero){UnhookWinEvent(hostMoveHook);hostMoveHook=IntPtr.Zero;}
        if(hostObjectHook!=IntPtr.Zero){UnhookWinEvent(hostObjectHook);hostObjectHook=IntPtr.Zero;}
        if(hostStateHook!=IntPtr.Zero){UnhookWinEvent(hostStateHook);hostStateHook=IntPtr.Zero;}
    }
    void OnHostWinEvent(IntPtr hook,uint eventType,IntPtr hwnd,int idObject,int idChild,uint eventThread,uint eventTime){
        if(closedForSession || hwnd==IntPtr.Zero || hwnd!=host || idObject!=0 || idChild!=0)return;
        if(eventType==0x8001){ // EVENT_OBJECT_DESTROY
            if(surface!=null && !surface.IsDisposed)surface.Dispose();
            return;
        }
        if(eventType==0x8003 || eventType==0x0016){ // EVENT_OBJECT_HIDE | EVENT_SYSTEM_MINIMIZESTART
            HideChild();
            return;
        }
        if(eventType==0x8002 || eventType==0x0017){ // EVENT_OBJECT_SHOW | EVENT_SYSTEM_MINIMIZEEND
            // Route through FollowWindow so popup suppression and virtual-desktop cloaking stay consistent.
            FollowWindow(GetForegroundWindow());
            return;
        }
        if(eventType==0x800B){ // EVENT_OBJECT_LOCATIONCHANGE
            // Only follow location when already shown so stray host moves never resurrect the overlay over popups.
            if(shown && surface!=null && !surface.IsDisposed && IsWindowVisible(host) && !IsIconic(host) && !IsCloaked(host))
                Place(false);
        }
    }
    void ActivateHostIfBackground(){
        if(host==IntPtr.Zero || !IsWindow(host))return;
        IntPtr front=GetForegroundWindow();
        if(front==host)return;
        int frontPid=0;
        if(front!=IntPtr.Zero)GetWindowThreadProcessId(front,out frontPid);
        int targetPid=hostPid;
        if(targetPid==0)GetWindowThreadProcessId(host,out targetPid);
        if(frontPid==0 || frontPid!=targetPid)SetForegroundWindow(host);
    }
    IntPtr OverlayWndProc(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled) {
        if(msg==0x0084 && placedShowInset>0.001 && surface!=null && !surface.IsDisposed){ // WM_NCHITTEST
            // Pass hover/clicks straight through overflowing artwork outside the inner hitbox/bubble.
            int sx=(short)(lParam.ToInt64()&0xFFFF);
            int sy=(short)((lParam.ToInt64()>>16)&0xFFFF);
            var pt=new POINT{X=sx,Y=sy};
            if(ScreenToClient(hwnd,ref pt)){
                var m=surface.CompositionTarget!=null?surface.CompositionTarget.TransformFromDevice:Matrix.Identity;
                var dip=m.Transform(new Point(pt.X,pt.Y));
                if(InputHitTest(dip)==null){
                    handled=true;
                    return new IntPtr(-1); // HTTRANSPARENT
                }
            }
        }
        if(msg==0x0021){ // WM_MOUSEACTIVATE
            // Activate an unfocused host immediately during genuine mouse input (left or right click),
            // while returning MA_NOACTIVATE so this WS_POPUP overlay never steals focus from Antigravity.
            ActivateHostIfBackground();
            handled=true;
            return new IntPtr(3); // MA_NOACTIVATE
        }
        if(msg==0x02E0){ // WM_DPICHANGED
            // Invalidate cached HWND geometry immediately because WPF resizes the popup to Windows'
            // suggested rect; resnap right after WPF updates TransformToDevice for the new monitor.
            lastWidth=0;lastHeight=0;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                if(!closedForSession && shown && surface!=null && !surface.IsDisposed){
                    placedZoom=0;
                    Place(true);
                }
            }));
        }
        return IntPtr.Zero;
    }
    // Pure WPF vector thought bubble matching bubble.clip's exact 224x162 design space
    // so all zoom levels, DPIs and left-dock rotations stay razor-sharp.
    static DrawingImage BuildVectorBubble(){
        var group=new DrawingGroup();
        group.ClipGeometry=new RectangleGeometry(new Rect(0,0,224,162));
        var outline=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E2452"));outline.Freeze();
        var fill=new LinearGradientBrush(Colors.White,(Color)ColorConverter.ConvertFromString("#F7F9FF"),new Point(0,0),new Point(0,1));fill.Freeze();
        var sheen=new SolidColorBrush(Color.FromArgb(145,255,255,255));sheen.Freeze();
        var dotFill=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDFEFF"));dotFill.Freeze();
        var mainPen=new Pen(outline,4.4){LineJoin=PenLineJoin.Round};mainPen.Freeze();
        var midPen=new Pen(outline,3.4){LineJoin=PenLineJoin.Round};midPen.Freeze();
        var smallPen=new Pen(outline,2.8){LineJoin=PenLineJoin.Round};smallPen.Freeze();

        // Symmetric soft outer glow so TopLeft / Left transforms stay balanced in every orientation.
        var halo=new SolidColorBrush(Color.FromArgb(30,7,10,20));halo.Freeze();
        group.Children.Add(new GeometryDrawing(halo,null,new EllipseGeometry(new Point(112,60.5),110.2,59.4)));
        group.Children.Add(new GeometryDrawing(halo,null,new EllipseGeometry(new Point(83,134),14.0,8.6)));
        // Main oval (exact Fig[0] bounds 0..224 x 0..123.2)
        group.Children.Add(new GeometryDrawing(fill,mainPen,new EllipseGeometry(new Point(112,60.5),108.2,57.4)));
        group.Children.Add(new GeometryDrawing(sheen,null,new EllipseGeometry(new Point(112,34),68,14)));
        // Trailing thought dots (exact Fig[1] & Fig[2] positions)
        group.Children.Add(new GeometryDrawing(dotFill,midPen,new EllipseGeometry(new Point(83,134),12.5,7.2)));
        group.Children.Add(new GeometryDrawing(dotFill,smallPen,new EllipseGeometry(new Point(109.2,154.5),8.4,5.2)));
        var image=new DrawingImage(group);image.Freeze();return image;
    }

    static BitmapSource BuildAppearanceIconBitmap(string assets,BitmapSource defaultSheet,string name){
        const double size=18;
        const double r=8.2;
        double c=size/2.0;
        var visual=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
        using(var dc=visual.RenderOpen()){
            dc.PushClip(new RectangleGeometry(new Rect(0,0,size,size)));
            if(name==null){
                var bg=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#333B52"));bg.Freeze();
                var ring=new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8BB9FE")),1.2);ring.Freeze();
                dc.DrawEllipse(bg,ring,new Point(c,c),r,r);
                var star=new StreamGeometry();
                using(var ctx=star.Open()){
                    double sr=4.5,k=0.25;
                    ctx.BeginFigure(new Point(c,c-sr),true,true);
                    ctx.QuadraticBezierTo(new Point(c+sr*k,c-sr*k),new Point(c+sr,c),true,true);
                    ctx.QuadraticBezierTo(new Point(c+sr*k,c+sr*k),new Point(c,c+sr),true,true);
                    ctx.QuadraticBezierTo(new Point(c-sr*k,c+sr*k),new Point(c-sr,c),true,true);
                    ctx.QuadraticBezierTo(new Point(c-sr*k,c-sr*k),new Point(c,c-sr),true,true);
                }
                star.Freeze();
                var starBrush=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A8C7FA"));starBrush.Freeze();
                dc.DrawGeometry(starBrush,null,star);
            }else{
                bool isClaude=name=="Claude娘";
                string file=name=="Gemini"?null:(isClaude?"claude.png":(name.ToLowerInvariant()+".png"));
                string bgHex=name=="Gemini"?"#E6F1FF":name=="Hydrogen"?"#FFFBE4":name=="Carbon"?"#EEEEF8":isClaude?"#FFF2E6":"#F1E7FF";
                string ringHex=name=="Gemini"?"#5AA9FF":name=="Hydrogen"?"#FFB84D":name=="Carbon"?"#9DA3C8":isClaude?"#D97757":"#9D6BFF";
                BitmapSource src=defaultSheet;
                if(file!=null){
                    try{
                        string path=Path.Combine(assets,file);
                        if(File.Exists(path)){
                            var thumb=new BitmapImage();
                            thumb.BeginInit();
                            thumb.CacheOption=BitmapCacheOption.OnLoad;
                            thumb.DecodePixelWidth=128;
                            thumb.UriSource=new Uri(path);
                            thumb.EndInit();
                            thumb.Freeze();
                            src=thumb;
                        }
                    }catch(Exception){}
                }
                var bg=new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));bg.Freeze();
                dc.DrawEllipse(bg,null,new Point(c,c),r,r);
                if(src!=null){
                    dc.PushClip(new EllipseGeometry(new Point(c,c),r-0.4,r-0.4));
                    if(isClaude){
                        double drawW=r*2.20;
                        double drawH=src.PixelWidth>0?drawW*src.PixelHeight/src.PixelWidth:drawW;
                        dc.DrawImage(src,new Rect(c-drawW*0.50,c-drawH*0.44,drawW,drawH));
                    }else{
                        double scale=(r*2.45)/560.0;
                        double fx=c-865.0*scale,fy=c-825.0*scale;
                        double drawW=1254.0*scale;
                        double drawH=src.PixelWidth>0?drawW*src.PixelHeight/src.PixelWidth:drawW;
                        dc.DrawImage(src,new Rect(fx,fy,drawW,drawH));
                    }
                    dc.Pop();
                }
                var ring=new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(ringHex)),1.3);ring.Freeze();
                dc.DrawEllipse(null,ring,new Point(c,c),r,r);
            }
            dc.Pop();
        }
        // Rasterize once at 36x36 (200% DPI) so the full 1254x1254 source PNGs are immediately eligible for GC.
        var rtb=new RenderTargetBitmap(36,36,192,192,PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    UIElement BuildCachedAppearanceIcon(string name,bool crawler){
        string key=(crawler?"crawler:":"good:")+(name??"__auto__");
        ImageSource bmp;
        if(!builtInIconCache.TryGetValue(key,out bmp)){
            if(crawler && name!=null){
                string file=name=="Gemini"?"character-sheet.crawler.png":(name.ToLowerInvariant()+".crawler.png");
                string path=Path.Combine(assetsDir,file);
                if(File.Exists(path))bmp=CustomSkins.BuildThumbnailFromPath(path,3);
            }
            if(bmp==null)bmp=BuildAppearanceIconBitmap(assetsDir,defaultSheet,name);
            builtInIconCache[key]=bmp;
        }
        var icon=new Image{Source=bmp,Width=18,Height=18,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
        return icon;
    }

    // Both pieces sample the same original artwork. WPF clips the outside background
    // and the thought bubble separately so hiding the bubble leaves the portrait intact.
    static Image ArtPart(BitmapSource sheet,string assets,string piece) {
        return new Image{Source=MascotMedia.ClipSheet(sheet,Path.Combine(assets,piece+".clip")),Stretch=Stretch.Fill};
    }
    // Called on the widget dispatcher by the host model-selection integration.
    internal void SetSelectedModel(string modelId) {
        Dispatcher.VerifyAccess();
        bool modelChanged=!string.Equals(currentModel,modelId,StringComparison.OrdinalIgnoreCase);
        if(modelChanged){
            preferredQuotaGroup=null;
            StopBlink();
        }
        currentModel=modelId;
        if(modelChanged && latestQuotaGroups!=null)UpdateMiniQuotaDisplay(latestQuotaGroups);
        var portrait=button.Content as Image;
        var before=portrait==null?null:portrait.Source;
        media.Select(currentModel,pinnedName);
        if(modelChanged && latestQuotaGroups!=null)media.SetLowWeekly(IsWeeklyQuotaLow(latestQuotaGroups));
        if(shown && !pressed && portrait!=null && !ReferenceEquals(before,portrait.Source))ReboundPortrait();
    }
    void SyncFormMenuChecks(){
        goodGirlFormItem.IsChecked=!alerts.CrawlerMode;
        crawlerFormItem.IsChecked=alerts.CrawlerMode;
    }
    internal void SwitchForm(bool crawler){
        bool changed=alerts.CrawlerMode!=crawler;
        alerts.CrawlerMode=crawler;
        SyncFormMenuChecks();
        media.SetCrawlerMode(crawler);
        if(!changed){
            SyncSettingsWindow();
            return;
        }
        alerts.Save(alertsPath);
        string nextPinned=pinnedName;
        if(crawler){
            bool isCrawlerCompatible=nextPinned==null ||
                string.Equals(nextPinned,"Gemini",StringComparison.OrdinalIgnoreCase) ||
                media.IsPatrolCustomSkin(nextPinned);
            if(!isCrawlerCompatible)nextPinned=null;
        }else{
            if(media.IsPatrolCustomSkin(nextPinned))nextPinned=null;
        }
        RebuildAppearanceMenu();
        ChooseAppearance(nextPinned);
    }
    void RebuildAppearanceMenu(){
        appearanceMenu.Items.Clear();
        Style itemStyle=sizeMenu.Resources.Contains("WidgetItem")?(Style)sizeMenu.Resources["WidgetItem"]:null;
        Style sepStyle=sizeMenu.Resources.Contains("WidgetSeparator")?(Style)sizeMenu.Resources["WidgetSeparator"]:null;
        bool crawler=alerts.CrawlerMode;
        string[] builtIns=crawler
            ?new string[]{null,"Gemini"}
            :new string[]{null,"Gemini","Hydrogen","Carbon","Argon","Claude娘"};
        foreach(string name in builtIns){
            var item=new MenuItem{Header=name??"跟随模型",Tag=name,IsCheckable=true,IsChecked=Equals(pinnedName,name),
                Icon=BuildCachedAppearanceIcon(name,crawler)};
            if(itemStyle!=null)item.Style=itemStyle;
            item.Click+=(s,e)=>ChooseAppearance(name);
            appearanceMenu.Items.Add(item);
        }
        var filteredCustoms=new List<CustomSkinInfo>();
        foreach(var skin in media.CustomSkinList){
            if(crawler?skin.Patrol:!skin.Patrol)filteredCustoms.Add(skin);
        }
        if(filteredCustoms.Count>0){
            var sep=new Separator();
            if(sepStyle!=null)sep.Style=sepStyle;
            appearanceMenu.Items.Add(sep);
            foreach(var skin in filteredCustoms){
                string key=skin.Key;
                string cacheKey=(skin.IdlePath??"")+"|"+skin.IdleFrames;
                ImageSource thumb;
                if(!customIconCache.TryGetValue(cacheKey,out thumb)){
                    thumb=CustomSkins.BuildThumbnailFromPath(skin.IdlePath,skin.IdleFrames);
                    if(thumb!=null)customIconCache[cacheKey]=thumb;
                }
                var icon=thumb==null?null:new Image{Source=thumb,Width=18,Height=18,Stretch=Stretch.Uniform};
                var item=new MenuItem{Header=skin.Name,Tag=key,IsCheckable=true,IsChecked=Equals(pinnedName,key),Icon=icon};
                if(itemStyle!=null)item.Style=itemStyle;
                item.Click+=(s,e)=>ChooseAppearance(key);
                appearanceMenu.Items.Add(item);
            }
        }
    }
    void RebuildShowMenu(){
        showAnimMenu.Items.Clear();
        var shows=media.ActiveSkinShows;
        if(shows==null || shows.Count==0){
            showAnimMenu.Visibility=Visibility.Collapsed;
            return;
        }
        Style itemStyle=sizeMenu.Resources.Contains("WidgetItem")?(Style)sizeMenu.Resources["WidgetItem"]:null;
        Style sepStyle=sizeMenu.Resources.Contains("WidgetSeparator")?(Style)sizeMenu.Resources["WidgetSeparator"]:null;
        var offItem=new MenuItem{Header="关闭（恢复正常）",Tag=null,IsCheckable=true,IsChecked=media.ActiveShowId==null};
        if(itemStyle!=null)offItem.Style=itemStyle;
        offItem.Click+=(s,e)=>ChooseShowAnimation(null);
        showAnimMenu.Items.Add(offItem);
        var sep=new Separator();
        if(sepStyle!=null)sep.Style=sepStyle;
        showAnimMenu.Items.Add(sep);
        foreach(var show in shows){
            string sid=show.Id;
            var item=new MenuItem{Header=show.Name,Tag=sid,IsCheckable=true,
                IsChecked=string.Equals(media.ActiveShowId,sid,StringComparison.OrdinalIgnoreCase)};
            if(itemStyle!=null)item.Style=itemStyle;
            item.Click+=(s,e)=>ChooseShowAnimation(string.Equals(media.ActiveShowId,sid,StringComparison.OrdinalIgnoreCase)?null:sid);
            showAnimMenu.Items.Add(item);
        }
        showAnimMenu.Visibility=Visibility.Visible;
    }
    internal void ChooseShowAnimation(string showId){
        media.SetActiveShow(showId);
        spriteAnimOriginElapsed=lifetime.Elapsed;
        foreach(var entry in showAnimMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.IsChecked=string.Equals(item.Tag as string,media.ActiveShowId,StringComparison.OrdinalIgnoreCase);
        }
        UpdateBreathingVisual();
        SyncPatrolWallTransform(button.Width,button.Height);
        SyncPatrolTimersAndMenu();
        if(shown){placedZoom=0;Place(true);}
    }
    void ApplyAppearance(string name){
        pinnedName=name;
        bool needFormSync=false;
        if(media.IsPatrolCustomSkin(name) && !alerts.CrawlerMode){
            alerts.CrawlerMode=true;
            needFormSync=true;
        }else if(alerts.CrawlerMode && (
            string.Equals(name,"Hydrogen",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name,"Carbon",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name,"Argon",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name,"Claude娘",StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(name) && name.StartsWith(CustomSkinInfo.IdPrefix,StringComparison.OrdinalIgnoreCase) && !media.IsPatrolCustomSkin(name)))){
            alerts.CrawlerMode=false;
            needFormSync=true;
        }
        if(needFormSync){
            media.SetCrawlerMode(alerts.CrawlerMode);
            SyncFormMenuChecks();
            alerts.Save(alertsPath);
            RebuildAppearanceMenu();
        }
        StopBlink();
        bool wasPatrol=media.IsPatrolSkin;
        double prevShowScale=media.ActiveShowScale;
        double prevShowAspect=media.ActiveShowAspect;
        double prevShowInset=media.ActiveShowHitboxInset;
        foreach(var entry in appearanceMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.IsChecked=Equals(item.Tag,name);
        }
        media.Select(currentModel,pinnedName);
        bool showLayoutChanged=Math.Abs(prevShowScale-media.ActiveShowScale)>0.001 ||
            Math.Abs(prevShowAspect-media.ActiveShowAspect)>0.001 ||
            Math.Abs(prevShowInset-media.ActiveShowHitboxInset)>0.001;
        if(media.IsPatrolSkin){
            StopMicroAnimations();
            if(!wasPatrol){
                patrolDir=dock.Fraction<=0.05?1:-1;
                patrolResumeAt=lifetime.Elapsed+TimeSpan.FromMilliseconds(250);
            }
            SetPortraitFacing(PatrolFacingScale());
            SyncPatrolWallTransform(button.Width,button.Height);
            SyncPatrolEdgeChecks();
            if(shown)Place(true);
        }else if(wasPatrol || showLayoutChanged){
            SyncPatrolWallTransform(button.Width,button.Height);
            SetPortraitFacing(dock.IsLeft?-1:1);
            if(shown)Place(true);
        }
        RebuildShowMenu();
        SyncPatrolTimersAndMenu();
        UpdateMiniPeekVisual(false);
        SyncSettingsWindow();
    }
    void LoadAppearance(){
        customIconCache.Clear();
        media.ReloadCustomSkins(skinsDir);
        string stored=null;
        savedAppearance=null;
        try{
            if(appearancePath!=null){
                stored=File.ReadAllText(appearancePath).Trim();
                savedAppearance=stored;
            }
        }catch(FileNotFoundException){savedAppearance="auto";}
        catch(DirectoryNotFoundException){savedAppearance="auto";}
        catch(IOException){}catch(UnauthorizedAccessException){}
        if(media.IsPatrolCustomSkin(stored) && !alerts.CrawlerMode){
            alerts.CrawlerMode=true;
            media.SetCrawlerMode(true);
            SyncFormMenuChecks();
            alerts.Save(alertsPath);
        }
        RebuildAppearanceMenu();
        string name=null;
        if(!string.IsNullOrWhiteSpace(stored)){
            foreach(var entry in appearanceMenu.Items){
                var item=entry as MenuItem;
                if(item!=null && string.Equals(item.Tag as string,stored,StringComparison.OrdinalIgnoreCase))name=item.Tag as string;
            }
        }
        ApplyAppearance(name);
    }
    void ChooseAppearance(string name){
        ApplyAppearance(name);
        string setting=name??"auto";
        if(appearancePath==null || savedAppearance==setting)return;
        string temporary=appearancePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(appearancePath));
            try{
                File.WriteAllText(temporary,setting);
                if(File.Exists(appearancePath))File.Replace(temporary,appearancePath,null);
                else File.Move(temporary,appearancePath);
                savedAppearance=setting;
            }finally{if(File.Exists(temporary))File.Delete(temporary);}
        }catch(IOException){ShowNotice("形象已切换，本次选择未能保存。");}
        catch(UnauthorizedAccessException){ShowNotice("形象已切换，本次选择未能保存。");}
    }
    string FormatLayout(){
        int zoom=(int)Math.Round(zoomSlider.Value);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,"zoom={0}\nedge={1}\nfraction={2:R}",
            zoom,dock.EdgeName,dock.Fraction);
    }
    void LoadLayout(){
        savedLayout=null;
        loadingLayout=true;
        try{
            if(layoutPath!=null && File.Exists(layoutPath)){
                string edgeName=null;
                double fraction=1.0;
                bool hasFraction=false;
                foreach(string raw in File.ReadAllLines(layoutPath)){
                    int eq=raw.IndexOf('=');
                    if(eq<=0)continue;
                    string key=raw.Substring(0,eq).Trim();
                    string val=raw.Substring(eq+1).Trim();
                    int z;
                    double f;
                    if(key.Equals("zoom",StringComparison.OrdinalIgnoreCase) && int.TryParse(val,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out z)){
                        z=Math.Min(200,Math.Max(50,z));
                        z=(int)(Math.Round(z/5.0)*5);
                        zoomSlider.Value=z;
                    }else if(key.Equals("edge",StringComparison.OrdinalIgnoreCase)){
                        edgeName=val;
                    }else if(key.Equals("fraction",StringComparison.OrdinalIgnoreCase) && double.TryParse(val,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out f)){
                        fraction=f;hasFraction=true;
                    }
                }
                if(edgeName!=null && hasFraction && dock.Restore(edgeName,fraction)){
                    SetPortraitFacing(media.IsPatrolSkin?PatrolFacingScale():(dock.IsLeft?-1:1));
                    SyncPatrolWallTransform(button.Width,button.Height);
                    SyncPatrolEdgeChecks();
                    placedZoom=0;
                }
            }
            savedLayout=FormatLayout();
        }catch(IOException){savedLayout=FormatLayout();}
        catch(UnauthorizedAccessException){savedLayout=FormatLayout();}
        finally{loadingLayout=false;}
    }
    void SaveLayout(){
        if(loadingLayout || layoutPath==null || (!leader && savedLayout==null))return;
        string setting=FormatLayout();
        if(savedLayout==setting)return;
        string temporary=layoutPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(layoutPath));
            try{
                File.WriteAllText(temporary,setting);
                if(File.Exists(layoutPath))File.Replace(temporary,layoutPath,null);
                else File.Move(temporary,layoutPath);
                savedLayout=setting;
            }finally{if(File.Exists(temporary))File.Delete(temporary);}
        }catch(IOException){}
        catch(UnauthorizedAccessException){}
    }
    void ApplyModelSnapshot(string model,int revision){
        // A rebuilt or temporarily disabled selector gives no evidence of a switch.
        if(revision==modelRevision && !string.IsNullOrWhiteSpace(model))SetSelectedModel(model);
    }
    void ResetBubbleIdle(){
        if(!expanded)return;
        if(bubbleIdle.IsEnabled)idleDeadline=lifetime.Elapsed+IdleTimeout;
        else ArmBubbleIdle(IdleTimeout);
    }
    void ArmBubbleIdle(TimeSpan remaining){
        idleDeadline=lifetime.Elapsed+remaining;
        bubbleIdle.Stop();bubbleIdle.Interval=remaining;bubbleIdle.Start();
    }
    void AnimateBubbleOpen(){
        bubble.RenderTransformOrigin=bubbleTail==EdgeDock.BubbleTail.Left?new Point(0.05,0.5)
            :(bubbleTail==EdgeDock.BubbleTail.TopLeft?new Point(0.25,0.12)
            :(bubbleTail==EdgeDock.BubbleTail.BottomLeft?new Point(0.25,0.88):new Point(0.5,0.88)));
        var ease=new BackEase{Amplitude=0.32,EasingMode=EasingMode.EaseOut};
        var pop=new DoubleAnimation(0.88,1.0,TimeSpan.FromMilliseconds(165)){EasingFunction=ease,FillBehavior=FillBehavior.Stop};
        bubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty,pop);
        bubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty,pop);
        bubble.BeginAnimation(OpacityProperty,new DoubleAnimation(0.0,1.0,TimeSpan.FromMilliseconds(125)){FillBehavior=FillBehavior.Stop});
    }
    void ResetQuoteStyle(){
        if(!quoteBubble)return;
        quoteBubble=false;
        quoteRawText=null;
        message.FontFamily=BalanceCard.BubbleFont;
        message.FontSize=14;
        message.FontWeight=FontWeights.Normal;
        message.LineHeight=double.NaN;
        message.LineStackingStrategy=LineStackingStrategy.MaxHeight;
        message.Width=BalanceCard.ContentWidth;
        bubbleContent.Width=bubbleTail==EdgeDock.BubbleTail.Left?138:BalanceCard.ContentWidth;
        bubbleContent.MaxHeight=83;
    }
    void ApplyQuoteLayout(string line){
        bool beside=bubbleTail==EdgeDock.BubbleTail.Left;
        string[] lines=BalanceCard.SplitQuoteLines(line);
        double lh;
        double size=BalanceCard.FitQuoteFontSize(lines,beside,out lh);
        message.FontFamily=BalanceCard.QuoteFont;
        message.FontWeight=FontWeights.Bold;
        message.FontSize=size;
        message.LineHeight=lh;
        message.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
        message.Width=(line!=null && line.Trim().Length>24)?(beside?132:178):double.NaN;
        message.Text=string.Join("\n",lines);
        bubbleContent.Width=beside?138:188;
        bubbleContent.MaxHeight=beside?96:92;
    }
    void Collapse(){
        bubbleIdle.Stop();
        quoteDeadline=TimeSpan.Zero;
        ResetQuoteStyle();
        media.SetQuoteExpression(null);
        bubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        bubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
        bubble.BeginAnimation(OpacityProperty,null);
        bubble.Opacity=1.0;
        bubbleContent.Child=message;
        approvalBubble=false;usageBubble=false;balanceBubble=false;
        preferredQuotaGroup=null;
        expanded=false;retry=false;generation++;
        message.Text=String.Empty;
        bubble.Visibility=Visibility.Collapsed;
        if(media.IsPatrolSkin)patrolResumeAt=lifetime.Elapsed+TimeSpan.FromMilliseconds(450);
        UpdateMiniPeekVisual(true);
    }
    void ClickMascot(){
        if(expanded){
            bool wasBalance=balanceBubble;
            Collapse();
            if(wasBalance)quoteDeadline=lifetime.Elapsed+TimeSpan.FromSeconds(1);
            return;
        }
        if(lifetime.Elapsed<quoteDeadline){
            quoteDeadline=TimeSpan.Zero;
            string line=null;
            try{line=(media.IsClaudeSkin?claudeQuotes:quotes).Pick();}catch(IOException){}catch(UnauthorizedAccessException){}
            if(line!=null){
                ShowQuote(line);
                return;
            }
        }
        Query();
    }
    void OpenQuoteEditor(){
        sizeMenu.IsOpen=false;
        quoteDeadline=TimeSpan.Zero;
        if(quoteEditor!=null){quoteEditor.RefreshTitleBarTheme(RefreshMenuTheme());quoteEditor.WindowState=WindowState.Normal;quoteEditor.Activate();return;}
        bool dark=RefreshMenuTheme();
        try{quoteEditor=new QuoteEditor(quotes,sizeMenu.Resources,dark);}
        catch(IOException){ShowNotice("语录读取失败，请稍后重试。");return;}
        catch(UnauthorizedAccessException){ShowNotice("没有权限读取语录文件。");return;}
        if(host!=IntPtr.Zero)new WindowInteropHelper(quoteEditor).Owner=host;
        quoteEditor.Closed+=(s,e)=>quoteEditor=null;
        quoteEditor.Show();
    }
    void OpenClaudeQuoteEditor(){
        sizeMenu.IsOpen=false;
        quoteDeadline=TimeSpan.Zero;
        if(claudeQuoteEditor!=null){claudeQuoteEditor.RefreshTitleBarTheme(RefreshMenuTheme());claudeQuoteEditor.WindowState=WindowState.Normal;claudeQuoteEditor.Activate();return;}
        bool dark=RefreshMenuTheme();
        try{claudeQuoteEditor=new QuoteEditor(claudeQuotes,sizeMenu.Resources,dark,"管理 Claude 语录","Claude 形象下连续点击时随机弹出的语录");}
        catch(IOException){ShowNotice("语录读取失败，请稍后重试。");return;}
        catch(UnauthorizedAccessException){ShowNotice("没有权限读取语录文件。");return;}
        if(host!=IntPtr.Zero)new WindowInteropHelper(claudeQuoteEditor).Owner=host;
        claudeQuoteEditor.Closed+=(s,e)=>claudeQuoteEditor=null;
        claudeQuoteEditor.Show();
    }
    void OpenSoundEditor(){
        sizeMenu.IsOpen=false;quoteDeadline=TimeSpan.Zero;
        if(soundEditor!=null){soundEditor.RefreshTitleBarTheme(RefreshMenuTheme());soundEditor.WindowState=WindowState.Normal;soundEditor.Activate();return;}
        soundEditor=new SoundEditor(customSounds,sizeMenu.Resources,RefreshMenuTheme());
        if(host!=IntPtr.Zero)new WindowInteropHelper(soundEditor).Owner=host;
        soundEditor.Closed+=(s,e)=>soundEditor=null;
        soundEditor.Show();
    }
    void OpenUsageWindow(){
        sizeMenu.IsOpen=false;quoteDeadline=TimeSpan.Zero;
        if(usageWindow!=null){usageWindow.RefreshTitleBarTheme(RefreshMenuTheme());usageWindow.Reload(true);usageWindow.WindowState=WindowState.Normal;usageWindow.Activate();return;}
        usageWindow=new UsageWindow(historyPath,sizeMenu.Resources,RefreshMenuTheme());
        if(host!=IntPtr.Zero)new WindowInteropHelper(usageWindow).Owner=host;
        usageWindow.Closed+=(s,e)=>usageWindow=null;
        usageWindow.Show();
    }
    void SyncSettingsWindow(){
        if(settingsWindow!=null)settingsWindow.SyncFromHost();
    }
    void ApplyShowAllModels(bool enabled){
        alerts.ShowAllModels=enabled;
        showAllModelsItem.IsChecked=enabled;
        alerts.Save(alertsPath);
        inFlight=null;
        nextRefillCheck=DateTime.MinValue;
        if(balanceBubble)LoadBalance();
        else if(shown)ReadBalance();
    }
    internal void SetDockEdge(string edgeName){
        string targetEdge=string.IsNullOrWhiteSpace(edgeName)?"Right":edgeName.Trim();
        if(!targetEdge.Equals("Left",StringComparison.OrdinalIgnoreCase) &&
           !targetEdge.Equals("Right",StringComparison.OrdinalIgnoreCase) &&
           !targetEdge.Equals("Top",StringComparison.OrdinalIgnoreCase) &&
           !targetEdge.Equals("Bottom",StringComparison.OrdinalIgnoreCase))return;
        if(media.IsPatrolSkin){
            if(alerts.PatrolLoop){
                alerts.PatrolLoop=false;
                alerts.Save(alertsPath);
            }
            double nextFrac=string.Equals(dock.EdgeName,targetEdge,StringComparison.OrdinalIgnoreCase)?dock.Fraction:0.5;
            dock.Restore(targetEdge,nextFrac);
            patrolDir=dock.Fraction<=0.05?1:-1;
            placedZoom=0;
            SetPortraitFacing(PatrolFacingScale());
            SyncPatrolWallTransform(button.Width,button.Height);
            SyncPatrolEdgeChecks();
            patrolResumeAt=lifetime.Elapsed+TimeSpan.FromMilliseconds(250);
            if(shown && surface!=null && !surface.IsDisposed)Place(true);
            SyncSettingsWindow();
            SaveLayout();
            return;
        }
        bool wasLeft=dock.IsLeft;
        if(string.Equals(dock.EdgeName,targetEdge,StringComparison.OrdinalIgnoreCase))return;
        dock.Restore(targetEdge,dock.Fraction);
        placedZoom=0;
        double target=dock.IsLeft?-1:1;
        if(shown && wasLeft!=dock.IsLeft)FlipPortrait(target);else SetPortraitFacing(target);
        SyncPatrolWallTransform(button.Width,button.Height);
        SyncPatrolEdgeChecks();
        if(shown && surface!=null && !surface.IsDisposed)Place(true);
        SyncSettingsWindow();
        UpdateMiniPeekVisual(false);
        SaveLayout();
    }
    void SetDockEdgeFromSettings(bool left){
        SetDockEdge(left?"Left":"Right");
    }
    void OpenSettingsWindow(){
        sizeMenu.IsOpen=false;quoteDeadline=TimeSpan.Zero;
        if(settingsWindow!=null){settingsWindow.RefreshTitleBarTheme(RefreshMenuTheme());settingsWindow.SyncFromHost();settingsWindow.WindowState=WindowState.Normal;settingsWindow.Activate();return;}
        var cb=new SettingsHost{
            GetZoom=()=>zoomSlider.Value,
            SetZoom=v=>{
                updatingZoomFromSettings=true;
                try{zoomSlider.Value=Math.Min(200,Math.Max(50,v));}
                finally{updatingZoomFromSettings=false;}
            },
            CommitZoom=SaveLayout,
            IsLeftDock=()=>dock.IsLeft,
            SetLeftDock=SetDockEdgeFromSettings,
            GetDockEdge=()=>dock.EdgeName,
            SetDockEdge=SetDockEdge,
            IsCrawlerMode=()=>alerts.CrawlerMode,
            SetCrawlerMode=SwitchForm,
            GetPinnedSkin=()=>pinnedName,
            SelectSkin=ChooseAppearance,
            GetCustomSkins=()=>media.CustomSkinList,
            ImportSkin=(name,idlePath,pressedPath)=>{
                string err;
                var info=CustomSkins.ImportPng(skinsDir,name,idlePath,pressedPath,"",out err);
                if(info==null)return null;
                customIconCache.Clear();
                media.ReloadCustomSkins(skinsDir);
                RebuildAppearanceMenu();
                ChooseAppearance(info.Key);
                return info;
            },
            DeleteSkin=id=>{
                bool removed=CustomSkins.Remove(skinsDir,id);
                if(!removed)return false;
                string removedKey=CustomSkinInfo.IdPrefix+id;
                customIconCache.Clear();
                media.ReloadCustomSkins(skinsDir);
                RebuildAppearanceMenu();
                if(string.Equals(pinnedName,removedKey,StringComparison.OrdinalIgnoreCase)){
                    ChooseAppearance(null);
                }else{
                    media.Select(currentModel,pinnedName);
                    RebuildShowMenu();
                    SyncPatrolTimersAndMenu();
                    if(shown){placedZoom=0;Place(true);}
                }
                return true;
            },
            OpenSkinsFolder=()=>{
                if(string.IsNullOrWhiteSpace(skinsDir))return;
                try{
                    Directory.CreateDirectory(skinsDir);
                    Process.Start(new ProcessStartInfo{FileName=skinsDir,UseShellExecute=true});
                }catch(Exception){}
            },
            GetAlerts=()=>alerts,
            ApplyAlerts=next=>{
                bool showAllChanged=alerts.ShowAllModels!=next.ShowAllModels;
                bool miniChanged=alerts.MiniPeek!=next.MiniPeek;
                bool renderChanged=alerts.SoftwareRender!=next.SoftwareRender;
                alerts.RefillToast=next.RefillToast;
                alerts.WeeklyResetAlert=next.WeeklyResetAlert;
                alerts.ApprovalAlert=next.ApprovalAlert;
                alerts.WorkingPulse=next.WorkingPulse;
                alerts.ShowAllModels=next.ShowAllModels;
                alerts.MiniPeek=next.MiniPeek;
                alerts.MultiSession=next.MultiSession;
                alerts.SoftwareRender=next.SoftwareRender;
                alerts.MicroAnim=next.MicroAnim;
                if(!alerts.MicroAnim){
                    StopMicroAnimations();
                }
                if(!alerts.MultiSession){
                    otherWaitingCount=0;
                    otherWaitingNotified=false;
                    latestWindows.Clear();
                }
                miniPeekItem.IsChecked=alerts.MiniPeek;
                showAllModelsItem.IsChecked=alerts.ShowAllModels;
                if(renderChanged)ApplyRenderMode();
                if(showAllChanged)ApplyShowAllModels(alerts.ShowAllModels);
                else alerts.Save(alertsPath);
                if(miniChanged && shown && surface!=null && !surface.IsDisposed){placedZoom=0;Place(true);}
                UpdateBreathingVisual();
                UpdateMiniPeekVisual(true);
            },
            OpenUsage=OpenUsageWindow,
            OpenQuotes=OpenQuoteEditor,
            OpenClaudeQuotes=OpenClaudeQuoteEditor,
            OpenSounds=OpenSoundEditor,
            OpenErrorLog=ErrorLog.OpenInExplorer,
            TestToast=TestRefillToast,
            TestWeeklyReset=TestWeeklyResetToast,
            PreviewChime=DesktopAlert.PlayChime
        };
        settingsWindow=new SettingsWindow(cb,sizeMenu.Resources,RefreshMenuTheme());
        if(host!=IntPtr.Zero)new WindowInteropHelper(settingsWindow).Owner=host;
        settingsWindow.Closed+=(s,e)=>settingsWindow=null;
        settingsWindow.Show();
    }
    void ShowBubbleNotice(string text,BalanceCard card){
        ShowBubbleNotice(text,card,IdleTimeout);
    }
    void ShowBubbleNotice(string text,BalanceCard card,TimeSpan timeout,bool animate=true){
        Collapse();expanded=true;
        UpdateMiniPeekVisual(true);
        ArmBubbleIdle(timeout);
        bubble.Visibility=Visibility.Visible;message.Text=text;
        if(card!=null)bubbleContent.Child=card;
        if(shown && animate)AnimateBubbleOpen();
    }
    void ShowNotice(string text){
        ShowBubbleNotice(text,BalanceCard.ForNotice(text));
    }
    void ShowQuote(string line){
        ShowBubbleNotice(line,null);
        quoteBubble=true;
        quoteRawText=line;
        ApplyQuoteLayout(line);
        media.SetQuoteExpression(media.IsClaudeSkin && string.Equals(line,QuoteBook.ClaudeCoverQuote,StringComparison.Ordinal)?".cover.png":null);
    }
    internal void ApplyRenderMode(){
        bool sw=alerts.SoftwareRender;
        var mode=sw?RenderMode.SoftwareOnly:RenderMode.Default;
        if(surface!=null && !surface.IsDisposed && surface.CompositionTarget!=null && surface.CompositionTarget.RenderMode!=mode)
            surface.CompositionTarget.RenderMode=mode;
        // Disable BitmapCache on animated sprites to avoid 24fps offscreen render-target churn.
        if(sw || media.HasSpriteAnimation){
            if(portrait.CacheMode!=null)portrait.CacheMode=null;
        }else{
            if(portrait.CacheMode==null)portrait.CacheMode=new BitmapCache(2.0);
        }
    }
    void LoadAlerts(){
        alerts=AlertSettings.Load(alertsPath);
        media.SetCrawlerMode(alerts.CrawlerMode);
        SyncFormMenuChecks();
        miniPeekItem.IsChecked=alerts.MiniPeek;
        showAllModelsItem.IsChecked=alerts.ShowAllModels;
        SyncPatrolEdgeChecks();
        ApplyRenderMode();
        SyncSettingsWindow();
        if(!alerts.MicroAnim)StopMicroAnimations();
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
    }
    void SetMiniHover(bool hovered){
        miniLeaveTimer.Stop();
        if(hovered)NoteActivity(true);
        if(miniHovered==hovered)return;
        miniHovered=hovered;
        UpdateMiniPeekVisual(true);
    }
    void ScheduleMiniLeave(){
        if(!alerts.MiniPeek){SetMiniHover(false);return;}
        miniLeaveTimer.Stop();
        miniLeaveTimer.Start();
    }
    bool IsBottomDockedForPeek(){
        string edge=dock.EdgeName;
        return edge=="Bottom" || ((edge=="Left" || edge=="Right") && dock.Fraction>=0.80);
    }
    internal bool ShouldCollapseMiniPeek(){
        return alerts.MiniPeek && !media.IsPatrolSkin && IsBottomDockedForPeek() && shown && !miniHovered && !expanded && !pressed && !dragging
            && !sizeMenu.IsOpen && !approvalPending && (!alerts.MultiSession || otherWaitingCount==0) && !closedForSession;
    }
    internal void UpdateMiniPeekVisual(bool animate){
        bool collapse=ShouldCollapseMiniPeek();
        double targetY=collapse?Math.Round(button.Height*0.58):0.0;
        double badgeY=collapse?Math.Round(targetY*0.72):0.0;
        button.ClipToBounds=collapse;
        miniQuotaPill.Visibility=collapse?Visibility.Visible:Visibility.Collapsed;
        bool stateChanged=collapse!=miniCollapsedVisual || Math.Abs(miniTargetY-targetY)>0.5;
        if(!stateChanged && animate)return;
        if(!stateChanged && !animate && Math.Abs(portraitPeek.Y-targetY)<=0.5)return;
        miniCollapsedVisual=collapse;
        miniTargetY=targetY;
        if(animate && shown){
            var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
            var slide=new DoubleAnimation(portraitPeek.Y,targetY,TimeSpan.FromMilliseconds(210)){
                EasingFunction=ease,FillBehavior=FillBehavior.Stop
            };
            portraitPeek.Y=targetY;
            portraitPeek.BeginAnimation(TranslateTransform.YProperty,slide);
            var badgeSlide=new DoubleAnimation(workingBadgeOffset.Y,badgeY,TimeSpan.FromMilliseconds(210)){
                EasingFunction=ease,FillBehavior=FillBehavior.Stop
            };
            workingBadgeOffset.Y=badgeY;
            workingBadgeOffset.BeginAnimation(TranslateTransform.YProperty,badgeSlide);
        }else{
            portraitPeek.BeginAnimation(TranslateTransform.YProperty,null);
            portraitPeek.Y=targetY;
            workingBadgeOffset.BeginAnimation(TranslateTransform.YProperty,null);
            workingBadgeOffset.Y=badgeY;
        }
    }
    void UpdateMiniQuotaDisplay(List<Quota.Group> groups){
        if(groups==null || groups.Count==0)return;
        latestQuotaGroups=groups;
        Quota.Entry fh=null,wk=null;
        int start=BalanceCard.PickInitialGroupIndex(groups,currentModel,preferredQuotaGroup);
        for(int step=0;step<groups.Count;step++){
            var g=groups[(start+step)%groups.Count];
            if(g==null || g.Entries==null)continue;
            foreach(var e in g.Entries){
                if(e==null)continue;
                var p=Quota.PeriodOf(e.Window,e.Label,e.Id);
                if(p==Quota.Period.FiveHours && fh==null)fh=e;
                else if(p==Quota.Period.Weekly && wk==null)wk=e;
            }
            if(fh!=null || wk!=null)break;
        }
        if(fh==null && wk==null)return;
        decimal primary=fh!=null && fh.Fraction.HasValue?fh.Fraction.Value:(wk!=null && wk.Fraction.HasValue?wk.Fraction.Value:1m);
        miniQuotaDot.Fill=primary<0.15m?MiniDotLow:(primary<0.40m?MiniDotMid:MiniDotHigh);
        string s1=fh!=null?(fh.Value??""):"";
        string s2=wk!=null?(wk.Value??""):"";
        miniQuotaText.Text=s1!="" && s2!=""?(s1+" | "+s2):(s1!=""?s1:s2);
    }
    internal void SetAgentWorking(bool active){
        SetActiveTurnCount(active?Math.Max(1,activeTurnCount):0);
    }
    internal void SetActiveTurnCount(int count){
        int normalized=Math.Max(0,count);
        bool active=normalized>0;
        bool finished=agentWorking && !active;
        bool changed=active!=agentWorking || normalized!=activeTurnCount;
        activeTurnCount=normalized;
        agentWorking=active;
        media.SetWorking(active);
        if(changed)spriteAnimOriginElapsed=lifetime.Elapsed;
        if(active){
            nextUiaCheck=DateTime.MinValue;
            NoteActivity(false);
        }
        UpdateBreathingVisual();
        SyncPatrolTimersAndMenu();
        if(changed && finished && shown && !pressed && !dragging && alerts.WorkingPulse)ReboundPortrait();
    }
    void ShowSessionBoardBubble(){
        var live=new List<MultiSession.WindowEntry>();
        foreach(var w in latestWindows){
            if(MultiSession.IsAlive(w.Handle))live.Add(w);
        }
        var windows=live.Count>0?live:MultiSession.EnumerateAntigravityWindows(host);
        var card=BalanceCard.BuildSessionBoard(activeTurnCount,windows,hwnd=>{
            Collapse();
            MultiSession.ActivateWindow(hwnd);
        });
        ShowBubbleNotice("多任务状态",card,TimeSpan.FromSeconds(10));
    }
    void PositionWorkingBadge(double zoom){
        if(zoom<=0 || placedBoundsWidth<=0)return;
        double badgeZoom=Math.Max(0.75,Math.Min(1.25,zoom));
        workingBadgeScale.ScaleX=badgeZoom;workingBadgeScale.ScaleY=badgeZoom;
        double estBadgeW=(alerts.MultiSession && (activeTurnCount>=2 || approvalPending || otherWaitingCount>0)?102.0:30.0)*badgeZoom;
        double rawBadgeX=dock.IsLeft?(placedMascotLocalX+placedMascotWidth-30*zoom):(placedMascotLocalX+6*zoom);
        double badgeX=Math.Max(2,Math.Min(Math.Max(2,placedBoundsWidth-estBadgeW),rawBadgeX));
        bool topCrawler=media.IsPatrolSkin && !media.IsPlayingShow && !dragging && dock.EdgeName=="Top";
        double badgeY=topCrawler
            ?(placedMascotLocalY+Math.Max(6*zoom,placedMascotHeight-24*zoom))
            :(placedMascotLocalY+6*zoom);
        Canvas.SetLeft(workingBadge,badgeX);Canvas.SetTop(workingBadge,Math.Max(0,badgeY));
    }
    void PositionZzzOverlay(double zoom){
        if(zoom<=0 || placedBoundsWidth<=0)return;
        double zScale=Math.Max(0.75,Math.Min(1.25,zoom));
        zzzOverlayScale.ScaleX=zScale;zzzOverlayScale.ScaleY=zScale;
        double rawX=dock.IsLeft?(placedMascotLocalX+placedMascotWidth-42*zoom):(placedMascotLocalX+placedMascotWidth-44*zoom);
        double x=Math.Max(2,Math.Min(Math.Max(2,placedBoundsWidth-46*zScale),rawX));
        double y=Math.Max(0,placedMascotLocalY-6*zoom);
        Canvas.SetLeft(zzzOverlay,x);Canvas.SetTop(zzzOverlay,y);
    }
    internal void NoteActivity(bool wakeRebound){
        lastActivityAt=lifetime.Elapsed;
        if(dozingVisual || media.IsDozing)SetDozingVisual(false,wakeRebound);
    }
    void StopBlink(){
        blinkEndTimer.Stop();
        media.SetBlinking(false);
    }
    bool IsVerticalPatrolEdge(){
        return media.IsPatrolSkin && !media.IsPlayingShow && !dragging &&
            (dock.EdgeName=="Left" || dock.EdgeName=="Right");
    }
    double ComputePatrolWallAngle(){
        if(!media.IsPatrolSkin || media.IsPlayingShow || dragging)return 0.0;
        string edge=dock.EdgeName;
        if(edge=="Top")return 180.0;
        if(edge=="Left")return 90.0;
        if(edge=="Right")return -90.0;
        return 0.0;
    }
    void SyncPatrolWallTransform(double bw,double bh){
        if(!media.IsPatrolSkin || media.IsPlayingShow || dragging){
            patrolEdgeRotate.Angle=0.0;
            patrolEdgeShift.X=0.0;
            patrolEdgeShift.Y=0.0;
            return;
        }
        double w=bw>0?bw:130.0;
        double h=bh>0?bh:128.0;
        string edge=dock.EdgeName;
        if(edge=="Top"){
            patrolEdgeRotate.Angle=180.0;
            patrolEdgeShift.X=0.0;
            patrolEdgeShift.Y=-h;
        }else if(edge=="Left"){
            patrolEdgeRotate.Angle=90.0;
            patrolEdgeShift.X=-w/2.0;
            patrolEdgeShift.Y=-h/2.0;
        }else if(edge=="Right"){
            patrolEdgeRotate.Angle=-90.0;
            patrolEdgeShift.X=w/2.0;
            patrolEdgeShift.Y=-h/2.0;
        }else{
            patrolEdgeRotate.Angle=0.0;
            patrolEdgeShift.X=0.0;
            patrolEdgeShift.Y=0.0;
        }
    }
    void SyncPatrolEdgeChecks(){
        patrolLoopItem.IsChecked=alerts.PatrolLoop;
        string cur=dock.EdgeName;
        foreach(var entry in patrolEdgeMenu.Items){
            var mi=entry as MenuItem;
            if(mi==null || ReferenceEquals(mi,patrolLoopItem))continue;
            mi.IsChecked=!alerts.PatrolLoop && string.Equals(mi.Tag as string,cur,StringComparison.OrdinalIgnoreCase);
        }
    }
    double PatrolFacingScale(){
        if(media.IsPlayingShow)return 1.0;
        bool invertedEdge=dock.EdgeName=="Top" || dock.EdgeName=="Right";
        bool forwardMatchesLeft=invertedEdge?(patrolDir>0):(patrolDir<0);
        return forwardMatchesLeft==media.PatrolFacesLeft?1.0:-1.0;
    }
    void OnPatrolRendering(object sender,EventArgs e){
        if(!shown || closedForSession || (!media.IsPatrolSkin && !media.HasSpriteAnimation)){
            SetPatrolRenderHook(false);
            return;
        }
        int fps=media.SpriteAnimationFps;
        if(fps>0 && media.HasSpriteAnimation){
            long frameIdx=(long)Math.Floor((lifetime.Elapsed-spriteAnimOriginElapsed).TotalSeconds*fps);
            media.SetSpriteFrameIndex(frameIdx);
        }
        if(media.IsPatrolSkin)StepPatrol();
    }
    void SetPatrolRenderHook(bool enable){
        if(enable==patrolRenderHooked)return;
        patrolRenderHooked=enable;
        if(enable){
            var now=lifetime.Elapsed;
            lastPatrolElapsed=now;
            spriteAnimOriginElapsed=now;
            CompositionTarget.Rendering+=OnPatrolRendering;
        }else{
            CompositionTarget.Rendering-=OnPatrolRendering;
        }
    }
    internal void SyncPatrolTimersAndMenu(){
        bool isPatrol=media.IsPatrolSkin;
        bool hasAnim=media.HasSpriteAnimation;
        miniPeekItem.Visibility=isPatrol?Visibility.Collapsed:Visibility.Visible;
        patrolSpeedMenu.Visibility=isPatrol?Visibility.Visible:Visibility.Collapsed;
        patrolEdgeMenu.Visibility=isPatrol?Visibility.Visible:Visibility.Collapsed;
        if(isPatrol)SyncPatrolEdgeChecks();
        if(shown && !closedForSession && isPatrol){
            double facing=PatrolFacingScale();
            if(Math.Abs(portraitFacing.ScaleX-facing)>0.001)SetPortraitFacing(facing);
            SyncPatrolWallTransform(button.Width,button.Height);
        }
        ApplyRenderMode();
        SetPatrolRenderHook(shown && !closedForSession && (isPatrol || hasAnim));
    }
    bool TryAdvancePatrolCorner(string edge,bool hitStart,TimeSpan nowElapsed){
        if(!alerts.PatrolLoop)return false;
        string nextEdge;
        double nextFrac;
        int nextDir;
        if(edge=="Bottom"){
            nextEdge=hitStart?"Left":"Right";
            nextFrac=1.0;
            nextDir=-1;
        }else if(edge=="Top"){
            nextEdge=hitStart?"Left":"Right";
            nextFrac=0.0;
            nextDir=1;
        }else if(edge=="Left"){
            nextEdge=hitStart?"Top":"Bottom";
            nextFrac=0.0;
            nextDir=1;
        }else if(edge=="Right"){
            nextEdge=hitStart?"Top":"Bottom";
            nextFrac=1.0;
            nextDir=-1;
        }else{
            return false;
        }
        bool nextVertical=nextEdge=="Left" || nextEdge=="Right";
        var nextMascot=new Size(130*placedZoom,(nextVertical?130:128)*placedZoom);
        var nextRange=EdgeDock.Travel(placedClient,nextMascot);
        if(nextVertical?(nextRange.Height<=1):(nextRange.Width<=1))return false;
        dock.Restore(nextEdge,nextFrac);
        var pos=dock.Position(nextRange);
        if(nextEdge=="Top")pos=new Point(pos.X,0.0);
        else if(nextEdge=="Left")pos=new Point(0.0,pos.Y);
        else if(nextEdge=="Right")pos=new Point(Math.Max(0,placedClient.Width-nextMascot.Width),pos.Y);
        else pos=new Point(pos.X,Math.Max(0,placedClient.Height-nextMascot.Height));
        mascotAt=pos;
        patrolDir=nextDir;
        patrolResumeAt=nowElapsed+TimeSpan.FromMilliseconds(160);
        SetPortraitFacing(PatrolFacingScale());
        SyncPatrolWallTransform(nextMascot.Width,nextMascot.Height);
        SyncPatrolEdgeChecks();
        SyncSettingsWindow();
        if(host!=IntPtr.Zero && surface!=null && !surface.IsDisposed)Place(false);
        return true;
    }
    internal void StepPatrol(double? dtOverride=null){
        var nowElapsed=lifetime.Elapsed;
        double dt=dtOverride.HasValue?dtOverride.Value:(nowElapsed-lastPatrolElapsed).TotalSeconds;
        lastPatrolElapsed=nowElapsed;
        if(!shown || closedForSession || !media.IsPatrolSkin){
            SetPatrolRenderHook(false);
            return;
        }
        if(patrolPaused || media.IsPlayingShow || pressed || dragging || expanded || sizeMenu.IsOpen || approvalPending ||
           button.IsMouseOver || miniQuotaPill.IsMouseOver || nowElapsed<patrolResumeAt)return;
        if(dt<=0 || dt>0.25)dt=1.0/60.0;
        if(placedClient.Width<=0 || placedClient.Height<=0 || placedZoom<=0)return;
        string edge=dock.EdgeName;
        bool vertical=edge=="Left" || edge=="Right";
        var mascot=new Size(130*placedZoom,(vertical?130:128)*placedZoom);
        var range=EdgeDock.Travel(placedClient,mascot);
        bool turned=false;
        if(vertical){
            double minY=range.Top;
            double maxY=range.Bottom;
            if(maxY<=minY+1)return;
            double nextY=mascotAt.Y+patrolDir*media.PatrolBaseSpeed*patrolSpeedMultiplier*dt;
            if(nextY<=minY){
                if(TryAdvancePatrolCorner(edge,true,nowElapsed))return;
                nextY=minY;
                patrolDir=1;
                turned=true;
            }else if(nextY>=maxY){
                if(TryAdvancePatrolCorner(edge,false,nowElapsed))return;
                nextY=maxY;
                patrolDir=-1;
                turned=true;
            }
            double wallX=edge=="Left"?0.0:Math.Max(0,placedClient.Width-mascot.Width);
            mascotAt=new Point(wallX,nextY);
            double frac=Math.Max(0.0,Math.Min(1.0,(nextY-minY)/(maxY-minY)));
            dock.Restore(edge,frac);
            if(turned){
                patrolResumeAt=nowElapsed+TimeSpan.FromMilliseconds(220);
                SetPortraitFacing(PatrolFacingScale());
            }
            if(host==IntPtr.Zero || surface==null || surface.IsDisposed)return;
            // Zero-layout fast path along vertical wall interior while bubble stays stably above mascot
            // and bounds are not corner-clipped from the bottom/top edge.
            if(!turned && placedBubbleAbove && placedHostScale>0 && placedBoundsHeight>0 && lastWidth>0 && lastHeight>0 &&
               placedEdgeName==edge && nextY>=placedBubbleHeight &&
               placedAt.Y>8 && placedAt.Y+placedMascotHeight<placedClient.Height-8){
                double boundsY=nextY-placedMascotLocalY;
                if(boundsY>=0 && boundsY+placedBoundsHeight<=placedClient.Height){
                    var origin=new POINT();
                    if(ClientToScreen(host,ref origin)){
                        int newLocalY=(int)Math.Round(boundsY*placedHostScale);
                        int newScreenX=origin.X+placedLocalX;
                        int newScreenY=origin.Y+newLocalY;
                        if(newScreenX!=lastX || newScreenY!=lastY){
                            if(SetWindowPos(surface.Handle,IntPtr.Zero,newScreenX,newScreenY,0,0,0x0215u)){
                                lastX=newScreenX;lastY=newScreenY;
                                placedLocalY=newLocalY;placedAt=mascotAt;
                            }else{Place(false);}
                        }else{
                            placedLocalY=newLocalY;placedAt=mascotAt;
                        }
                        return;
                    }
                }
            }
            Place(false);
            return;
        }
        double minX=range.Left;
        double maxX=range.Right;
        if(maxX<=minX+1)return;
        double nextX=mascotAt.X+patrolDir*media.PatrolBaseSpeed*patrolSpeedMultiplier*dt;
        if(nextX<=minX){
            if(TryAdvancePatrolCorner(edge,true,nowElapsed))return;
            nextX=minX;
            patrolDir=1;
            turned=true;
        }else if(nextX>=maxX){
            if(TryAdvancePatrolCorner(edge,false,nowElapsed))return;
            nextX=maxX;
            patrolDir=-1;
            turned=true;
        }
        double wallY=edge=="Top"?0.0:Math.Max(0,placedClient.Height-mascot.Height);
        mascotAt=new Point(nextX,wallY);
        double hFrac=Math.Max(0.0,Math.Min(1.0,(nextX-minX)/(maxX-minX)));
        dock.Restore(edge,hFrac);
        if(turned){
            patrolResumeAt=nowElapsed+TimeSpan.FromMilliseconds(220);
            SetPortraitFacing(PatrolFacingScale());
        }
        if(host==IntPtr.Zero || surface==null || surface.IsDisposed)return;
        // Zero-layout fast path: when moving across the interior of top/bottom edge with the bubble
        // already centered over the mascot, slide the HWND directly via pure DWM SetWindowPos(SWP_NOSIZE).
        bool bubbleCentered=Math.Abs(placedMascotLocalX-(placedBoundsWidth-placedMascotWidth)/2.0)<1.0;
        if(!turned && bubbleCentered && placedHostScale>0 && placedBoundsWidth>0 && lastWidth>0 && lastHeight>0 && placedEdgeName==edge){
            double boundsX=nextX-placedMascotLocalX;
            if(boundsX>=0 && boundsX+placedBoundsWidth<=placedClient.Width){
                var origin=new POINT();
                if(ClientToScreen(host,ref origin)){
                    int newLocalX=(int)Math.Round(boundsX*placedHostScale);
                    int newScreenX=origin.X+newLocalX;
                    int newScreenY=origin.Y+placedLocalY;
                    if(newScreenX!=lastX || newScreenY!=lastY){
                        // SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER
                        if(SetWindowPos(surface.Handle,IntPtr.Zero,newScreenX,newScreenY,0,0,0x0215u)){
                            lastX=newScreenX;lastY=newScreenY;
                            placedLocalX=newLocalX;placedAt=mascotAt;
                        }else{Place(false);}
                    }else{
                        placedLocalX=newLocalX;placedAt=mascotAt;
                    }
                    return;
                }
            }
        }
        Place(false);
    }
    void StopMicroAnimations(){
        StopBlink();
        SetDozingVisual(false,false);
        SetPatrolRenderHook(false);
        twitchRotate.BeginAnimation(RotateTransform.AngleProperty,null);
        twitchRotate.Angle=0;
        nextBlinkAt=TimeSpan.Zero;
        nextTwitchAt=TimeSpan.Zero;
    }
    void TriggerIdleBlink(){
        if(!alerts.MicroAnim || !shown || pressed || dragging || agentWorking || dozingVisual ||
           media.IsLowWeekly || miniCollapsedVisual || closedForSession || !media.HasBlinkImage())return;
        media.SetBlinking(true);
        blinkEndTimer.Stop();
        blinkEndTimer.Start();
    }
    void TriggerWorkingTwitch(){
        if(!alerts.MicroAnim || !agentWorking || !shown || pressed || dragging || miniCollapsedVisual || closedForSession)return;
        double dir=dock.IsLeft?-1.0:1.0;
        var kf=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        kf.KeyFrames.Add(new LinearDoubleKeyFrame(0,TimeSpan.Zero));
        kf.KeyFrames.Add(new LinearDoubleKeyFrame(2.2*dir,TimeSpan.FromMilliseconds(70)));
        kf.KeyFrames.Add(new LinearDoubleKeyFrame(-1.0*dir,TimeSpan.FromMilliseconds(150)));
        kf.KeyFrames.Add(new LinearDoubleKeyFrame(0,TimeSpan.FromMilliseconds(220)));
        Timeline.SetDesiredFrameRate(kf,30);
        twitchRotate.BeginAnimation(RotateTransform.AngleProperty,kf);
    }
    void StartZzzAnimation(){
        if(zzzAnimActive)return;
        zzzAnimActive=true;
        var zInk=RefreshMenuTheme()?ZzzInkDark:ZzzInkLight;
        PositionZzzOverlay(placedZoom);
        zzzOverlay.Visibility=Visibility.Visible;
        var cycle=TimeSpan.FromMilliseconds(3200);
        for(int i=0;i<zzzLetters.Length;i++){
            zzzLetters[i].Foreground=zInk;
            var begin=TimeSpan.FromMilliseconds(i*1050);
            var op=new DoubleAnimationUsingKeyFrames{Duration=cycle,BeginTime=begin,RepeatBehavior=RepeatBehavior.Forever};
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0.0,KeyTime.FromPercent(0.0)));
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0.95,KeyTime.FromPercent(0.20)));
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0.70,KeyTime.FromPercent(0.75)));
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0.0,KeyTime.FromPercent(1.0)));
            var dx=new DoubleAnimation(0,14,cycle){BeginTime=begin,RepeatBehavior=RepeatBehavior.Forever};
            var dy=new DoubleAnimation(0,-34,cycle){BeginTime=begin,RepeatBehavior=RepeatBehavior.Forever};
            Timeline.SetDesiredFrameRate(op,24);
            Timeline.SetDesiredFrameRate(dx,24);
            Timeline.SetDesiredFrameRate(dy,24);
            zzzLetters[i].BeginAnimation(OpacityProperty,op);
            zzzShifts[i].BeginAnimation(TranslateTransform.XProperty,dx);
            zzzShifts[i].BeginAnimation(TranslateTransform.YProperty,dy);
        }
    }
    void StopZzzAnimation(){
        if(!zzzAnimActive && zzzOverlay.Visibility!=Visibility.Visible)return;
        zzzAnimActive=false;
        for(int i=0;i<zzzLetters.Length;i++){
            zzzLetters[i].BeginAnimation(OpacityProperty,null);
            zzzLetters[i].Opacity=0;
            zzzShifts[i].BeginAnimation(TranslateTransform.XProperty,null);
            zzzShifts[i].BeginAnimation(TranslateTransform.YProperty,null);
            zzzShifts[i].X=0;zzzShifts[i].Y=0;
        }
        zzzOverlay.Visibility=Visibility.Collapsed;
    }
    internal void SetDozingVisual(bool active,bool wakeRebound){
        if(active){
            StopBlink();
            media.SetDozing(true);
            if(!dozingVisual){
                dozingVisual=true;
                if(!breathingActive){
                    // Calm vertical breathing ONLY (no horizontal swaying)
                    var ease=new SineEase{EasingMode=EasingMode.EaseInOut};
                    var dur=TimeSpan.FromMilliseconds(1800);
                    var animY=new DoubleAnimation(1.0,0.972,dur){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=ease};
                    var animX=new DoubleAnimation(1.0,1.012,dur){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=ease};
                    Timeline.SetDesiredFrameRate(animY,24);
                    Timeline.SetDesiredFrameRate(animX,24);
                    breathScale.BeginAnimation(ScaleTransform.ScaleYProperty,animY);
                    breathScale.BeginAnimation(ScaleTransform.ScaleXProperty,animX);
                }
                StartZzzAnimation();
            }
        }else{
            media.SetDozing(false);
            if(dozingVisual){
                dozingVisual=false;
                StopZzzAnimation();
                if(!breathingActive){
                    breathScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
                    breathScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                    breathScale.ScaleX=1.0;breathScale.ScaleY=1.0;
                }
                if(wakeRebound && shown && !pressed && !dragging)ReboundPortrait();
            }
        }
    }
    internal void StepMicroAnimations(TimeSpan elapsed){
        if(!alerts.MicroAnim || !shown || pressed || dragging || closedForSession ||
           miniCollapsedVisual || media.IsLowWeekly || approvalPending || media.IsPatrolSkin){
            if(pressed || dragging || approvalPending)lastActivityAt=elapsed;
            StopBlink();
            if(dozingVisual || media.IsDozing)SetDozingVisual(false,false);
            return;
        }
        if(agentWorking){
            StopBlink();
            if(dozingVisual || media.IsDozing)SetDozingVisual(false,false);
            lastActivityAt=elapsed;
            if(nextTwitchAt==TimeSpan.Zero){
                nextTwitchAt=elapsed+TimeSpan.FromMilliseconds(microRng.Next(3200,6800));
            }else if(elapsed>=nextTwitchAt){
                TriggerWorkingTwitch();
                nextTwitchAt=elapsed+TimeSpan.FromMilliseconds(microRng.Next(3800,7600));
            }
            return;
        }
        nextTwitchAt=TimeSpan.Zero;
        if(expanded || sizeMenu.IsOpen){
            lastActivityAt=elapsed;
            if(dozingVisual || media.IsDozing)SetDozingVisual(false,false);
        }else if(elapsed-lastActivityAt>=DozeIdleTimeout){
            SetDozingVisual(true,false);
            return;
        }
        if(!dozingVisual){
            if(nextBlinkAt==TimeSpan.Zero){
                nextBlinkAt=elapsed+TimeSpan.FromMilliseconds(microRng.Next(8000,16000));
            }else if(elapsed>=nextBlinkAt){
                TriggerIdleBlink();
                nextBlinkAt=elapsed+TimeSpan.FromMilliseconds(microRng.Next(12000,24000));
            }
        }
    }
    internal bool IsDozingVisual { get { return dozingVisual; } }
    void UpdateBreathingVisual(){
        int waitingTotal=(approvalPending?1:0)+otherWaitingCount;
        bool showMulti=alerts.MultiSession && (activeTurnCount>=2 || waitingTotal>0);
        bool workingSpriteOverride=agentWorking && media.HasWorkingSprite;
        bool shouldBreathe=agentWorking && alerts.WorkingPulse && !workingSpriteOverride && !media.IsPlayingShow && shown && !pressed && !dragging && !closedForSession;
        bool showBadge=shown && !pressed && !dragging && !closedForSession && (shouldBreathe || (agentWorking && (workingSpriteOverride || media.IsPlayingShow)) || showMulti);
        if(showMulti){
            workingCountText.Text=activeTurnCount>=2?string.Format("{0} 任务",activeTurnCount):"";
            workingCountText.Visibility=activeTurnCount>=2?Visibility.Visible:Visibility.Collapsed;
            approvalBadgeText.Text=string.Format("待批 {0}",waitingTotal);
            approvalBadgePill.Visibility=waitingTotal>0?Visibility.Visible:Visibility.Collapsed;
            workingBadge.IsHitTestVisible=true;
            workingBadge.Cursor=System.Windows.Input.Cursors.Hand;
            workingBadge.ToolTip="点击查看并行任务并一键切换窗口";
        }else{
            workingCountText.Visibility=Visibility.Collapsed;
            approvalBadgePill.Visibility=Visibility.Collapsed;
            workingBadge.IsHitTestVisible=false;
            workingBadge.Cursor=null;
            workingBadge.ToolTip=null;
        }
        if(showBadge)PositionWorkingBadge(placedZoom);
        if(shouldBreathe){
            if(dozingVisual || media.IsDozing)SetDozingVisual(false,false);
            if(!breathingActive){
                breathingActive=true;
                var ease=new SineEase{EasingMode=EasingMode.EaseInOut};
                var duration=TimeSpan.FromMilliseconds(1600);
                var animY=new DoubleAnimation(1.0,1.032,duration){
                    AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=ease
                };
                var animX=new DoubleAnimation(1.0,0.992,duration){
                    AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=ease
                };
                var animBadge=new DoubleAnimation(0.55,1.0,duration){
                    AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=ease
                };
                Timeline.SetDesiredFrameRate(animY,24);
                Timeline.SetDesiredFrameRate(animX,24);
                Timeline.SetDesiredFrameRate(animBadge,24);
                breathScale.BeginAnimation(ScaleTransform.ScaleYProperty,animY);
                breathScale.BeginAnimation(ScaleTransform.ScaleXProperty,animX);
                workingBadge.Visibility=Visibility.Visible;
                workingBadge.BeginAnimation(OpacityProperty,animBadge);
            }
        }else{
            if(breathingActive){
                breathingActive=false;
                if(!dozingVisual){
                    breathScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
                    breathScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                    breathScale.ScaleX=1.0;breathScale.ScaleY=1.0;
                }
                workingBadge.BeginAnimation(OpacityProperty,null);
                workingBadge.Opacity=1.0;
            }
            workingBadge.Visibility=showBadge?Visibility.Visible:Visibility.Collapsed;
        }
    }
    void ActivateHost(){
        Dispatcher.BeginInvoke(new Action(()=>{
            if(closedForSession || host==IntPtr.Zero || !IsWindow(host))return;
            if(IsIconic(host))ShowWindow(host,9); // SW_RESTORE
            SetForegroundWindow(host);
        }));
    }
    internal void DeliverAgentSay(TurnUsage.SayRequest request){
        if(request==null || string.IsNullOrWhiteSpace(request.Message) || closedForSession)return;
        if(leader)Dispatcher.BeginInvoke(new Action(()=>SayFromAgent(request)));
        else TurnUsage.EnqueueSay(request);
    }
    internal void SayFromAgent(TurnUsage.SayRequest request){
        if(closedForSession || request==null || string.IsNullOrWhiteSpace(request.Message))return;
        int secs=Math.Min(20,Math.Max(3,request.DurationSeconds>0?request.DurationSeconds:6));
        if(request.Toast){
            Action fallback=request.Sound?(Action)(()=>DesktopAlert.PlayChime(ChimeKind.Mascot)):null;
            DesktopAlert.ShowToastAsync("反重力猫猫",request.Message,logoPath,!request.Sound,"mascot",ActivateHost,fallback);
        }else if(request.Sound){
            DesktopAlert.PlayChime(ChimeKind.Mascot);
        }
        if(!approvalPending){
            NoteActivity(false);
            ShowBubbleNotice(request.Message,BalanceCard.BuildAgentMessage(request.Message),TimeSpan.FromSeconds(secs));
            if(shown && !pressed && !dragging)ReboundPortrait();
        }
    }
    internal void ObserveQuota(List<Quota.Group> groups,bool? sourceIncludeAll=null){
        if(groups==null || groups.Count==0 || closedForSession)return;
        if(Dispatcher.CheckAccess())HandleQuotaGroups(groups,sourceIncludeAll);
        else Dispatcher.BeginInvoke(new Action(()=>HandleQuotaGroups(groups,sourceIncludeAll)));
    }
    bool IsWeeklyQuotaLow(List<Quota.Group> groups){
        if(groups==null || groups.Count==0)return false;
        int idx=BalanceCard.PickInitialGroupIndex(groups,currentModel,null);
        var g=groups[idx];
        if(g==null || g.Entries==null)return false;
        foreach(var e in g.Entries){
            if(e!=null && e.Fraction.HasValue && Quota.PeriodOf(e.Window,e.Label,e.Id)==Quota.Period.Weekly)
                return e.Fraction.Value<LowWeeklyThreshold;
        }
        return false;
    }
    void UpdateLowWeeklyExpression(){
        bool low=IsWeeklyQuotaLow(latestQuotaGroups);
        bool changed=low!=media.IsLowWeekly;
        media.SetLowWeekly(low);
        if(changed && low && shown && !pressed && !dragging)ReboundPortrait();
    }
    internal void HandleQuotaGroups(List<Quota.Group> groups,bool? sourceIncludeAll=null){
        if(groups==null || groups.Count==0 || closedForSession)return;
        if(sourceIncludeAll.HasValue && sourceIncludeAll.Value!=alerts.ShowAllModels)return;
        latestQuotaGroups=groups;
        UpdateMiniQuotaDisplay(groups);
        UpdateLowWeeklyExpression();
        var refilled=refillMonitor.Observe(groups,DateTimeOffset.UtcNow);
        if(refilled.Count==0)return;
        var weeklyResetEvents=new List<RefillEvent>();
        var regularRefills=new List<RefillEvent>();
        foreach(var ev in refilled){
            bool routeToWeekly=alerts.WeeklyResetAlert && ev.Period==Quota.Period.Weekly;
            if(routeToWeekly)weeklyResetEvents.Add(ev);
            else if(alerts.RefillToast && ev.NewFraction>=RefillMonitor.FullThreshold)regularRefills.Add(ev);
        }
        if(weeklyResetEvents.Count==0 && regularRefills.Count==0)return;
        inFlight=null;
        bool foreground=shown && !pressed && !dragging && !approvalPending && host!=IntPtr.Zero && GetForegroundWindow()==host;
        if(weeklyResetEvents.Count>0){
            DesktopAlert.ShowToastAsync(RefillMonitor.FormatWeeklyResetToastTitle(weeklyResetEvents),
                RefillMonitor.FormatWeeklyResetToastBody(weeklyResetEvents),logoPath,false,"weeklyreset",ActivateHost,
                ()=>DesktopAlert.PlayChime(ChimeKind.WeeklyReset));
            if(foreground){
                pendingWeeklyReset=null;
                if(!balanceBubble)ShowBubbleNotice(RefillMonitor.FormatWeeklyResetBubbleText(weeklyResetEvents),
                    BalanceCard.BuildWeeklyReset(weeklyResetEvents),TimeSpan.FromSeconds(10));
                ReboundPortrait();
            }else{
                var merged=new List<RefillEvent>();
                if(pendingWeeklyReset!=null && DateTime.UtcNow<=pendingWeeklyResetUntil)merged.AddRange(pendingWeeklyReset);
                foreach(var ev in weeklyResetEvents){
                    merged.RemoveAll(old=>string.Equals(old.Id??"",ev.Id??"",StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(old.Label??"",ev.Label??"",StringComparison.OrdinalIgnoreCase));
                    merged.Add(ev);
                }
                pendingWeeklyReset=merged;
                pendingWeeklyResetUntil=DateTime.UtcNow.AddHours(24);
            }
        }
        if(regularRefills.Count>0){
            DesktopAlert.ShowToastAsync(RefillMonitor.FormatToastTitle(regularRefills),
                RefillMonitor.FormatToastBody(regularRefills),logoPath,false,"refill",ActivateHost,
                ()=>DesktopAlert.PlayChime(ChimeKind.Refill));
            if(foreground && weeklyResetEvents.Count==0){
                if(!balanceBubble)ShowBubbleNotice(RefillMonitor.FormatBubbleText(regularRefills),BalanceCard.BuildRefill(regularRefills),TimeSpan.FromSeconds(8));
                ReboundPortrait();
            }
        }
    }
    void TestRefillToast(){
        sizeMenu.IsOpen=false;
        var sample=new List<RefillEvent>{new RefillEvent{Period=Quota.Period.FiveHours,Label="五小时额度"}};
        DesktopAlert.ShowToastAsync(RefillMonitor.FormatToastTitle(sample),
            RefillMonitor.FormatToastBody(sample),logoPath,false,"refill",ActivateHost,
            ()=>DesktopAlert.PlayChime(ChimeKind.Refill));
        ShowBubbleNotice(RefillMonitor.FormatBubbleText(sample),BalanceCard.BuildRefill(sample),TimeSpan.FromSeconds(6));
        if(shown && !pressed)ReboundPortrait();
    }
    void TestWeeklyResetToast(){
        sizeMenu.IsOpen=false;
        var sample=new List<RefillEvent>{new RefillEvent{
            Period=Quota.Period.Weekly,Label="每周额度",IsEarlyReset=true,
            PreviousFraction=0.35m,NewFraction=1m,SavedTime=TimeSpan.FromDays(4)
        }};
        DesktopAlert.ShowToastAsync(RefillMonitor.FormatWeeklyResetToastTitle(sample),
            RefillMonitor.FormatWeeklyResetToastBody(sample),logoPath,false,"weeklyreset",ActivateHost,
            ()=>DesktopAlert.PlayChime(ChimeKind.WeeklyReset));
        ShowBubbleNotice(RefillMonitor.FormatWeeklyResetBubbleText(sample),BalanceCard.BuildWeeklyReset(sample),TimeSpan.FromSeconds(8));
        if(shown && !pressed)ReboundPortrait();
    }
    async void CheckRefillProbe(){
        if(!leader || closedForSession || (!alerts.RefillToast && !alerts.WeeklyResetAlert) || checkingRefill)return;
        var utc=DateTime.UtcNow;
        if(utc<nextRefillCheck)return;
        nextRefillCheck=utc.AddSeconds(5);
        var now=DateTimeOffset.UtcNow;
        bool includeAll=alerts.ShowAllModels;
        bool dueScheduled=alerts.RefillToast && refillMonitor.ShouldProbe(now,includeAll);
        bool dueWeekly=alerts.WeeklyResetAlert && refillMonitor.ShouldProbeWeeklyReset(now,includeAll);
        if(!dueScheduled && !dueWeekly)return;
        checkingRefill=true;
        if(dueScheduled)refillMonitor.MarkProbeStarted(now,includeAll);
        if(dueWeekly)refillMonitor.MarkWeeklyProbeStarted(now);
        try{
            var groups=await Task.Run(()=>{
                try{
                    int session;
                    using(var self=Process.GetCurrentProcess())session=self.SessionId;
                    List<Quota.Group> parsed=null;
                    Quota.ReadForSession(session,6000,(json,serverPid)=>{parsed=Quota.Groups(json,includeAll);return "";});
                    return parsed;
                }catch(Exception){return null;}
            });
            if(!closedForSession && groups!=null && groups.Count>0)HandleQuotaGroups(groups,includeAll);
            else if(!closedForSession && dueWeekly)refillMonitor.MarkWeeklyProbeFailed(now,DateTimeOffset.UtcNow);
        }finally{checkingRefill=false;}
    }
    async void CheckActiveTurn(){
        if(checkingActive || closedForSession)return;
        checkingActive=true;
        try{
            int count=await Task.Run(()=>{try{return TurnUsage.CountActiveTurns();}catch(Exception){return 0;}});
            if(!closedForSession)SetActiveTurnCount(count);
        }finally{checkingActive=false;}
    }
    async void CheckBackgroundApproval(IntPtr window){
        if(checkingApproval || closedForSession || window==IntPtr.Zero)return;
        checkingApproval=true;
        var current=surface;
        try{
            var state=await Task.Run(()=>{try{return ApprovalPrompt.ReadWindow(window);}catch(Exception){return null;}});
            if(closedForSession || current!=surface || !shown || !IsWindow(window) || !IsWindowVisible(window) || IsIconic(window))return;
            if(state!=null)ApprovalChanged(state.Waiting);
        }finally{checkingApproval=false;}
    }
    void RememberUsage(){
        if(!usageBubble)return;
        interruptedDeadline=idleDeadline;
        interruptedUsage=message.Text;
    }
    void SuspendBubble(){
        RememberUsage();
        if(approvalBubble)approvalPending=false;
        Collapse();
    }
    void ApprovalChanged(bool waiting){
        if(!waiting)approvalNotified=false;
        if(waiting==approvalPending)return;
        approvalPending=waiting;
        if(waiting){
            RememberUsage();
            ShowBubbleNotice("请求老大批准中...",BalanceCard.BuildApproval());approvalBubble=true;
            if(shown && !pressed)ReboundPortrait();
            if(alerts.ApprovalAlert && !approvalNotified && leader){
                approvalNotified=true;
                bool foreground=host!=IntPtr.Zero && GetForegroundWindow()==host;
                if(foreground){
                    DesktopAlert.PlayChime(ChimeKind.Approval);
                }else{
                    DesktopAlert.ShowToastAsync("反重力猫猫 · 请求老大批准",
                        "Antigravity 有操作正在等待你确认（点击返回窗口）",logoPath,false,"approval",ActivateHost,
                        ()=>DesktopAlert.PlayChime(ChimeKind.Approval));
                }
            }
        }
        else{
            approvalNotified=false;
            if(approvalBubble)Collapse();
        }
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(true);
    }
    async void CheckActivity(){
        var now=DateTime.UtcNow;
        if(now<nextCheck || !shown || pressed || sizeMenu.IsOpen)return;
        nextCheck=now.AddSeconds(1.5);
        if(!approvalPending){
            bool showedWeeklyReset=false;
            if(pendingWeeklyReset!=null){
                if(now>pendingWeeklyResetUntil){
                    pendingWeeklyReset=null;
                }else if(!expanded){
                    var pending=pendingWeeklyReset;
                    pendingWeeklyReset=null;
                    ShowBubbleNotice(RefillMonitor.FormatWeeklyResetBubbleText(pending),
                        BalanceCard.BuildWeeklyReset(pending),TimeSpan.FromSeconds(10));
                    if(!dragging)ReboundPortrait();
                    showedWeeklyReset=true;
                }
            }
            if(!usageBubble && !showedWeeklyReset){
                var remaining=interruptedDeadline-lifetime.Elapsed;
                if(remaining<=TimeSpan.Zero)interruptedUsage=null;
                bool resuming=interruptedUsage!=null;
                string notice=interruptedUsage??TurnUsage.NextNotice();
                if(notice!=null){
                    interruptedUsage=null;
                    ShowBubbleNotice(notice,BalanceCard.ForNotice(notice),resuming?remaining:IdleTimeout,!resuming);
                    usageBubble=true;
                }
            }
        }
        if(checkingApproval || now<nextUiaCheck)return;
        // Fast UIA polling while an agent turn/approval is live or before initial model discovery;
        // back off to 8s while idle so Chromium isn't continuously crawled over COM IPC.
        bool fastUia=agentWorking || approvalPending || currentModel==null;
        nextUiaCheck=now.AddSeconds(fastUia?1.5:8.0);
        checkingApproval=true;
        var current=surface;var window=host;
        int ticket=generation,modelTicket=modelRevision;
        bool scanMulti=alerts.MultiSession && (now>=nextMultiScan || activeTurnCount>=2 || otherWaitingCount>0);
        if(scanMulti)nextMultiScan=now.AddSeconds(activeTurnCount>=2 || otherWaitingCount>0?4.0:10.0);
        try{
            var result=await Task.Run(()=>{
                try{
                    var st=ApprovalPrompt.ReadWindow(window);
                    List<MultiSession.WindowEntry> wins=null;
                    if(scanMulti){
                        wins=MultiSession.ScanWindows(window,st!=null && st.Waiting,st!=null?st.Model:null,true);
                    }
                    return Tuple.Create(st,wins);
                }catch(Exception){return null;}
            });
            if(closedForSession || current!=surface || !shown || pressed || sizeMenu.IsOpen ||
               GetForegroundWindow()!=window)return;
            if(result!=null){
                var state=result.Item1;
                if(state!=null){
                    ApplyModelSnapshot(state.Model,modelTicket);
                    ApprovalChanged(state.Waiting);
                }
                if(result.Item2!=null){
                    latestWindows=result.Item2;
                    int others=0;
                    foreach(var w in latestWindows)if(!w.IsCurrent && w.WaitingApproval)others++;
                    bool otherChanged=others!=otherWaitingCount;
                    otherWaitingCount=others;
                    if(others==0)otherWaitingNotified=false;
                    else if(alerts.ApprovalAlert && leader && !otherWaitingNotified){
                        otherWaitingNotified=true;
                        DesktopAlert.PlayChime(ChimeKind.Approval);
                    }
                    if(otherChanged){
                        UpdateBreathingVisual();
                        UpdateMiniPeekVisual(true);
                    }
                }
            }
        }finally{checkingApproval=false;}
    }
    bool InvalidateSettledBalance(){
        if(!balanceChanged.WaitOne(0))return false;
        inFlight=null;
        nextCheck=DateTime.MinValue;
        nextActiveCheck=DateTime.MinValue;
        if(usageWindow!=null)usageWindow.Reload(false);
        return true;
    }
    void UpdateVisibleBalance(bool becameVisible){
        if(InvalidateSettledBalance()){
            if(balanceBubble)LoadBalance();
            else ReadBalance();
        }else if(becameVisible)ReadBalance();
    }
    Task<Quota.Balance> ReadBalance() {
        InvalidateSettledBalance();
        var target=host;
        if(queryHost==target && inFlight!=null){
            if(!inFlight.IsCompleted)return inFlight;
            if(inFlight.Status==TaskStatus.RanToCompletion && inFlight.Result!=null && inFlight.Result.Error==null &&
                queryAge.Elapsed<TimeSpan.FromSeconds(30))return inFlight;
        }
        queryHost=target;
        queryAge.Restart();
        bool includeAll=alerts.ShowAllModels;
        inFlight=Task.Run(()=>{
            try{
                var result=useBuiltInQuotaReader?Quota.Read(target,includeAll):readQuota(target);
                if(result!=null && result.Error==null && result.Groups!=null && result.Groups.Count>0)
                    ObserveQuota(result.Groups,useBuiltInQuotaReader?(bool?)includeAll:null);
                return result;
            }
            catch(Exception){return new Quota.Balance{Error="暂时没查到，请点击气泡重试。"};}
        });
        return inFlight;
    }
    void Query() {
        quoteDeadline=TimeSpan.Zero;
        ResetQuoteStyle();
        media.SetQuoteExpression(null);
        approvalBubble=false;usageBubble=false;
        bool opening=!expanded;
        expanded=true;balanceBubble=true;retry=false;
        UpdateMiniPeekVisual(true);
        ResetBubbleIdle();
        LoadBalance();
        if(opening && shown)AnimateBubbleOpen();
    }
    async void LoadBalance() {
        retry=false;bubbleContent.Child=message;
        bubble.Visibility=Visibility.Visible;message.Text="我看看……";
        int ticket=++generation;string error;
        try{
            Quota.Balance balance;
            do{
                balance=await ReadBalance();
                if(ticket!=generation)return;
            }while(InvalidateSettledBalance());
            if(balance!=null && balance.Error==null){
                bubbleContent.Child=BalanceCard.Build(balance.Groups,currentModel,preferredQuotaGroup,name=>{
                    preferredQuotaGroup=name;
                    if(latestQuotaGroups!=null)UpdateMiniQuotaDisplay(latestQuotaGroups);
                });
                message.Text=String.Empty;
                return;
            }
            error=balance!=null && !string.IsNullOrWhiteSpace(balance.Error)?balance.Error:"暂时没查到，请点击气泡重试。";
        }
        catch(Exception){error="暂时没查到，请点击气泡重试。";}
        if(ticket!=generation) return;
        retry=true;
        message.Text=error+(!error.Contains("重试")?"\n点气泡重试":"");
    }
    internal static bool IsMainSurface(string cls,int style,int ex,bool owned,bool menuActive) {
        // Electron main frames are captioned top-level windows. Tray menus can belong
        // to the very same process, including popups created by Chromium itself.
        return !menuActive && !owned && cls=="Chrome_WidgetWin_1" && (style&0x00C00000)==0x00C00000
            && (style&0x40000000)==0 && (ex&0x80)==0;
    }
    bool Eligible(IntPtr front,out int pid) {
        pid=0;
        if(front==IntPtr.Zero || IsIconic(front) || !IsWindowVisible(front) || IsCloaked(front))return false;
        uint thread=GetWindowThreadProcessId(front,out pid);
        if(thread==0 || pid==0)return false;
        var gui=new GuiThreadInfo{size=Marshal.SizeOf(typeof(GuiThreadInfo))};
        if(!GetGUIThreadInfo(thread,ref gui))return false;
        var cls=new StringBuilder(64);GetClassName(front,cls,cls.Capacity);
        if(!IsMainSurface(cls.ToString(),GetWindowLong(front,-16),GetWindowLong(front,-20),
            GetWindow(front,4)!=IntPtr.Zero,(gui.flags&0x1c)!=0 || gui.menuOwner!=IntPtr.Zero))return false;
        // Reuse only the attached frame's verified process identity. Its visibility,
        // popup ownership and menu state can change between ticks and are checked above.
        if(front==host && pid==hostPid)return true;
        var elapsed=lifetime.Elapsed;
        if(pid==lastCheckedPid && elapsed-lastPidCheckAt<TimeSpan.FromSeconds(5))return lastCheckedIsAntigravity;
        bool isAntigravity=false;
        try{using(var p=Process.GetProcessById(pid))isAntigravity=p.ProcessName.Equals("Antigravity",StringComparison.OrdinalIgnoreCase);}
        catch(ArgumentException){}
        catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){}
        lastCheckedPid=pid;lastCheckedIsAntigravity=isAntigravity;lastPidCheckAt=elapsed;
        return isAntigravity;
    }
    static double GetHostDpiScale(IntPtr target,Matrix fallbackScale){
        if(hostDpiSupported && target!=IntPtr.Zero){
            try{
                uint dpi=GetDpiForWindow(target);
                if(dpi>=48 && dpi<=960)return dpi/96.0;
            }catch(EntryPointNotFoundException){
                hostDpiSupported=false;
            }
        }
        return fallbackScale.M11>0?fallbackScale.M11:1.0;
    }
    internal static void ComputeDpiCompensation(double hostScale,Matrix surfaceScale,out double scaleX,out double scaleY){
        scaleX=(surfaceScale.M11>0 && hostScale>0)?hostScale/surfaceScale.M11:1.0;
        scaleY=(surfaceScale.M22>0 && hostScale>0)?hostScale/surfaceScale.M22:1.0;
        if(Math.Abs(scaleX-1.0)<0.0001 && Math.Abs(scaleY-1.0)<0.0001){
            scaleX=1.0;scaleY=1.0;
        }
    }
    void ApplyDpiCompensation(double hostScale,Matrix surfaceScale){
        double kx,ky;
        ComputeDpiCompensation(hostScale,surfaceScale,out kx,out ky);
        if(kx==1.0 && ky==1.0){
            if(!ReferenceEquals(layout.RenderTransform,Transform.Identity))layout.RenderTransform=Transform.Identity;
            return;
        }
        dpiCompScale.ScaleX=kx;
        dpiCompScale.ScaleY=ky;
        if(!ReferenceEquals(layout.RenderTransform,dpiCompScale))layout.RenderTransform=dpiCompScale;
    }
    bool Metrics(out Size client,out double hostScale,out Matrix surfaceScale) {
        client=new Size();hostScale=1.0;surfaceScale=Matrix.Identity;
        RECT r;
        if(surface==null || surface.CompositionTarget==null || !GetClientRect(host,out r))return false;
        surfaceScale=surface.CompositionTarget.TransformToDevice;
        if(surfaceScale.M11<=0 || surfaceScale.M22<=0)return false;
        hostScale=GetHostDpiScale(host,surfaceScale);
        client=new Size(r.Right/hostScale,r.Bottom/hostScale);
        return client.Width>0 && client.Height>0;
    }
    bool Pointer(out Point pos,out Rect travel) {
        POINT cursor;Size client;double hostScale;Matrix surfaceScale;pos=new Point();travel=Rect.Empty;
        if(!Metrics(out client,out hostScale,out surfaceScale) || !GetCursorPos(out cursor) || !ScreenToClient(host,ref cursor))return false;
        pos=new Point(cursor.X/hostScale,cursor.Y/hostScale);
        travel=EdgeDock.Travel(client,new Size(button.Width,button.Height));return true;
    }
    void AnimatePortrait(DoubleAnimationBase animation) {
        BeginAnimation(PortraitHeightScaleProperty,animation);
    }
    void CompressPortrait() {
        AnimatePortrait(new DoubleAnimation(pressScale.ScaleY,PressedHeight,TimeSpan.FromMilliseconds(75)){
            DecelerationRatio=0.7
        });
    }
    void ReboundPortrait() {
        double current=pressScale.ScaleY;
        // Even a tap released between render frames should still show a short dip.
        var bounce=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        bounce.KeyFrames.Add(new LinearDoubleKeyFrame(current,TimeSpan.Zero));
        bounce.KeyFrames.Add(new LinearDoubleKeyFrame(Math.Min(current,0.90),TimeSpan.FromMilliseconds(25)));
        bounce.KeyFrames.Add(new SplineDoubleKeyFrame(ReboundHeight,TimeSpan.FromMilliseconds(125),new KeySpline(.2,0,.25,1)));
        bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1,TimeSpan.FromMilliseconds(220),new KeySpline(.3,0,.4,1)));
        AnimatePortrait(bounce);
    }
    void Press(object sender,MouseButtonEventArgs e) {
        Rect travel;
        if(!Pointer(out pressAt,out travel))return;
        grab=new Point(pressAt.X-mascotAt.X,pressAt.Y-mascotAt.Y);
        dragging=false;
        ActivateHostIfBackground();
        pressed=button.CaptureMouse();
        if(!pressed){
            if(Mouse.Captured!=null)Mouse.Capture(null);
            pressed=button.CaptureMouse();
        }
        if(!pressed)return;
        e.Handled=true;
        NoteActivity(false);
        StopBlink();
        twitchRotate.BeginAnimation(RotateTransform.AngleProperty,null);
        twitchRotate.Angle=0;
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
        media.SetPressed(true);
        audio.BeginGesture();
        pointerSounds.Down(e.Timestamp);
        CompressPortrait();
    }
    void UpdateDrag(Point pos,Rect travel) {
        if(!dragging){
            if(Math.Abs(pos.X-pressAt.X)<SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pos.Y-pressAt.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            quoteDeadline=TimeSpan.Zero;
            dragging=true;pointerSounds.StartHold();AnimatePortrait(null);if(expanded)SuspendBubble();
            SyncPatrolWallTransform(button.Width,button.Height);
        }
        mascotAt=EdgeDock.Clamp(new Point(pos.X-grab.X,pos.Y-grab.Y),travel);
    }
    void Move(object sender,MouseEventArgs e) {
        if(!pressed || e.LeftButton!=MouseButtonState.Pressed)return;
        Point pos;Rect travel;if(!Pointer(out pos,out travel))return;
        UpdateDrag(pos,travel);if(dragging)Place(false);
    }
    void Release(object sender,MouseButtonEventArgs e) {
        if(!pressed)return;
        media.SetPressed(false);
        Point pos;Rect travel;int pid;
        bool ok=Pointer(out pos,out travel) && GetForegroundWindow()==host && Eligible(host,out pid) && pid==hostPid;
        if(ok)UpdateDrag(pos,travel);
        bool wasDragging=dragging;
        bool click=ok && !wasDragging;
        if(ok)pointerSounds.Up(e.Timestamp,wasDragging);else pointerSounds.Cancel();
        pressed=false;dragging=false;button.ReleaseMouseCapture();e.Handled=true;
        if(wasDragging){
            if(ok){SnapToEdge(mascotAt,travel);SaveLayout();}
            else SyncPatrolWallTransform(button.Width,button.Height);
        }else{
            SyncPatrolWallTransform(button.Width,button.Height);
        }
        if(click){
            ReboundPortrait();
            ClickMascot();
        }else AnimatePortrait(null);
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(true);
        Follow();
    }
    void SetPortraitFacing(double target) {
        portraitFacing.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        portraitFacing.ScaleX=target;
    }
    void FlipPortrait(double target) {
        double current=Math.Max(-1.0,Math.Min(1.0,portraitFacing.ScaleX));
        double startTheta=Math.Acos(current);
        double endTheta=target<0?Math.PI:0.0;
        double span=Math.Abs(endTheta-startTheta);
        portraitFacing.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        portraitFacing.ScaleX=target;
        if(span<0.01)return;
        double durationMs=Math.Max(60.0,FlipDurationMs*(span/Math.PI));
        var flip=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        for(int i=0;i<=FlipSteps;i++){
            double t=(double)i/FlipSteps;
            double u=t<0.5?2*t*t:1-2*(1-t)*(1-t);
            double theta=startTheta+(endTheta-startTheta)*u;
            double sx=i==FlipSteps?target:Math.Cos(theta);
            flip.KeyFrames.Add(new LinearDoubleKeyFrame(sx,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs*t))));
        }
        flip.Freeze();
        portraitFacing.BeginAnimation(ScaleTransform.ScaleXProperty,flip);
    }
    internal void SnapToEdge(Point position,Rect travel,bool animate=true) {
        if(media.IsPatrolSkin){
            dock.Snap(position,travel);
            if(dock.Fraction<=0.05)patrolDir=1;
            else if(dock.Fraction>=0.95)patrolDir=-1;
            placedZoom=0;
            SetPortraitFacing(PatrolFacingScale());
            SyncPatrolWallTransform(button.Width,button.Height);
            SyncPatrolEdgeChecks();
            patrolResumeAt=lifetime.Elapsed+TimeSpan.FromMilliseconds(250);
            SyncSettingsWindow();
            UpdateMiniPeekVisual(false);
            return;
        }
        bool wasLeft=dock.IsLeft;
        dock.Snap(position,travel);
        bool flipped=wasLeft!=dock.IsLeft;
        if(flipped)placedZoom=0;
        double target=dock.IsLeft?-1:1;
        if(animate && flipped && shown)FlipPortrait(target);
        else SetPortraitFacing(target);
        SyncPatrolEdgeChecks();
        SyncSettingsWindow();
        UpdateMiniPeekVisual(false);
    }
    void FaceBubble(EdgeDock.BubbleTail tail){
        if(tail==bubbleTail)return;
        bubbleTail=tail;
        bool beside=tail==EdgeDock.BubbleTail.Left;
        bool below=tail==EdgeDock.BubbleTail.TopLeft;
        // Transform only the outline in its 224 x 162 design space.
        var matrix=Matrix.Identity;
        if(beside)matrix=new Matrix(0,162.0/224,-224.0/162,0,224,0);
        else if(tail!=EdgeDock.BubbleTail.Original)matrix=new Matrix(-1,0,0,below?-1:1,224,below?162:0);
        bubbleOutline.RenderTransform=new MatrixTransform(matrix);
        textArea.VerticalAlignment=beside?VerticalAlignment.Center:(below?VerticalAlignment.Bottom:VerticalAlignment.Top);
        textArea.Margin=beside?new Thickness(60,0,0,0):new Thickness(0);
        if(quoteBubble && quoteRawText!=null)ApplyQuoteLayout(quoteRawText);
        else bubbleContent.Width=beside?138:BalanceCard.ContentWidth;
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);

    void ConfigureMenu(){
        if(SystemParameters.HighContrast)return;
        using(var stream=typeof(Widget).Assembly.GetManifestResourceStream("WidgetMenu.xaml"))
            sizeMenu.Resources=(ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
        sizeMenu.Style=(Style)sizeMenu.Resources["WidgetMenu"];
        var itemStyle=(Style)sizeMenu.Resources["WidgetItem"];
        var sepStyle=(Style)sizeMenu.Resources["WidgetSeparator"];
        foreach(var entry in sizeMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.Style=itemStyle;
            var sep=entry as Separator;
            if(sep!=null)sep.Style=sepStyle;
        }
        foreach(var entry in formMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.Style=itemStyle;
        }
        foreach(var entry in patrolSpeedMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.Style=itemStyle;
            var sep=entry as Separator;
            if(sep!=null)sep.Style=sepStyle;
        }
        foreach(var entry in patrolEdgeMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.Style=itemStyle;
            var sep=entry as Separator;
            if(sep!=null)sep.Style=sepStyle;
        }
        foreach(var entry in appearanceMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.Style=itemStyle;
            var sep=entry as Separator;
            if(sep!=null)sep.Style=sepStyle;
        }
        zoomSlider.Style=(Style)sizeMenu.Resources["WidgetSlider"];
        sizeMenu.Opened+=(s,e)=>{RefreshMenuTheme();UpdateMiniPeekVisual(false);};
    }
    bool? previousDark;
    static readonly System.Text.RegularExpressions.Regex SurfaceBgColorPattern=new System.Text.RegularExpressions.Regex(
        "\"hubSurfaceBackgroundColor\"\\s*:\\s*\"#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\"",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static readonly object ThemeCacheLock=new object();
    static DateTime cachedThemeMtime;
    static long cachedThemeLength=-1;
    static bool cachedThemeValid;
    static bool cachedThemeDark;
    internal static bool TryParseSurfaceDarkColor(string text,out bool dark){
        dark=false;
        if(string.IsNullOrEmpty(text))return false;
        var match=SurfaceBgColorPattern.Match(text);
        if(!match.Success)return false;
        string hex=match.Groups[1].Value;
        int r,g,b;
        try{
            if(hex.Length==3){
                r=Convert.ToInt32(new string(hex[0],2),16);
                g=Convert.ToInt32(new string(hex[1],2),16);
                b=Convert.ToInt32(new string(hex[2],2),16);
            }else if(hex.Length==6){
                r=Convert.ToInt32(hex.Substring(0,2),16);
                g=Convert.ToInt32(hex.Substring(2,2),16);
                b=Convert.ToInt32(hex.Substring(4,2),16);
            }else if(hex.Length==8){
                // CSS #RRGGBBAA
                r=Convert.ToInt32(hex.Substring(0,2),16);
                g=Convert.ToInt32(hex.Substring(2,2),16);
                b=Convert.ToInt32(hex.Substring(4,2),16);
            }else{
                return false;
            }
        }catch(Exception){return false;}
        double luma=0.299*r+0.587*g+0.114*b;
        dark=luma<128.0;
        return true;
    }
    static bool TryReadHostStorageTheme(out bool dark){
        dark=false;
        try{
            string appData=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if(string.IsNullOrEmpty(appData))return false;
            string path=Path.Combine(appData,"Antigravity","app_storage.json");
            var info=new FileInfo(path);
            if(!info.Exists || info.Length<=0)return false;
            DateTime mtime=info.LastWriteTimeUtc;
            long len=info.Length;
            lock(ThemeCacheLock){
                if(len==cachedThemeLength && mtime==cachedThemeMtime){
                    dark=cachedThemeDark;
                    return cachedThemeValid;
                }
            }
            // Read bounded head (and tail if >64 KB) windows to stay fast even on large storage files.
            int take=(int)Math.Min(65536,len);
            byte[] buf=new byte[take];
            bool parsedDark=false;
            bool ok=false;
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                int read=0;
                while(read<take){
                    int n=fs.Read(buf,read,take-read);
                    if(n<=0)break;
                    read+=n;
                }
                if(read>0)ok=TryParseSurfaceDarkColor(Encoding.UTF8.GetString(buf,0,read),out parsedDark);
                if(!ok && len>take){
                    fs.Seek(len-take,SeekOrigin.Begin);
                    read=0;
                    while(read<take){
                        int n=fs.Read(buf,read,take-read);
                        if(n<=0)break;
                        read+=n;
                    }
                    if(read>0)ok=TryParseSurfaceDarkColor(Encoding.UTF8.GetString(buf,0,read),out parsedDark);
                }
            }
            lock(ThemeCacheLock){
                cachedThemeMtime=mtime;cachedThemeLength=len;
                cachedThemeValid=ok;cachedThemeDark=parsedDark;
            }
            dark=parsedDark;
            return ok;
        }catch(Exception){return false;}
    }
    internal static bool TryReadDarkFrame(IntPtr window,out bool dark){
        dark=false;
        if(window==IntPtr.Zero)return false;
        int darkFrame;
        if(DwmGetWindowAttribute(window,20,out darkFrame,sizeof(int))==0 ||
           DwmGetWindowAttribute(window,19,out darkFrame,sizeof(int))==0){
            dark=darkFrame!=0;
            return true;
        }
        return false;
    }
    bool RefreshMenuTheme(){
        if(SystemParameters.HighContrast)return false;
        bool hostDark;
        // Win11 supports reading DWMWA_USE_IMMERSIVE_DARK_MODE directly; on Win10 (where it is
        // write-only) fall back to Antigravity's persisted surface background before OS AppsUseLightTheme.
        bool dark=TryReadDarkFrame(host,out hostDark)
            ?hostDark
            :(TryReadHostStorageTheme(out hostDark)
                ?hostDark
                :Equals(Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0));
        ApplyMenuTheme(dark);
        return dark;
    }
    void ApplyMenuTheme(bool dark){
        if(previousDark!=dark){
            previousDark=dark;
            var zInk=dark?ZzzInkDark:ZzzInkLight;
            for(int i=0;i<zzzLetters.Length;i++)zzzLetters[i].Foreground=zInk;
            sizeMenu.Resources["MenuSurface"]=ColorOf(dark?"#262930":"#FFFFFF");
            sizeMenu.Resources["MenuOutline"]=ColorOf(dark?"#454A56":"#DADCE0");
            sizeMenu.Resources["MenuSeparator"]=ColorOf(dark?"#383C46":"#E8EAED");
            sizeMenu.Resources["MenuInk"]=ColorOf(dark?"#E3E5E8":"#202124");
            sizeMenu.Resources["MenuCloseInk"]=ColorOf(dark?"#F28B82":"#B3261E");
            sizeMenu.Resources["MenuMuted"]=ColorOf(dark?"#B3B7BC":"#5F6368");
            sizeMenu.Resources["MenuHover"]=ColorOf(dark?"#363B47":"#F1F3F4");
            sizeMenu.Resources["MenuAccent"]=ColorOf(dark?"#8BB9FE":"#1967D2");
            sizeMenu.Resources["MenuRail"]=ColorOf(dark?"#54585E":"#DADCE0");
            sizeMenu.Resources["EditorCanvas"]=ColorOf(dark?"#1E1F20":"#F8F9FA");
            sizeMenu.Resources["EditorSelected"]=ColorOf(dark?"#334357":"#E8F0FE");
            sizeMenu.Resources["EditorOnAccent"]=ColorOf(dark?"#17314F":"#FFFFFF");
            sizeMenu.Resources["UsageSpendInk"]=ColorOf(dark?"#FF7B86":"#D94150");
            sizeMenu.Resources["UsageZeroInk"]=ColorOf(dark?"#57D39B":"#157A4F");
            sizeMenu.Resources["UsageWarnInk"]=ColorOf(dark?"#F6B756":"#B86B00");
            sizeMenu.Resources["UsageSubtleBar"]=ColorOf(dark?"#3F577C":"#B9D2FA");
            sizeMenu.Resources["UsageTrack"]=ColorOf(dark?"#303540":"#E9EEF6");
            if(quoteEditor!=null)quoteEditor.RefreshTitleBarTheme(dark);
            if(claudeQuoteEditor!=null)claudeQuoteEditor.RefreshTitleBarTheme(dark);
            if(soundEditor!=null)soundEditor.RefreshTitleBarTheme(dark);
            if(usageWindow!=null)usageWindow.RefreshTitleBarTheme(dark);
            if(settingsWindow!=null)settingsWindow.RefreshTitleBarTheme(dark);
        }
    }
    MenuItem CreateZoomMenuItem() {
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var label=new TextBlock{Text="调整大小",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        var value=new TextBlock{TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Width=42};
        value.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value"){Source=zoomSlider,StringFormat="{0:0}%"});
        System.Windows.Automation.AutomationProperties.SetLabeledBy(zoomSlider,label);
        row.Children.Add(label);row.Children.Add(zoomSlider);row.Children.Add(value);
        return new MenuItem{Header=row,StaysOpenOnClick=true};
    }
    readonly ModelSelectorEvents modelEvents=new ModelSelectorEvents();
    int modelRevision;
    internal void Attach(IntPtr parent,int verifiedPid=0,bool preserveModel=false) {
        UnhookHostEvents();
        if(surface!=null)surface.Dispose();
        shown=false;placedZoom=0;placedShowScale=0;placedShowAspect=0;placedShowInset=0;placedHostScale=0;placedSurfaceScale=Matrix.Identity;placedLocalX=0;placedLocalY=0;
        placedBoundsWidth=0;placedBoundsHeight=0;placedMascotWidth=0;placedMascotHeight=0;placedBubbleHeight=0;placedPatrolAngle=0;placedEdgeName=null;placedDragging=false;placedBubbleAbove=false;
        lastX=int.MinValue;lastY=int.MinValue;lastWidth=0;lastHeight=0;
        if(!ReferenceEquals(layout.RenderTransform,Transform.Identity))layout.RenderTransform=Transform.Identity;
        var origin=new POINT();
        ClientToScreen(parent,ref origin);
        var parameters=new HwndSourceParameters("额度小人"){
            // Owned top-level WS_POPUP + WS_EX_LAYERED avoids Win11 24H2/26H2 DWM/DirectComposition
            // swallowing cross-process WS_CHILD layered redirection bitmaps on Chrome_WidgetWin_1.
            ParentWindow=parent,WindowStyle=unchecked((int)0x80000000), // WS_POPUP, initially hidden.
            ExtendedWindowStyle=0x08000080, // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            UsesPerPixelTransparency=true,
            AcquireHwndFocusInMenuMode=false,HwndSourceHook=OverlayWndProc
        };
        parameters.SetPosition(origin.X,origin.Y);parameters.SetSize(1,1);
        surface=new HwndSource(parameters);
        surface.Disposed+=(s,e)=>{
            if(s!=surface)return;
            UnhookHostEvents();
            if(quoteEditor!=null)quoteEditor.Close();
            if(claudeQuoteEditor!=null)claudeQuoteEditor.Close();
            if(soundEditor!=null)soundEditor.Close();
            if(usageWindow!=null)usageWindow.Close();
            if(settingsWindow!=null)settingsWindow.Close();
            miniLeaveTimer.Stop();miniHovered=false;
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
            CancelPressState();
            surface=null;host=IntPtr.Zero;hostPid=0;shown=false;
            SetPortraitFacing(media.IsPatrolSkin?PatrolFacingScale():(dock.IsLeft?-1:1));
            StopMicroAnimations();
            UpdateBreathingVisual();
            UpdateMiniPeekVisual(false);
            if(!closedForSession)modelEvents.Watch(IntPtr.Zero,null);
            approvalPending=false;
            sizeMenu.IsOpen=false;
            inFlight=null;queryHost=IntPtr.Zero;
            SuspendBubble();
        };
        host=parent;hostPid=verifiedPid;
        HookHostEvents(parent);
        nextCheck=DateTime.MinValue;
        nextUiaCheck=DateTime.MinValue;
        if(!preserveModel)SetSelectedModel(null);
        surface.SizeToContent=SizeToContent.Manual;
        surface.CompositionTarget.BackgroundColor=Colors.Transparent;
        ApplyRenderMode();
        surface.RootVisual=this;
        var attached=surface;
        modelEvents.Watch(parent,model=>{
            Dispatcher.BeginInvoke(new Action(()=>{
                if(surface!=attached)return;
                modelRevision++;
                SetSelectedModel(model);
            }));
        });
    }
    void HideChild(){
        if(!shown)return;
        shown=false;
        miniLeaveTimer.Stop();miniHovered=false;
        approvalPending=false;
        if(button.IsMouseCaptured)button.ReleaseMouseCapture();
        CancelPressState();
        SetPortraitFacing(media.IsPatrolSkin?PatrolFacingScale():(dock.IsLeft?-1:1));
        StopMicroAnimations();
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
        if(surface!=null && !surface.IsDisposed)ShowWindow(surface.Handle,0);
        SuspendBubble();
    }
    void Place(bool force) {
        Size client;double hostScale;Matrix surfaceScale;
        if(host==IntPtr.Zero || IsIconic(host) || !IsWindowVisible(host) || IsCloaked(host) || !Metrics(out client,out hostScale,out surfaceScale)){HideChild();return;}
        var origin=new POINT();
        if(!ClientToScreen(host,ref origin)){HideChild();return;}
        ApplyDpiCompensation(hostScale,surfaceScale);
        if(shown && !IsWindowVisible(surface.Handle))force=true;
        if(!IsWindowEnabled(surface.Handle))EnableWindow(surface.Handle,true);
        double showScale=media.ActiveShowScale;
        double showAspect=media.ActiveShowAspect;
        double showInset=media.ActiveShowHitboxInset;
        bool verticalPatrol=IsVerticalPatrolEdge();
        double baseH=(verticalPatrol?130:128)*showScale;
        double baseW=(media.IsPlayingShow && showAspect>0)?baseH*Math.Max(0.5,Math.Min(2.2,showAspect)):130*showScale;
        double hitBaseW=baseW*Math.Max(0.3,1.0-2.0*showInset);
        double zoom=Math.Min(zoomSlider.Value/100.0,Math.Min(client.Width/hitBaseW,client.Height/baseH));
        var visualSize=new Size(baseW*zoom,baseH*zoom);
        double insetX=visualSize.Width*showInset;
        var mascot=new Size(Math.Max(1,visualSize.Width-2*insetX),visualSize.Height);
        var range=EdgeDock.Travel(client,mascot);
        mascotAt=dragging?EdgeDock.Clamp(mascotAt,range):dock.Position(range);
        if(!dragging){
            if(media.IsPatrolSkin && !media.IsPlayingShow){
                // Flush-lock 0px against whichever wall the crawler is attached to.
                string edge=dock.EdgeName;
                if(edge=="Top")mascotAt=new Point(mascotAt.X,0);
                else if(edge=="Left")mascotAt=new Point(0,mascotAt.Y);
                else if(edge=="Right")mascotAt=new Point(Math.Max(0,client.Width-mascot.Width),mascotAt.Y);
                else mascotAt=new Point(mascotAt.X,Math.Max(0,client.Height-mascot.Height));
            }else if((media.IsPatrolSkin && dock.EdgeName=="Bottom") || (alerts.MiniPeek && IsBottomDockedForPeek())){
                // Flush-lock bottom edge at 0px for bottom-docked showcases and Mini Peek.
                mascotAt=new Point(mascotAt.X,Math.Max(0,client.Height-mascot.Height));
            }
        }
        double desiredPatrolAngle=ComputePatrolWallAngle();
        if(shown && !force && client==placedClient && hostScale==placedHostScale && surfaceScale==placedSurfaceScale &&
           zoom==placedZoom && showScale==placedShowScale && Math.Abs(showAspect-placedShowAspect)<0.001 &&
           Math.Abs(showInset-placedShowInset)<0.001 && placedEdgeName==dock.EdgeName &&
           Math.Abs(desiredPatrolAngle-placedPatrolAngle)<0.01 && placedDragging==dragging &&
           Math.Abs(mascotAt.X-placedAt.X)<0.01 && Math.Abs(mascotAt.Y-placedAt.Y)<0.01){
            int sx=origin.X+placedLocalX,sy=origin.Y+placedLocalY;
            bool moved=sx!=lastX || sy!=lastY;
            bool alreadyPlaced=true;
            IntPtr insertAfter=sizeMenu.IsOpen?IntPtr.Zero:InsertAfterForHost(host,surface.Handle,out alreadyPlaced);
            bool needZ=!sizeMenu.IsOpen && !alreadyPlaced;
            if(moved || needZ){
                uint swp=0x0211u; // SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER
                if(!moved)swp|=0x0002u; // SWP_NOMOVE
                if(!needZ)swp|=0x0004u; // SWP_NOZORDER
                if(SetWindowPos(surface.Handle,insertAfter,sx,sy,0,0,swp)){
                    lastX=sx;lastY=sy;
                }
            }
            return;
        }
        button.Width=mascot.Width;button.Height=mascot.Height;
        SyncPatrolWallTransform(mascot.Width,mascot.Height);
        if(insetX>0.01){
            portrait.IsHitTestVisible=false;
            portrait.Width=visualSize.Width;
            portrait.Height=visualSize.Height;
            portrait.Margin=new Thickness(-insetX,0,-insetX,0);
        }else{
            portrait.IsHitTestVisible=true;
            if(!double.IsNaN(portrait.Width))portrait.Width=double.NaN;
            if(!double.IsNaN(portrait.Height))portrait.Height=double.NaN;
            if(portrait.Margin.Left!=0 || portrait.Margin.Right!=0)portrait.Margin=new Thickness(0);
        }
        Rect bounds=new Rect(mascotAt.X-insetX,mascotAt.Y,visualSize.Width,visualSize.Height);
        // Reserve space for the bulge along the wall and the inward rebound perpendicular to the wall.
        double sideRoom=visualSize.Width*(1-PressedHeight)*WidthGainPerHeightLost/2;
        double headRoom=visualSize.Height*(ReboundHeight-1);
        if(!dragging && media.IsPatrolSkin && !media.IsPlayingShow){
            string edge=dock.EdgeName;
            if(edge=="Top")bounds=new Rect(bounds.X-sideRoom,bounds.Y,bounds.Width+2*sideRoom,bounds.Height+headRoom);
            else if(edge=="Left")bounds=new Rect(bounds.X,bounds.Y-sideRoom,bounds.Width+headRoom,bounds.Height+2*sideRoom);
            else if(edge=="Right")bounds=new Rect(bounds.X-headRoom,bounds.Y-sideRoom,bounds.Width+headRoom,bounds.Height+2*sideRoom);
            else bounds=new Rect(bounds.X-sideRoom,bounds.Y-headRoom,bounds.Width+2*sideRoom,bounds.Height+headRoom);
        }else{
            bounds=new Rect(bounds.X-sideRoom,bounds.Y-headRoom,bounds.Width+2*sideRoom,bounds.Height+headRoom);
        }
        bounds.Intersect(new Rect(client));
        // Reserve the transparent bubble area even while it is hidden. Moving or
        // resizing a layered HWND on click can expose a frame without the portrait.
        var size=new Size(Math.Min(224*zoom,client.Width),Math.Min(162*zoom,client.Height));
        bubble.Width=size.Width;bubble.Height=size.Height;
        EdgeDock.BubbleTail tail;
        var speech=dock.PlaceBubble(mascotAt,client,mascot,size,out tail);
        FaceBubble(tail);
        // Keep the portrait clickable where the thought-bubble tail overlaps it.
        Panel.SetZIndex(button,speech.Y<mascotAt.Y && speech.Y+size.Height<=mascotAt.Y+mascot.Height/4+0.001?2:0);
        bounds.Union(new Rect(speech,size));
        Canvas.SetLeft(button,mascotAt.X-bounds.X);Canvas.SetTop(button,mascotAt.Y-bounds.Y);
        Canvas.SetLeft(bubble,speech.X-bounds.X);Canvas.SetTop(bubble,speech.Y-bounds.Y);
        placedBoundsWidth=bounds.Width;
        placedBoundsHeight=bounds.Height;
        placedMascotLocalX=mascotAt.X-bounds.X;
        placedMascotLocalY=mascotAt.Y-bounds.Y;
        placedMascotWidth=mascot.Width;
        placedMascotHeight=mascot.Height;
        placedBubbleHeight=size.Height;
        placedBubbleAbove=speech.Y<mascotAt.Y;
        PositionWorkingBadge(zoom);
        if(dozingVisual)PositionZzzOverlay(zoom);
        double pillZoom=Math.Max(0.80,Math.Min(1.20,zoom));
        miniQuotaScale.ScaleX=pillZoom;miniQuotaScale.ScaleY=pillZoom;
        double rawPillX=dock.IsLeft?(mascotAt.X-bounds.X+mascot.Width-22*zoom):(mascotAt.X-bounds.X-48*zoom);
        double pillX=Math.Max(2,Math.Min(Math.Max(2,bounds.Width-104*pillZoom),rawPillX));
        double pillY=mascotAt.Y-bounds.Y+mascot.Height-30*zoom;
        Canvas.SetLeft(miniQuotaPill,pillX);Canvas.SetTop(miniQuotaPill,Math.Max(2,pillY));
        int localX=(int)Math.Round(bounds.X*hostScale),localY=(int)Math.Round(bounds.Y*hostScale);
        int x=origin.X+localX,y=origin.Y+localY;
        int w=(int)Math.Ceiling(bounds.Width*hostScale),h=(int)Math.Ceiling(bounds.Height*hostScale);
        bool zAlready=true;
        IntPtr zAfter=sizeMenu.IsOpen?IntPtr.Zero:InsertAfterForHost(host,surface.Handle,out zAlready);
        bool skipZ=sizeMenu.IsOpen || zAlready;
        if(!shown || force || surfaceScale!=placedSurfaceScale || x!=lastX || y!=lastY || w!=lastWidth || h!=lastHeight){
            bool sameSize=shown && !force && surfaceScale==placedSurfaceScale && w==lastWidth && h==lastHeight;
            uint swp=(skipZ?0x0254u:0x0250u)|(sameSize?0x0001u:0u); // + SWP_NOSIZE when dimensions are unchanged
            if(!SetWindowPos(surface.Handle,zAfter,x,y,w,h,swp)){placedZoom=0;return;}
            shown=true;
            lastX=x;lastY=y;lastWidth=w;lastHeight=h;
        }else if(!skipZ){
            SetWindowPos(surface.Handle,zAfter,0,0,0,0,0x0213);
        }
        placedLocalX=localX;placedLocalY=localY;
        placedClient=client;placedHostScale=hostScale;placedSurfaceScale=surfaceScale;placedAt=mascotAt;
        placedZoom=zoom;placedShowScale=showScale;placedShowAspect=showAspect;placedShowInset=showInset;
        placedEdgeName=dock.EdgeName;placedPatrolAngle=patrolEdgeRotate.Angle;placedDragging=dragging;
        if(miniCollapsedVisual)UpdateMiniPeekVisual(false);
    }
    TimeSpan nextDiscovery;
    IntPtr SelectHost(IntPtr front,out int pid){
        if(Eligible(front,out pid))return front;
        int frontPid=pid;
        if(host!=IntPtr.Zero && Eligible(host,out pid))
            return frontPid==pid && front!=host?IntPtr.Zero:host;
        // Discover an already visible main window even when another app has focus.
        // Enumerate in Z order only while no usable attachment is available.
        if(lifetime.Elapsed<nextDiscovery)return IntPtr.Zero;
        nextDiscovery=lifetime.Elapsed+TimeSpan.FromSeconds(2);
        IntPtr found=IntPtr.Zero;int foundPid=0;
        EnumWindows((window,data)=>{
            int candidatePid;
            if(!Eligible(window,out candidatePid) || (candidatePid==frontPid && window!=front))return true;
            found=window;foundPid=candidatePid;return false;
        },IntPtr.Zero);
        pid=foundPid;return found;
    }
    void Follow() {
        if(!leader){
            try{leader=singleton.WaitOne(0);}catch(AbandonedMutexException){leader=true;}
            if(!leader)return;
            SubscribeEnvironmentEvents();
            LoadAlerts();
            LoadLayout();
            LoadAppearance();
            customSounds.Load();
        }
        FollowWindow(GetForegroundWindow());
    }
    internal void FollowWindow(IntPtr front){
        if(closedForSession)return;
        if(leader){
            CheckRefillProbe();
            var nowUtc=DateTime.UtcNow;
            if(nowUtc>=nextActiveCheck){
                nextActiveCheck=nowUtc.AddSeconds(agentWorking?1.5:3.0);
                CheckActiveTurn();
            }
        }
        if(sizeMenu.IsOpen){
            var popup=PresentationSource.FromVisual(sizeMenu) as HwndSource;
            Visual subVisual=formMenu.IsSubmenuOpen && formMenu.Items.Count>0?formMenu.Items[0] as Visual:
                (appearanceMenu.IsSubmenuOpen && appearanceMenu.Items.Count>0?appearanceMenu.Items[0] as Visual:
                (patrolSpeedMenu.IsSubmenuOpen && patrolSpeedMenu.Items.Count>0?patrolSpeedMenu.Items[0] as Visual:
                (patrolEdgeMenu.IsSubmenuOpen && patrolEdgeMenu.Items.Count>0?patrolEdgeMenu.Items[0] as Visual:
                (showAnimMenu.IsSubmenuOpen && showAnimMenu.Items.Count>0?showAnimMenu.Items[0] as Visual:null))));
            var subPopup=subVisual!=null?PresentationSource.FromVisual(subVisual) as HwndSource:null;
            if((surface!=null && front==surface.Handle) || (popup!=null && front==popup.Handle) ||
                (subPopup!=null && front==subPopup.Handle))front=host;
        }
        int pid;
        var target=SelectHost(front,out pid);
        if(front!=target || target==IntPtr.Zero){
            if(sizeMenu.IsOpen)sizeMenu.IsOpen=false;
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
        }
        if(pressed && (!button.IsMouseCaptured || !IsPrimaryButtonDown())){
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
            CancelPressState();
        }
        if(target==IntPtr.Zero){
            HideChild();
            return;
        }
        bool brokenSurface=surface==null || surface.IsDisposed || !IsWindow(surface.Handle) || !IsWindow(target) || GetWindow(surface.Handle,4)!=target;
        bool refreshSurface=reattachNeeded && !pressed && !sizeMenu.IsOpen && quoteEditor==null && claudeQuoteEditor==null && soundEditor==null && usageWindow==null && settingsWindow==null;
        if(refreshSurface)reattachNeeded=false;
        bool sameHost=target==host && pid==hostPid;
        bool changed=!sameHost || brokenSurface || refreshSurface;
        if(changed){
            string preservedModel=sameHost?currentModel:null;
            if(sizeMenu.IsOpen)sizeMenu.IsOpen=false;
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
            // The host can close between foreground discovery and child creation.
            try { Attach(target,pid,sameHost && preservedModel!=null); } catch(System.ComponentModel.Win32Exception e) { ErrorLog.Write("Widget.Attach",e); return; }
            if(preservedModel!=null){
                currentModel=preservedModel;
                media.Select(currentModel,pinnedName);
                if(latestQuotaGroups!=null){
                    UpdateMiniQuotaDisplay(latestQuotaGroups);
                    media.SetLowWeekly(IsWeeklyQuotaLow(latestQuotaGroups));
                }
            }
        }
        bool wasShown=shown;
        Place(changed);
        if(shown){
            UpdateBreathingVisual();
            StepMicroAnimations(lifetime.Elapsed);
            SyncPatrolTimersAndMenu();
            if(!wasShown || changed)UpdateMiniPeekVisual(false);
            UpdateVisibleBalance(!wasShown);
            if(leader && !pressed && !sizeMenu.IsOpen && DateTime.UtcNow>=nextSayCheck){
                nextSayCheck=DateTime.UtcNow.AddMilliseconds(500);
                var say=TurnUsage.NextSay();
                if(say!=null)SayFromAgent(say);
            }
            var card=bubbleContent.Child as BalanceCard;
            if(card!=null)card.UpdateCountdowns(DateTimeOffset.UtcNow);
        }
        if(target==front){
            CheckActivity();
        }else if(leader && (agentWorking || approvalPending) && alerts.ApprovalAlert && !checkingApproval && DateTime.UtcNow>=nextBgApprovalCheck){
            nextBgApprovalCheck=DateTime.UtcNow.AddSeconds(2.5);
            CheckBackgroundApproval(target);
        }
    }
    void CloseForSession(){
        if(closedForSession)return;
        SaveLayout();
        closedForSession=true;
        SetPortraitFacing(media.IsPatrolSkin?PatrolFacingScale():(dock.IsLeft?-1:1));
        StopMicroAnimations();
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
        miniLeaveTimer.Stop();
        UnhookHostEvents();
        UnsubscribeEnvironmentEvents();
        tick.Stop();
        if(quoteEditor!=null)quoteEditor.Close();
        if(soundEditor!=null)soundEditor.Close();
        if(usageWindow!=null)usageWindow.Close();
        if(settingsWindow!=null)settingsWindow.Close();
        sizeMenu.IsOpen=false;
        if(button.IsMouseCaptured)button.ReleaseMouseCapture();
        media.SetPressed(false);
        pressed=false;dragging=false;
        pointerSounds.Cancel();
        audio.Dispose();
        Collapse();
        modelEvents.Watch(IntPtr.Zero,null);
        if(surface!=null)surface.Dispose();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        CloseForSession();
        balanceChanged.Dispose();
        if(leader)singleton.ReleaseMutex();
        singleton.Dispose();
    }
}
