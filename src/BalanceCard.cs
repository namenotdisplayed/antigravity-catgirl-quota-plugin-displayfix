using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

internal sealed class BalanceCard : StackPanel {
    internal const double ContentWidth=166;
    internal static readonly FontFamily BubbleFont=new FontFamily("SimSun");
    internal static readonly FontFamily QuoteFont=new FontFamily("Microsoft YaHei UI, SimHei");
    static readonly Typeface QuoteTypeface=new Typeface(QuoteFont,FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    internal static readonly FontFamily CardFont=new FontFamily("Microsoft YaHei UI, Segoe UI");
    internal static readonly FontFamily NumberFont=new FontFamily("Segoe UI Variable Display, Segoe UI");
    internal static readonly Brush Indigo=BrushOf("#283870");
    static readonly Brush TitleInk=BrushOf("#1E2452");
    static readonly Brush BodyInk=BrushOf("#2D3A64");
    static readonly Brush MutedInk=BrushOf("#6E7B9E");
    static readonly Brush TrackInk=BrushOf("#E4E9F4");
    static readonly Brush HighRing=BrushOf("#22A06B");
    static readonly Brush HighText=BrushOf("#1A7F54");
    static readonly Brush MidRing=BrushOf("#E59400");
    static readonly Brush MidText=BrushOf("#C87A00");
    static readonly Brush LowRing=BrushOf("#E5484D");
    static readonly Brush LowText=BrushOf("#D9383E");
    static readonly Brush LowPillBg=BrushOf("#FFE8E8");
    static readonly Brush ApprovePillBg=BrushOf("#F2EBFF");
    static readonly Brush ApproveAccent=BrushOf("#8C5BFF");
    static readonly Brush ApproveText=BrushOf("#6938DB");
    static readonly Brush UsagePillBg=BrushOf("#EDF4FF");
    static readonly Brush UsagePillBorder=BrushOf("#BFD8FF");
    static readonly Brush UsageDeltaInk=BrushOf("#1D5FD6");
    static readonly Brush CoralSpendRing=BrushOf("#F05A66");
    static readonly Brush CoralSpendLowRing=BrushOf("#FF8A93");
    static readonly Brush CoralSpendInk=BrushOf("#D94150");
    static readonly Brush HairlineInk=BrushOf("#E6ECF7");
    static readonly Brush WarnText=BrushOf("#B86B00");
    static readonly Brush RefillPillBg=BrushOf("#E7F8F0");
    static readonly Brush RefillPillBorder=BrushOf("#5BC893");
    static readonly Brush RefillText=BrushOf("#157A4F");
    static readonly Brush WeeklyPillBg=BrushOf("#FFF6E0");
    static readonly Brush WeeklyPillBorder=BrushOf("#F2B63D");
    static readonly Brush WeeklyPillText=BrushOf("#A66000");
    static readonly Brush WeeklyDot=BrushOf("#E59400");
    static readonly Brush GeminiSparkBrush=CreateGeminiGradient();

    static Brush CreateGeminiGradient(){
        var g=new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#4285F4"),
            (Color)ColorConverter.ConvertFromString("#8E63F3"),
            new Point(0,0),new Point(1,1));
        g.Freeze();
        return g;
    }

    sealed class Countdown {
        internal TextBlock Block;
        internal DateTimeOffset Reset;
        internal string Prefix;
    }

    readonly List<Countdown> countdowns=new List<Countdown>();
    DateTimeOffset nextUpdate;

    static Brush BrushOf(string hex){
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        b.Freeze();
        return b;
    }

    BalanceCard(){
        Width=ContentWidth;
        TextElement.SetFontFamily(this,CardFont);
        TextElement.SetFontSize(this,12);
        TextElement.SetForeground(this,BodyInk);
    }

    static double VisualUnits(string text){
        double sum=0;
        for(int i=0;i<text.Length;i++){
            char ch=text[i];
            if(char.IsHighSurrogate(ch) && i+1<text.Length && char.IsLowSurrogate(text[i+1])){
                sum+=1.0;
                i++;
                continue;
            }
            sum+=ch<=0x00FF?0.5:1.0;
        }
        return sum;
    }

    static bool IsBreakPunctuation(char ch){
        return ch=='，' || ch=='、' || ch=='。' || ch=='！' || ch=='？' || ch=='…' || ch==',' || ch=='!' || ch=='?';
    }

    static bool IsTrailingPunctuation(char ch){
        return IsBreakPunctuation(ch) || ch=='.' || ch=='”' || ch=='」' || ch=='』' || ch=='）' || ch==')';
    }

