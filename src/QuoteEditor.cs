using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

internal sealed class QuoteEditor : EditorWindow {
    readonly QuoteBook book;
    readonly ListBox list=new ListBox();
    readonly TextBox input=new TextBox{MinHeight=28,VerticalContentAlignment=VerticalAlignment.Center};
    readonly Button add=new Button{Content="添加",IsEnabled=false};
    readonly Button remove=new Button{Content="删除所选",IsEnabled=false};
    readonly Button restore=new Button{Content="恢复默认"};
    internal QuoteEditor(QuoteBook book,ResourceDictionary theme,bool dark,string title=null,string hintText=null):base(theme,dark){
        this.book=book;
        Title=title??"管理自动语录";Width=420;Height=438;MinWidth=320;MinHeight=260;
        var panel=new DockPanel{Margin=new Thickness(16)};
        var top=new Grid{Margin=new Thickness(0,0,0,10)};
        top.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var hint=new TextBlock{Text=hintText??"连续点击猫猫时随机弹出的语录",VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        var edit=new DockPanel{Margin=new Thickness(0,12,0,0)};
        if(!SystemParameters.HighContrast){
            hint.SetResourceReference(TextBlock.ForegroundProperty,"MenuMuted");
            list.Style=(Style)theme["QuoteList"];list.ItemContainerStyle=(Style)theme["QuoteRow"];
            input.Style=(Style)theme["QuoteInput"];
            add.Style=(Style)theme["QuoteAdd"];remove.Style=(Style)theme["QuoteButton"];
            restore.Style=(Style)theme["QuoteButton"];
            remove.SetResourceReference(ForegroundProperty,"MenuCloseInk");
        }
        restore.Padding=new Thickness(10,4,10,4);
        restore.MinHeight=26;
        Grid.SetColumn(hint,0);top.Children.Add(hint);
        Grid.SetColumn(restore,1);top.Children.Add(restore);
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        foreach(var button in new[]{remove,add}){
            button.Padding=new Thickness(12,5,12,5);
            button.Margin=new Thickness(6,0,0,0);
            DockPanel.SetDock(button,Dock.Right);edit.Children.Add(button);
        }
        AutomationProperties.SetName(input,"新语录");
        AutomationProperties.SetName(list,"自动语录列表");
        edit.Children.Add(input);
        DockPanel.SetDock(edit,Dock.Bottom);panel.Children.Add(edit);panel.Children.Add(list);
        Content=panel;list.ItemsSource=book.Lines;
        input.TextChanged+=(s,e)=>add.IsEnabled=!string.IsNullOrWhiteSpace(input.Text);
        list.SelectionChanged+=(s,e)=>remove.IsEnabled=list.SelectedIndex>=0;
        add.Click+=(s,e)=>AddLine();
        input.KeyDown+=(s,e)=>{if(e.Key==Key.Enter && add.IsEnabled){e.Handled=true;AddLine();}};
        remove.Click+=(s,e)=>{
            int index=list.SelectedIndex;
            if(index<0)return;
            var updated=book.Lines.ToList();updated.RemoveAt(index);
            if(Save(updated.ToArray()) && updated.Count>0)list.SelectedIndex=Math.Min(index,updated.Count-1);
        };
        restore.Click+=(s,e)=>{
            var answer=MessageBox.Show(this,"确定恢复为内置默认语录吗？这会覆盖你当前的自定义语录列表。",Title,MessageBoxButton.YesNo,MessageBoxImage.Question);
            if(answer==MessageBoxResult.Yes)Save(book.Defaults);
        };
    }
    void AddLine(){
        string line=input.Text.Replace('\r',' ').Replace('\n',' ').Trim();
        if(line.Length==0)return;
        if(Save(book.Lines.Concat(new[]{line}).ToArray())){
            input.Clear();list.SelectedIndex=list.Items.Count-1;
            list.ScrollIntoView(list.SelectedItem);input.Focus();
        }
    }
    bool Save(string[] updated){
        try{book.Save(updated);list.ItemsSource=book.Lines;return true;}
        catch(IOException){}catch(UnauthorizedAccessException){}
        MessageBox.Show(this,"语录未能保存，请检查本地文件是否可写后重试。",Title,MessageBoxButton.OK,MessageBoxImage.Warning);
        return false;
    }
}
