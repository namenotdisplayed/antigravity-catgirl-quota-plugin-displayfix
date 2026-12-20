using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Web.Script.Serialization;

internal static class Program {
    [STAThread]
    static int Main(string[] args) {
        if(args.Length==1 && (args[0]=="--turn-start" || args[0]=="--turn-end")){
            try{using(var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))
                TurnUsage.HandleHook(reader.ReadToEnd(),args[0]=="--turn-end");}
            catch(Exception e){
                ErrorLog.Write("Hook",e);
                try{Console.Error.WriteLine("QuotaBuddy: "+e.GetType().Name);}catch(IOException){}catch(ObjectDisposedException){}
            }
            try{Console.WriteLine("{}");}catch(IOException){}catch(ObjectDisposedException){}
            return 0;
        }
        if(args.Length!=1 || args[0]!="--mcp") return 2;
        AppDomain.CurrentDomain.UnhandledException+=(s,e)=>{
            var ex=e.ExceptionObject as Exception;
            if(ex!=null)ErrorLog.Write("UnhandledException",ex);
            else if(e.ExceptionObject!=null)ErrorLog.Write("UnhandledException",e.ExceptionObject.ToString());
        };
        TaskScheduler.UnobservedTaskException+=(s,e)=>{
            if(e.Exception!=null)ErrorLog.Write("UnobservedTask",e.Exception);
        };
        AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
        var app=new Application();
        app.DispatcherUnhandledException+=(s,e)=>{
            if(e.Exception!=null)ErrorLog.Write("Dispatcher",e.Exception);
        };
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var widget=new Widget();
        var input=new Thread(()=>Serve(app,widget));
        input.IsBackground=true; input.Start();
        app.Run();
        widget.Dispose();
        return 0;
    }
    internal static object ListTools() {
        return new {
            tools=new object[] {
                new {
                    name="mascot_say",
                    description="让桌面右下角的反重力猫猫弹出气泡说话，并可选择播轻提示音或弹出 Windows 右下角系统通知。适合在长任务完成、测试通过或卡住需要提醒用户时主动报喜/喊人。",
                    inputSchema=new {
                        type="object",
                        properties=new {
                            message=new { type="string", description="猫猫气泡要显示的一句简短提示（建议 60 字以内）。" },
                            sound=new { type="boolean", description="是否同时播放轻提示音（默认 false）。" },
                            toast=new { type="boolean", description="是否同时弹出 Windows 右下角系统通知（默认 false；适合用户可能切屏时）。" },
                            durationSeconds=new { type="integer", description="气泡停留秒数（3 到 20，默认 6）。" }
                        },
                        required=new[] { "message" }
                    }
                },
                new {
                    name="get_quota_summary",
                    description="读取当前登录 Antigravity 账户的套餐剩余额度（五小时额度、每周额度及各自重置倒计时与重置时间），便于在执行大任务前评估余额或提醒切换模型。",
                    inputSchema=new {
                        type="object",
                        properties=new {
                            includeAllModels=new { type="boolean", description="是否包含非 Gemini（如 Claude / GPT）模型分组额度；省略时跟随用户菜单设置。" }
                        }
                    }
                }
            }
        };
    }
    static bool ReadBool(IDictionary<string,object> args,string key) {
        object raw=Quota.Get(args,key);
        if(raw is bool)return (bool)raw;
        return string.Equals(Convert.ToString(raw,CultureInfo.InvariantCulture),"true",StringComparison.OrdinalIgnoreCase);
    }
    static int ReadInt(IDictionary<string,object> args,string key,int fallback,int min,int max) {
        int value;
        if(!int.TryParse(Quota.Text(args,key),NumberStyles.Integer,CultureInfo.InvariantCulture,out value))return fallback;
        return Math.Min(max,Math.Max(min,value));
    }
    internal static string FormatQuotaSummary(List<Quota.Group> groups,DateTimeOffset now) {
        var sb=new StringBuilder();
        foreach(var group in groups){
            if(sb.Length>0)sb.AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(group.Name)?"套餐额度":group.Name);
            foreach(var item in group.Entries.Select(e=>new {Entry=e,Cycle=Quota.PeriodOf(e.Window,e.Label,e.Id)}).OrderBy(x=>x.Cycle)){
                var e=item.Entry;
                string label=item.Cycle==Quota.Period.FiveHours?"五小时额度":item.Cycle==Quota.Period.Weekly?"每周额度":e.Label;
                sb.Append("- ").Append(label).Append(": ").Append(e.Value);
                DateTimeOffset reset;
                if(Quota.TryReset(e.RawReset,out reset)){
                    sb.Append(" (").Append(BalanceCard.Remaining(reset-now))
                      .Append(", 重置时间 ").Append(reset.ToLocalTime().ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)).Append(")");
                }else if(e.Fraction.HasValue && e.Fraction.Value>=RefillMonitor.FullThreshold && item.Cycle!=Quota.Period.Other){
                    sb.Append(" (满额，使用后开始计时)");
                }
                sb.AppendLine();
            }
        }
        return sb.ToString().TrimEnd();
    }
    internal static object HandleToolCall(IDictionary<string,object> callParams,Action<TurnUsage.SayRequest> onSay,
        Func<Quota.Balance> readQuota,out int errorCode,out string errorMessage) {
        return HandleToolCallWithOptions(callParams,onSay,includeAll=>readQuota==null?null:readQuota(),out errorCode,out errorMessage);
    }
    internal static object HandleToolCallWithOptions(IDictionary<string,object> callParams,Action<TurnUsage.SayRequest> onSay,
        Func<bool?,Quota.Balance> readQuota,out int errorCode,out string errorMessage) {
        errorCode=0;errorMessage=null;
        string name=Quota.Text(callParams,"name");
        if(string.IsNullOrWhiteSpace(name)){errorCode=-32602;errorMessage="Missing tool name";return null;}
        var args=Quota.Get(callParams,"arguments") as IDictionary<string,object>;
        if(name=="mascot_say"){
            string message=((Quota.Get(args,"message") as string)??"").Trim();
            if(message==""){
                return new {content=new[]{new {type="text",text="message 不能为空。"}},isError=true};
            }
            if(message.Length>160){
                int cut=char.IsHighSurrogate(message[158])?158:159;
                message=message.Substring(0,cut)+"…";
            }
            var req=new TurnUsage.SayRequest{
                Message=message,
                Sound=ReadBool(args,"sound"),
                Toast=ReadBool(args,"toast"),
                DurationSeconds=ReadInt(args,"durationSeconds",6,3,20)
            };
            if(onSay!=null)onSay(req);
            return new {content=new[]{new {type="text",text="已通知猫猫播报："+message}},isError=false};
        }
        if(name=="get_quota_summary"){
            bool? includeAll=null;
            if(args!=null && args.ContainsKey("includeAllModels") && args["includeAllModels"]!=null)
                includeAll=ReadBool(args,"includeAllModels");
            var balance=readQuota==null?new Quota.Balance{Error="额度服务暂不可用。"}:readQuota(includeAll);
            if(balance==null || balance.Error!=null || balance.Groups==null || balance.Groups.Count==0){
                string err=balance!=null && !string.IsNullOrWhiteSpace(balance.Error)?balance.Error:"服务未返回可显示的套餐额度。";
                return new {content=new[]{new {type="text",text=err}},isError=true};
            }
            string summary=FormatQuotaSummary(balance.Groups,DateTimeOffset.UtcNow);
            return new {content=new[]{new {type="text",text=summary}},isError=false};
        }
        errorCode=-32602;errorMessage="Unknown tool: "+name;
        return null;
    }
    static Quota.Balance ReadSessionBalance(Widget widget,bool? includeAllOverride) {
        var balance=new Quota.Balance();
        try{
            bool includeAll=includeAllOverride.HasValue?includeAllOverride.Value:AlertSettings.Load(AlertSettings.DefaultPath).ShowAllModels;
            int session;
            using(var self=Process.GetCurrentProcess())session=self.SessionId;
            balance.Error=Quota.ReadForSession(session,8000,(json,serverPid)=>{
                balance.Groups=Quota.Groups(json,includeAll);
                return balance.Groups.Count==0?"服务未返回可显示的套餐额度。":null;
            });
            if(balance.Error==null && balance.Groups!=null && widget!=null && widget.IsLeader)widget.ObserveQuota(balance.Groups,includeAll);
        }catch(Exception){balance.Error="读取套餐额度失败。";}
        return balance;
    }
    static void Serve(Application app,Widget widget) {
        var json=new JavaScriptSerializer();
        try {
            using(var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))
            using(var writer=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) {AutoFlush=true}) {
                string line;
                while((line=reader.ReadLine())!=null) {
                    if(string.IsNullOrWhiteSpace(line)) continue;
                    object parsed;
                    try { parsed=json.DeserializeObject(line); }
                    catch(ArgumentException) { WriteError(writer,json,null,-32700,"Parse error");continue; }
                    catch(InvalidOperationException) { WriteError(writer,json,null,-32700,"Parse error");continue; }
                    var req=parsed as Dictionary<string,object>;
                    if(req==null || !req.ContainsKey("jsonrpc") || !object.Equals(req["jsonrpc"],"2.0")
                        || !req.ContainsKey("method") || !(req["method"] is string)) {
                        WriteError(writer,json,null,-32600,"Invalid Request");continue;
                    }
                    if(!req.ContainsKey("id")) continue;
                    object result;
                    switch(Convert.ToString(req["method"])) {
                        case "initialize":
                            var options=req.ContainsKey("params") ? req["params"] as Dictionary<string,object>:null;
                            var v=options!=null && options.ContainsKey("protocolVersion")?Convert.ToString(options["protocolVersion"]):"";
                            if(v!="2024-11-05" && v!="2025-03-26" && v!="2025-06-18" && v!="2025-11-25") v="2025-11-25";
                            result=new {protocolVersion=v,capabilities=new {tools=new {}},serverInfo=new {name="antigravity-catgirl-quota-plugin",version="0.8.5"}};
                            break;
                        case "ping": result=new {};break;
                        case "tools/list": result=ListTools(); break;
                        case "tools/call":
                            var callParams=req.ContainsKey("params")?req["params"] as Dictionary<string,object>:null;
                            int code;string errMsg;
                            result=HandleToolCallWithOptions(callParams,widget.DeliverAgentSay,includeAll=>ReadSessionBalance(widget,includeAll),out code,out errMsg);
                            if(code!=0){WriteError(writer,json,req["id"],code,errMsg);continue;}
                            break;
                        default: WriteError(writer,json,req["id"],-32601,"Method not found");continue;
                    }
                    writer.WriteLine(json.Serialize(new {jsonrpc="2.0", id=req["id"],result=result}));
                }
            }
        } catch(Exception e) {
            try{Console.Error.WriteLine(e.GetType().Name);}catch(IOException){}catch(ObjectDisposedException){}
        }
        finally {app.Dispatcher.BeginInvoke(new Action(()=>app.Shutdown()));}
    }
    static void WriteError(StreamWriter writer,JavaScriptSerializer json,object id,int code,string message) {
        writer.WriteLine(json.Serialize(new {jsonrpc="2.0",id=id,error=new {code=code,message=message}}));
    }
}
