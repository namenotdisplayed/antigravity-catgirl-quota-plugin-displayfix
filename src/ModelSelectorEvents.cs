using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;

internal sealed class ModelSelectorEvents {
    // The UI dispatcher queues host changes. Register and unregister serially on
    // the thread pool so a provider call cannot stall dragging or rendering.
    Task changes=Task.FromResult(0);
    AutomationElement root;
    AutomationPropertyChangedEventHandler handler;
    int watchVersion;

    internal static string ModelName(string label){
        const string prefix="Select model, current:";
        if(label==null || !label.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return null;
        string rest=label.Substring(prefix.Length).Trim();
        int note=rest.IndexOf(". ",StringComparison.Ordinal);
        if(note<0)note=rest.IndexOf(".\n",StringComparison.Ordinal);
        if(note<0)note=rest.IndexOf(".\r",StringComparison.Ordinal);
        if(note<0)note=rest.IndexOf("。",StringComparison.Ordinal);
        if(note>=0)rest=rest.Substring(0,note).Trim();
        const string orchestrator="Orchestrator";
        if(rest.StartsWith(orchestrator,StringComparison.OrdinalIgnoreCase)
            && rest.Length>orchestrator.Length && !char.IsLetterOrDigit(rest[orchestrator.Length])){
            rest=rest.Substring(orchestrator.Length).TrimStart(':','-',' ');
        }
        return rest;
    }
    internal Task Watch(IntPtr window,Action<string> changed){
        int myVersion=System.Threading.Interlocked.Increment(ref watchVersion);
        changes=changes.ContinueWith(previous=>{
            if(root!=null){
                try{Automation.RemoveAutomationPropertyChangedEventHandler(root,handler);}
                catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
                root=null;handler=null;
            }
            if(window==IntPtr.Zero || myVersion!=System.Threading.Volatile.Read(ref watchVersion))return;
            try{
                var target=AutomationElement.FromHandle(window);
                if(target==null || myVersion!=System.Threading.Volatile.Read(ref watchVersion))return;
                AutomationPropertyChangedEventHandler listener=(sender,e)=>{
                    string name=ModelName(e.NewValue as string);
                    if(string.IsNullOrWhiteSpace(name))return;
                    var button=sender as AutomationElement;
                    if(button==null)return;
                    try{
                        var props=button.Current;
                        if(props.ControlType==ControlType.Button && props.IsEnabled && !props.IsOffscreen)changed(name);
                    }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
                };
                // Avoid attaching a CacheRequest to a full-subtree NameProperty listener:
                // otherwise UIA marshals 3 extra properties across COM for every unrelated DOM text change.
                Automation.AddAutomationPropertyChangedEventHandler(target,
                    TreeScope.Descendants,listener,AutomationElement.NameProperty);
                root=target;handler=listener;
            }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(ArgumentException){}catch(COMException){}
            catch(Exception ex){ErrorLog.Write("ModelSelectorEvents.Watch",ex);}
        },TaskScheduler.Default);
        return changes;
    }
}
