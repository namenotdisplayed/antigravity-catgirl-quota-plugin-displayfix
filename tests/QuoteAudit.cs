using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class QuoteAudit {
    const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);}
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void ExpireBubble(Widget widget){
        typeof(Widget).GetMethod("ArmBubbleIdle",Private).Invoke(widget,new object[]{TimeSpan.FromMilliseconds(1)});
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    internal static void Run(){
        string folder=Path.Combine(Path.GetTempPath(),"quota-buddy-quotes-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try{
            string path=Path.Combine(folder,"quotes.txt");
            var draws=new QuoteBook(null);
            draws.Save(new[]{"甲","甲"," 甲 ","乙"});
            string last=null;
            for(int i=0;i<60;i++){
                string next=draws.Pick();Check(next!=null && next!=last,"Consecutive draws must differ by text");last=next;
            }
            draws.Save(new[]{last,last});
            Check(draws.Pick()==null && draws.Pick()==last,"One unique quote must skip a draw before repeating");
            string previous="极其极其极其极其",revised=previous+"极其";
            File.WriteAllLines(path,new[]{"自定义句",previous});
            var legacy=new QuoteBook(path);
            Check(legacy.Lines.SequenceEqual(new[]{"自定义句",revised}),"Migrate just the original phrase");
            legacy.Save(new[]{previous,"自定义句"});
            Check(new QuoteBook(path).Lines.SequenceEqual(new[]{previous,"自定义句"}),"Keep explicitly re-added original wording");
            File.Delete(path);File.Delete(path+".v2");
            File.WriteAllLines(path,new[]{"自定义句"});
            Check(new QuoteBook(path).Lines.SequenceEqual(new[]{"自定义句"}),"Keep removed built-ins removed");
            File.Delete(path);
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},Path.Combine(folder,"appearance.txt"))){
                var t=typeof(Widget);
                Func<string,object> field=name=>t.GetField(name,Private).GetValue(widget);
                ((DispatcherTimer)field("tick")).Stop();
                var cat=(Button)((Canvas)widget.Child).Children[0];
                var book=(QuoteBook)field("quotes");
                var defaults=new[]{
                    "好模型...","爵士豪猫...","你叫谁北美豆包！","哈！","如何发明新的化学元素",revised,"哦猫猫...","？！老吴！？",
                    "别戳啦，戳我也不会涨额度","再点一下我就去催谷歌重置！","五小时一到，又是一条好猫","额度还够，尽管使唤我！",
                    "思考中……请勿拍打猫头","在干活了在干活了！"
                };
                Check(book.Lines.SequenceEqual(defaults),"Incorrect starter quotes");
                var copy=QuoteBook.DefaultLines;
                copy[0]="mutated";
                Check(QuoteBook.DefaultLines.SequenceEqual(defaults),"DefaultLines must return a defensive copy");
                var settingsItem=cat.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"设置中心…"));
                settingsItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var sw=(SettingsWindow)field("settingsWindow");
                sw.SelectTab(3);
                t.GetMethod("OpenQuoteEditor",Private).Invoke(widget,null);
                sw.Close();
                var editor=(QuoteEditor)field("quoteEditor");
                var panel=(DockPanel)editor.Content;
                var list=panel.Children.OfType<ListBox>().Single();
                var edit=panel.Children.OfType<DockPanel>().Single();
                var input=edit.Children.OfType<TextBox>().Single();
                var add=edit.Children.OfType<Button>().Single(b=>Equals(b.Content,"添加"));
                var remove=edit.Children.OfType<Button>().Single(b=>Equals(b.Content,"删除所选"));
                if(!SystemParameters.HighContrast){
                    foreach(bool dark in new[]{true,false}){
                        t.GetMethod("ApplyMenuTheme",Private).Invoke(widget,new object[]{dark});
                        list.SelectedIndex=0;editor.UpdateLayout();
                        var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                        var row=(Border)item.Template.FindName("Row",item);
                        Check(((TextBlock)row.Child).Text==defaults[0],"Themed quote row must show the full sentence");
                        Check(editor.Background.ToString()==(dark?"#FF1E1F20":"#FFF8F9FA") && row.Background.ToString()==(dark?"#FF334357":"#FFE8F0FE"),"Editor colors must follow the menu palette");
                        Check(input.Template.FindName("PART_ContentHost",input)!=null,"Themed input needs a native editing surface");
                    }
                }
                input.Text="  新的一句！  ";Click(add);
                Check(new QuoteBook(path).Lines.Last()=="新的一句！","Adding must persist and trim");
                for(int i=0;i<defaults.Length;i++){list.SelectedIndex=0;Click(remove);}
                editor.Close();
                Check(new QuoteBook(path).Lines.SequenceEqual(new[]{"新的一句！"}),"Deleting built-ins must persist");
                Click(cat);Check((bool)field("balanceBubble"),"First click shows quota");
                var clock=(System.Diagnostics.Stopwatch)field("lifetime");
                var beforeClose=clock.Elapsed;
                Click(cat);Check(!(bool)field("expanded"),"Second click closes quota");
                var deadline=(TimeSpan)field("quoteDeadline");
                Check(deadline>=beforeClose+TimeSpan.FromSeconds(1) && deadline<=clock.Elapsed+TimeSpan.FromSeconds(1),"Manual close arms exactly one second");
                Click(cat);Check((bool)field("quoteBubble") && ((TextBlock)field("message")).Text=="新的一句！","Quick reopen uses the edited list");
                var message=(TextBlock)field("message");
                Check(message.FontFamily==BalanceCard.QuoteFont && message.FontSize>28 && message.FontWeight==FontWeights.Bold && message.Foreground.ToString()=="#FF283870",
                    "Quote uses bold Heiti auto-fit typography that generously fills the oval bubble");
                double shortLh,longLh;
                double shortSz=BalanceCard.FitQuoteFontSize(BalanceCard.SplitQuoteLines("哈！"),false,out shortLh);
                double midSz=BalanceCard.FitQuoteFontSize(BalanceCard.SplitQuoteLines("爵士豪猫..."),false,out longLh);
                string[] commaSplit=BalanceCard.SplitQuoteLines("别戳啦，戳我也不会涨额度");
                double longSz=BalanceCard.FitQuoteFontSize(commaSplit,false,out longLh);
                Check(shortSz>midSz && midSz>longSz && shortSz>=48 && longSz>=18 && commaSplit.SequenceEqual(new[]{"别戳啦，","戳我也不会涨额度"}),
                    "Elliptical auto-fit scales short quotes larger, splits semantically at punctuation, and keeps long quotes crisp");
                Check(BalanceCard.SplitQuoteLines("爵士豪猫...").Length==1 && BalanceCard.SplitQuoteLines("在干活了在干活了！").SequenceEqual(new[]{"在干活了","在干活了！"}),
                    "Visual-unit line breaking keeps narrow-ellipsis phrases on 1 line and balances symmetric phrases");
                book.Save(new[]{"新的一句！","另一句！"});
                Click(cat);
                Check(!(bool)field("expanded") && ((UIElement)field("bubble")).Visibility==Visibility.Collapsed,"Clicking a visible quote must only close it");
                Click(cat);Check((bool)field("balanceBubble"),"First click after closing a quote must show quota");
                var contentBox=(Viewbox)field("bubbleContent");
                Check(message.FontFamily==BalanceCard.BubbleFont && message.FontSize==14 && message.FontWeight==FontWeights.Normal &&
                      Math.Abs(contentBox.Width-BalanceCard.ContentWidth)<0.1 && Math.Abs(contentBox.MaxHeight-83)<0.1,
                    "Quote typography and expanded bubble bounds must not carry into balance notices");
                Click(cat);
                // Move the open window into the past to exercise expiry without sleeping.
                t.GetField("quoteDeadline",Private).SetValue(widget,TimeSpan.FromTicks(1));
                Click(cat);Check((bool)field("balanceBubble"),"Late click must show quota");
                ExpireBubble(widget);
                Check(!(bool)field("expanded"),"Quota did not auto-dismiss");
                Click(cat);Check((bool)field("balanceBubble"),"Automatic dismissal must not arm a quote");
                Click(cat);Click(cat);
                Check((bool)field("quoteBubble"),"Quick reopen must show a second quote");
                ExpireBubble(widget);
                Check(!(bool)field("expanded"),"Quote did not auto-dismiss");
                Click(cat);Check((bool)field("balanceBubble"),"Quota follows an expired quote");
                book.Save(new[]{"请求老大批准中..."});
                Click(cat);Click(cat);
                Check((bool)field("quoteBubble") && ((Viewbox)field("bubbleContent")).Child==message && message.Text.Replace("\n","")=="请求老大批准中...","Custom quote matching approval text must stay a plain quote");
                book.Save(new string[0]);
                Click(cat);Click(cat);
                Check((bool)field("balanceBubble") && new QuoteBook(path).Pick()==null,"Empty list must keep showing quota across restarts");
            }
        }finally{File.Delete(Path.Combine(folder,"quotes.txt"));File.Delete(Path.Combine(folder,"quotes.txt.v2"));Directory.Delete(folder);}
    }
}
