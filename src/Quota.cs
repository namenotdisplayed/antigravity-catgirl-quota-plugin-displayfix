using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class Quota {
    const string Endpoint="/exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary";
    const string GetConversationEndpoint="/product.v1.ConversationService/GetConversation";
    internal enum ConversationRunState { Unknown, Running, Idle, CanceledOrMissing }
    internal sealed class ConversationInfo {
        internal ConversationRunState RunState;
        internal bool IsSubagent;
        internal Guid RootConversationId;
    }
    static readonly object EndpointCacheLock=new object();
    static int cachedSession=-1,cachedPort,cachedServerPid;
    static string cachedAuth;
    static DateTime cachedAtUtc;
    const uint ProcessQueryLimitedInformation=0x1000;
    const int ErrorAccessDenied=5,ErrorInsufficientBuffer=122;
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int tableClass,uint reserved);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool CloseHandle(IntPtr handle);

    // QueryFullProcessImageNameW needs only PROCESS_QUERY_LIMITED_INFORMATION (no PROCESS_VM_READ
    // or module enumeration), so it works reliably across x64/ARM64 emulation and restricted hosts.
    internal static bool TryGetProcessPath(int pid,out string path,out bool accessDenied) {
        path=null;accessDenied=false;
        if(pid<=0)return false;
        IntPtr handle=OpenProcess(ProcessQueryLimitedInformation,false,pid);
        if(handle==IntPtr.Zero){
            accessDenied=Marshal.GetLastWin32Error()==ErrorAccessDenied;
            return false;
        }
        try{
            for(int capacity=512;capacity<=32768;capacity*=2){
                var buffer=new StringBuilder(capacity);
                int size=buffer.Capacity;
                if(QueryFullProcessImageName(handle,0,buffer,ref size)){
                    if(size<=0)return false;
                    path=buffer.ToString(0,size);
                    return true;
                }
                int err=Marshal.GetLastWin32Error();
                if(err==ErrorInsufficientBuffer)continue;
                accessDenied=err==ErrorAccessDenied;
                return false;
            }
            return false;
        }finally{CloseHandle(handle);}
    }

    // IPv4 TCP_TABLE_OWNER_PID_LISTENER rows are six DWORDs (MIB_TCPROW_OWNER_PID).
    static bool OwnsPort(int pid,int port) {
        int size=0;
        GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);
        for(int attempt=0;attempt<2 && size>=4;attempt++) {
            var buffer=Marshal.AllocHGlobal(size);
            try {
                uint status=GetExtendedTcpTable(buffer,ref size,false,2,3,0);
                if(status==122)continue; // ERROR_INSUFFICIENT_BUFFER: table grew between calls.
                if(status!=0)return false;
                int count=Marshal.ReadInt32(buffer);
                for(int i=0;i<count;i++) {
                    int offset=4+24*i;
                    int address=Marshal.ReadInt32(buffer,offset+4);
                    int networkPort=Marshal.ReadInt32(buffer,offset+8);
                    int localPort=((networkPort&255)<<8)|((networkPort>>8)&255);
                    if((address==0 || address==0x0100007f) && localPort==port && Marshal.ReadInt32(buffer,offset+20)==pid)return true;
                }
                return false;
            }finally{Marshal.FreeHGlobal(buffer);}
        }
        return false;
    }
    internal static object Get(IDictionary<string,object> o,string key) {
        object v;return o!=null && o.TryGetValue(key,out v)?v:null;
    }
    internal static string Text(IDictionary<string,object> o,string key) {
        return Convert.ToString(Get(o,key),CultureInfo.InvariantCulture);
    }
    internal static IEnumerable<IDictionary<string,object>> Rows(IDictionary<string,object> o,string key) {
        var items=Get(o,key) as IList;
        if(items!=null)foreach(var entry in items){var row=entry as IDictionary<string,object>;if(row!=null)yield return row;}
    }
    internal sealed class Entry {
        internal string Id,Window,Label,Value,RawReset,GroupName;
        internal decimal Remaining;
        internal decimal? Fraction;
    }
    internal enum Period { FiveHours, Weekly, Other }
    static readonly Regex CycleName=new Regex(
        @"(?<![a-z0-9.])(?:(?<five>(?:5|five)[\s_\p{Pd}]*(?:hours?|hrs?|h)|五\s*小时|5\s*小时)|weekly|week|每周)(?![a-z0-9])",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static Period PeriodOf(string window,string label,string id){
        foreach(var field in new[]{window,label,id}){
            if(string.IsNullOrEmpty(field))continue;
            var match=CycleName.Match(field);
            if(match.Success)return match.Groups["five"].Success?Period.FiveHours:Period.Weekly;
        }
        return Period.Other;
    }
    internal sealed class Group {
        internal string Name;
        internal readonly List<Entry> Entries=new List<Entry>();
    }
    internal sealed class Balance {
        internal List<Group> Groups;
        internal string Error;
    }
    static bool AddBucket(List<Entry> result,IDictionary<string,object> b,string groupName) {
        if(object.Equals(Get(b,"disabled"),true))return false;
        string label=Text(b,"displayName");
        if(label=="")label=Text(b,"bucketId");
        string window=Text(b,"window");
        if(window!="" && label.IndexOf(window,StringComparison.OrdinalIgnoreCase)<0)label=(label+" "+window).Trim();
        decimal fraction,amount;
        var entry=new Entry{Id=Text(b,"bucketId"),Window=window,Label=label==""?"剩余额度":label,RawReset=Text(b,"resetTime"),GroupName=groupName??""};
        string value;
        if(decimal.TryParse(Text(b,"remainingFraction"),NumberStyles.Float,CultureInfo.InvariantCulture,out fraction) && fraction>=0 && fraction<=1)
        {
            decimal percent=100*fraction;
            entry.Fraction=fraction;
            entry.Remaining=percent;
            if(percent>0 && percent<0.01m)value="<0.01%";
            else if(percent<100 && percent>99.99m)value=">99.99%";
            else value=percent.ToString("0.##",CultureInfo.InvariantCulture)+"%";
        }
        else if(decimal.TryParse(Text(b,"remainingAmount"),NumberStyles.Float,CultureInfo.InvariantCulture,out amount) && amount>=0)
        {
            entry.Remaining=amount;
            value=amount.ToString("G29",CultureInfo.InvariantCulture);
        }
        else return false;
        entry.Value=value;
        result.Add(entry);
        return true;
    }
    internal static bool TryReset(string raw,out DateTimeOffset reset){
        return DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out reset);
    }
    static bool HiddenModel(IDictionary<string,object> row,string idKey){
        string id=Text(row,idKey);
        string names=Text(row,"displayName")+" "+id+" "+Text(row,"modelId");
        return names.IndexOf("claude",StringComparison.OrdinalIgnoreCase)>=0 ||
               names.IndexOf("gpt",StringComparison.OrdinalIgnoreCase)>=0 ||
               id.StartsWith("3p-",StringComparison.OrdinalIgnoreCase);
    }
    static Tuple<string,string> BucketKey(IDictionary<string,object> bucket){
        string id=Text(bucket,"bucketId");
        string name=Text(bucket,"displayName");
        if(id=="" && name=="")return null;
        return Tuple.Create(id!=""?"id:"+id:"name:"+name,Text(bucket,"window"));
    }
    internal static bool IsThirdPartyBucket(string groupName,string id,string label){
        string combined=(groupName??"")+" "+(id??"")+" "+(label??"");
        return combined.IndexOf("claude",StringComparison.OrdinalIgnoreCase)>=0 ||
               combined.IndexOf("gpt",StringComparison.OrdinalIgnoreCase)>=0 ||
               (id!=null && id.StartsWith("3p-",StringComparison.OrdinalIgnoreCase));
    }
    internal static string FriendlyBucketLabel(Period period,string groupName,string id,string fallback){
        string baseLabel=period==Period.FiveHours?"五小时额度":period==Period.Weekly?"每周额度":(string.IsNullOrWhiteSpace(fallback)?"套餐额度":fallback);
        if(IsThirdPartyBucket(groupName,id,fallback)){
            if(period==Period.FiveHours)return "Claude/GPT 五小时";
            if(period==Period.Weekly)return "Claude/GPT 每周";
        }
        return baseLabel;
    }
    internal static List<Group> Groups(string json) { return Groups(json,false); }
    internal static List<Group> Groups(string json,bool includeAllModels) {
        var root=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
        var data=Get(root,"response") as IDictionary<string,object>;
        var groups=new List<Group>();
        var groupedBuckets=new HashSet<Tuple<string,string>>();
        foreach(var g in Rows(data,"groups")){
            var group=new Group{Name=Text(g,"displayName")};
            bool hidden=!includeAllModels && HiddenModel(g,"groupId");
            foreach(var b in Rows(g,"buckets")){
                bool hideBucket=!includeAllModels && HiddenModel(b,"bucketId");
                if(hidden || hideBucket || object.Equals(Get(b,"disabled"),true) || AddBucket(group.Entries,b,group.Name)){
                    var key=BucketKey(b);
                    if(key!=null)groupedBuckets.Add(key);
                }
            }
            if(group.Entries.Count>0)groups.Add(group);
        }
        var other=new Group();
        foreach(var b in Rows(data,"buckets")){
            var key=BucketKey(b);
            if(groupedBuckets.Contains(key) || (!includeAllModels && HiddenModel(b,"bucketId")))continue;
            if(AddBucket(other.Entries,b,"") && key!=null)groupedBuckets.Add(key);
        }
        if(other.Entries.Count>0)groups.Add(other);
        return groups;
    }
    static string ReadBody(WebResponse response) {
        const int maxChars=256*1024;
        using(var reader=new StreamReader(response.GetResponseStream())){
            var text=new StringBuilder();
            var buffer=new char[4096];int n;
            while((n=reader.Read(buffer,0,buffer.Length))>0){
                if(text.Length+n>maxChars)throw new InvalidDataException("Quota response too large");
                text.Append(buffer,0,n);
            }
            return text.ToString();
        }
    }
    static bool IsTimeoutException(Exception e) {
        for(var cur=e;cur!=null;cur=cur.InnerException){
            var sock=cur as System.Net.Sockets.SocketException;
            if(sock!=null && sock.SocketErrorCode==System.Net.Sockets.SocketError.TimedOut)return true;
            var web=cur as WebException;
            if(web!=null && (web.Status==WebExceptionStatus.Timeout || web.Status==WebExceptionStatus.RequestCanceled))return true;
        }
        return false;
    }
    static string Request(int port,string localAuth,int timeout,Func<string,string> parse) {
        var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+Endpoint);
        req.Method="POST";req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=false;
        // Send the small JSON body immediately, including on the first request to a new daemon port.
        req.ServicePoint.Expect100Continue=false;
        req.Timeout=timeout;req.ReadWriteTimeout=timeout+1000;req.ContentType="application/json";
        req.Headers["X-Codeium-Csrf-Token"]=localAuth;
        var body=Encoding.UTF8.GetBytes("{\"forceRefresh\":true}");req.ContentLength=body.Length;
        using(var deadline=new System.Threading.CancellationTokenSource(timeout))
        using(deadline.Token.Register(req.Abort))
        try{
            using(var stream=req.GetRequestStream())stream.Write(body,0,body.Length);
            using(var response=(HttpWebResponse)req.GetResponse()){
                if((int)response.StatusCode>=300)return "额度服务返回了意外的响应。";
                return parse(ReadBody(response));
            }
        }catch(WebException e){
            bool bodyTimedOut=false;
            using(var response=e.Response as HttpWebResponse){
                if(response!=null){
                    string error="";
                    try{error=ReadBody(response);}
                    catch(IOException ioe){bodyTimedOut=IsTimeoutException(ioe);}
                    catch(WebException we){bodyTimedOut=IsTimeoutException(we);}
                    catch(ObjectDisposedException){bodyTimedOut=deadline.IsCancellationRequested;}
                    catch(InvalidDataException){}
                    if(bodyTimedOut || deadline.IsCancellationRequested){try{req.Abort();}catch(Exception){}}
                    if(error.IndexOf("not currently available in your location",StringComparison.OrdinalIgnoreCase)>=0)
                        return "当前账户所在地区暂不支持额度查询。";
                    if(response.StatusCode==HttpStatusCode.Forbidden || error.IndexOf("PERMISSION_DENIED",StringComparison.OrdinalIgnoreCase)>=0)
                        return "当前账户没有查询套餐额度的权限。";
                    if(response.StatusCode==HttpStatusCode.Unauthorized)return "当前会话尚未获得额度查询授权。";
                }
            }
            if(bodyTimedOut || deadline.IsCancellationRequested || e.Status==WebExceptionStatus.Timeout || e.Status==WebExceptionStatus.RequestCanceled)
                return "额度查询超时。";
            return "后台额度服务暂时不可用。";
        }catch(IOException ioe){
            if(deadline.IsCancellationRequested || IsTimeoutException(ioe))return "额度查询超时。";
            return "后台额度服务暂时不可用。";
        }catch(ObjectDisposedException){
            if(deadline.IsCancellationRequested)return "额度查询超时。";
            return "后台额度服务暂时不可用。";
        }
    }
    internal static Balance Read(IntPtr window) { return Read(window,false); }
    internal static Balance Read(IntPtr window,bool includeAllModels) {
        var balance=new Balance();
        balance.Error=Read(window,8000,json=>{
            balance.Groups=Groups(json,includeAllModels);
            return balance.Groups.Count==0?"服务未返回可显示的套餐额度。":null;
        });
        return balance;
    }
    internal static string Read(IntPtr window,int timeout,Func<string,string> parse) {
        int pid;GetWindowThreadProcessId(window,out pid);
        if(pid<=0)return "未找到反重力主窗口。";
        string expected;int session;
        try{
            using(var host=Process.GetProcessById(pid)){
                if(!host.ProcessName.Equals("Antigravity",StringComparison.OrdinalIgnoreCase))return "未找到反重力主窗口。";
                session=host.SessionId;
            }
            string exe;bool denied;
            if(!TryGetProcessPath(pid,out exe,out denied))
                return denied?"无法读取反重力进程信息。":"未找到反重力主窗口。";
            string dir=string.IsNullOrEmpty(exe)?null:Path.GetDirectoryName(exe);
            if(string.IsNullOrEmpty(dir))return "未找到反重力主窗口。";
            expected=Path.Combine(dir,@"resources\bin\language_server.exe");
        }catch(ArgumentException){return "未找到反重力主窗口。";}
        catch(InvalidOperationException){return "未找到反重力主窗口。";}
        catch(System.ComponentModel.Win32Exception){return "无法读取反重力进程信息。";}
        catch(UnauthorizedAccessException){return "无法读取反重力进程信息。";}
        return ReadFromServer(expected,session,timeout,(json,serverPid)=>parse(json));
    }
    static bool TryFindSessionServer(int session,out string expected,out int activePort,out int activeServer,out string auth,out string error) {
        expected=null;activePort=0;activeServer=0;auth=null;error=null;
        foreach(var host in Process.GetProcessesByName("Antigravity"))using(host){
            try{
                if(host.SessionId!=session)continue;
                string exe;bool denied;
                if(!TryGetProcessPath(host.Id,out exe,out denied) || string.IsNullOrEmpty(exe))continue;
                string dir=Path.GetDirectoryName(exe);
                if(string.IsNullOrEmpty(dir))continue;
                string candidate=Path.Combine(dir,@"resources\bin\language_server.exe");
                if(expected!=null && !string.Equals(expected,candidate,StringComparison.OrdinalIgnoreCase)){
                    error="检测到多个反重力实例，无法确认当前账户。";return false;
                }
                expected=candidate;
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}catch(UnauthorizedAccessException){}
        }
        if(expected==null){error="未找到反重力主窗口。";return false;}
        return TryFindServer(expected,session,out activePort,out activeServer,out auth,out error);
    }
    static bool TryFindServer(string expected,int session,out int activePort,out int activeServer,out string auth,out string error) {
        activePort=0;activeServer=0;auth=null;error=null;
        string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".gemini\antigravity\daemon");
        if(!Directory.Exists(directory)){error="未找到反重力后台服务。";return false;}
        var liveServers=new HashSet<int>();
        foreach(var p in Process.GetProcessesByName("language_server"))using(p){
            try{
                string exe;bool denied;
                if(p.SessionId==session && TryGetProcessPath(p.Id,out exe,out denied) &&
                    string.Equals(exe,expected,StringComparison.OrdinalIgnoreCase))
                    liveServers.Add(p.Id);
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}catch(UnauthorizedAccessException){}
        }
        if(liveServers.Count==0){error="未找到当前反重力的后台额度服务。";return false;}
        var json=new JavaScriptSerializer();
        IEnumerable<string> hubFiles;
        try{hubFiles=Directory.EnumerateFiles(directory,"hub_*.json");}
        catch(IOException){error="未找到当前反重力的后台额度服务。";return false;}
        catch(UnauthorizedAccessException){error="未找到当前反重力的后台额度服务。";return false;}
        try{
            foreach(string f in hubFiles){
                try{
                    string hubText;
                    using(var fs=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using(var sr=new StreamReader(fs,Encoding.UTF8))
                        hubText=sr.ReadToEnd();
                    var h=json.Deserialize<Dictionary<string,object>>(hubText);
                    int server,port;
                    if(!int.TryParse(Text(h,"pid"),out server)||!liveServers.Contains(server)||
                       !int.TryParse(Text(h,"httpPort"),out port)||port<=0||port>65535||!OwnsPort(server,port))continue;
                    string ticket=Text(h,"csrfToken");if(string.IsNullOrWhiteSpace(ticket))continue;
                    if(activePort!=0 && (activePort!=port || activeServer!=server)){
                        error="检测到多个反重力实例，无法确认当前账户。";return false;
                    }
                    activePort=port;activeServer=server;auth=ticket;
                }catch(ArgumentException){}catch(IOException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}catch(UnauthorizedAccessException){}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        if(activePort==0){error="未找到当前反重力的后台额度服务。";return false;}
        return true;
    }
    internal static int FindActiveServerPid(int session) {
        int found=0;
        foreach(var p in Process.GetProcessesByName("language_server"))using(p){
            try{
                if(p.SessionId!=session)continue;
                if(found!=0)return 0;
                found=p.Id;
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}catch(UnauthorizedAccessException){}
        }
        return found;
    }
    internal static ConversationInfo ParseConversationInfo(string json,Guid conversationId){
        var info=new ConversationInfo();
        if(string.IsNullOrWhiteSpace(json))return info;
        try{
            var root=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
            var conv=Get(root,"conversation") as IDictionary<string,object>;
            var state=Get(root,"state") as IDictionary<string,object>;
            if(state==null && conv!=null)state=Get(conv,"state") as IDictionary<string,object>;
            string run=Text(state,"runState");
            if(!string.IsNullOrWhiteSpace(run)){
                if(run.Equals("RUN_STATE_RUNNING",StringComparison.OrdinalIgnoreCase))info.RunState=ConversationRunState.Running;
                else if(run.Equals("RUN_STATE_IDLE",StringComparison.OrdinalIgnoreCase))info.RunState=ConversationRunState.Idle;
                else if(run.Equals("RUN_STATE_CANCELLING",StringComparison.OrdinalIgnoreCase) ||
                        run.Equals("RUN_STATE_CANCELLED",StringComparison.OrdinalIgnoreCase) ||
                        run.Equals("RUN_STATE_CANCELED",StringComparison.OrdinalIgnoreCase))
                    info.RunState=ConversationRunState.CanceledOrMissing;
            }
            var metadata=Get(root,"metadata") as IDictionary<string,object>;
            if(metadata==null && conv!=null)metadata=Get(conv,"metadata") as IDictionary<string,object>;
            if(metadata!=null){
                string parentRaw=Text(metadata,"parentConversationId");
                string rootRaw=Text(metadata,"rootConversationId");
                Guid parsedParent=Guid.Empty,parsedRoot=Guid.Empty;
                bool hasParentGuid=!string.IsNullOrWhiteSpace(parentRaw) && Guid.TryParse(parentRaw,out parsedParent);
                bool hasValidParent=(hasParentGuid && parsedParent!=Guid.Empty && parsedParent!=conversationId) ||
                    (!hasParentGuid && !string.IsNullOrWhiteSpace(parentRaw));
                if(!string.IsNullOrWhiteSpace(rootRaw))Guid.TryParse(rootRaw,out parsedRoot);
                if(parsedRoot==Guid.Empty && hasParentGuid && parsedParent!=Guid.Empty)parsedRoot=parsedParent;
                info.RootConversationId=parsedRoot;
                if(hasValidParent ||
                   (parsedRoot!=Guid.Empty && conversationId!=Guid.Empty && parsedRoot!=conversationId)){
                    info.IsSubagent=true;
                }
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}
        return info;
    }
    internal static ConversationRunState ParseConversationRunState(string json){
        return ParseConversationInfo(json,Guid.Empty).RunState;
    }
    static bool TryGetCachedServer(int session,bool allowCache,out int port,out int server,out string auth,out bool fromCache){
        port=0;server=0;auth=null;fromCache=false;
        if(allowCache){
            lock(EndpointCacheLock){
                if(cachedSession==session && cachedPort>0 && !string.IsNullOrEmpty(cachedAuth) &&
                   DateTime.UtcNow-cachedAtUtc<TimeSpan.FromSeconds(20)){
                    port=cachedPort;server=cachedServerPid;auth=cachedAuth;fromCache=true;
                    return true;
                }
            }
        }
        string expected,error;
        if(!TryFindSessionServer(session,out expected,out port,out server,out auth,out error))return false;
        lock(EndpointCacheLock){
            cachedSession=session;cachedPort=port;cachedServerPid=server;cachedAuth=auth;cachedAtUtc=DateTime.UtcNow;
        }
        return true;
    }
    static void ClearServerCache(){
        lock(EndpointCacheLock){cachedPort=0;cachedAuth=null;cachedAtUtc=DateTime.MinValue;}
    }
    internal static ConversationInfo QueryConversationInfo(int session,Guid conversationId,int timeout=800){
        for(int attempt=0;attempt<2;attempt++){
            int port,server;string auth;bool fromCache;
            if(!TryGetCachedServer(session,attempt==0,out port,out server,out auth,out fromCache))return new ConversationInfo();
            var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+GetConversationEndpoint);
            req.Method="POST";req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=false;
            req.ServicePoint.Expect100Continue=false;
            req.Timeout=timeout;req.ReadWriteTimeout=timeout+1000;req.ContentType="application/json";
            req.Headers["Connect-Protocol-Version"]="1";
            req.Headers["x-antigravity-csrf-token"]=auth;
            var body=Encoding.UTF8.GetBytes("{\"conversationId\":\""+conversationId.ToString("D")+"\"}");
            req.ContentLength=body.Length;
            using(var deadline=new System.Threading.CancellationTokenSource(timeout))
            using(deadline.Token.Register(req.Abort))
            try{
                using(var stream=req.GetRequestStream())stream.Write(body,0,body.Length);
                using(var response=(HttpWebResponse)req.GetResponse()){
                    if((int)response.StatusCode>=300)return new ConversationInfo();
                    return ParseConversationInfo(ReadBody(response),conversationId);
                }
            }catch(WebException e){
                using(var response=e.Response as HttpWebResponse){
                    if(response!=null){
                        if(response.StatusCode==HttpStatusCode.NotFound)return new ConversationInfo{RunState=ConversationRunState.CanceledOrMissing};
                        if(response.StatusCode==HttpStatusCode.Unauthorized || response.StatusCode==HttpStatusCode.Forbidden){
                            ClearServerCache();
                            if(attempt==0 && fromCache)continue;
                            return new ConversationInfo();
                        }
                        return new ConversationInfo();
                    }
                }
                ClearServerCache();
                if(attempt==0 && fromCache)continue;
                return new ConversationInfo();
            }catch(InvalidDataException){
                return new ConversationInfo();
            }catch(ArgumentException){
                return new ConversationInfo();
            }catch(InvalidOperationException){
                return new ConversationInfo();
            }catch(Exception){
                ClearServerCache();
                return new ConversationInfo();
            }
        }
        return new ConversationInfo();
    }
    internal static ConversationRunState QueryConversationState(int session,Guid conversationId,int timeout=800){
        return QueryConversationInfo(session,conversationId,timeout).RunState;
    }
    internal static string ReadForSession(int session,int timeout,Func<string,int,string> parse) {
        string expected,auth,error;int port,server;
        if(!TryFindSessionServer(session,out expected,out port,out server,out auth,out error))return error;
        return Request(port,auth,timeout,json=>parse(json,server));
    }
    static string ReadFromServer(string expected,int session,int timeout,Func<string,int,string> parse) {
        string auth,error;int port,server;
        if(!TryFindServer(expected,session,out port,out server,out auth,out error))return error;
        return Request(port,auth,timeout,json=>parse(json,server));
    }
}
