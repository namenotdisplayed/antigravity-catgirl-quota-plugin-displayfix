using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;

internal enum ChimeKind { Approval, Refill, Mascot, WeeklyReset }

internal sealed class AlertSettings {
    internal static readonly string DefaultPath=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QuotaBuddy","alerts.txt");
    internal bool RefillToast=true;
    internal bool WeeklyResetAlert=true;
    internal bool ApprovalAlert=true;
    internal bool WorkingPulse=true;
    internal bool ShowAllModels=false;
    internal bool MiniPeek=false;
    internal bool MultiSession=true;
    internal bool SoftwareRender=false;
    internal bool MicroAnim=true;
    internal bool CrawlerMode=false;
    internal bool PatrolLoop=false;

    internal static AlertSettings Load(string path){
        var settings=new AlertSettings();
        if(string.IsNullOrEmpty(path) || !File.Exists(path))return settings;
        try{
            string text;
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var sr=new StreamReader(fs,System.Text.Encoding.UTF8))
                text=sr.ReadToEnd();
            foreach(string raw in text.Split(new[]{"\r\n","\n","\r"},StringSplitOptions.None)){
                int eq=raw.IndexOf('=');
                if(eq<=0)continue;
                string key=raw.Substring(0,eq).Trim();
                string val=raw.Substring(eq+1).Trim();
                bool enabled=val!="0" && !val.Equals("false",StringComparison.OrdinalIgnoreCase);
                if(key.Equals("refillToast",StringComparison.OrdinalIgnoreCase))settings.RefillToast=enabled;
                else if(key.Equals("weeklyResetAlert",StringComparison.OrdinalIgnoreCase))settings.WeeklyResetAlert=enabled;
                else if(key.Equals("approvalAlert",StringComparison.OrdinalIgnoreCase))settings.ApprovalAlert=enabled;
                else if(key.Equals("workingPulse",StringComparison.OrdinalIgnoreCase))settings.WorkingPulse=enabled;
                else if(key.Equals("showAllModels",StringComparison.OrdinalIgnoreCase))settings.ShowAllModels=enabled;
                else if(key.Equals("miniPeek",StringComparison.OrdinalIgnoreCase))settings.MiniPeek=enabled;
                else if(key.Equals("multiSession",StringComparison.OrdinalIgnoreCase))settings.MultiSession=enabled;
                else if(key.Equals("softwareRender",StringComparison.OrdinalIgnoreCase))settings.SoftwareRender=enabled;
                else if(key.Equals("microAnim",StringComparison.OrdinalIgnoreCase))settings.MicroAnim=enabled;
                else if(key.Equals("crawlerMode",StringComparison.OrdinalIgnoreCase))settings.CrawlerMode=enabled;
                else if(key.Equals("patrolLoop",StringComparison.OrdinalIgnoreCase))settings.PatrolLoop=enabled;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return settings;
    }

    internal void Save(string path){
        if(string.IsNullOrEmpty(path))return;
        string content=string.Format("refillToast={0}\r\nweeklyResetAlert={1}\r\napprovalAlert={2}\r\nworkingPulse={3}\r\nshowAllModels={4}\r\nminiPeek={5}\r\nmultiSession={6}\r\nsoftwareRender={7}\r\nmicroAnim={8}\r\ncrawlerMode={9}\r\npatrolLoop={10}\r\n",
            RefillToast?1:0,WeeklyResetAlert?1:0,ApprovalAlert?1:0,WorkingPulse?1:0,ShowAllModels?1:0,MiniPeek?1:0,MultiSession?1:0,SoftwareRender?1:0,MicroAnim?1:0,CrawlerMode?1:0,PatrolLoop?1:0);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            string dir=Path.GetDirectoryName(path);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            try{
                File.WriteAllText(tmp,content);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
    }
}

internal static class DesktopAlert {
    internal const string AppId="AntigravityCatgirl.QuotaBuddy";
    internal const string FallbackAppId="electron.app.Antigravity";
    static readonly int OsBuild=Environment.OSVersion.Version.Build;
    static readonly object ChimeCacheLock=new object();
    static readonly object ChimePlayLock=new object();
    static readonly Dictionary<ChimeKind,byte[]> ChimeCache=new Dictionary<ChimeKind,byte[]>();
    static readonly object RegLock=new object();
    static readonly object HostShortcutLock=new object();
    static bool hostShortcutChecked;
    static string cachedHostAppId;
    static string registeredIcon;
    static bool shortcutEnsured;

    internal static string DefaultStartMenuShortcutPath {
        get {
            string appData=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if(string.IsNullOrEmpty(appData))return null;
            return Path.Combine(appData,@"Microsoft\Windows\Start Menu\Programs\反重力猫猫插件.lnk");
        }
    }

    internal static string[] CandidateAppIds(int osBuild){
        // Windows 10 (<22000) silently drops unpackaged toasts for custom HKCU AUMIDs without a
        // Start Menu shortcut and does not throw; prefer Antigravity's installed AUMID first there.
        return osBuild>0 && osBuild<22000
            ?new[]{FallbackAppId,AppId}
            :new[]{AppId,FallbackAppId};
    }

    internal static string[] ResolveCandidateAppIds(int osBuild,string discoveredHostAppId){
        if(osBuild<=0 || osBuild>=22000)return new[]{AppId,FallbackAppId};
        if(!string.IsNullOrWhiteSpace(discoveredHostAppId)){
            string hostId=discoveredHostAppId.Trim();
            if(string.Equals(hostId,FallbackAppId,StringComparison.OrdinalIgnoreCase))
                return new[]{FallbackAppId,AppId};
            return new[]{hostId,AppId,FallbackAppId};
        }
        // On Windows 10 without an Antigravity Start Menu shortcut (portable install or removed shortcut),
        // prefer our own AppId backed by an on-demand Start Menu .lnk so Win10 never silently drops toasts.
        return new[]{AppId,FallbackAppId};
    }

    [ComImport,Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLinkCom {}

    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,int cchMaxPath,IntPtr pfd,uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName,int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir,int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs,int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out ushort pwHotkey);
        void SetHotkey(ushort wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,int cchIconPath,out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath,int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel,uint dwReserved);
        void Resolve(IntPtr hwnd,uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [StructLayout(LayoutKind.Sequential,Pack=4)]
    struct PropertyKey {
        public Guid FmtId;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Explicit)]
    struct PropVariant {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(2)] public ushort wReserved1;
        [FieldOffset(4)] public ushort wReserved2;
        [FieldOffset(6)] public ushort wReserved3;
        [FieldOffset(8)] public IntPtr ptrVal;
        [FieldOffset(8)] public uint ulVal;
        [FieldOffset(16)] public IntPtr pad;
    }

    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    interface IPropertyStore {
        void GetCount(out uint cProps);
        void GetAt(uint iProp,out PropertyKey pkey);
        void GetValue(ref PropertyKey key,out PropVariant pv);
        void SetValue(ref PropertyKey key,ref PropVariant pv);
        void Commit();
    }

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pvar);

