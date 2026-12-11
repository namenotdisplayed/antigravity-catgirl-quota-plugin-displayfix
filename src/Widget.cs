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
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr w,ref POINT p);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w,ref POINT p);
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
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr w);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w,uint relation);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder text,int capacity);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    readonly EdgeDock dock=new EdgeDock();
    readonly Button button;
    readonly MascotMedia media;
    readonly GestureAudio audio=new GestureAudio();
    readonly PointerSounds pointerSounds;
    readonly ContextMenu sizeMenu=new ContextMenu();
    readonly MenuItem appearanceMenu=new MenuItem{Header="角色形象"};
    readonly MenuItem miniPeekItem=new MenuItem{Header="边缘迷你探头",IsCheckable=true,IsChecked=false};
    readonly MenuItem showAllModelsItem=new MenuItem{Header="显示全部模型额度",IsCheckable=true,IsChecked=false};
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
    bool quoteBubble,loadingLayout;
    string pinnedName,currentModel,savedAppearance,savedLayout,preferredQuotaGroup,quoteRawText;
    List<Quota.Group> latestQuotaGroups;
    List<RefillEvent> pendingWeeklyReset;
    DateTime pendingWeeklyResetUntil;
    readonly Dictionary<string,BitmapSource> builtInIconCache=new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
    readonly Slider zoomSlider=new Slider{
        Minimum=50,Maximum=200,Value=100,Width=105,TickFrequency=5,SmallChange=5,LargeChange=10,
        IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center
    };
    readonly ScaleTransform portraitFacing=new ScaleTransform(1,1);
    readonly ScaleTransform pressScale=new ScaleTransform(1,1);
    readonly ScaleTransform breathScale=new ScaleTransform(1,1);
    readonly TranslateTransform portraitPeek=new TranslateTransform(0,0);
    readonly ScaleTransform bubbleScale=new ScaleTransform(1,1);
    readonly ScaleTransform workingBadgeScale=new ScaleTransform(1,1);
    readonly TranslateTransform workingBadgeOffset=new TranslateTransform(0,0);
    readonly ScaleTransform miniQuotaScale=new ScaleTransform(1,1);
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
    bool leader,expanded,retry,shown,closedForSession;
    Task<Quota.Balance> inFlight;
    IntPtr queryHost;
    readonly Stopwatch queryAge=new Stopwatch();
    int lastX,lastY,lastWidth,lastHeight;
    Size placedClient;
    Matrix placedScale;
    Point placedAt;
    POINT placedHostOrigin;
    double placedZoom,placedBoundsWidth,placedMascotLocalX,placedMascotLocalY,placedMascotWidth;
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
        var portrait=ArtPart(sheet,assets,"character");
        media=new MascotMedia(assets,portrait);
        customSounds=new CustomSounds(dataDir==null?null:Path.Combine(dataDir,"sounds"));
        pointerSounds=new PointerSounds(media,audio.Enqueue,customSounds);
        portrait.RenderTransformOrigin=new Point(0.5,1);
        var transforms=new TransformGroup();
        transforms.Children.Add(portraitFacing);
        transforms.Children.Add(pressScale);
        transforms.Children.Add(breathScale);
        transforms.Children.Add(portraitPeek);
        portrait.RenderTransform=transforms;
        portrait.CacheMode=new BitmapCache(2.0);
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
        template.VisualTree=new FrameworkElementFactory(typeof(ContentPresenter));button.Template=template;
        System.Windows.Automation.AutomationProperties.SetName(button,"点击查询套餐余额");
        zoomSlider.ValueChanged+=(s,e)=>{if(shown)Place(false);};
        RebuildAppearanceMenu();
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
        button.MouseEnter+=(s,e)=>{SetMiniHover(true);if(shown && !expanded)ReadBalance();};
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
        Panel.SetZIndex(bubble,1);Panel.SetZIndex(workingBadge,3);Panel.SetZIndex(miniQuotaPill,4);
        layout.Children.Add(button);layout.Children.Add(bubble);layout.Children.Add(workingBadge);layout.Children.Add(miniQuotaPill);Child=layout;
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
        media.SetPressed(false);
        pointerSounds.Cancel();
        if(pressed)AnimatePortrait(null);
        pressed=false;dragging=false;
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(true);
    }
    static bool IsPrimaryButtonDown(){
        int vk=GetSystemMetrics(23)!=0?0x02:0x01; // SM_SWAPBUTTON: VK_RBUTTON vs VK_LBUTTON
        return (GetAsyncKeyState(vk)&0x8000)!=0;
    }
    static bool HasVisibleSiblingAbove(IntPtr hwnd){
        int steps=0;
        for(IntPtr prev=GetWindow(hwnd,3);prev!=IntPtr.Zero && steps<64;prev=GetWindow(prev,3),steps++){
            if(IsWindowVisible(prev))return true;
        }
        return false;
    }
    static IntPtr KeepHostActive(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled) {
        if(msg!=0x0021)return IntPtr.Zero; // WM_MOUSEACTIVATE
        // A click on an inactive host should activate it like a click on the frame.
        handled=true;return new IntPtr(GetForegroundWindow()==wParam?3:1);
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
                string file=name=="Gemini"?null:(name.ToLowerInvariant()+".png");
                string bgHex=name=="Gemini"?"#E6F1FF":name=="Hydrogen"?"#FFFBE4":name=="Carbon"?"#EEEEF8":name=="Claude"?"#FFF4E6":"#F1E7FF";
                string ringHex=name=="Gemini"?"#5AA9FF":name=="Hydrogen"?"#FFB84D":name=="Carbon"?"#9DA3C8":name=="Claude"?"#F2994A":"#9D6BFF";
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
                    if(name=="Claude"){
                        double drawW=r*2.4;
                        double drawH=src.PixelWidth>0?drawW*src.PixelHeight/src.PixelWidth:drawW;
                        dc.DrawImage(src,new Rect(c-drawW/2,c-drawH*0.42,drawW,drawH));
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

    UIElement BuildCachedAppearanceIcon(string name){
        string key=name??"__auto__";
        BitmapSource bmp;
        if(!builtInIconCache.TryGetValue(key,out bmp)){
            bmp=BuildAppearanceIconBitmap(assetsDir,defaultSheet,name);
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
        if(modelChanged)preferredQuotaGroup=null;
        currentModel=modelId;
        if(modelChanged && latestQuotaGroups!=null)UpdateMiniQuotaDisplay(latestQuotaGroups);
        var portrait=button.Content as Image;
        var before=portrait==null?null:portrait.Source;
        media.Select(currentModel,pinnedName);
        if(modelChanged && latestQuotaGroups!=null)media.SetLowWeekly(IsWeeklyQuotaLow(latestQuotaGroups));
        if(shown && !pressed && portrait!=null && !ReferenceEquals(before,portrait.Source))ReboundPortrait();
    }
    void RebuildAppearanceMenu(){
        appearanceMenu.Items.Clear();
        Style itemStyle=sizeMenu.Resources.Contains("WidgetItem")?(Style)sizeMenu.Resources["WidgetItem"]:null;
        Style sepStyle=sizeMenu.Resources.Contains("WidgetSeparator")?(Style)sizeMenu.Resources["WidgetSeparator"]:null;
        foreach(string name in new string[]{null,"Gemini","Hydrogen","Carbon","Argon","Claude"}){
            var item=new MenuItem{Header=name??"跟随模型",Tag=name,IsCheckable=true,IsChecked=Equals(pinnedName,name),
                Icon=BuildCachedAppearanceIcon(name)};
            if(itemStyle!=null)item.Style=itemStyle;
            item.Click+=(s,e)=>ChooseAppearance(name);
            appearanceMenu.Items.Add(item);
        }
        var customs=media.CustomSkinList;
        if(customs.Count>0){
            var sep=new Separator();
            if(sepStyle!=null)sep.Style=sepStyle;
            appearanceMenu.Items.Add(sep);
            foreach(var skin in customs){
                string key=skin.Key;
                var thumb=CustomSkins.BuildThumbnailFromPath(skin.IdlePath);
                var icon=thumb==null?null:new Image{Source=thumb,Width=18,Height=18,Stretch=Stretch.Uniform};
                var item=new MenuItem{Header=skin.Name,Tag=key,IsCheckable=true,IsChecked=Equals(pinnedName,key),Icon=icon};
                if(itemStyle!=null)item.Style=itemStyle;
                item.Click+=(s,e)=>ChooseAppearance(key);
                appearanceMenu.Items.Add(item);
            }
        }
    }
    void ApplyAppearance(string name){
        pinnedName=name;
        foreach(var entry in appearanceMenu.Items){
            var item=entry as MenuItem;
            if(item!=null)item.IsChecked=Equals(item.Tag,name);
        }
        media.Select(currentModel,pinnedName);
        SyncSettingsWindow();
    }
    void LoadAppearance(){
        media.ReloadCustomSkins(skinsDir);
        RebuildAppearanceMenu();
        string name=null;
        savedAppearance=null;
        try{
            if(appearancePath!=null){
                string stored=File.ReadAllText(appearancePath).Trim();
                foreach(var entry in appearanceMenu.Items){
                    var item=entry as MenuItem;
                    if(item!=null && string.Equals(item.Tag as string,stored,StringComparison.OrdinalIgnoreCase))name=item.Tag as string;
                }
                savedAppearance=stored;
            }
        }catch(FileNotFoundException){savedAppearance="auto";}
        catch(DirectoryNotFoundException){savedAppearance="auto";}
        catch(IOException){}catch(UnauthorizedAccessException){}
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
                    SetPortraitFacing(dock.IsLeft?-1:1);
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
    void SetDockEdgeFromSettings(bool left){
        if(dock.IsLeft==left)return;
        dock.Restore(left?"Left":"Right",dock.Fraction);
        placedZoom=0;
        double target=dock.IsLeft?-1:1;
        if(shown)FlipPortrait(target);else SetPortraitFacing(target);
        if(shown && surface!=null && !surface.IsDisposed)Place(true);
        SaveLayout();
    }
    void OpenSettingsWindow(){
        sizeMenu.IsOpen=false;quoteDeadline=TimeSpan.Zero;
        if(settingsWindow!=null){settingsWindow.RefreshTitleBarTheme(RefreshMenuTheme());settingsWindow.SyncFromHost();settingsWindow.WindowState=WindowState.Normal;settingsWindow.Activate();return;}
        var cb=new SettingsHost{
            GetZoom=()=>zoomSlider.Value,
            SetZoom=v=>{zoomSlider.Value=Math.Min(200,Math.Max(50,v));},
            CommitZoom=SaveLayout,
            IsLeftDock=()=>dock.IsLeft,
            SetLeftDock=SetDockEdgeFromSettings,
            GetPinnedSkin=()=>pinnedName,
            SelectSkin=ChooseAppearance,
            GetCustomSkins=()=>media.CustomSkinList,
            ImportSkin=(name,idlePath,pressedPath)=>{
                string err;
                var info=CustomSkins.ImportPng(skinsDir,name,idlePath,pressedPath,"",out err);
                if(info==null)return null;
                media.ReloadCustomSkins(skinsDir);
                RebuildAppearanceMenu();
                ChooseAppearance(info.Key);
                return info;
            },
            DeleteSkin=id=>{
                bool removed=CustomSkins.Remove(skinsDir,id);
                if(!removed)return false;
                string removedKey=CustomSkinInfo.IdPrefix+id;
                media.ReloadCustomSkins(skinsDir);
                RebuildAppearanceMenu();
                if(string.Equals(pinnedName,removedKey,StringComparison.OrdinalIgnoreCase))ChooseAppearance(null);
                else media.Select(currentModel,pinnedName);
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
                alerts.RefillToast=next.RefillToast;
                alerts.WeeklyResetAlert=next.WeeklyResetAlert;
                alerts.ApprovalAlert=next.ApprovalAlert;
                alerts.WorkingPulse=next.WorkingPulse;
                alerts.ShowAllModels=next.ShowAllModels;
                alerts.MiniPeek=next.MiniPeek;
                alerts.MultiSession=next.MultiSession;
                if(!alerts.MultiSession){
                    otherWaitingCount=0;
                    otherWaitingNotified=false;
                    latestWindows.Clear();
                }
                miniPeekItem.IsChecked=alerts.MiniPeek;
                showAllModelsItem.IsChecked=alerts.ShowAllModels;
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
    void LoadAlerts(){
        alerts=AlertSettings.Load(alertsPath);
        miniPeekItem.IsChecked=alerts.MiniPeek;
        showAllModelsItem.IsChecked=alerts.ShowAllModels;
        SyncSettingsWindow();
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
    }
    void SetMiniHover(bool hovered){
        miniLeaveTimer.Stop();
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
        return alerts.MiniPeek && IsBottomDockedForPeek() && shown && !miniHovered && !expanded && !pressed && !dragging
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
                var p=Quota.PeriodOf(e.Window,e.Label,e.Id);
                if(p==Quota.Period.FiveHours && fh==null)fh=e;
                else if(p==Quota.Period.Weekly && wk==null)wk=e;
            }
            if(fh!=null || wk!=null)break;
        }
        if(fh==null && wk==null)return;
        decimal primary=fh!=null && fh.Fraction.HasValue?fh.Fraction.Value:(wk!=null && wk.Fraction.HasValue?wk.Fraction.Value:1m);
        miniQuotaDot.Fill=primary<0.15m?MiniDotLow:(primary<0.40m?MiniDotMid:MiniDotHigh);
        string s1=fh!=null?fh.Value:"";
        string s2=wk!=null?wk.Value:"";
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
        if(active)nextUiaCheck=DateTime.MinValue;
        UpdateBreathingVisual();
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
        double badgeY=placedMascotLocalY+6*zoom;
        Canvas.SetLeft(workingBadge,badgeX);Canvas.SetTop(workingBadge,Math.Max(0,badgeY));
    }
    void UpdateBreathingVisual(){
        int waitingTotal=(approvalPending?1:0)+otherWaitingCount;
        bool showMulti=alerts.MultiSession && (activeTurnCount>=2 || waitingTotal>0);
        bool shouldBreathe=agentWorking && alerts.WorkingPulse && shown && !pressed && !dragging && !closedForSession;
        bool showBadge=shown && !pressed && !dragging && !closedForSession && (shouldBreathe || showMulti);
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
                Timeline.SetDesiredFrameRate(animY,8);
                Timeline.SetDesiredFrameRate(animX,8);
                Timeline.SetDesiredFrameRate(animBadge,8);
                breathScale.BeginAnimation(ScaleTransform.ScaleYProperty,animY);
                breathScale.BeginAnimation(ScaleTransform.ScaleXProperty,animX);
                workingBadge.Visibility=Visibility.Visible;
                workingBadge.BeginAnimation(OpacityProperty,animBadge);
            }
        }else{
            if(breathingActive){
                breathingActive=false;
                breathScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
                breathScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                breathScale.ScaleX=1.0;breathScale.ScaleY=1.0;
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
            bool routeToWeekly=alerts.WeeklyResetAlert && ev.Period==Quota.Period.Weekly &&
                (ev.IsEarlyReset || ev.NewFraction<RefillMonitor.FullThreshold || !alerts.RefillToast);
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
                pendingWeeklyResetUntil=DateTime.UtcNow.AddMinutes(30);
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
            if(closedForSession || current!=surface || !IsWindow(window))return;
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
            if(current!=surface || ticket!=generation || !shown || pressed || sizeMenu.IsOpen ||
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
        if(front==IntPtr.Zero || IsIconic(front) || !IsWindowVisible(front))return false;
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
    bool Metrics(out Size client,out Matrix scale) {
        client=new Size();scale=Matrix.Identity;
        RECT r;
        if(surface==null || surface.CompositionTarget==null || !GetClientRect(host,out r))return false;
        scale=surface.CompositionTarget.TransformToDevice;
        client=new Size(r.Right/scale.M11,r.Bottom/scale.M22);
        return client.Width>0 && client.Height>0;
    }
    bool Pointer(out Point pos,out Rect travel) {
        POINT cursor;Size client;Matrix scale;pos=new Point();travel=Rect.Empty;
        if(!Metrics(out client,out scale) || !GetCursorPos(out cursor) || !ScreenToClient(host,ref cursor))return false;
        pos=new Point(cursor.X/scale.M11,cursor.Y/scale.M22);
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
        if(host!=IntPtr.Zero){
            IntPtr front=GetForegroundWindow();
            if(front!=host){
                int frontPid=0;
                if(front!=IntPtr.Zero)GetWindowThreadProcessId(front,out frontPid);
                if(frontPid!=hostPid)SetForegroundWindow(host);
            }
        }
        pressed=button.CaptureMouse();
        if(!pressed){
            if(Mouse.Captured!=null)Mouse.Capture(null);
            pressed=button.CaptureMouse();
        }
        if(!pressed)return;
        e.Handled=true;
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
        if(ok){
            UpdateDrag(pos,travel);
            if(dragging){SnapToEdge(mascotAt,travel);SaveLayout();}
        }
        bool click=ok && !dragging;
        if(ok)pointerSounds.Up(e.Timestamp,dragging);else pointerSounds.Cancel();
        pressed=false;dragging=false;button.ReleaseMouseCapture();e.Handled=true;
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
        bool wasLeft=dock.IsLeft;
        dock.Snap(position,travel);
        bool flipped=wasLeft!=dock.IsLeft;
        if(flipped)placedZoom=0;
        double target=dock.IsLeft?-1:1;
        if(animate && flipped && shown)FlipPortrait(target);
        else SetPortraitFacing(target);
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
    bool RefreshMenuTheme(){
        if(SystemParameters.HighContrast)return false;
        int darkFrame;
        bool dark=host!=IntPtr.Zero && DwmGetWindowAttribute(host,20,out darkFrame,sizeof(int))==0
            ?darkFrame!=0:Equals(Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0);
        ApplyMenuTheme(dark);
        return dark;
    }
    void ApplyMenuTheme(bool dark){
        if(previousDark!=dark){
            previousDark=dark;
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
    readonly ModelSelectorEvents modelEvents=new ModelSelectorEvents();
    int modelRevision;
    internal void Attach(IntPtr parent,int verifiedPid=0) {
        if(surface!=null)surface.Dispose();
        var parameters=new HwndSourceParameters("额度小人"){
            ParentWindow=parent,WindowStyle=unchecked((int)0x80000000), // WS_POPUP, initially hidden.
            ExtendedWindowStyle=0x08000080,UsesPerPixelTransparency=true, // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            AcquireHwndFocusInMenuMode=false,HwndSourceHook=KeepHostActive
        };
        parameters.SetPosition(0,0);parameters.SetSize(1,1);
        surface=new HwndSource(parameters);
        surface.Disposed+=(s,e)=>{
            if(s!=surface)return;
            if(quoteEditor!=null)quoteEditor.Close();
            if(claudeQuoteEditor!=null)claudeQuoteEditor.Close();
            if(soundEditor!=null)soundEditor.Close();
            if(usageWindow!=null)usageWindow.Close();
            if(settingsWindow!=null)settingsWindow.Close();
            miniLeaveTimer.Stop();miniHovered=false;
            surface=null;host=IntPtr.Zero;hostPid=0;shown=false;
            SetPortraitFacing(dock.IsLeft?-1:1);
            UpdateBreathingVisual();
            UpdateMiniPeekVisual(false);
            modelEvents.Watch(IntPtr.Zero,null);
            approvalPending=false;
            sizeMenu.IsOpen=false;
            inFlight=null;queryHost=IntPtr.Zero;
            SuspendBubble();
        };
        host=parent;hostPid=verifiedPid;
        nextCheck=DateTime.MinValue;
        nextUiaCheck=DateTime.MinValue;
        SetSelectedModel(null);
        surface.SizeToContent=SizeToContent.Manual;
        surface.CompositionTarget.BackgroundColor=Colors.Transparent;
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
        SetPortraitFacing(dock.IsLeft?-1:1);
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
        if(surface!=null && !surface.IsDisposed)ShowWindow(surface.Handle,0);
        SuspendBubble();
    }
    void Place(bool force) {
        Size client;Matrix scale;
        if(!Metrics(out client,out scale)){HideChild();return;}
        var hostOrigin=new POINT();
        if(!ClientToScreen(host,ref hostOrigin)){HideChild();return;}
        if(shown && !IsWindowVisible(surface.Handle))force=true;
        if(!IsWindowEnabled(surface.Handle))EnableWindow(surface.Handle,true);
        double zoom=Math.Min(zoomSlider.Value/100.0,Math.Min(client.Width/130,client.Height/128));
        var mascot=new Size(130*zoom,128*zoom);
        var range=EdgeDock.Travel(client,mascot);
        mascotAt=dragging?EdgeDock.Clamp(mascotAt,range):dock.Position(range);
        if(!dragging && alerts.MiniPeek && IsBottomDockedForPeek()){
            // Flush-lock bottom edge at 0px in Mini Peek mode so the flat cropped edge has zero gap.
            mascotAt=new Point(mascotAt.X,Math.Max(0,client.Height-mascot.Height));
        }
        if(shown && !force && client==placedClient && scale==placedScale && zoom==placedZoom && mascotAt==placedAt
            && hostOrigin.X==placedHostOrigin.X && hostOrigin.Y==placedHostOrigin.Y){
            return;
        }
        button.Width=mascot.Width;button.Height=mascot.Height;
        Rect bounds=new Rect(mascotAt,mascot);
        // Reserve space for the bulge on each side and the upward rebound.
        double sideRoom=mascot.Width*(1-PressedHeight)*WidthGainPerHeightLost/2;
        double headRoom=mascot.Height*(ReboundHeight-1);
        bounds=new Rect(bounds.X-sideRoom,bounds.Y-headRoom,bounds.Width+2*sideRoom,bounds.Height+headRoom);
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
        placedMascotLocalX=mascotAt.X-bounds.X;
        placedMascotLocalY=mascotAt.Y-bounds.Y;
        placedMascotWidth=mascot.Width;
        PositionWorkingBadge(zoom);
        double pillZoom=Math.Max(0.80,Math.Min(1.20,zoom));
        miniQuotaScale.ScaleX=pillZoom;miniQuotaScale.ScaleY=pillZoom;
        double rawPillX=dock.IsLeft?(mascotAt.X-bounds.X+mascot.Width-22*zoom):(mascotAt.X-bounds.X-48*zoom);
        double pillX=Math.Max(2,Math.Min(Math.Max(2,bounds.Width-104*pillZoom),rawPillX));
        double pillY=mascotAt.Y-bounds.Y+mascot.Height-30*zoom;
        Canvas.SetLeft(miniQuotaPill,pillX);Canvas.SetTop(miniQuotaPill,Math.Max(2,pillY));
        int x=hostOrigin.X+(int)Math.Round(bounds.X*scale.M11),y=hostOrigin.Y+(int)Math.Round(bounds.Y*scale.M22);
        int w=(int)Math.Ceiling(bounds.Width*scale.M11),h=(int)Math.Ceiling(bounds.Height*scale.M22);
        if(!shown || force || x!=lastX || y!=lastY || w!=lastWidth || h!=lastHeight){
            if(!SetWindowPos(surface.Handle,IntPtr.Zero,x,y,w,h,0x0050)){placedZoom=0;return;} // SWP_NOACTIVATE | SWP_SHOWWINDOW
            shown=true;
            lastX=x;lastY=y;lastWidth=w;lastHeight=h;
        }
        placedClient=client;placedScale=scale;placedAt=mascotAt;placedHostOrigin=hostOrigin;placedZoom=zoom;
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
            LoadAppearance();
            LoadLayout();
            LoadAlerts();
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
            var subPopup=appearanceMenu.IsSubmenuOpen && appearanceMenu.Items.Count>0?PresentationSource.FromVisual((MenuItem)appearanceMenu.Items[0]) as HwndSource:null;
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
        bool brokenSurface=surface==null || surface.IsDisposed || !IsWindow(surface.Handle) || GetWindow(surface.Handle,4)!=target;
        bool refreshSurface=reattachNeeded && !pressed && !sizeMenu.IsOpen && quoteEditor==null && claudeQuoteEditor==null && soundEditor==null && usageWindow==null && settingsWindow==null;
        if(refreshSurface)reattachNeeded=false;
        bool sameHost=target==host && pid==hostPid;
        bool changed=!sameHost || brokenSurface || refreshSurface;
        if(changed){
            string preservedModel=sameHost?currentModel:null;
            if(sizeMenu.IsOpen)sizeMenu.IsOpen=false;
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
            // The host can close between foreground discovery and child creation.
            try { Attach(target,pid); } catch(System.ComponentModel.Win32Exception) { return; }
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
        SetPortraitFacing(dock.IsLeft?-1:1);
        UpdateBreathingVisual();
        UpdateMiniPeekVisual(false);
        miniLeaveTimer.Stop();
        UnsubscribeEnvironmentEvents();
        tick.Stop();
        if(quoteEditor!=null)quoteEditor.Close();
        if(soundEditor!=null)soundEditor.Close();
        if(usageWindow!=null)usageWindow.Close();
        if(settingsWindow!=null)settingsWindow.Close();
        sizeMenu.IsOpen=false;
        if(button.IsMouseCaptured)button.ReleaseMouseCapture();
        pointerSounds.Cancel();
        audio.Dispose();
        Collapse();
        modelEvents.Watch(IntPtr.Zero,null);
        if(surface!=null)surface.Dispose();
    }
    public void Dispose(){CloseForSession();balanceChanged.Dispose();if(leader) singleton.ReleaseMutex();singleton.Dispose();}
}
