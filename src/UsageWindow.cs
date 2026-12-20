using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

internal sealed class UsageWindow : EditorWindow {
    static readonly Brush SparkBrush=CreateSparkGradient();

    readonly string historyPath;
    readonly TextBlock subtitle=new TextBlock{FontSize=12,Margin=new Thickness(0,2,0,0)};
    readonly Button btnToday,btnWeek,btnAll;
    readonly Button btnTrendWeekly,btnTrend5h;
    readonly TextBlock kpi5hValue,kpi5hSub,kpiWkValue,kpiWkSub,kpiTurnValue,kpiTurnSub;
    readonly TextBlock trendPeak=new TextBlock{FontSize=11,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
    readonly UniformGrid trendBars=new UniformGrid{Rows=1,Columns=7,Height=104};
    readonly StackPanel modelList=new StackPanel();
    readonly StackPanel recentList=new StackPanel();
    readonly TextBlock recentCount=new TextBlock{FontSize=11,VerticalAlignment=VerticalAlignment.Center};
    readonly Button clearBtn;
    UsageHistory.RangeKind activeRange=UsageHistory.RangeKind.Today;
    bool trendWeekly=true;
    UsageHistory.Summary lastSummary;
    DateTime lastToday;
    List<UsageHistory.Entry> cachedEntries=new List<UsageHistory.Entry>();
    bool hasLoadedOnce;
    DateTime loadedMtime;
    long loadedLength=-1;

    static Brush CreateSparkGradient(){
        var g=new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#4285F4"),
            (Color)ColorConverter.ConvertFromString("#8E63F3"),
            new Point(0,0),new Point(1,1));
        g.Freeze();
        return g;
    }