    static readonly PropertyKey AppUserModelIdKey=new PropertyKey{
        FmtId=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Pid=5
    };
    static readonly PropertyKey StartPinOptionKey=new PropertyKey{
        FmtId=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Pid=12
    };

    internal static bool TryReadShortcutInfo(string shortcutPath,out string appId,out string targetPath){
        appId=null;targetPath=null;
        if(string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))return false;
        object comObj=null;
        try{
            comObj=new ShellLinkCom();
            var link=(IShellLinkW)comObj;
            ((IPersistFile)comObj).Load(shortcutPath,0); // STGM_READ
            var pathBuf=new StringBuilder(512);
            try{link.GetPath(pathBuf,pathBuf.Capacity,IntPtr.Zero,0);targetPath=pathBuf.ToString();}catch(Exception){}
            var store=(IPropertyStore)comObj;
            var key=AppUserModelIdKey;
            PropVariant pv;
            store.GetValue(ref key,out pv);
            try{
                if(pv.vt==31 && pv.ptrVal!=IntPtr.Zero)appId=Marshal.PtrToStringUni(pv.ptrVal); // VT_LPWSTR
                else if(pv.vt==8 && pv.ptrVal!=IntPtr.Zero)appId=Marshal.PtrToStringBSTR(pv.ptrVal); // VT_BSTR
            }finally{
                PropVariantClear(ref pv);
            }
            return !string.IsNullOrWhiteSpace(appId);
        }catch(Exception){
            return false;
        }finally{
            if(comObj!=null){try{Marshal.FinalReleaseComObject(comObj);}catch(Exception){}}
        }
    }

    internal static bool EnsureStartMenuShortcut(string shortcutPath,string appId,string exePath){
        if(string.IsNullOrWhiteSpace(shortcutPath) || string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(exePath))return false;
        string fullExe;
        try{fullExe=Path.GetFullPath(exePath);}catch(Exception){return false;}
        if(!File.Exists(fullExe))return false;
        string existingId,existingTarget;
        if(TryReadShortcutInfo(shortcutPath,out existingId,out existingTarget) &&
           string.Equals(existingId,appId,StringComparison.OrdinalIgnoreCase) &&
           !string.IsNullOrWhiteSpace(existingTarget) &&
           string.Equals(existingTarget.Trim(),fullExe,StringComparison.OrdinalIgnoreCase)){
            return true;
        }
        object comObj=null;
        try{
            string dir=Path.GetDirectoryName(shortcutPath);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            comObj=new ShellLinkCom();
            var link=(IShellLinkW)comObj;
            link.SetPath(fullExe);
            string workDir=Path.GetDirectoryName(fullExe);
            if(!string.IsNullOrEmpty(workDir))link.SetWorkingDirectory(workDir);
            link.SetDescription("反重力猫猫插件");
            link.SetShowCmd(7); // SW_SHOWMINNOACTIVE
            link.SetIconLocation(fullExe,0);
            var store=(IPropertyStore)comObj;
            var idKey=AppUserModelIdKey;
            var idVal=new PropVariant{vt=31,ptrVal=Marshal.StringToCoTaskMemUni(appId)};
            try{store.SetValue(ref idKey,ref idVal);}finally{PropVariantClear(ref idVal);}
            var pinKey=StartPinOptionKey;
            var pinVal=new PropVariant{vt=19,ulVal=1}; // VT_UI4, APPUSERMODEL_STARTPINOPTION_NOPINONINSTALL
            try{store.SetValue(ref pinKey,ref pinVal);}finally{PropVariantClear(ref pinVal);}
            store.Commit();
            ((IPersistFile)comObj).Save(shortcutPath,true);
            return File.Exists(shortcutPath);
        }catch(Exception){
            return false;
        }finally{
            if(comObj!=null){try{Marshal.FinalReleaseComObject(comObj);}catch(Exception){}}
        }
    }

    static string DiscoverAntigravityStartMenuAppId(){
        lock(HostShortcutLock){
            if(hostShortcutChecked)return cachedHostAppId;
            hostShortcutChecked=true;
            try{
                var roots=new List<string>();
                string userPrograms=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string commonPrograms=Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                if(!string.IsNullOrEmpty(userPrograms))roots.Add(userPrograms);
                if(!string.IsNullOrEmpty(commonPrograms) && !string.Equals(commonPrograms,userPrograms,StringComparison.OrdinalIgnoreCase))roots.Add(commonPrograms);
                foreach(string root in roots){
                    if(!Directory.Exists(root))continue;
                    var dirs=new List<string>{root};
                    string directAg=Path.Combine(root,"Antigravity");
                    if(Directory.Exists(directAg))dirs.Add(directAg);
                    try{
                        foreach(string sub in Directory.EnumerateDirectories(root)){
                            if(string.Equals(sub,directAg,StringComparison.OrdinalIgnoreCase))continue;
                            dirs.Add(sub);
                            if(dirs.Count>=256)break;
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                    foreach(string dir in dirs){
                        try{
                            foreach(string lnk in Directory.EnumerateFiles(dir,"*Antigravity*.lnk")){
                                string foundId,foundTarget;
                                if(TryReadShortcutInfo(lnk,out foundId,out foundTarget)){
                                    cachedHostAppId=foundId.Trim();
                                    return cachedHostAppId;
                                }
                            }
                        }catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }
            }catch(Exception){}
            return null;
        }
    }

    static string ResolveCurrentExePath(){
        try{
            string loc=Assembly.GetExecutingAssembly().Location;
            if(!string.IsNullOrEmpty(loc) && File.Exists(loc))return loc;
        }catch(Exception){}
        try{
            using(var self=System.Diagnostics.Process.GetCurrentProcess()){
                string p;bool denied;
                if(Quota.TryGetProcessPath(self.Id,out p,out denied) && !string.IsNullOrEmpty(p))return p;
            }
        }catch(Exception){}
        return null;
    }

    // Isolated in a nested type with NoInlining so WinRT metadata (Windows.UI.Notifications /
    // Windows.Data.Xml.Dom) is never touched when calling pure-Win32 APIs like PlayChime,
    // and missing WinRT components on stripped Server/LTSC editions degrade cleanly without crashing.
    static class WinRtToastBridge {
        static readonly object ActiveToastsLock=new object();
        static readonly List<Windows.UI.Notifications.ToastNotification> ActiveToasts=
            new List<Windows.UI.Notifications.ToastNotification>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TrySend(string appId,string xml,string tag,Action onActivated,Action onAsyncFailed){
            Windows.UI.Notifications.ToastNotification addedToast=null;
            try{
                var doc=new Windows.Data.Xml.Dom.XmlDocument();
                doc.LoadXml(xml);
                var toast=new Windows.UI.Notifications.ToastNotification(doc);
                if(!string.IsNullOrWhiteSpace(tag)){
                    toast.Tag=tag.Length<=16?tag:tag.Substring(0,16);
                    toast.Group="QuotaBuddy";
                }
                Action release=()=>{
                    lock(ActiveToastsLock){ActiveToasts.Remove(toast);}
                };
                if(onActivated!=null){
                    toast.Activated+=(sender,args)=>{
                        release();
                        try{onActivated();}catch(Exception){}
                    };
                }else{
                    toast.Activated+=(sender,args)=>release();
                }
                toast.Dismissed+=(sender,args)=>release();
                toast.Failed+=(sender,args)=>{
                    release();
                    onAsyncFailed();
                };
                lock(ActiveToastsLock){
                    if(ActiveToasts.Count>=8){
                        int victim=0;
                        if(!string.IsNullOrEmpty(tag)){
                            for(int k=0;k<ActiveToasts.Count;k++){
                                if(string.Equals(ActiveToasts[k].Tag,tag,StringComparison.OrdinalIgnoreCase)){victim=k;break;}
                            }
                        }
                        ActiveToasts.RemoveAt(victim);
                    }
                    ActiveToasts.Add(toast);
                    addedToast=toast;
                }
                Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(appId).Show(toast);
                return true;
            }catch(Exception){
                if(addedToast!=null){
                    lock(ActiveToastsLock){ActiveToasts.Remove(addedToast);}
                }
                return false;
            }
        }
    }

    internal static bool DispatchWithFallback(string[] appIds,Func<string,Action,bool> trySend,Action onFallback,bool asyncRetryOnThreadPool=false){
        int fallbackFired=0;
        Action fireFallback=()=>{
            if(Interlocked.Exchange(ref fallbackFired,1)==0 && onFallback!=null){
                try{onFallback();}catch(Exception){}
            }
        };
        if(appIds==null || appIds.Length==0 || trySend==null){
            fireFallback();
            return false;
        }
        Func<int,bool> sendFrom=null;
        sendFrom=index=>{
            for(int i=index;i<appIds.Length;i++){
                int nextIndex=i+1;
                int failedOnce=0;
                int state=0; // 0 = in-flight, 1 = accepted, -1 = failed-before-return
                Action onAsyncFailed=()=>{
                    if(Interlocked.Exchange(ref failedOnce,1)!=0)return;
                    if(Interlocked.CompareExchange(ref state,-1,0)==0)return;
                    Action next=()=>{
                        if(nextIndex<appIds.Length)sendFrom(nextIndex);
                        else fireFallback();
                    };
                    if(asyncRetryOnThreadPool)ThreadPool.QueueUserWorkItem(_=>next());
                    else next();
                };
                bool accepted=false;
                try{accepted=trySend(appIds[i],onAsyncFailed);}catch(Exception){}
                if(!accepted)continue;
                if(Interlocked.CompareExchange(ref state,1,0)==0)return true;
            }
            fireFallback();
            return false;
        };
        return sendFrom(0);
    }

    // Unit tests can install sinks so assertions verify alerts without popping real desktop toasts or audio.
    internal static Action<string,string,bool,string> TestToastSink { get; set; }
    internal static Action<ChimeKind> TestChimeSink { get; set; }

    static string EscapeXml(string value){
        if(string.IsNullOrEmpty(value))return "";
        var cleaned=new StringBuilder(value.Length);
        for(int i=0;i<value.Length;i++){
            char ch=value[i];
            if(char.IsHighSurrogate(ch)){
                if(i+1<value.Length && char.IsLowSurrogate(value[i+1])){
                    cleaned.Append(ch).Append(value[++i]);
                }
                continue;
            }
            if(char.IsLowSurrogate(ch) || ch==0xFFFE || ch==0xFFFF)continue;
            if(ch>=0x20 || ch=='\t' || ch=='\n' || ch=='\r')cleaned.Append(ch);
        }
        return SecurityElement.Escape(cleaned.ToString())??"";
    }

    internal static string BuildToastXml(string title,string body,string iconPath,bool silent){
        var sb=new StringBuilder();
        sb.Append("<toast><visual><binding template=\"ToastGeneric\">");
        sb.Append("<text>").Append(EscapeXml(title??"")).Append("</text>");
        if(!string.IsNullOrWhiteSpace(body))
            sb.Append("<text>").Append(EscapeXml(body)).Append("</text>");
        if(!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath)){
            try{
                string uri=new Uri(Path.GetFullPath(iconPath)).AbsoluteUri;
                sb.Append("<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"")
                  .Append(EscapeXml(uri)).Append("\"/>");
            }catch(UriFormatException){}catch(ArgumentException){}
        }
        sb.Append("</binding></visual>");
        if(silent)sb.Append("<audio silent=\"true\"/>");
        sb.Append("</toast>");
        return sb.ToString();
    }

    static void EnsureRegistered(string iconPath){
        string resolved=null;
        if(!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath)){
            try{resolved=Path.GetFullPath(iconPath);}catch(ArgumentException){}
        }
        lock(RegLock){
            bool needReg=registeredIcon==null || !string.Equals(registeredIcon,resolved??"",StringComparison.OrdinalIgnoreCase);
            if(needReg){
                try{
                    using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\"+AppId)){
                        if(key!=null){
                            key.SetValue("DisplayName","反重力猫猫插件",RegistryValueKind.String);
                            key.SetValue("IconBackgroundColor","0",RegistryValueKind.String);
                            key.SetValue("ShowInSettings",1,RegistryValueKind.DWord);
                            if(resolved!=null)key.SetValue("IconUri",resolved,RegistryValueKind.String);
                        }
                    }
                    registeredIcon=resolved??"";
                }catch(Exception){}
            }
            if(OsBuild>0 && OsBuild<22000 && !shortcutEnsured){
                if(EnsureStartMenuShortcut(DefaultStartMenuShortcutPath,AppId,ResolveCurrentExePath()))
                    shortcutEnsured=true;
            }
        }
    }

    internal static void ShowToastAsync(string title,string body,string iconPath=null,bool silent=false,string tag=null,Action onActivated=null,Action onFallback=null){
        if(string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))return;
        var sink=TestToastSink;
        if(sink!=null){
            sink(title??"",body??"",silent,tag??"");
            return;
        }
        int fallbackFired=0;
        Action safeFallback=onFallback==null?(Action)null:()=>{
            if(Interlocked.Exchange(ref fallbackFired,1)==0){
                try{onFallback();}catch(Exception){}
            }
        };
        ThreadPool.QueueUserWorkItem(_=>{
            try{
                ShowToastInternal(title,body,iconPath,silent,tag,onActivated,safeFallback);
            }catch(Exception ex){
                ErrorLog.Write("DesktopAlert",ex);
                if(safeFallback!=null)safeFallback();
            }
        });
    }

    internal static bool ShowToast(string title,string body,string iconPath=null,bool silent=false,string tag=null,Action onActivated=null){
        return ShowToastInternal(title,body,iconPath,silent,tag,onActivated,null);
    }

    static bool ShowToastInternal(string title,string body,string iconPath,bool silent,string tag,Action onActivated,Action onFallback){
        if(string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))return false;
        var sink=TestToastSink;
        if(sink!=null){
            sink(title??"",body??"",silent,tag??"");
            return true;
        }
        string xml=BuildToastXml(title,body,iconPath,silent);
        string discoveredHostAppId=(OsBuild>0 && OsBuild<22000)?DiscoverAntigravityStartMenuAppId():null;
        string[] appIds=ResolveCandidateAppIds(OsBuild,discoveredHostAppId);
        return DispatchWithFallback(appIds,(appId,onAsyncFailed)=>{
            if(string.Equals(appId,AppId,StringComparison.OrdinalIgnoreCase))EnsureRegistered(iconPath);
            try{
                return WinRtToastBridge.TrySend(appId,xml,tag,onActivated,onAsyncFailed);
            }catch(Exception ex){
                ErrorLog.Write("DesktopAlert",ex);
                return false;
            }
        },onFallback,true);
    }

    internal static byte[] BuildChimeWav(ChimeKind kind){
        const int sampleRate=48000;
        const int channels=2;
        const int bitsPerSample=16;
        double[] freqs;
        int[] durationsMs;
        double gain;
        if(kind==ChimeKind.WeeklyReset){
            freqs=new[]{523.25,659.25,783.99,1046.50};
            durationsMs=new[]{65,65,75,230};
            gain=0.23;
        }else if(kind==ChimeKind.Refill){
            freqs=new[]{523.25,659.25,1046.50};
            durationsMs=new[]{75,75,210};
            gain=0.22;
        }else if(kind==ChimeKind.Mascot){
            freqs=new[]{659.25,783.99};
            durationsMs=new[]{65,125};
            gain=0.19;
        }else{
            freqs=new[]{587.33,880.00};
            durationsMs=new[]{95,170};
            gain=0.21;
        }
        int totalSamples=0;
        for(int i=0;i<durationsMs.Length;i++)totalSamples+=(sampleRate*durationsMs[i])/1000;
        int dataBytes=totalSamples*channels*(bitsPerSample/8);
        using(var ms=new MemoryStream(44+dataBytes))
        using(var bw=new BinaryWriter(ms,Encoding.ASCII)){
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36+dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)channels);
            bw.Write(sampleRate);
            bw.Write(sampleRate*channels*(bitsPerSample/8));
            bw.Write((short)(channels*(bitsPerSample/8)));
            bw.Write((short)bitsPerSample);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for(int n=0;n<freqs.Length;n++){
                int count=(sampleRate*durationsMs[n])/1000;
                double f=freqs[n];
                double attack=Math.Max(1.0,sampleRate*0.008);
                double decayRate=5.5/(durationsMs[n]/1000.0);
                for(int i=0;i<count;i++){
                    double t=(double)i/sampleRate;
                    double env=(i<attack?i/attack:1.0)*Math.Exp(-decayRate*t);
                    double wave=Math.Sin(2.0*Math.PI*f*t)*0.78+Math.Sin(2.0*Math.PI*f*2.0*t)*0.22;
                    short pcm=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,(int)Math.Round(wave*env*gain*32767.0)));
                    bw.Write(pcm);
                    bw.Write(pcm);
                }
            }
            bw.Flush();
            return ms.ToArray();
        }
    }

    internal static void PlayChime(ChimeKind kind){
        var sink=TestChimeSink;
        if(sink!=null){
            sink(kind);
            return;
        }
        byte[] wav;
        lock(ChimeCacheLock){
            if(!ChimeCache.TryGetValue(kind,out wav)){
                wav=BuildChimeWav(kind);
                ChimeCache[kind]=wav;
            }
        }
        ThreadPool.QueueUserWorkItem(_=>{
            lock(ChimePlayLock){
                try{
                    using(var stream=new MemoryStream(wav,false))
                    using(var player=new SoundPlayer(stream)){
                        player.PlaySync();
                    }
                }catch(Exception){}
            }
        });
    }
}
