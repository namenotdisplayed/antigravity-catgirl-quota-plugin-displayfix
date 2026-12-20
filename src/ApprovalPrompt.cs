using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows.Automation;

internal static class ApprovalPrompt {
    const string Key=@"(?:Enter|Return|Esc(?:ape)?|Tab|回车|退格|↵|⏎)";
    const string Modifiers=@"(?:(?:Alt|Ctrl|Shift|Cmd)(?:\s*\+\s*|\s+)|[⌘⌥⇧]\s*\+?\s*)+";
    const string ShortcutKeys=@"(?:"+Key+"|"+Modifiers+"(?:"+Key+"|[A-Z0-9]))";
    static readonly Regex Shortcut=new Regex(@"(?:\s+[ ]*"+ShortcutKeys+@"|\s*[（(]\s*"+ShortcutKeys+@"\s*[）)])$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly HashSet<string> Allow=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "Allow","Allow once","Allow this time","Allow for this conversation","Allow for this project","Allow globally","Always allow","Approve","Run","Run command",
        "允许","允许一次","仅允许一次","本次允许","对此对话允许","对此项目允许","全局允许","始终允许","批准","运行","运行命令","执行命令"
    };
    static readonly HashSet<string> Deny=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "Deny","Reject","Don't allow","Decline","拒绝","不允许","拒绝执行"
    };
    internal static int ActionKind(string name){
        string label=Shortcut.Replace((name??"").Trim(),"").Trim();
        return Allow.Contains(label)?1:Deny.Contains(label)?-1:0;
    }
    static bool IsValidRect(System.Windows.Rect r){
        return !r.IsEmpty && r.Width>0 && r.Height>0 &&
               !double.IsNaN(r.Left) && !double.IsInfinity(r.Left) &&
               !double.IsNaN(r.Top) && !double.IsInfinity(r.Top);
    }
    static bool SamePrompt(AutomationElement yes,AutomationElement no,AutomationElement root){
        try{
            var a=yes.Cached.BoundingRectangle;var b=no.Cached.BoundingRectangle;
            double dx=Math.Max(a.Left-b.Right,b.Left-a.Right),dy=Math.Max(a.Top-b.Bottom,b.Top-a.Bottom);
            if(dx>Math.Max(a.Height,b.Height)*7 || dy>Math.Max(a.Height,b.Height))return false;
            var walker=TreeWalker.ControlViewWalker;
            var allowParent=walker.GetParent(yes);
            var denyParent=walker.GetParent(no);
            if(allowParent==null || denyParent==null)return false;
            if(Automation.Compare(allowParent,denyParent))return true;

            // Electron often wraps a split Allow button in one more group than Deny.
            var parents=new List<AutomationElement>(3);
            for(int depth=1;allowParent!=null && depth<=3;depth++){
                if(Automation.Compare(allowParent,root) || allowParent.Current.ControlType==ControlType.Document)break;
                parents.Add(allowParent);
                if(depth<3)allowParent=walker.GetParent(allowParent);
            }
            if(parents.Count==0)return false;
            for(int depth=1;denyParent!=null && depth<=3;depth++){
                if(Automation.Compare(denyParent,root) || denyParent.Current.ControlType==ControlType.Document)break;
                if(parents.Exists(p=>Automation.Compare(p,denyParent)))return true;
                if(depth<3)denyParent=walker.GetParent(denyParent);
            }
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(System.Runtime.InteropServices.COMException){}
        return false;
    }
    internal sealed class WindowState {
        internal bool Waiting;
        internal string Model;
    }
    internal static bool IsWaiting(IntPtr window){return ReadWindow(window).Waiting;}
    internal static WindowState ReadWindow(IntPtr window){
        var state=new WindowState();
        if(window==IntPtr.Zero)return state;
        var root=AutomationElement.FromHandle(window);
        if(root==null)return state;
        var condition=new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button);
        var yes=new List<AutomationElement>();var no=new List<AutomationElement>();
        var cache=new CacheRequest();
        cache.Add(AutomationElement.NameProperty);cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.IsEnabledProperty);cache.Add(AutomationElement.BoundingRectangleProperty);
        using(cache.Activate()){
            var found=root.FindAll(TreeScope.Descendants,condition);
            if(found==null)return state;
            foreach(AutomationElement button in found){
                var props=button.Cached;
                if(props.IsOffscreen || !props.IsEnabled || !IsValidRect(props.BoundingRectangle))continue;
                string model=ModelSelectorEvents.ModelName(props.Name);
                if(model!=null)state.Model=model;
                int kind=ActionKind(props.Name);
                if(kind>0)yes.Add(button);else if(kind<0)no.Add(button);
            }
        }
        foreach(var allow in yes)foreach(var deny in no)if(SamePrompt(allow,deny,root)){state.Waiting=true;return state;}
        return state;
    }
}