    internal static string[] SplitQuoteLines(string raw){
        string s=(raw??"").Trim();
        if(s.Length==0)return new[]{""};
        if(VisualUnits(s)<=6.5)return new[]{s};

        // 1. Prefer natural semantic break after punctuation (comma, ellipsis, etc.) when reasonably balanced.
        int bestPunc=-1;
        double bestImbalance=double.MaxValue;
        double totalUnits=VisualUnits(s);
        for(int i=0;i<s.Length-1;i++){
            if(!IsBreakPunctuation(s[i]))continue;
            int end=i+1;
            while(end<s.Length && IsBreakPunctuation(s[end]))end++;
            if(end>=s.Length)continue;
            double leftU=VisualUnits(s.Substring(0,end));
            double rightU=totalUnits-leftU;
            if(leftU>=2.5 && rightU>=2.5 && rightU<=8.5 && Math.Abs(leftU-rightU)<=4.5){
                double imb=Math.Abs(leftU-rightU);
                if(imb<bestImbalance){bestImbalance=imb;bestPunc=end;}
            }
            i=end-1;
        }
        if(bestPunc>0)return new[]{s.Substring(0,bestPunc).TrimEnd(),s.Substring(bestPunc).TrimStart()};

        // 2. For medium quotes (<=14 units), split evenly into 2 balanced lines.
        if(totalUnits<=14.5){
            int cut=s.Length/2;
            while(cut>2 && cut<s.Length && (IsTrailingPunctuation(s[cut]) || char.IsLowSurrogate(s[cut])))cut--;
            if(cut<=1 || cut>=s.Length)cut=s.Length/2;
            if(cut>0 && cut<s.Length && char.IsLowSurrogate(s[cut]))cut--;
            return new[]{s.Substring(0,cut).TrimEnd(),s.Substring(cut).TrimStart()};
        }

        // 3. For longer custom quotes, split evenly into 3 balanced lines.
        int step=(s.Length+2)/3;
        int c1=step,c2=Math.Min(s.Length-1,step*2);
        while(c1>2 && c1<s.Length && (IsTrailingPunctuation(s[c1]) || char.IsLowSurrogate(s[c1])))c1--;
        if(c1>0 && c1<s.Length && char.IsLowSurrogate(s[c1]))c1--;
        while(c2>c1+1 && c2<s.Length && (IsTrailingPunctuation(s[c2]) || char.IsLowSurrogate(s[c2])))c2--;
        if(c2>c1+1 && c2<s.Length && char.IsLowSurrogate(s[c2]))c2--;
        var parts=new List<string>(3);
        if(c1>0)parts.Add(s.Substring(0,c1).Trim());
        if(c2>c1)parts.Add(s.Substring(c1,c2-c1).Trim());
        if(c2<s.Length)parts.Add(s.Substring(c2).Trim());
        return parts.Where(p=>p.Length>0).ToArray();
    }

    // Binary-searches the largest crisp bold font size whose lines stay inside the inner oval chord.
    internal static double FitQuoteFontSize(string[] lines,bool beside,out double lineHeight){
        const double lhFactor=1.15;
        double rx=beside?65.0:93.0;
        double ry=beside?47.0:45.5;
        double lo=12.0,hi=beside?44.0:58.0;
        var culture=System.Globalization.CultureInfo.CurrentUICulture;
        for(int iter=0;iter<14;iter++){
            double mid=(lo+hi)/2.0;
            double lh=mid*lhFactor;
            double totalH=lines.Length*lh;
            bool fits=totalH<=ry*2.0;
            if(fits){
                for(int i=0;i<lines.Length;i++){
                    double topY=-totalH/2.0+i*lh+lh*0.10;
                    double botY=-totalH/2.0+(i+1)*lh-lh*0.10;
                    double worstDy=Math.Max(Math.Abs(topY),Math.Abs(botY));
                    if(worstDy>=ry){fits=false;break;}
                    double allowedW=2.0*rx*Math.Sqrt(1.0-(worstDy/ry)*(worstDy/ry));
                    var ft=new FormattedText(lines[i],culture,FlowDirection.LeftToRight,QuoteTypeface,mid,Indigo,1.0);
                    if(ft.WidthIncludingTrailingWhitespace>allowedW){fits=false;break;}
                }
            }
            if(fits)lo=mid;else hi=mid;
        }
        double size=Math.Floor(lo*2.0)/2.0;
        lineHeight=Math.Round(size*lhFactor,1);
        return size;
    }

    internal static string Remaining(TimeSpan span){
        if(span<=TimeSpan.Zero)return "已到重置时间";
        if(span.TotalMinutes<1)return "不到 1 分钟后重置";
        var minutes=(long)Math.Ceiling(span.TotalMinutes);
        long hours=minutes/60,days=hours/24;
        string duration;
        if(days>0)duration=days+" 天"+(hours%24>0?" "+(hours%24)+" 小时":"");
        else if(hours>0)duration=hours+" 小时"+(minutes%60>0?" "+(minutes%60)+" 分钟":"");
        else duration=minutes+" 分钟";
        return duration+"后重置";
    }

    static bool IsLow(decimal? fraction){return fraction.HasValue && fraction.Value<0.15m;}
    static Brush RingBrush(decimal fraction){return fraction<0.15m?LowRing:(fraction<0.40m?MidRing:HighRing);}
    static Brush ValueBrush(decimal? fraction){return !fraction.HasValue?TitleInk:(fraction.Value<0.15m?LowText:(fraction.Value<0.40m?MidText:HighText));}

    void AddReset(Panel parent,DateTimeOffset reset,TextAlignment alignment,string prefix="",bool low=false,double fontSize=11.5,double lineHeight=13.5,bool singleLine=false,double bottomMargin=1){
        double leftInset=alignment==TextAlignment.Left?6:1;
        var caption=new TextBlock{
            FontSize=fontSize,
            LineHeight=lineHeight,
            LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            FontWeight=low?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=Brushes.Black,
            Margin=new Thickness(leftInset,0,1,bottomMargin),
            TextAlignment=alignment,
            TextWrapping=singleLine?TextWrapping.NoWrap:TextWrapping.Wrap,
            TextTrimming=singleLine?TextTrimming.CharacterEllipsis:TextTrimming.None,
            ToolTip=reset.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
        };
        countdowns.Add(new Countdown{Block=caption,Reset=reset,Prefix=prefix??""});
        parent.Children.Add(caption);
    }

    internal void UpdateCountdowns(DateTimeOffset now){
        if(countdowns.Count==0 || (now<nextUpdate && now>=nextUpdate.AddSeconds(-2)))return;
        nextUpdate=now.AddSeconds(1);
        foreach(var item in countdowns){
            var text=item.Prefix+Remaining(item.Reset-now);
            if(item.Block.Text!=text)item.Block.Text=text;
        }
    }

