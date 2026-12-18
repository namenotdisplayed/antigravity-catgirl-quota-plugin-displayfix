using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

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

    internal static AlertSettings Load(string path){
        var settings=new AlertSettings();
        if(string.IsNullOrEmpty(path) || !File.Exists(path))return settings;
        try{
            foreach(string raw in File.ReadAllLines(path)){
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
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return settings;
    }

    internal void Save(string path){
        if(string.IsNullOrEmpty(path))return;
        string content=string.Format("refillToast={0}\r\nweeklyResetAlert={1}\r\napprovalAlert={2}\r\nworkingPulse={3}\r\nshowAllModels={4}\r\nminiPeek={5}\r\nmultiSession={6}\r\nsoftwareRender={7}\r\nmicroAnim={8}\r\n",
            RefillToast?1:0,WeeklyResetAlert?1:0,ApprovalAlert?1:0,WorkingPulse?1:0,ShowAllModels?1:0,MiniPeek?1:0,MultiSession?1:0,SoftwareRender?1:0,MicroAnim?1:0);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try{
                File.WriteAllText(tmp,content);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }catch(IOException){}catch(UnauthorizedAccessException){}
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
    static readonly object ActiveToastsLock=new object();
    static readonly List<ToastNotification> ActiveToasts=new List<ToastNotification>();
    static string registeredIcon;

    internal static string[] CandidateAppIds(int osBuild){
        // Windows 10 (<22000) silently drops unpackaged toasts for custom HKCU AUMIDs without a
        // Start Menu shortcut and does not throw; prefer Antigravity's installed AUMID first there.
        return osBuild>0 && osBuild<22000
            ?new[]{FallbackAppId,AppId}
            :new[]{AppId,FallbackAppId};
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
            if(registeredIcon!=null && string.Equals(registeredIcon,resolved??"",StringComparison.OrdinalIgnoreCase))return;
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
    }

    internal static void ShowToastAsync(string title,string body,string iconPath=null,bool silent=false,string tag=null,Action onActivated=null,Action onFallback=null){
        if(string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))return;
        var sink=TestToastSink;
        if(sink!=null){
            sink(title??"",body??"",silent,tag??"");
            return;
        }
        ThreadPool.QueueUserWorkItem(_=>ShowToastInternal(title,body,iconPath,silent,tag,onActivated,onFallback));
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
        string[] appIds=CandidateAppIds(OsBuild);
        return DispatchWithFallback(appIds,(appId,onAsyncFailed)=>{
            if(string.Equals(appId,AppId,StringComparison.OrdinalIgnoreCase))EnsureRegistered(iconPath);
            ToastNotification addedToast=null;
            try{
                var doc=new XmlDocument();
                doc.LoadXml(xml);
                var toast=new ToastNotification(doc);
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
                    if(ActiveToasts.Count>=8)ActiveToasts.RemoveAt(0);
                    ActiveToasts.Add(toast);
                    addedToast=toast;
                }
                ToastNotificationManager.CreateToastNotifier(appId).Show(toast);
                return true;
            }catch(Exception){
                if(addedToast!=null){
                    lock(ActiveToastsLock){ActiveToasts.Remove(addedToast);}
                }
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
