using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

internal sealed class SoundEditor : EditorWindow {
    readonly CustomSounds settings;
    readonly CancellationTokenSource closing=new CancellationTokenSource();
    readonly StackPanel panel=new StackPanel{Margin=new Thickness(16)};
    readonly TextBlock status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
    SoundClip press,release;
    bool closed,committing;
    internal SoundEditor(CustomSounds settings,ResourceDictionary theme,bool dark):base(theme,dark){
        this.settings=settings;press=settings.Press;release=settings.Release;
        Title="自定义音效";Width=420;MinWidth=340;SizeToContent=SizeToContent.Height;
        status.Text=(settings.Enabled?"当前使用自定义音效。":"当前使用默认音效。")+"留空的动作将静音。";
        panel.Children.Add(status);
        panel.Children.Add(Slot("按下时",press,clip=>press=clip));
        panel.Children.Add(Slot("松开时",release,clip=>release=clip));
        var actions=new DockPanel{LastChildFill=false,Margin=new Thickness(0,6,0,0)};
        var save=MakeButton("保存自定义",true);
        var reset=MakeButton("恢复默认",false);
        DockPanel.SetDock(save,Dock.Right);actions.Children.Add(save);actions.Children.Add(reset);
        save.Click+=async(s,e)=>await Commit(true);
        reset.Click+=async(s,e)=>await Commit(false);
        panel.Children.Add(actions);Content=panel;
        Closed+=(s,e)=>{closed=true;closing.Cancel();if(!committing)closing.Dispose();};
    }
    Button MakeButton(string text,bool primary){
        var button=new Button{Content=text,Padding=new Thickness(12,5,12,5)};
        if(!SystemParameters.HighContrast)button.SetResourceReference(StyleProperty,primary?"QuoteAdd":"QuoteButton");
        return button;
    }
    Border Slot(string title,SoundClip original,Action<SoundClip> set){
        var frame=new Border{Margin=new Thickness(0,0,0,10),Padding=new Thickness(12)};
        if(!SystemParameters.HighContrast)frame.SetResourceReference(StyleProperty,"PanelFrame");
        var stack=new StackPanel();
        stack.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold});
        var row=new DockPanel{Margin=new Thickness(0,6,0,0)};
        var clear=MakeButton("清空",false);
        var choose=MakeButton("选择文件",false);
        AutomationProperties.SetName(choose,title+"选择音频文件");
        AutomationProperties.SetName(clear,"清空"+title+"的音效");
        clear.Margin=new Thickness(6,0,0,0);
        DockPanel.SetDock(clear,Dock.Right);row.Children.Add(clear);
        DockPanel.SetDock(choose,Dock.Right);row.Children.Add(choose);
        var label=new TextBlock{TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};
        if(!SystemParameters.HighContrast)label.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
        row.Children.Add(label);stack.Children.Add(row);frame.Child=stack;
        Action<SoundClip> select=clip=>{
            set(clip);label.Text=clip==null?"未选择":clip.Name;label.ToolTip=label.Text;clear.IsEnabled=clip!=null;
        };
        select(original);
        clear.Click+=(s,e)=>select(null);
        choose.Click+=(s,e)=>{
            var dialog=new OpenFileDialog{Title="选择"+title+"的音效",Filter="音频文件 (*.wav;*.mp3;*.m4a)|*.wav;*.mp3;*.m4a"};
            if(dialog.ShowDialog(this)==true)select(new SoundClip(dialog.FileName,Path.GetFileName(dialog.FileName)));
        };
        return frame;
    }
    async Task Commit(bool enabled){
        if(closed)return;
        committing=true;panel.IsEnabled=false;status.Text="正在保存音效…";
        try{
            await settings.SaveAsync(enabled,press,release,closing.Token);
            if(!closed && !closing.IsCancellationRequested)Close();
        }catch(InvalidDataException e){
            if(!closed && !closing.IsCancellationRequested){
                status.Text=string.IsNullOrWhiteSpace(e.Message)?"保存失败，请检查音频文件后重试。":e.Message;
                status.ToolTip=e.Message;
            }
        }catch(Exception e){
            if(!closed && !closing.IsCancellationRequested){
                status.Text="保存失败，请检查音频文件后重试。";status.ToolTip=e.Message;
            }
        }finally{
            committing=false;
            panel.IsEnabled=true;
            if(closed)closing.Dispose();
        }
    }
}
