using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

internal sealed class SettingsHost {
    internal Func<double> GetZoom;
    internal Action<double> SetZoom;
    internal Action CommitZoom;
    internal Func<bool> IsLeftDock;
    internal Action<bool> SetLeftDock;
    internal Func<string> GetDockEdge;
    internal Action<string> SetDockEdge;
    internal Func<bool> IsCrawlerMode;
    internal Action<bool> SetCrawlerMode;
    internal Func<string> GetPinnedSkin;
    internal Action<string> SelectSkin;
    internal Func<List<CustomSkinInfo>> GetCustomSkins;
    internal Func<string,string,string,CustomSkinInfo> ImportSkin;
    internal Func<string,bool> DeleteSkin;
    internal Action OpenSkinsFolder;
    internal Func<AlertSettings> GetAlerts;
    internal Action<AlertSettings> ApplyAlerts;
    internal Action OpenUsage;
    internal Action OpenQuotes;
    internal Action OpenClaudeQuotes;
    internal Action OpenSounds;
    internal Action OpenErrorLog;
    internal Action TestToast;
    internal Action TestWeeklyReset;
    internal Action<ChimeKind> PreviewChime;
}

internal sealed class SettingsWindow : EditorWindow {
    readonly SettingsHost host;
    readonly List<Button> navButtons=new List<Button>();
    readonly List<UIElement> panes=new List<UIElement>();
    readonly Slider zoomSlider;
    readonly TextBlock zoomLabel;
    readonly Button btnLeft,btnRight,btnTop,btnBottom,btnGoodGirlForm,btnCrawlerForm;
    readonly CheckBox chkMiniPeek,chkSoftwareRender,chkShowAll,chkRefill,chkWeeklyReset,chkApproval,chkWorking,chkMicroAnim,chkMultiSession;
    readonly StackPanel skinListPanel=new StackPanel();
    readonly TextBlock skinStatus=new TextBlock{FontSize=12,Margin=new Thickness(0,6,0,0),TextWrapping=TextWrapping.Wrap};
    bool syncing;
    int activeTab;