    internal static BalanceCard BuildApproval(){
        var card=new BalanceCard();
        var badgeRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        badgeRow.Children.Add(new Ellipse{Width=6,Height=6,Fill=ApproveAccent,Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center});
        badgeRow.Children.Add(new TextBlock{Text="等待确认",FontSize=10.5,FontWeight=FontWeights.Bold,Foreground=ApproveText,VerticalAlignment=VerticalAlignment.Center});
        card.Children.Add(new Border{
            Background=ApprovePillBg,BorderBrush=ApproveAccent,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(8,1.5,9,1.5),
            HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,4),Child=badgeRow
        });
        card.Children.Add(new TextBlock{
            Text="请求老大批准中...",FontSize=15.5,FontWeight=FontWeights.Bold,Foreground=TitleInk,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,3)
        });
        card.Children.Add(new TextBlock{
            Text="请在主窗口点击 Allow / Deny",FontSize=10.5,Foreground=MutedInk,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap
        });
        return card;
    }

    internal static BalanceCard BuildAgentMessage(string text){
        var card=new BalanceCard();
        var badgeRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        badgeRow.Children.Add(new Ellipse{Width=6,Height=6,Fill=UsageDeltaInk,Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center});
        badgeRow.Children.Add(new TextBlock{Text="搭档播报",FontSize=10.5,FontWeight=FontWeights.Bold,Foreground=UsageDeltaInk,VerticalAlignment=VerticalAlignment.Center});
        card.Children.Add(new Border{
            Background=UsagePillBg,BorderBrush=UsagePillBorder,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(8,1.5,9,1.5),
            HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,5),Child=badgeRow
        });
        card.Children.Add(new TextBlock{
            Text=text??"",FontSize=13.5,FontWeight=FontWeights.SemiBold,Foreground=TitleInk,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
            LineHeight=18,LineStackingStrategy=LineStackingStrategy.BlockLineHeight
        });
        return card;
    }

    internal static BalanceCard BuildRefill(List<RefillEvent> events){
        var card=new BalanceCard();
        var badgeRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        badgeRow.Children.Add(new Ellipse{Width=6,Height=6,Fill=HighRing,Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center});
        badgeRow.Children.Add(new TextBlock{Text="满血复活",FontSize=10.5,FontWeight=FontWeights.Bold,Foreground=RefillText,VerticalAlignment=VerticalAlignment.Center});
        card.Children.Add(new Border{
            Background=RefillPillBg,BorderBrush=RefillPillBorder,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(8,1.5,9,1.5),
            HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,4),Child=badgeRow
        });
        card.Children.Add(new TextBlock{
            Text="额度回满啦！",FontSize=16,FontWeight=FontWeights.Bold,Foreground=TitleInk,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,3)
        });
        string names=events!=null && events.Count>0
            ?string.Join("、",events.Select(e=>e.Label).Distinct().ToArray())
            :"套餐额度";
        card.Children.Add(new TextBlock{
            Text=names+"已恢复至 100%",FontSize=11.5,Foreground=RefillText,FontWeight=FontWeights.SemiBold,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap
        });
        return card;
    }

    internal static BalanceCard BuildWeeklyReset(List<RefillEvent> events){
        var card=new BalanceCard();
        bool early=events!=null && events.Any(e=>e.IsEarlyReset);
        var badgeRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        badgeRow.Children.Add(new Ellipse{Width=6,Height=6,Fill=WeeklyDot,Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center});
        badgeRow.Children.Add(new TextBlock{
            Text=early?"官方提前重置":"每周额度重置",
            FontSize=10.5,FontWeight=FontWeights.Bold,Foreground=WeeklyPillText,VerticalAlignment=VerticalAlignment.Center
        });
        card.Children.Add(new Border{
            Background=WeeklyPillBg,BorderBrush=WeeklyPillBorder,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(8,1.5,9,1.5),
            HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,3.5),Child=badgeRow
        });
        card.Children.Add(new TextBlock{
            Text=early?"收到每周额度重置！":"每周额度已重置！",
            FontSize=14.5,FontWeight=FontWeights.Bold,Foreground=TitleInk,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,2.5)
        });
        string detail;
        if(events!=null && events.Count==1){
            var e=events[0];
            detail=e.Label+" "+RefillMonitor.FormatPercentValue(e.PreviousFraction)+" → "+RefillMonitor.FormatPercentValue(e.NewFraction);
        }else if(events!=null && events.Count>1){
            detail=string.Join("、",events.Select(e=>e.Label).Distinct().ToArray())+"已恢复";
        }else{
            detail="每周额度已恢复至 100%";
        }
        card.Children.Add(new TextBlock{
            Text=detail,FontSize=11.5,Foreground=WeeklyPillText,FontWeight=FontWeights.SemiBold,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap
        });
        if(early && events!=null){
            var maxSaved=events.Where(e=>e.IsEarlyReset).Select(e=>e.SavedTime).DefaultIfEmpty(TimeSpan.Zero).Max();
            string savedText=RefillMonitor.FormatSavedSpan(maxSaved);
            if(savedText!=""){
                card.Children.Add(new TextBlock{
                    Text="比原计划提前 "+savedText,FontSize=10,Foreground=MutedInk,
                    TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.NoWrap,
                    TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,1.5,0,0)
                });
            }
        }
        return card;
    }

    static UIElement BuildSparkle(double size,Brush fill){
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
        return new Path{Data=g,Fill=fill,Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
    }

    static bool TryParsePercentFraction(string text,out double fraction){
        fraction=0;
        if(string.IsNullOrWhiteSpace(text))return false;
        string s=text.Trim();
        if(s.StartsWith(TurnUsage.RemainingPrefix,StringComparison.Ordinal))
            s=s.Substring(TurnUsage.RemainingPrefix.Length).Trim();
        if(!s.EndsWith("%",StringComparison.Ordinal))return false;
        s=s.Substring(0,s.Length-1).Trim();
        bool less=s.StartsWith("<",StringComparison.Ordinal);
        bool greater=s.StartsWith(">",StringComparison.Ordinal);
        if(less || greater)s=s.Substring(1).Trim();
        decimal pct;
        if(!decimal.TryParse(s,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out pct))return false;
        if(less)pct=Math.Max(0.005m,pct*0.5m);
        else if(greater)pct=Math.Min(99.995m,pct);
        fraction=Math.Max(0.0,Math.Min(1.0,(double)(pct/100m)));
        return true;
    }

    static Path MakeArc(double size,double strokeWidth,double startFrac,double sweepFrac,Brush stroke,PenLineCap startCap,PenLineCap endCap){
        double c=size/2.0;
        double r=c-strokeWidth/2.0-0.3;
        double s=Math.Max(0.0,Math.Min(1.0,startFrac));
        double w=Math.Max(0.0,Math.Min(0.998,sweepFrac));
        double a0=s*2.0*Math.PI;
        double a1=(s+w)*2.0*Math.PI;
        var g=new StreamGeometry();
        using(var ctx=g.Open()){
            ctx.BeginFigure(new Point(c+r*Math.Sin(a0),c-r*Math.Cos(a0)),false,false);
            ctx.ArcTo(new Point(c+r*Math.Sin(a1),c-r*Math.Cos(a1)),new Size(r,r),0,w>0.5,SweepDirection.Clockwise,true,false);
        }
        g.Freeze();
        return new Path{
            Data=g,Stroke=stroke,StrokeThickness=strokeWidth,
            StrokeStartLineCap=startCap,StrokeEndLineCap=endCap
        };
    }

    static Grid BuildDualRing(double remFrac,double usedFrac,bool compact){
        double sz=compact?16.5:18.0;
        double strokeW=compact?2.6:2.8;
        var grid=new Grid{Width=sz,Height=sz,VerticalAlignment=VerticalAlignment.Center};
        grid.Children.Add(new Ellipse{Stroke=TrackInk,StrokeThickness=strokeW});
        Brush remBrush=RingBrush((decimal)remFrac);
        Brush spentBrush=remFrac<0.15?CoralSpendLowRing:CoralSpendRing;
        double clampedRem=Math.Max(0.0,Math.Min(1.0,remFrac));
        // Flat caps avoid inflating tiny arcs; keep a ~1px (~2.2%) minimum only so sub-1% spends stay visible.
        double visualUsed=usedFrac>0?Math.Max(usedFrac,0.022):0.0;
        if(clampedRem+visualUsed>0.995)clampedRem=Math.Max(0.0,0.995-visualUsed);
        if(clampedRem>0.005){
            grid.Children.Add(MakeArc(sz,strokeW,0.0,clampedRem,remBrush,PenLineCap.Flat,PenLineCap.Flat));
        }
        if(visualUsed>0.005){
            grid.Children.Add(MakeArc(sz,strokeW,clampedRem,visualUsed,spentBrush,PenLineCap.Flat,PenLineCap.Flat));
        }
        return grid;
    }

    static string ShortUsageLabel(string label){
        if(label=="五小时额度")return "五小时";
        if(label=="每周额度")return "每周";
        if(label=="Claude/GPT 五小时")return "Claude/GPT 5h";
        if(label=="Claude/GPT 每周")return "Claude/GPT 周";
        return label;
    }

    static UIElement BuildUsageHeader(string title,bool compact){
        var header=new StackPanel{
            Orientation=Orientation.Horizontal,
            HorizontalAlignment=HorizontalAlignment.Center,
            Margin=new Thickness(0,0,0,compact?3:5)
        };
        header.Children.Add(BuildSparkle(11.5,GeminiSparkBrush));
        header.Children.Add(new TextBlock{
            Text=title,FontSize=compact?12.5:13,FontWeight=FontWeights.Bold,
            LineHeight=14.5,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            Foreground=TitleInk,Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center
        });
        return header;
    }

    static Border BuildUsageRow(string label,string amount,string remainingText,bool compact){
        string delta=amount.StartsWith("<",StringComparison.Ordinal)||amount.StartsWith("-",StringComparison.Ordinal)?amount:"-"+amount;
        var row=new DockPanel();
        double remFrac,usedFrac=0;
        bool hasRing=TryParsePercentFraction(remainingText,out remFrac) && TryParsePercentFraction(amount,out usedFrac);
        if(hasRing){
            var ring=BuildDualRing(remFrac,usedFrac,compact);
            DockPanel.SetDock(ring,Dock.Right);
            row.Children.Add(ring);
        }
        var right=new TextBlock{
            Text=delta,FontFamily=NumberFont,FontSize=compact?14:15.5,FontWeight=FontWeights.Bold,
            LineHeight=compact?16.5:18.5,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            Foreground=CoralSpendInk,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(4,0,hasRing?5.5:0,0)
        };
        DockPanel.SetDock(right,Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock{
            Text=ShortUsageLabel(label),FontSize=compact?12.5:13.5,FontWeight=FontWeights.SemiBold,Foreground=BodyInk,
            LineHeight=compact?16.5:18.5,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis
        });
        return new Border{
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),
            Margin=new Thickness(7,0,7,0),Child=row
        };
    }

    static BalanceCard BuildStatusNotice(string[] lines,string sessionLine){
        var card=new BalanceCard();
        if(!string.IsNullOrEmpty(sessionLine))card.ToolTip=sessionLine;
        string primary=lines.FirstOrDefault(l=>!string.IsNullOrWhiteSpace(l) && !l.StartsWith("会话 ",StringComparison.Ordinal))??"";
        string title="本轮结算";
        Brush titleInk=TitleInk,sparkFill=GeminiSparkBrush;
        string displayPrimary=primary;
        if(primary.Contains("暂未观察到扣减")){
            title="本轮无扣减";titleInk=RefillText;sparkFill=HighRing;
            displayPrimary="本轮暂未观察到额度变动";
        }else if(primary.Contains("并行")){
            title="并行对话中";titleInk=WarnText;sparkFill=MidRing;
            displayPrimary="多条对话并行\n无法单独计算本轮消耗";
        }else if(primary.Contains("已刷新") || primary.Contains("分组有变化")){
            title="窗口已刷新";titleInk=UsageDeltaInk;
            displayPrimary="额度已刷新或分组变化\n无法计算本轮消耗";
        }else if(primary.Contains("缺少可比较的余额")){
            title="暂无对比基线";titleInk=UsageDeltaInk;
            displayPrimary="缺少起始快照\n暂无法计算本轮消耗";
        }
        var header=new StackPanel{
            Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            Margin=new Thickness(0,0,0,4)
        };
        header.Children.Add(BuildSparkle(12,sparkFill));
        header.Children.Add(new TextBlock{
            Text=title,FontSize=13.5,FontWeight=FontWeights.Bold,Foreground=titleInk,
            Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center
        });
        card.Children.Add(header);
        card.Children.Add(new TextBlock{
            Text=displayPrimary,FontSize=11.5,FontWeight=FontWeights.Normal,Foreground=BodyInk,
            LineHeight=16,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,0,6,0)
        });
        foreach(string line in lines.Skip(1)){
            if(string.IsNullOrWhiteSpace(line) || line.StartsWith("会话 ",StringComparison.Ordinal))continue;
            card.Children.Add(new TextBlock{
                Text=line,FontSize=9.5,Foreground=WarnText,FontWeight=FontWeights.SemiBold,
                LineHeight=12.5,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10,2.5,10,0)
            });
        }
        return card;
    }

    internal static BalanceCard ForNotice(string text){
        if(string.IsNullOrEmpty(text))return null;
        var lines=text.Split('\n');
        string sessionLine=lines.FirstOrDefault(l=>l.StartsWith("会话 ",StringComparison.Ordinal));
        if(!text.StartsWith("本轮消耗\n",StringComparison.Ordinal)){
            return sessionLine!=null?BuildStatusNotice(lines,sessionLine):null;
        }
        int entryCount=0;
        for(int i=1;i<lines.Length;i++){
            string line=lines[i];
            if(line.IndexOf(" · ",StringComparison.Ordinal)>0 &&
               !line.StartsWith(TurnUsage.ResetPrefix,StringComparison.Ordinal) &&
               !line.StartsWith(TurnUsage.RemainingPrefix,StringComparison.Ordinal) &&
               !line.StartsWith("会话 ",StringComparison.Ordinal))entryCount++;
        }
        bool compact=entryCount>1;
        var card=new BalanceCard();
        if(!string.IsNullOrEmpty(sessionLine))card.ToolTip=sessionLine;
        card.Children.Add(BuildUsageHeader("本轮消耗",compact));
        int renderedEntries=0;
        for(int i=1;i<lines.Length;i++){
            string line=lines[i];
            if(line.StartsWith("会话 ",StringComparison.Ordinal))continue;
            int sep=line.IndexOf(" · ",StringComparison.Ordinal);
            if(sep>0 && !line.StartsWith(TurnUsage.ResetPrefix,StringComparison.Ordinal) &&
               !line.StartsWith(TurnUsage.RemainingPrefix,StringComparison.Ordinal)){
                renderedEntries++;
                string label=line.Substring(0,sep);
                string amount=line.Substring(sep+3);
                string remainingText=null;
                if(i+1<lines.Length && lines[i+1].StartsWith(TurnUsage.RemainingPrefix,StringComparison.Ordinal)){
                    remainingText=lines[++i];
                }
                card.Children.Add(BuildUsageRow(label,amount,remainingText,compact));
                bool hasNextEntry=renderedEntries<entryCount;
                double metaFont=compact?9.5:9.8;
                double metaLine=compact?12.0:13.0;
                double metaBottom=compact?(hasNextEntry?1.5:0.0):1.0;
                DateTimeOffset reset;
                if(i+1<lines.Length && lines[i+1].StartsWith(TurnUsage.ResetPrefix,StringComparison.Ordinal) &&
                   Quota.TryReset(lines[i+1].Substring(TurnUsage.ResetPrefix.Length),out reset)){
                    i++;
                    card.AddReset(card,reset,TextAlignment.Center,remainingText!=null?remainingText+" · ":"",false,metaFont,metaLine,true,metaBottom);
                }else if(remainingText!=null){
                    card.Children.Add(new TextBlock{
                        Text=remainingText,FontSize=metaFont,LineHeight=metaLine,
                        LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                        Foreground=Brushes.Black,
                        TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.NoWrap,
                        TextTrimming=TextTrimming.CharacterEllipsis,
                        Margin=new Thickness(1,0.5,1,metaBottom)
                    });
                }
                if(compact && hasNextEntry){
                    card.Children.Add(new Border{Height=0.8,Background=HairlineInk,Margin=new Thickness(16,0.5,16,2)});
                }
                continue;
            }
            DateTimeOffset standaloneReset;
            if(line.StartsWith(TurnUsage.ResetPrefix,StringComparison.Ordinal) &&
               Quota.TryReset(line.Substring(TurnUsage.ResetPrefix.Length),out standaloneReset)){
                card.AddReset(card,standaloneReset,TextAlignment.Center,"",false,compact?9.5:9.8,compact?12.0:13.0,true,0);
            }else if(!string.IsNullOrWhiteSpace(line)){
                bool isPending=line.Contains("待结算");
                card.Children.Add(new TextBlock{
                    Text=line,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
                    FontSize=9.5,LineHeight=12,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                    Foreground=isPending?WarnText:MutedInk,
                    FontWeight=isPending?FontWeights.SemiBold:FontWeights.Normal,
                    Margin=new Thickness(6,1.5,6,0)
                });
            }
        }
        card.UpdateCountdowns(DateTimeOffset.UtcNow);
        return card;
    }

    static FrameworkElement Ring(decimal fraction){
        var ring=new Grid{Width=17,Height=17,Margin=new Thickness(5,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        ring.Children.Add(new Ellipse{Stroke=TrackInk,StrokeThickness=2.5});
        var color=RingBrush(fraction);
        if(fraction>=RefillMonitor.FullThreshold){
            ring.Children.Add(new Ellipse{Stroke=color,StrokeThickness=2.5});
        }else if(fraction>0m){
            double angle=(double)fraction*2*Math.PI,r=7.0;
            var arc=new StreamGeometry();
            using(var c=arc.Open()){
                c.BeginFigure(new Point(8.5,8.5-r),false,false);
                c.ArcTo(new Point(8.5+r*Math.Sin(angle),8.5-r*Math.Cos(angle)),new Size(r,r),0,fraction>.5m,SweepDirection.Clockwise,true,false);
            }
            arc.Freeze();
            ring.Children.Add(new Path{
                Data=arc,Stroke=color,StrokeThickness=2.5,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round
            });
        }
        return ring;
    }

    static readonly Brush TabIdleBg=BrushOf("#EDF1FA");
    static readonly Brush TabIdleInk=BrushOf("#43507A");
    static readonly Brush TabLowDot=BrushOf("#F04438");
    static readonly Brush WarnSurfaceBg=BrushOf("#FFF7E6");
    static readonly Brush NeutralPillBg=BrushOf("#EEF2FA");
    static readonly Brush CardSurfaceBg=BrushOf("#F5F7FC");

    List<Quota.Group> tabGroups;
    readonly List<Border> tabPills=new List<Border>();
    readonly List<TextBlock> tabLabels=new List<TextBlock>();
    StackPanel tabBodyHost;
    Action<string> onGroupSelected;
    internal int SelectedGroupIndex { get; private set; }
    internal int GroupCount { get { return tabGroups==null?0:tabGroups.Count; } }

    internal static string ShortGroupTabName(string name){
        if(string.IsNullOrWhiteSpace(name))return "其他";
        string s=name.Trim();
        bool hasGemini=s.IndexOf("gemini",StringComparison.OrdinalIgnoreCase)>=0;
        bool hasClaude=s.IndexOf("claude",StringComparison.OrdinalIgnoreCase)>=0;
        bool hasGpt=s.IndexOf("gpt",StringComparison.OrdinalIgnoreCase)>=0 ||
                    s.IndexOf("openai",StringComparison.OrdinalIgnoreCase)>=0;
        if(hasGemini && !hasClaude && !hasGpt)return "Gemini";
        if(hasClaude && hasGpt)return "Claude/GPT";
        if(hasClaude)return "Claude";
        if(hasGpt)return "GPT";
        string[] trimSuffixes=new[]{" Models"," models"," Quota"," quota"," 额度"," 模型"};
        foreach(string suf in trimSuffixes){
            if(s.EndsWith(suf,StringComparison.OrdinalIgnoreCase) && s.Length>suf.Length){
                s=s.Substring(0,s.Length-suf.Length).Trim();
                break;
            }
        }
        return s.Length>10?s.Substring(0,9)+"…":s;
    }

    internal static int PickInitialGroupIndex(List<Quota.Group> groups,string activeModel,string preferredGroupName=null){
        if(groups==null || groups.Count<=1)return 0;
        if(!string.IsNullOrWhiteSpace(preferredGroupName)){
            for(int i=0;i<groups.Count;i++){
                if(string.Equals(groups[i].Name??"",preferredGroupName,StringComparison.OrdinalIgnoreCase))return i;
            }
        }
        if(!string.IsNullOrWhiteSpace(activeModel)){
            bool want3p=activeModel.IndexOf("claude",StringComparison.OrdinalIgnoreCase)>=0 ||
                        activeModel.IndexOf("gpt",StringComparison.OrdinalIgnoreCase)>=0 ||
                        activeModel.IndexOf("openai",StringComparison.OrdinalIgnoreCase)>=0;
            bool wantGemini=activeModel.IndexOf("gemini",StringComparison.OrdinalIgnoreCase)>=0 ||
                            activeModel.IndexOf("hydrogen",StringComparison.OrdinalIgnoreCase)>=0 ||
                            activeModel.IndexOf("carbon",StringComparison.OrdinalIgnoreCase)>=0 ||
                            activeModel.IndexOf("argon",StringComparison.OrdinalIgnoreCase)>=0 ||
                            activeModel.IndexOf("neon",StringComparison.OrdinalIgnoreCase)>=0;
            for(int i=0;i<groups.Count;i++){
                string gname=groups[i].Name??"";
                bool is3p=Quota.IsThirdPartyBucket(gname,"",gname) ||
                          (groups[i].Entries!=null && groups[i].Entries.Any(e=>Quota.IsThirdPartyBucket(e.GroupName,e.Id,e.Label)));
                if(want3p && is3p)return i;
                if(wantGemini && !is3p && gname.IndexOf("gemini",StringComparison.OrdinalIgnoreCase)>=0)return i;
            }
        }
        return 0;
    }

    static bool HasLowEntry(Quota.Group group){
        return group!=null && group.Entries!=null && group.Entries.Any(e=>IsLow(e.Fraction));
    }

    void PopulateGroupRows(StackPanel rows,Quota.Group group,bool tabbed){
        rows.Children.Clear();
        countdowns.Clear();
        nextUpdate=DateTimeOffset.MinValue;
        if(group==null || group.Entries==null)return;
        foreach(var item in group.Entries.Select(e=>new {Entry=e, Cycle=Quota.PeriodOf(e.Window,e.Label,e.Id)}).OrderBy(x=>x.Cycle)){
            var entry=item.Entry;
            bool low=IsLow(entry.Fraction);
            var row=new DockPanel{Margin=new Thickness(2,0,2,0)};
            if(entry.Fraction.HasValue){
                var ring=Ring(entry.Fraction.Value);
                DockPanel.SetDock(ring,Dock.Right);
                row.Children.Add(ring);
            }
            var valueText=new TextBlock{
                Text=entry.Value,FontFamily=NumberFont,FontSize=low?14:15,FontWeight=FontWeights.Bold,
                LineHeight=17,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                Foreground=ValueBrush(entry.Fraction),VerticalAlignment=VerticalAlignment.Center
            };
            UIElement valueElement;
            if(low){
                valueElement=new Border{
                    Background=LowPillBg,CornerRadius=new CornerRadius(4),
                    Padding=new Thickness(4,0,4,0),Margin=new Thickness(4,0,0,0),
                    VerticalAlignment=VerticalAlignment.Center,Child=valueText
                };
            }else{
                valueText.Margin=new Thickness(4,0,0,0);
                valueElement=valueText;
            }
            DockPanel.SetDock(valueElement,Dock.Right);
            row.Children.Add(valueElement);
            string label=item.Cycle==Quota.Period.FiveHours?"五小时剩余":item.Cycle==Quota.Period.Weekly?"每周剩余":entry.Label;
            row.Children.Add(new TextBlock{
                Text=label,FontSize=13.5,FontWeight=FontWeights.SemiBold,Foreground=BodyInk,
                LineHeight=17,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center
            });
            rows.Children.Add(row);
            DateTimeOffset reset;
            if(Quota.TryReset(entry.RawReset,out reset)){
                AddReset(rows,reset,TextAlignment.Left,"",low,tabbed?11:11.5,tabbed?13:13.5,tabbed,1);
            }else if(entry.Fraction.HasValue && entry.Fraction.Value>=RefillMonitor.FullThreshold && item.Cycle!=Quota.Period.Other){
                rows.Children.Add(new TextBlock{
                    Text="满额 · 使用后开始计时",
                    FontSize=tabbed?10.5:11,
                    LineHeight=tabbed?13:13.5,
                    LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                    Foreground=MutedInk,
                    Margin=new Thickness(6,0,1,1),
                    TextAlignment=TextAlignment.Left,
                    TextWrapping=TextWrapping.NoWrap,
                    TextTrimming=TextTrimming.CharacterEllipsis
                });
            }
        }
        UpdateCountdowns(DateTimeOffset.UtcNow);
    }

    internal void SelectGroup(int index){
        if(tabGroups==null || tabGroups.Count==0 || tabBodyHost==null)return;
        int wrapped=((index%tabGroups.Count)+tabGroups.Count)%tabGroups.Count;
        if(wrapped==SelectedGroupIndex && tabBodyHost.Children.Count>0)return;
        SelectedGroupIndex=wrapped;
        for(int i=0;i<tabPills.Count;i++){
            bool active=i==wrapped;
            tabPills[i].Background=active?TitleInk:TabIdleBg;
            tabLabels[i].Foreground=active?Brushes.White:TabIdleInk;
        }
        PopulateGroupRows(tabBodyHost,tabGroups[wrapped],true);
        if(onGroupSelected!=null)onGroupSelected(tabGroups[wrapped].Name??"");
    }

    internal static BalanceCard Build(List<Quota.Group> groups){
        return Build(groups,null,null,null);
    }

    internal static BalanceCard Build(List<Quota.Group> groups,string activeModel,string preferredGroupName=null,Action<string> onGroupSelected=null){
        var list=new BalanceCard();
        if(groups==null || groups.Count==0)return list;
        if(groups.Count==1){
            var group=groups[0];
            list.Children.Add(new TextBlock{
                Text=string.IsNullOrWhiteSpace(group.Name)?"套餐额度":group.Name,
                FontFamily=NumberFont,FontWeight=FontWeights.Bold,FontSize=15.5,
                LineHeight=17.5,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                Foreground=TitleInk,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,
                Margin=new Thickness(0,0,0,1)
            });
            var rows=new StackPanel();
            list.PopulateGroupRows(rows,group,false);
            list.Children.Add(rows);
            return list;
        }

        // Plan A: Multi-group capsule tab bar inside the classic 224x162 bubble.
        // Active group renders at 100% full readable typography with zero Viewbox shrinking.
        list.tabGroups=groups;
        var tabRow=new StackPanel{
            Orientation=Orientation.Horizontal,
            HorizontalAlignment=HorizontalAlignment.Center
        };
        for(int i=0;i<groups.Count;i++){
            int tabIdx=i;
            var group=groups[i];
            var inner=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            if(HasLowEntry(group)){
                inner.Children.Add(new Ellipse{
                    Width=4.8,Height=4.8,Fill=TabLowDot,
                    Margin=new Thickness(0,0,3.5,0),VerticalAlignment=VerticalAlignment.Center
                });
            }
            var lbl=new TextBlock{
                Text=ShortGroupTabName(group.Name),
                FontFamily=NumberFont,FontSize=10.5,FontWeight=FontWeights.Bold,
                VerticalAlignment=VerticalAlignment.Center
            };
            inner.Children.Add(lbl);
            var pill=new Border{
                CornerRadius=new CornerRadius(8),
                Padding=new Thickness(6.5,1.5,6.5,1.5),
                Margin=new Thickness(i==0?0:3.5,0,0,0),
                Cursor=System.Windows.Input.Cursors.Hand,
                ToolTip=string.IsNullOrWhiteSpace(group.Name)?"其他额度":group.Name,
                Child=inner
            };
            pill.MouseLeftButtonUp+=(s,e)=>{
                e.Handled=true;
                list.SelectGroup(tabIdx);
            };
            list.tabPills.Add(pill);
            list.tabLabels.Add(lbl);
            tabRow.Children.Add(pill);
        }
        var tabBarHost=new Viewbox{
            Stretch=Stretch.Uniform,
            StretchDirection=StretchDirection.DownOnly,
            MaxHeight=19,
            HorizontalAlignment=HorizontalAlignment.Center,
            Margin=new Thickness(0,0,0,3),
            Child=tabRow
        };
        list.Children.Add(tabBarHost);
        list.tabBodyHost=new StackPanel();
        list.Children.Add(list.tabBodyHost);
        list.Background=Brushes.Transparent; // Enable mouse wheel hit-testing across full card area.
        list.PreviewMouseWheel+=(s,e)=>{
            if(e.Delta==0)return;
            e.Handled=true;
            list.SelectGroup(list.SelectedGroupIndex+(e.Delta<0?1:-1));
        };
        int initial=PickInitialGroupIndex(groups,activeModel,preferredGroupName);
        list.SelectGroup(initial);
        list.onGroupSelected=onGroupSelected;
        return list;
    }

    internal static BalanceCard BuildSessionBoard(int activeTurns,List<MultiSession.WindowEntry> windows,Action<IntPtr> onActivate){
        var card=new BalanceCard();
        int waitingCount=windows==null?0:windows.Count(w=>w.WaitingApproval);
        string header=waitingCount>0
            ?string.Format("多任务聚合 · 待批 {0}",waitingCount)
            :(activeTurns>1?string.Format("并行运行中 · {0} 任务",activeTurns):"多窗口状态");
        var badgeRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        badgeRow.Children.Add(new Ellipse{
            Width=5.5,Height=5.5,Fill=waitingCount>0?MidRing:UsageDeltaInk,
            Margin=new Thickness(0,0,4,0),VerticalAlignment=VerticalAlignment.Center
        });
        badgeRow.Children.Add(new TextBlock{
            Text=header,FontSize=10,FontWeight=FontWeights.Bold,
            Foreground=waitingCount>0?WarnText:UsageDeltaInk,VerticalAlignment=VerticalAlignment.Center
        });
        card.Children.Add(new Border{
            Background=waitingCount>0?WarnSurfaceBg:UsagePillBg,
            BorderBrush=waitingCount>0?MidRing:UsagePillBorder,
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),
            Padding=new Thickness(7,1,8,1),HorizontalAlignment=HorizontalAlignment.Center,
            Margin=new Thickness(0,0,0,4),Child=badgeRow
        });
        if(windows!=null && windows.Count>0){
            int shown=0;
            foreach(var win in windows){
                if(shown>=3)break;
                shown++;
                var row=new DockPanel{LastChildFill=true};
                var actionTag=new Border{
                    Background=win.WaitingApproval?UsageDeltaInk:NeutralPillBg,
                    CornerRadius=new CornerRadius(4),Padding=new Thickness(5,1,5,1),
                    Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                    Child=new TextBlock{
                        Text=win.IsCurrent?"当前":"切窗",
                        FontSize=9.5,FontWeight=FontWeights.Bold,
                        Foreground=win.WaitingApproval?Brushes.White:TitleInk
                    }
                };
                DockPanel.SetDock(actionTag,Dock.Right);
                row.Children.Add(actionTag);
                var dot=new Ellipse{
                    Width=5,Height=5,
                    Fill=win.WaitingApproval?LowRing:(win.IsCurrent?HighRing:MutedInk),
                    Margin=new Thickness(0,0,4,0),VerticalAlignment=VerticalAlignment.Center
                };
                DockPanel.SetDock(dot,Dock.Left);
                row.Children.Add(dot);
                row.Children.Add(new TextBlock{
                    Text=string.IsNullOrWhiteSpace(win.Title)?"Antigravity 窗口":win.Title,
                    FontSize=10.5,FontWeight=win.WaitingApproval?FontWeights.Bold:FontWeights.SemiBold,
                    Foreground=TitleInk,TextTrimming=TextTrimming.CharacterEllipsis,
                    VerticalAlignment=VerticalAlignment.Center
                });
                var itemBorder=new Border{
                    Background=win.WaitingApproval?WarnSurfaceBg:CardSurfaceBg,
                    BorderBrush=win.WaitingApproval?MidRing:HairlineInk,
                    BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),
                    Padding=new Thickness(5,2.5,5,2.5),Margin=new Thickness(0,0,0,2.5),
                    Cursor=System.Windows.Input.Cursors.Hand,Child=row
                };
                IntPtr targetHwnd=win.Handle;
                itemBorder.MouseLeftButtonUp+=(s,e)=>{
                    e.Handled=true;
                    if(onActivate!=null)onActivate(targetHwnd);
                };
                card.Children.Add(itemBorder);
            }
            if(windows.Count>shown){
                card.Children.Add(new TextBlock{
                    Text=string.Format("另有 {0} 个窗口运行中",windows.Count-shown),
                    FontSize=9.5,Foreground=MutedInk,TextAlignment=TextAlignment.Center
                });
            }
        }else{
            card.Children.Add(new TextBlock{
                Text=activeTurns>0?string.Format("当前有 {0} 个对话正在后台执行",activeTurns):"所有会话均已空闲",
                FontSize=11,Foreground=BodyInk,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap
            });
        }
        return card;
    }
}