    static UIElement BuildSparkle(double size){
        double c=size/2.0,r=size*0.48,k=0.24;
        var g=new StreamGeometry();
        using(var ctx=g.Open()){
            ctx.BeginFigure(new Point(c,c-r),true,true);
            ctx.QuadraticBezierTo(new Point(c+r*k,c-r*k),new Point(c+r,c),true,true);
            ctx.QuadraticBezierTo(new Point(c+r*k,c+r*k),new Point(c,c+r),true,true);
            ctx.QuadraticBezierTo(new Point(c-r*k,c+r*k),new Point(c-r,c),true,true);
            ctx.QuadraticBezierTo(new Point(c-r*k,c-r*k),new Point(c,c-r),true,true);
        }
        g.Freeze();
        return new Path{Data=g,Fill=SparkBrush,Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
    }

    internal UsageWindow(string historyPath,ResourceDictionary theme,bool dark):base(theme,dark){
        this.historyPath=historyPath;
        Title="配额消耗账本";
        Width=600;Height=600;MinWidth=520;MinHeight=460;

        var root=new DockPanel{Margin=new Thickness(16)};

        // Header
        var header=new DockPanel{Margin=new Thickness(0,0,0,12)};
        var rangeBar=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        btnToday=MakeRangeButton("今日",UsageHistory.RangeKind.Today);
        btnWeek=MakeRangeButton("近 7 天",UsageHistory.RangeKind.Week);
        btnAll=MakeRangeButton("全部",UsageHistory.RangeKind.All);
        rangeBar.Children.Add(btnToday);
        rangeBar.Children.Add(btnWeek);
        rangeBar.Children.Add(btnAll);
        DockPanel.SetDock(rangeBar,Dock.Right);
        header.Children.Add(rangeBar);

        var titleStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        var titleRow=new StackPanel{Orientation=Orientation.Horizontal};
        titleRow.Children.Add(BuildSparkle(15));
        titleRow.Children.Add(new TextBlock{Text="配额消耗账本",FontSize=16,FontWeight=FontWeights.Bold,Margin=new Thickness(6,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        titleStack.Children.Add(titleRow);
        ApplyMuted(subtitle);
        titleStack.Children.Add(subtitle);
        header.Children.Add(titleStack);
        DockPanel.SetDock(header,Dock.Top);
        root.Children.Add(header);

        // Footer
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        clearBtn=MakeActionButton("清空记录",false);
        clearBtn.Margin=new Thickness(8,0,0,0);
        if(!SystemParameters.HighContrast)clearBtn.SetResourceReference(ForegroundProperty,"MenuCloseInk");
        clearBtn.Click+=(s,e)=>ClearHistory();
        var refreshBtn=MakeActionButton("刷新",false);
        refreshBtn.Click+=(s,e)=>Reload(true);
        DockPanel.SetDock(clearBtn,Dock.Right);
        DockPanel.SetDock(refreshBtn,Dock.Right);
        footer.Children.Add(clearBtn);
        footer.Children.Add(refreshBtn);
        var pathHint=new TextBlock{
            Text="本机账本：history.jsonl",
            ToolTip=historyPath??"",
            FontSize=11,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis
        };
        ApplyMuted(pathHint);
        footer.Children.Add(pathHint);
        DockPanel.SetDock(footer,Dock.Bottom);
        root.Children.Add(footer);

        // Scrollable Content
        var body=new StackPanel{Margin=new Thickness(0,0,8,0)};

        // 1. KPI Summary Cards
        var kpis=new UniformGrid{Rows=1,Columns=3,Margin=new Thickness(0,0,0,10)};
        kpis.Children.Add(MakeKpiCard("五小时累计消耗",out kpi5hValue,out kpi5hSub,new Thickness(0,0,8,0)));
        kpis.Children.Add(MakeKpiCard("每周累计消耗",out kpiWkValue,out kpiWkSub,new Thickness(0,0,8,0)));
        kpis.Children.Add(MakeKpiCard("记录轮次",out kpiTurnValue,out kpiTurnSub,new Thickness(0)));
        body.Children.Add(kpis);

        // 2. 7-Day Trend Bar Chart
        var trendCard=MakeCardFrame(new Thickness(0,0,0,10));
        var trendStack=new StackPanel();
        var trendHeader=new DockPanel{Margin=new Thickness(0,0,0,8)};
        var trendRight=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        ApplyMuted(trendPeak);
        btnTrendWeekly=MakeTrendButton("每周额度",true,"按每周额度显示近 7 天趋势");
        btnTrend5h=MakeTrendButton("五小时",false,"按五小时额度显示近 7 天趋势");
        trendRight.Children.Add(trendPeak);
        trendRight.Children.Add(btnTrendWeekly);
        trendRight.Children.Add(btnTrend5h);
        DockPanel.SetDock(trendRight,Dock.Right);
        trendHeader.Children.Add(trendRight);
        trendHeader.Children.Add(new TextBlock{Text="近 7 天消耗趋势",FontSize=13,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        trendStack.Children.Add(trendHeader);
        trendStack.Children.Add(trendBars);
        trendCard.Child=trendStack;
        body.Children.Add(trendCard);

        // 3. Model Breakdown
        var modelCard=MakeCardFrame(new Thickness(0,0,0,10));
        var modelStack=new StackPanel();
        var modelHeader=new DockPanel{Margin=new Thickness(0,0,0,8)};
        var modelHint=new TextBlock{Text="按五小时消耗排序",FontSize=11,VerticalAlignment=VerticalAlignment.Center};
        ApplyMuted(modelHint);
        DockPanel.SetDock(modelHint,Dock.Right);
        modelHeader.Children.Add(modelHint);
        modelHeader.Children.Add(new TextBlock{Text="模型耗额排行",FontSize=13,FontWeight=FontWeights.SemiBold});
        modelStack.Children.Add(modelHeader);
        modelStack.Children.Add(modelList);
        modelCard.Child=modelStack;
        body.Children.Add(modelCard);

        // 4. Recent Turns Detail
        var recentCard=MakeCardFrame(new Thickness(0));
        var recentStack=new StackPanel();
        var recentHeader=new DockPanel{Margin=new Thickness(0,0,0,8)};
        ApplyMuted(recentCount);
        DockPanel.SetDock(recentCount,Dock.Right);
        recentHeader.Children.Add(recentCount);
        recentHeader.Children.Add(new TextBlock{Text="近期每轮明细",FontSize=13,FontWeight=FontWeights.SemiBold});
        recentStack.Children.Add(recentHeader);
        recentStack.Children.Add(recentList);
        recentCard.Child=recentStack;
        body.Children.Add(recentCard);

        var scroll=new ScrollViewer{
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Content=body
        };
        AutomationProperties.SetName(scroll,"配额消耗账本内容");
        root.Children.Add(scroll);
        Content=root;

        Reload();
    }

    void ApplyMuted(TextBlock block){
        if(!SystemParameters.HighContrast)block.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
    }

    Border MakeCardFrame(Thickness margin){
        var frame=new Border{Margin=margin,Padding=new Thickness(12,10,12,10)};
        if(!SystemParameters.HighContrast)frame.SetResourceReference(StyleProperty,"PanelFrame");
        else{frame.BorderBrush=SystemColors.WindowTextBrush;frame.BorderThickness=new Thickness(1);}
        return frame;
    }

    Border MakeKpiCard(string title,out TextBlock value,out TextBlock sub,Thickness margin){
        var frame=MakeCardFrame(margin);
        var stack=new StackPanel();
        var heading=new TextBlock{Text=title,FontSize=11.5};
        ApplyMuted(heading);
        value=new TextBlock{FontSize=20,FontWeight=FontWeights.Bold,FontFamily=BalanceCard.NumberFont,Margin=new Thickness(0,4,0,2)};
        sub=new TextBlock{FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis};
        ApplyMuted(sub);
        stack.Children.Add(heading);
        stack.Children.Add(value);
        stack.Children.Add(sub);
        frame.Child=stack;
        return frame;
    }

    Button MakeActionButton(string text,bool primary){
        var button=new Button{Content=text,Padding=new Thickness(12,5,12,5)};
        if(!SystemParameters.HighContrast)button.SetResourceReference(StyleProperty,primary?"QuoteAdd":"QuoteButton");
        return button;
    }

    Button MakeRangeButton(string text,UsageHistory.RangeKind kind){
        var button=new Button{Content=text,Padding=new Thickness(10,4,10,4),Margin=new Thickness(6,0,0,0),MinHeight=28};
        button.Click+=(s,e)=>{if(activeRange==kind)return;activeRange=kind;RenderSummary();};
        return button;
    }

    Button MakeTrendButton(string text,bool weekly,string a11yName){
        var button=new Button{Content=text,FontSize=11,Padding=new Thickness(8,2,8,2),Margin=new Thickness(4,0,0,0),MinHeight=24};
        AutomationProperties.SetName(button,a11yName);
        button.Click+=(s,e)=>{
            if(trendWeekly==weekly)return;
            trendWeekly=weekly;
            UpdateTrendButtons();
            if(lastSummary!=null)RenderTrend(lastSummary,lastToday);
        };
        return button;
    }

    void UpdateRangeButtons(){
        btnToday.FontWeight=activeRange==UsageHistory.RangeKind.Today?FontWeights.SemiBold:FontWeights.Normal;
        btnWeek.FontWeight=activeRange==UsageHistory.RangeKind.Week?FontWeights.SemiBold:FontWeights.Normal;
        btnAll.FontWeight=activeRange==UsageHistory.RangeKind.All?FontWeights.SemiBold:FontWeights.Normal;
        if(SystemParameters.HighContrast)return;
        btnToday.SetResourceReference(StyleProperty,activeRange==UsageHistory.RangeKind.Today?"QuoteAdd":"QuoteButton");
        btnWeek.SetResourceReference(StyleProperty,activeRange==UsageHistory.RangeKind.Week?"QuoteAdd":"QuoteButton");
        btnAll.SetResourceReference(StyleProperty,activeRange==UsageHistory.RangeKind.All?"QuoteAdd":"QuoteButton");
    }

    void UpdateTrendButtons(){
        btnTrendWeekly.FontWeight=trendWeekly?FontWeights.SemiBold:FontWeights.Normal;
        btnTrend5h.FontWeight=!trendWeekly?FontWeights.SemiBold:FontWeights.Normal;
        if(SystemParameters.HighContrast)return;
        btnTrendWeekly.SetResourceReference(StyleProperty,trendWeekly?"QuoteAdd":"QuoteButton");
        btnTrend5h.SetResourceReference(StyleProperty,!trendWeekly?"QuoteAdd":"QuoteButton");
    }

    internal void Reload(bool force=true){
        DateTime mtime=DateTime.MinValue;
        long len=-1;
        if(!string.IsNullOrEmpty(historyPath)){
            try{
                var info=new System.IO.FileInfo(historyPath);
                if(info.Exists){mtime=info.LastWriteTimeUtc;len=info.Length;}
            }catch(System.IO.IOException){}
            catch(UnauthorizedAccessException){}
            catch(ArgumentException){}
            catch(NotSupportedException){}
        }
        if(!force && hasLoadedOnce && mtime==loadedMtime && len==loadedLength && DateTime.Now.Date==lastToday)return;
        List<UsageHistory.Entry> loaded;
        if(!UsageHistory.TryLoad(historyPath,out loaded))return;
        loadedMtime=mtime;loadedLength=len;hasLoadedOnce=true;
        cachedEntries=loaded;
        RenderSummary();
    }

    static string FormatSignedSpend(decimal value){
        if(value<=0m)return "0%";
        string fmt=UsageHistory.FormatPercent(value);
        return fmt.StartsWith("<",StringComparison.Ordinal)?fmt:"-"+fmt;
    }

    void RenderSummary(){
        UpdateRangeButtons();
        UpdateTrendButtons();
        var now=DateTimeOffset.Now;
        var summary=UsageHistory.Summarize(cachedEntries,activeRange,now);
        lastSummary=summary;
        lastToday=now.Date;
        string rangeLabel=activeRange==UsageHistory.RangeKind.Today?"今日":activeRange==UsageHistory.RangeKind.Week?"近 7 天":"全部记录";
        subtitle.Text=string.Format(CultureInfo.InvariantCulture,"{0} · 共记录 {1} 轮结算（总计 {2} 条）",rangeLabel,summary.TotalTurns,cachedEntries.Count);
        clearBtn.IsEnabled=cachedEntries.Count>0;

        // KPI 1: Five-hour spend
        kpi5hValue.Text=FormatSignedSpend(summary.FiveHourUsed);
        if(!SystemParameters.HighContrast){
            kpi5hValue.SetResourceReference(TextBlock.ForegroundProperty,summary.FiveHourUsed>0m?"UsageSpendInk":"MenuInk");
        }
        if(summary.ThirdPartyFiveHourUsed>0m){
            kpi5hSub.Text="Gemini "+FormatSignedSpend(summary.GeminiFiveHourUsed)+" · 3P "+FormatSignedSpend(summary.ThirdPartyFiveHourUsed);
        }else if(summary.OkTurns+summary.ZeroTurns>0){
            kpi5hSub.Text="均每轮 "+FormatSignedSpend(summary.AvgFiveHourPerTurn);
        }else{
            kpi5hSub.Text="暂无可计算扣减";
        }
        kpi5hSub.ToolTip=kpi5hSub.Text;

        // KPI 2: Weekly spend
        kpiWkValue.Text=FormatSignedSpend(summary.WeeklyUsed);
        if(!SystemParameters.HighContrast){
            if(summary.WeeklyUsed>0m)kpiWkValue.SetResourceReference(TextBlock.ForegroundProperty,"MenuAccent");
            else kpiWkValue.SetResourceReference(TextBlock.ForegroundProperty,"MenuInk");
        }
        if(summary.ThirdPartyWeeklyUsed>0m){
            kpiWkSub.Text="Gemini "+FormatSignedSpend(summary.GeminiWeeklyUsed)+" · 3P "+FormatSignedSpend(summary.ThirdPartyWeeklyUsed);
        }else{
            kpiWkSub.Text="有效扣减 "+summary.OkTurns+" 轮";
        }
        kpiWkSub.ToolTip=kpiWkSub.Text;

        // KPI 3: Turn count
        kpiTurnValue.Text=summary.TotalTurns+" 轮";
        kpiTurnSub.Text="无扣减 "+summary.ZeroTurns+" · 并行/跳过 "+summary.SkippedTurns;
        kpiTurnSub.ToolTip=kpiTurnSub.Text;

        RenderTrend(summary,now.Date);
        RenderModels(summary);
        RenderRecent(summary,now);
    }

    void RenderTrend(UsageHistory.Summary summary,DateTime today){
        trendBars.Children.Clear();
        decimal maxVal=0m;
        foreach(var d in summary.DailyTrend){
            decimal v=trendWeekly?d.WeeklyUsed:d.FiveHourUsed;
            if(v>maxVal)maxVal=v;
        }
        trendPeak.Text=maxVal>0m?"单日峰值 "+FormatSignedSpend(maxVal):"近 7 天暂无扣减";
        string todayInkKey=trendWeekly?"MenuAccent":"UsageSpendInk";

        foreach(var d in summary.DailyTrend){
            bool isToday=d.LocalDate==today;
            decimal val=trendWeekly?d.WeeklyUsed:d.FiveHourUsed;
            var col=new Grid{Margin=new Thickness(3,0,3,0),Background=Brushes.Transparent};
            col.RowDefinitions.Add(new RowDefinition{Height=new GridLength(16)});
            col.RowDefinitions.Add(new RowDefinition{Height=new GridLength(66)});
            col.RowDefinitions.Add(new RowDefinition{Height=new GridLength(18)});

            string tip=string.Format(CultureInfo.InvariantCulture,"{0:yyyy-MM-dd}\n每周消耗：{1}\n五小时消耗：{2}\n记录轮次：{3} 轮",
                d.LocalDate,
                FormatSignedSpend(d.WeeklyUsed),
                FormatSignedSpend(d.FiveHourUsed),
                d.Turns);
            col.ToolTip=tip;

            if(val>0m){
                var topVal=new TextBlock{
                    Text=FormatSignedSpend(val),
                    FontSize=9.5,FontFamily=BalanceCard.NumberFont,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom
                };
                if(!SystemParameters.HighContrast){
                    topVal.SetResourceReference(TextBlock.ForegroundProperty,isToday?todayInkKey:"MenuMuted");
                }
                Grid.SetRow(topVal,0);
                col.Children.Add(topVal);
            }

            double barHeight=val>0m && maxVal>0m?Math.Max(5.0,60.0*(double)(val/maxVal)):2.0;
            var bar=new Border{
                Width=22,Height=barHeight,
                CornerRadius=val>0m?new CornerRadius(4,4,2,2):new CornerRadius(1),
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,
                Margin=new Thickness(0,0,0,2)
            };
            if(SystemParameters.HighContrast){
                bar.Background=val>0m?SystemColors.HighlightBrush:SystemColors.GrayTextBrush;
            }else if(val<=0m){
                bar.SetResourceReference(Border.BackgroundProperty,"UsageTrack");
            }else if(isToday){
                bar.SetResourceReference(Border.BackgroundProperty,todayInkKey);
            }else{
                bar.SetResourceReference(Border.BackgroundProperty,"UsageSubtleBar");
            }
            Grid.SetRow(bar,1);
            col.Children.Add(bar);

            var label=new TextBlock{
                Text=isToday?"今天":d.LocalDate.ToString("MM/dd",CultureInfo.InvariantCulture),
                FontSize=10.5,
                FontWeight=isToday?FontWeights.SemiBold:FontWeights.Normal,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
            };
            if(!isToday)ApplyMuted(label);
            Grid.SetRow(label,2);
            col.Children.Add(label);

            trendBars.Children.Add(col);
        }
    }

    void RenderModels(UsageHistory.Summary summary){
        modelList.Children.Clear();
        if(summary.Models.Count==0){
            var empty=new TextBlock{Text="该时间段暂无消耗记录，完成一轮对话后会自动记账。",FontSize=12,Margin=new Thickness(0,4,0,4)};
            ApplyMuted(empty);
            modelList.Children.Add(empty);
            return;
        }
        decimal maxModel5h=0m,maxModelWk=0m;
        foreach(var m in summary.Models){
            if(m.FiveHourUsed>maxModel5h)maxModel5h=m.FiveHourUsed;
            if(m.WeeklyUsed>maxModelWk)maxModelWk=m.WeeklyUsed;
        }

        int shown=0;
        foreach(var m in summary.Models){
            if(shown++>=8)break;
            var row=new StackPanel{Margin=new Thickness(0,shown==1?0:7,0,0)};
            var top=new DockPanel();
            var rightStack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            bool weeklyOnly=m.FiveHourUsed<=0m && m.WeeklyUsed>0m;
            bool hasSpend=m.FiveHourUsed>0m || m.WeeklyUsed>0m;
            var spend=new TextBlock{
                Text=m.FiveHourUsed>0m?FormatSignedSpend(m.FiveHourUsed):(weeklyOnly?"周 "+FormatSignedSpend(m.WeeklyUsed):"0%"),
                FontSize=12.5,FontWeight=FontWeights.Bold,FontFamily=BalanceCard.NumberFont
            };
            if(!SystemParameters.HighContrast){
                spend.SetResourceReference(TextBlock.ForegroundProperty,hasSpend?"UsageSpendInk":"MenuInk");
            }
            string detail=string.Format(CultureInfo.InvariantCulture,"  {0} 轮",m.Turns);
            if(m.AvgFiveHour>0m)detail+=" · 均 "+FormatSignedSpend(m.AvgFiveHour);
            if(!weeklyOnly && m.WeeklyUsed>0m)detail+=" · 周 "+FormatSignedSpend(m.WeeklyUsed);
            var meta=new TextBlock{Text=detail,FontSize=11,VerticalAlignment=VerticalAlignment.Center};
            ApplyMuted(meta);
            rightStack.Children.Add(spend);
            rightStack.Children.Add(meta);
            DockPanel.SetDock(rightStack,Dock.Right);
            top.Children.Add(rightStack);
            top.Children.Add(new TextBlock{
                Text=m.Name,FontSize=12.5,FontWeight=FontWeights.SemiBold,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center
            });
            row.Children.Add(top);

            var track=new Grid{Height=5,Margin=new Thickness(0,4,0,0)};
            var bg=new Border{CornerRadius=new CornerRadius(2.5)};
            if(SystemParameters.HighContrast)bg.Background=SystemColors.ControlDarkBrush;
            else bg.SetResourceReference(Border.BackgroundProperty,"UsageTrack");
            track.Children.Add(bg);
            decimal barMetric=maxModel5h>0m?m.FiveHourUsed:m.WeeklyUsed;
            decimal barMax=maxModel5h>0m?maxModel5h:maxModelWk;
            if(barMetric>0m && barMax>0m){
                double ratio=Math.Max(0.04,Math.Min(1.0,(double)(barMetric/barMax)));
                var fillGrid=new Grid();
                fillGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(ratio,GridUnitType.Star)});
                fillGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(0.0001,1.0-ratio),GridUnitType.Star)});
                var fill=new Border{CornerRadius=new CornerRadius(2.5)};
                if(SystemParameters.HighContrast)fill.Background=SystemColors.HighlightBrush;
                else fill.SetResourceReference(Border.BackgroundProperty,"MenuAccent");
                Grid.SetColumn(fill,0);
                fillGrid.Children.Add(fill);
                track.Children.Add(fillGrid);
            }
            row.Children.Add(track);
            modelList.Children.Add(row);
        }
    }

    void RenderRecent(UsageHistory.Summary summary,DateTimeOffset nowLocal){
        recentList.Children.Clear();
        int total=summary.Recent.Count;
        int limit=Math.Min(total,80);
        recentCount.Text=total>limit?string.Format("显示最新 {0} / {1} 条",limit,total):string.Format("共 {0} 条",total);

        if(total==0){
            var empty=new TextBlock{Text="暂无轮次明细。",FontSize=12,Margin=new Thickness(0,4,0,4)};
            ApplyMuted(empty);
            recentList.Children.Add(empty);
            return;
        }
        for(int i=0;i<limit;i++){
            var entry=summary.Recent[i];
            if(i>0){
                var sep=new Border{Height=1,Margin=new Thickness(0,5,0,5)};
                if(!SystemParameters.HighContrast)sep.SetResourceReference(Border.BackgroundProperty,"MenuSeparator");
                else sep.Background=SystemColors.GrayTextBrush;
                recentList.Children.Add(sep);
            }
            var row=new DockPanel();

            var right=BuildEntryOutcome(entry);
            DockPanel.SetDock(right,Dock.Right);
            row.Children.Add(right);

            DateTimeOffset ts;
            string timeText="--:--";
            if(Quota.TryReset(entry.TimestampUtc,out ts)){
                var local=ts.ToOffset(nowLocal.Offset);
                timeText=local.Date==nowLocal.Date
                    ?local.ToString("HH:mm",CultureInfo.InvariantCulture)
                    :local.ToString("MM/dd HH:mm",CultureInfo.InvariantCulture);
            }
            var left=new DockPanel{VerticalAlignment=VerticalAlignment.Center,LastChildFill=true,Margin=new Thickness(0,0,8,0)};
            var timeBlock=new TextBlock{
                Text=timeText,FontSize=11.5,FontFamily=BalanceCard.NumberFont,
                MinWidth=activeRange==UsageHistory.RangeKind.Today?42:76,VerticalAlignment=VerticalAlignment.Center
            };
            ApplyMuted(timeBlock);
            DockPanel.SetDock(timeBlock,Dock.Left);
            left.Children.Add(timeBlock);

            if(!string.IsNullOrWhiteSpace(entry.SessionId)){
                var sid=new TextBlock{Text="#"+entry.SessionId,FontSize=10.5,VerticalAlignment=VerticalAlignment.Center};
                ApplyMuted(sid);
                DockPanel.SetDock(sid,Dock.Right);
                left.Children.Add(sid);
            }
            string modelLabel=string.IsNullOrWhiteSpace(entry.Model)?"未知模型":entry.Model;
            left.Children.Add(new TextBlock{
                Text=modelLabel,FontSize=12,FontWeight=FontWeights.SemiBold,
                Margin=new Thickness(6,0,6,0),
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center
            });
            row.Children.Add(left);
            recentList.Children.Add(row);
        }
    }

    UIElement BuildEntryOutcome(UsageHistory.Entry entry){
        var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Background=Brushes.Transparent};
        if(string.Equals(entry.Status,"ok",StringComparison.OrdinalIgnoreCase) && entry.Deltas!=null && entry.Deltas.Count>0){
            var tips=new List<string>();
            int rendered=0;
            for(int i=0;i<entry.Deltas.Count;i++){
                var d=entry.Deltas[i];
                if(d==null || d.Used<=0m)continue;
                bool first=rendered==0;
                rendered++;
                string tag=d.PeriodCode==(int)Quota.Period.FiveHours?"5h":d.PeriodCode==(int)Quota.Period.Weekly?"周":(d.Label??"");
                if(Quota.IsThirdPartyBucket(d.Group,d.Id,d.Label))tag="3P "+tag;
                string val=d.Percent?FormatSignedSpend(d.Used):"-"+d.Used.ToString("G29",CultureInfo.InvariantCulture);
                var tb=new TextBlock{
                    Text=tag+" "+val,
                    FontSize=12,FontFamily=BalanceCard.NumberFont,
                    FontWeight=first?FontWeights.Bold:FontWeights.SemiBold,
                    Margin=new Thickness(first?0:8,0,0,0),
                    VerticalAlignment=VerticalAlignment.Center
                };
                if(!SystemParameters.HighContrast){
                    tb.SetResourceReference(TextBlock.ForegroundProperty,first?"UsageSpendInk":"MenuMuted");
                }
                panel.Children.Add(tb);
                string rem=d.Percent?UsageHistory.FormatPercent(d.Remaining):d.Remaining.ToString("G29",CultureInfo.InvariantCulture);
                tips.Add((d.Label??tag)+"：扣减 "+val+"，剩余 "+rem);
            }
            if(tips.Count>0)panel.ToolTip=string.Join("\n",tips.ToArray());
            if(rendered>0)return panel;
        }
        string statusText="无扣减";
        string inkKey="UsageZeroInk";
        if(string.Equals(entry.Status,"parallel",StringComparison.OrdinalIgnoreCase)){statusText="并行未计";inkKey="UsageWarnInk";}
        else if(string.Equals(entry.Status,"reset",StringComparison.OrdinalIgnoreCase)){statusText="窗口刷新";inkKey="MenuMuted";}
        else if(string.Equals(entry.Status,"missing",StringComparison.OrdinalIgnoreCase)){statusText="缺基线";inkKey="MenuMuted";}
        var badge=new TextBlock{Text=statusText,FontSize=11.5,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
        if(!SystemParameters.HighContrast)badge.SetResourceReference(TextBlock.ForegroundProperty,inkKey);
        panel.Children.Add(badge);
        return panel;
    }

    async void ClearHistory(){
        if(cachedEntries.Count==0)return;
        var answer=MessageBox.Show(this,"确定清空所有本地配额消耗历史记录吗？此操作无法撤销。",Title,MessageBoxButton.YesNo,MessageBoxImage.Warning);
        if(answer!=MessageBoxResult.Yes)return;
        clearBtn.IsEnabled=false;
        string target=historyPath;
        bool ok=await System.Threading.Tasks.Task.Run(()=>UsageHistory.Clear(target));
        if(!IsLoaded)return;
        if(!ok){
            clearBtn.IsEnabled=cachedEntries.Count>0;
            MessageBox.Show(this,"清空失败，请检查本地历史文件是否被占用后重试。",Title,MessageBoxButton.OK,MessageBoxImage.Warning);
            return;
        }
        Reload(true);
    }
}