    internal SettingsWindow(SettingsHost host,ResourceDictionary theme,bool dark) : base(theme,dark) {
        this.host=host;
        Title="反重力猫猫 · 设置中心";
        Width=660;Height=470;MinWidth=580;MinHeight=410;
        ResizeMode=ResizeMode.CanResizeWithGrip;
        ShowInTaskbar=true;

        var root=new DockPanel{LastChildFill=true};

        // Top Header
        var header=new Border{
            Padding=new Thickness(18,12,18,12),
            BorderThickness=new Thickness(0,0,0,1)
        };
        if(!SystemParameters.HighContrast){
            header.SetResourceReference(Border.BackgroundProperty,"MenuSurface");
            header.SetResourceReference(Border.BorderBrushProperty,"MenuSeparator");
        }
        var headerDock=new DockPanel{LastChildFill=true};
        var versionTag=new TextBlock{Text="v0.8.5 · 修改实时生效",FontSize=12,VerticalAlignment=VerticalAlignment.Center};
        if(!SystemParameters.HighContrast)versionTag.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        DockPanel.SetDock(versionTag,Dock.Right);
        headerDock.Children.Add(versionTag);
        var titleStack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var spark=new TextBlock{Text="✦",FontSize=15,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
        if(!SystemParameters.HighContrast)spark.SetResourceReference(TextBlock.ForegroundProperty,"MenuAccent");
        titleStack.Children.Add(spark);
        titleStack.Children.Add(new TextBlock{Text="反重力猫猫 · 设置中心",FontSize=15,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center});
        headerDock.Children.Add(titleStack);
        header.Child=headerDock;
        DockPanel.SetDock(header,Dock.Top);
        root.Children.Add(header);

        // Left Sidebar Navigation
        var navBorder=new Border{
            Width=146,Padding=new Thickness(10,12,10,12),
            BorderThickness=new Thickness(0,0,1,0)
        };
        if(!SystemParameters.HighContrast){
            navBorder.SetResourceReference(Border.BorderBrushProperty,"MenuSeparator");
        }
        var navStack=new StackPanel();
        string[] navTitles=new[]{"外观与停靠","皮肤与导入","配额与提醒","音效与语录"};
        for(int i=0;i<navTitles.Length;i++){
            int idx=i;
            var btn=new Button{
                Content=navTitles[i],HorizontalContentAlignment=HorizontalAlignment.Left,
                Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,4),
                FontSize=13,Cursor=System.Windows.Input.Cursors.Hand
            };
            if(!SystemParameters.HighContrast)btn.SetResourceReference(StyleProperty,"QuoteButton");
            btn.Click+=(s,e)=>SelectTab(idx);
            navButtons.Add(btn);
            navStack.Children.Add(btn);
        }
        navBorder.Child=navStack;
        DockPanel.SetDock(navBorder,Dock.Left);
        root.Children.Add(navBorder);

        // Right Content Area
        var contentHost=new Grid{Margin=new Thickness(18,14,18,14)};

        // Pane 0: General & Dock
        var paneGeneral=new StackPanel();
        zoomSlider=new Slider{
            Minimum=50,Maximum=200,Value=100,Width=180,TickFrequency=5,SmallChange=5,LargeChange=10,
            IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center
        };
        if(!SystemParameters.HighContrast)zoomSlider.SetResourceReference(StyleProperty,"WidgetSlider");
        zoomLabel=new TextBlock{Width=44,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};
        zoomSlider.ValueChanged+=(s,e)=>{
            zoomLabel.Text=string.Format("{0:0}%",zoomSlider.Value);
            if(!syncing && host.SetZoom!=null)host.SetZoom(zoomSlider.Value);
        };
        zoomSlider.PreviewMouseLeftButtonUp+=(s,e)=>{if(host.CommitZoom!=null)host.CommitZoom();};
        zoomSlider.KeyUp+=(s,e)=>{if(host.CommitZoom!=null)host.CommitZoom();};
        Closed+=(s,e)=>{if(host.CommitZoom!=null)host.CommitZoom();};
        var zoomCtrl=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        zoomCtrl.Children.Add(zoomSlider);zoomCtrl.Children.Add(zoomLabel);
        paneGeneral.Children.Add(MakeSettingRow("猫猫缩放比例","实时调整尺寸并记忆到本机布局",zoomCtrl));

        btnLeft=MakeActionButton("左侧",false,()=>SetDockEdge("Left"));
        btnRight=MakeActionButton("右侧",false,()=>SetDockEdge("Right"));
        btnTop=MakeActionButton("顶边",false,()=>SetDockEdge("Top"));
        btnBottom=MakeActionButton("底边",false,()=>SetDockEdge("Bottom"));
        foreach(var db in new[]{btnLeft,btnRight,btnTop,btnBottom})db.Padding=new Thickness(9,5,9,5);
        btnRight.Margin=new Thickness(4,0,0,0);
        btnTop.Margin=new Thickness(4,0,0,0);
        btnBottom.Margin=new Thickness(4,0,0,0);
        var dockCtrl=new StackPanel{Orientation=Orientation.Horizontal};
        dockCtrl.Children.Add(btnLeft);dockCtrl.Children.Add(btnRight);dockCtrl.Children.Add(btnTop);dockCtrl.Children.Add(btnBottom);
        paneGeneral.Children.Add(MakeSettingRow("窗口停靠边缘","支持上下左右四边停靠；区形态可附着在任意一边爬行",dockCtrl));

        chkMiniPeek=MakeCheckBox("开启边缘迷你探头模式（底边猫耳）",()=>PushAlerts());
        paneGeneral.Children.Add(MakeCheckCard(chkMiniPeek,"空闲时猫猫顺着窗口底边缩回只露猫耳与微型配额环，绝不挡代码；鼠标移入或收到消息时丝滑展开。"));

        chkSoftwareRender=MakeCheckBox("软件渲染兼容模式（解决显卡驱动导致猫猫透明/黑块）",()=>PushAlerts());
        paneGeneral.Children.Add(MakeCheckCard(chkSoftwareRender,"默认关闭以使用硬件加速；若在个别 Win11 新版或双显卡切换环境下出现猫猫隐身或花屏，开启后立即切换 CPU 软渲染自救。"));

        var quickRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,12,0,0)};
        var openLedgerBtn=MakeActionButton("打开用量账本与趋势…",true,()=>{if(host.OpenUsage!=null)host.OpenUsage();});
        var openLogBtn=MakeActionButton("打开错误日志…",false,()=>{if(host.OpenErrorLog!=null)host.OpenErrorLog();});
        openLogBtn.Margin=new Thickness(8,0,0,0);
        openLogBtn.ToolTip="定位本地 error.log（自动脱敏、限流并严格限制 ≤ 256 KB，便于反馈问题）";
        quickRow.Children.Add(openLedgerBtn);
        quickRow.Children.Add(openLogBtn);
        paneGeneral.Children.Add(quickRow);
        panes.Add(WrapScroll(paneGeneral));

        // Pane 1: Skins & Zero-Clip Import
        var paneSkins=new StackPanel();
        btnGoodGirlForm=MakeActionButton("好女孩",false,()=>SetFormMode(false));
        btnCrawlerForm=MakeActionButton("区形态",false,()=>SetFormMode(true));
        btnCrawlerForm.Margin=new Thickness(6,0,0,0);
        var formCtrl=new StackPanel{Orientation=Orientation.Horizontal};
        formCtrl.Children.Add(btnGoodGirlForm);formCtrl.Children.Add(btnCrawlerForm);
        paneSkins.Children.Add(MakeSettingRow("当前形态","区形态显示 Gemini 本体区形态与梵醺儿（四边附着巡逻）；好女孩显示原猫猫",formCtrl));
        var skinActions=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,10)};
        var importBtn=MakeActionButton("＋ 导入 PNG 皮肤…",true,ImportPngSkin);
        var folderBtn=MakeActionButton("打开皮肤目录",false,()=>{if(host.OpenSkinsFolder!=null)host.OpenSkinsFolder();});
        folderBtn.Margin=new Thickness(8,0,0,0);
        skinActions.Children.Add(importBtn);skinActions.Children.Add(folderBtn);
        paneSkins.Children.Add(skinActions);
        var skinHint=new TextBlock{
            Text="支持直接导入任意透明 PNG（无需手写 .clip），自动识别 Alpha 透明边界并紧贴窗口角落。",
            FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)
        };
        if(!SystemParameters.HighContrast)skinHint.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        paneSkins.Children.Add(skinHint);
        paneSkins.Children.Add(skinListPanel);
        if(!SystemParameters.HighContrast)skinStatus.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        paneSkins.Children.Add(skinStatus);
        panes.Add(WrapScroll(paneSkins));

        // Pane 2: Quota & Alerts
        var paneAlerts=new StackPanel();
        chkShowAll=MakeCheckBox("显示全部模型额度（含 Claude / GPT 等分组）",()=>PushAlerts());
        chkRefill=MakeCheckBox("额度 100% 满血回满弹窗提醒（含后台退避探测）",()=>PushAlerts());
        chkWeeklyReset=MakeCheckBox("官方 / 提前每周额度重置提醒（含后台低频巡检）",()=>PushAlerts());
        chkApproval=MakeCheckBox("审批提示音与后台 Windows 原生通知",()=>PushAlerts());
        chkWorking=MakeCheckBox("AI 干活呼吸动画与头顶状态角标",()=>PushAlerts());
        chkMicroAnim=MakeCheckBox("轻量微动画（待机眨眼 / 工作中抖耳 / 久置打瞌睡）",()=>PushAlerts());
        chkMultiSession=MakeCheckBox("多会话并发计数与待审批窗口聚合切窗",()=>PushAlerts());
        paneAlerts.Children.Add(MakeCheckCard(chkShowAll,"关闭时仅聚焦当前账户 Gemini 套餐额度；开启后同步展示第三方模型额度。"));
        paneAlerts.Children.Add(MakeCheckCard(chkRefill,"额度消耗后后台低频监测重置，满血瞬间弹原生通知并支持一键切回。"));
        paneAlerts.Children.Add(MakeCheckCard(chkWeeklyReset,"谷歌给全员重置每周额度或提前恢复时，第一时间弹窗通知并在切回窗口时由猫猫报喜（后台每 15 分钟低频巡检，即使重置后已消耗少许额度也能识别）。"));
        paneAlerts.Children.Add(MakeCheckCard(chkApproval,"前台播放柔和轻音，切到其他软件时改为 Windows 通知中心提醒。"));
        paneAlerts.Children.Add(MakeCheckCard(chkWorking,"对话运行中开启低功耗轻呼吸，空闲时自动停止保持极低占用。"));
        paneAlerts.Children.Add(MakeCheckCard(chkMicroAnim,"待机时偶尔自然眨眼、AI 干活时偶尔轻抖猫耳、连续空闲 5 分钟后垂耳闭眼打瞌睡并飘起 Zzz，划过、点击或新任务到达即刻惊醒。"));
        paneAlerts.Children.Add(MakeCheckCard(chkMultiSession,"多个任务并行时在猫猫角标显示任务数，点击气泡中的待批项可一键切换窗口。"));
        var testRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
        var testToastBtn=MakeActionButton("测试满血提醒",false,()=>{if(host.TestToast!=null)host.TestToast();});
        var testWeeklyBtn=MakeActionButton("测试每周重置提醒",false,()=>{if(host.TestWeeklyReset!=null)host.TestWeeklyReset();});
        testWeeklyBtn.Margin=new Thickness(8,0,0,0);
        testRow.Children.Add(testToastBtn);testRow.Children.Add(testWeeklyBtn);
        paneAlerts.Children.Add(testRow);
        panes.Add(WrapScroll(paneAlerts));

        // Pane 3: Audio & Quotes
        var paneAudio=new StackPanel();
        var chimeRow=new StackPanel{Orientation=Orientation.Horizontal};
        var c1=MakeActionButton("▶ 播报",false,()=>{if(host.PreviewChime!=null)host.PreviewChime(ChimeKind.Mascot);});
        var c2=MakeActionButton("▶ 回满",false,()=>{if(host.PreviewChime!=null)host.PreviewChime(ChimeKind.Refill);});
        var c3=MakeActionButton("▶ 审批",false,()=>{if(host.PreviewChime!=null)host.PreviewChime(ChimeKind.Approval);});
        var c4=MakeActionButton("▶ 周重置",false,()=>{if(host.PreviewChime!=null)host.PreviewChime(ChimeKind.WeeklyReset);});
        foreach(var cb in new[]{c1,c2,c3,c4})cb.Padding=new Thickness(8,5,8,5);
        c2.Margin=new Thickness(5,0,0,0);c3.Margin=new Thickness(5,0,0,0);c4.Margin=new Thickness(5,0,0,0);
        chimeRow.Children.Add(c1);chimeRow.Children.Add(c2);chimeRow.Children.Add(c3);chimeRow.Children.Add(c4);
        paneAudio.Children.Add(MakeSettingRow("内置轻提示音试听","柔和合成轻音阶，不刺耳不打断工作",chimeRow));

        var soundBtn=MakeActionButton("打开自定义音效管理…",false,()=>{if(host.OpenSounds!=null)host.OpenSounds();});
        paneAudio.Children.Add(MakeSettingRow("点击 / 按压 / 拖拽音效","支持替换为你喜欢的本地 .wav 音效文件",soundBtn));

        var quoteBtn=MakeActionButton("打开自动语录管理…",false,()=>{if(host.OpenQuotes!=null)host.OpenQuotes();});
        paneAudio.Children.Add(MakeSettingRow("随机互动语录","连续点击猫猫时随机弹出的自定义台词",quoteBtn));
        var claudeQuoteBtn=MakeActionButton("打开 Claude 语录管理…",false,()=>{if(host.OpenClaudeQuotes!=null)host.OpenClaudeQuotes();});
        paneAudio.Children.Add(MakeSettingRow("Claude 专属语录","Claude娘 形象下连续点击时随机弹出的台词",claudeQuoteBtn));
        panes.Add(WrapScroll(paneAudio));

        foreach(var p in panes)contentHost.Children.Add(p);
        root.Children.Add(contentHost);
        Content=root;

        SyncFromHost();
        SelectTab(0);
    }

    static ScrollViewer WrapScroll(UIElement content){
        return new ScrollViewer{
            Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
        };
    }

    Button MakeActionButton(string text,bool accent,Action onClick){
        var btn=new Button{
            Content=text,Padding=new Thickness(12,6,12,6),FontSize=12.5,
            Cursor=System.Windows.Input.Cursors.Hand
        };
        if(!SystemParameters.HighContrast)btn.SetResourceReference(StyleProperty,accent?"QuoteAdd":"QuoteButton");
        btn.Click+=(s,e)=>{if(onClick!=null)onClick();};
        return btn;
    }

    CheckBox MakeCheckBox(string label,Action onChanged){
        var chk=new CheckBox{
            Content=label,FontSize=13,FontWeight=FontWeights.SemiBold,
            VerticalContentAlignment=VerticalAlignment.Center
        };
        if(!SystemParameters.HighContrast)chk.SetResourceReference(Control.ForegroundProperty,"MenuInk");
        chk.Checked+=(s,e)=>{if(!syncing && onChanged!=null)onChanged();};
        chk.Unchecked+=(s,e)=>{if(!syncing && onChanged!=null)onChanged();};
        return chk;
    }

    Border MakeSettingRow(string title,string subtitle,UIElement rightControl){
        var card=new Border{
            CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),
            Padding=new Thickness(12,10,12,10),Margin=new Thickness(0,0,0,8)
        };
        if(!SystemParameters.HighContrast){
            card.SetResourceReference(Border.BackgroundProperty,"MenuSurface");
            card.SetResourceReference(Border.BorderBrushProperty,"MenuOutline");
        }
        var dock=new DockPanel{LastChildFill=true};
        DockPanel.SetDock(rightControl,Dock.Right);
        dock.Children.Add(rightControl);
        var left=new StackPanel{Margin=new Thickness(0,0,12,0),VerticalAlignment=VerticalAlignment.Center};
        left.Children.Add(new TextBlock{Text=title,FontSize=13,FontWeight=FontWeights.SemiBold});
        var sub=new TextBlock{Text=subtitle,FontSize=11.5,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,0)};
        if(!SystemParameters.HighContrast)sub.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        left.Children.Add(sub);
        dock.Children.Add(left);
        card.Child=dock;
        return card;
    }

    Border MakeCheckCard(CheckBox chk,string subtitle){
        var card=new Border{
            CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),
            Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,0,8)
        };
        if(!SystemParameters.HighContrast){
            card.SetResourceReference(Border.BackgroundProperty,"MenuSurface");
            card.SetResourceReference(Border.BorderBrushProperty,"MenuOutline");
        }
        var stack=new StackPanel();
        stack.Children.Add(chk);
        var sub=new TextBlock{Text=subtitle,FontSize=11.5,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20,3,0,0)};
        if(!SystemParameters.HighContrast)sub.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        stack.Children.Add(sub);
        card.Child=stack;
        return card;
    }

    internal void SelectTab(int index){
        activeTab=Math.Max(0,Math.Min(panes.Count-1,index));
        for(int i=0;i<panes.Count;i++){
            panes[i].Visibility=i==activeTab?Visibility.Visible:Visibility.Collapsed;
            if(!SystemParameters.HighContrast){
                navButtons[i].SetResourceReference(StyleProperty,i==activeTab?"QuoteAdd":"QuoteButton");
            }
        }
        if(activeTab==1)RebuildSkinList();
    }

    void SetFormMode(bool crawler){
        if(host.SetCrawlerMode!=null)host.SetCrawlerMode(crawler);
        UpdateFormButtons();
        RebuildSkinList();
    }

    void UpdateFormButtons(){
        bool crawler=host.IsCrawlerMode!=null && host.IsCrawlerMode();
        if(!SystemParameters.HighContrast){
            btnGoodGirlForm.SetResourceReference(StyleProperty,!crawler?"QuoteAdd":"QuoteButton");
            btnCrawlerForm.SetResourceReference(StyleProperty,crawler?"QuoteAdd":"QuoteButton");
        }
    }

    void SetDockEdge(string edge){
        if(host.SetDockEdge!=null)host.SetDockEdge(edge);
        else if(host.SetLeftDock!=null)host.SetLeftDock(string.Equals(edge,"Left",StringComparison.OrdinalIgnoreCase));
        UpdateDockButtons();
    }

    void UpdateDockButtons(){
        string edge=host.GetDockEdge!=null?host.GetDockEdge():((host.IsLeftDock!=null && host.IsLeftDock())?"Left":"Right");
        if(!SystemParameters.HighContrast){
            btnLeft.SetResourceReference(StyleProperty,string.Equals(edge,"Left",StringComparison.OrdinalIgnoreCase)?"QuoteAdd":"QuoteButton");
            btnRight.SetResourceReference(StyleProperty,string.Equals(edge,"Right",StringComparison.OrdinalIgnoreCase)?"QuoteAdd":"QuoteButton");
            btnTop.SetResourceReference(StyleProperty,string.Equals(edge,"Top",StringComparison.OrdinalIgnoreCase)?"QuoteAdd":"QuoteButton");
            btnBottom.SetResourceReference(StyleProperty,string.Equals(edge,"Bottom",StringComparison.OrdinalIgnoreCase)?"QuoteAdd":"QuoteButton");
        }
    }

    void PushAlerts(){
        if(host.ApplyAlerts==null)return;
        var next=new AlertSettings{
            ShowAllModels=chkShowAll.IsChecked==true,
            RefillToast=chkRefill.IsChecked==true,
            WeeklyResetAlert=chkWeeklyReset.IsChecked==true,
            ApprovalAlert=chkApproval.IsChecked==true,
            WorkingPulse=chkWorking.IsChecked==true,
            MicroAnim=chkMicroAnim.IsChecked==true,
            MiniPeek=chkMiniPeek.IsChecked==true,
            MultiSession=chkMultiSession.IsChecked==true,
            SoftwareRender=chkSoftwareRender.IsChecked==true
        };
        host.ApplyAlerts(next);
    }

    internal void SyncFromHost(){
        syncing=true;
        try{
            double z=host.GetZoom!=null?host.GetZoom():100;
            zoomSlider.Value=Math.Min(200,Math.Max(50,z));
            zoomLabel.Text=string.Format("{0:0}%",zoomSlider.Value);
            UpdateDockButtons();
            UpdateFormButtons();
            var a=host.GetAlerts!=null?(host.GetAlerts()??new AlertSettings()):new AlertSettings();
            chkMiniPeek.IsChecked=a.MiniPeek;
            chkSoftwareRender.IsChecked=a.SoftwareRender;
            chkShowAll.IsChecked=a.ShowAllModels;
            chkRefill.IsChecked=a.RefillToast;
            chkWeeklyReset.IsChecked=a.WeeklyResetAlert;
            chkApproval.IsChecked=a.ApprovalAlert;
            chkWorking.IsChecked=a.WorkingPulse;
            chkMicroAnim.IsChecked=a.MicroAnim;
            chkMultiSession.IsChecked=a.MultiSession;
            if(activeTab==1)RebuildSkinList();
        }finally{syncing=false;}
    }

    void RebuildSkinList(){
        skinListPanel.Children.Clear();
        UpdateFormButtons();
        bool crawler=host.IsCrawlerMode!=null && host.IsCrawlerMode();
        string pinned=host.GetPinnedSkin!=null?host.GetPinnedSkin():null;
        if(crawler){
            AddSkinRow(null,"跟随当前对话模型","区形态 · 统一显示 Gemini 本体区形态（12 FPS 四边附着巡逻）",pinned==null,false,null);
            AddSkinRow("Gemini","Gemini（区形态）","内置区形态 · 12 FPS 手绘抖动四边附着巡逻",string.Equals(pinned,"Gemini",StringComparison.OrdinalIgnoreCase),false,null);
        }else{
            AddSkinRow(null,"跟随当前对话模型","好女孩 · 自动切换 Gemini / Hydrogen / Carbon / Argon / Claude娘",pinned==null,false,null);
            foreach(string name in new[]{"Gemini","Hydrogen","Carbon","Argon","Claude娘"}){
                AddSkinRow(name,name,"内置官方立绘",string.Equals(pinned,name,StringComparison.OrdinalIgnoreCase),false,null);
            }
        }
        var customs=host.GetCustomSkins!=null?host.GetCustomSkins():new List<CustomSkinInfo>();
        foreach(var c in customs){
            if(crawler?!c.Patrol:c.Patrol)continue;
            string sub=c.Patrol
                ?(c.IsBundled?"随包动态巡逻皮肤（第三方素材 · 不适用 MIT）· 四边附着与整圈巡逻":"动态巡逻皮肤包 · 四边附着与整圈巡逻（点击刹停查余额）")
                :(c.IsAnimated?"动态精灵表皮肤包":
                (c.PressedPath!=null?"自定义皮肤包 · 含按压表情（自动 Alpha 裁切）":"自定义 PNG · 自动 Alpha 裁切"));
            AddSkinRow(c.Key,c.Name,sub,string.Equals(pinned,c.Key,StringComparison.OrdinalIgnoreCase),!c.IsBundled,c.Id);
        }
    }

    void AddSkinRow(string key,string title,string subtitle,bool selected,bool canDelete,string customId){
        var card=new Border{
            CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(selected?1.5:1),
            Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,0,0,6)
        };
        if(!SystemParameters.HighContrast){
            card.SetResourceReference(Border.BackgroundProperty,selected?"EditorSelected":"MenuSurface");
            card.SetResourceReference(Border.BorderBrushProperty,selected?"MenuAccent":"MenuOutline");
        }
        var dock=new DockPanel{LastChildFill=true};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var useBtn=MakeActionButton(selected?"当前使用":"切换",selected,()=>{
            if(host.SelectSkin!=null)host.SelectSkin(key);
            RebuildSkinList();
        });
        useBtn.IsEnabled=!selected;
        actions.Children.Add(useBtn);
        if(canDelete){
            var delBtn=MakeActionButton("删除",false,()=>{
                if(host.DeleteSkin!=null && host.DeleteSkin(customId)){
                    skinStatus.Text="已移除自定义皮肤："+title;
                    RebuildSkinList();
                }
            });
            delBtn.Margin=new Thickness(6,0,0,0);
            actions.Children.Add(delBtn);
        }
        DockPanel.SetDock(actions,Dock.Right);
        dock.Children.Add(actions);

        var info=new StackPanel{Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};
        info.Children.Add(new TextBlock{Text=title,FontSize=13,FontWeight=FontWeights.SemiBold});
        var sub=new TextBlock{Text=subtitle,FontSize=11.5,TextTrimming=TextTrimming.CharacterEllipsis};
        if(!SystemParameters.HighContrast)sub.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        info.Children.Add(sub);
        dock.Children.Add(info);
        card.Child=dock;
        skinListPanel.Children.Add(card);
    }

    void ImportPngSkin(){
        var dlg=new OpenFileDialog{
            Title="选择自定义猫猫待机图片（支持透明 PNG）",
            Filter="PNG / 图片文件 (*.png;*.webp;*.bmp)|*.png;*.webp;*.bmp|所有文件 (*.*)|*.*"
        };
        if(dlg.ShowDialog(this)!=true)return;
        string idlePath=dlg.FileName;
        string pressedPath=null;
        string sibPressed=Path.ChangeExtension(idlePath,".pressed.png");
        if(File.Exists(sibPressed))pressedPath=sibPressed;
        string defaultName=Path.GetFileNameWithoutExtension(idlePath);
        CustomSkinInfo imported=host.ImportSkin!=null?host.ImportSkin(defaultName,idlePath,pressedPath):null;
        if(imported==null){
            skinStatus.Text="导入失败：请确认所选图片是 20MB 以内的有效透明 PNG/图片。";
            return;
        }
        skinStatus.Text=string.Format("已导入并应用「{0}」（{1}×{2} → 自动裁切 {3}×{4}）",
            imported.Name,imported.SourceWidth,imported.SourceHeight,imported.CroppedWidth,imported.CroppedHeight);
        RebuildSkinList();
    }
}
