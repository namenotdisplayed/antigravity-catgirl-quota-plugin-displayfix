using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal static class ErrorLog {
    internal const int MaxFileBytes=128*1024; // 128 KB active + 128 KB .1 backup = 256 KB hard cap
    internal const int MaxEntryChars=2048;
    internal const int MaxSummaryChars=512;
    static readonly Encoding Utf8NoBom=new UTF8Encoding(false);
    internal static readonly TimeSpan RepeatCooldown=TimeSpan.FromSeconds(60);
    internal static readonly string DefaultPath=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QuotaBuddy","error.log");
    static readonly string UserProfileDir=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)??"";
    static readonly Regex SecretPattern=new Regex(
        @"(?i)(Bearer\s+[A-Za-z0-9\-._~+/]+=*|(?:authorization|cookie)\s*[:=]\s*[^\r\n]+|""?csrf[_-]?token""?\s*[:=]\s*""?[^\s;,&""'}]+""?)",
        RegexOptions.Compiled);

    static readonly object Sync=new object();
    static readonly Dictionary<string,EntryThrottle> Throttles=new Dictionary<string,EntryThrottle>(StringComparer.Ordinal);
    static string activePath=DefaultPath;
    static string appVersion="0.8.5";
    static bool headerWritten;

    sealed class EntryThrottle {
        public DateTime LastUtc;
        public int Suppressed;
    }

    internal static string CurrentPath {
        get { lock(Sync) return activePath; }
    }

    internal static void Configure(string path,string version=null){
        lock(Sync){
            activePath=string.IsNullOrWhiteSpace(path)?DefaultPath:path;
            if(!string.IsNullOrWhiteSpace(version))appVersion=version;
            Throttles.Clear();
            headerWritten=false;
        }
    }

    internal static void Write(string source,Exception ex){
        if(ex==null)return;
        string summary=ex.GetType().Name+": "+ex.Message;
        string detail=ex.ToString();
        WriteInternal(source,summary,detail,DateTime.UtcNow,false);
    }

    internal static void Write(string source,string message){
        if(string.IsNullOrWhiteSpace(message))return;
        WriteInternal(source,message,null,DateTime.UtcNow,false);
    }

    internal static void WriteAt(string source,string message,string detail,DateTime utcNow,bool bypassCooldown=false){
        if(string.IsNullOrWhiteSpace(message))return;
        WriteInternal(source,message,detail,utcNow,bypassCooldown);
    }

    internal static string Sanitize(string text){
        if(string.IsNullOrEmpty(text))return "";
        string clean=SecretPattern.Replace(text,"[REDACTED]");
        if(!string.IsNullOrEmpty(UserProfileDir) && UserProfileDir.Length>3){
            clean=ReplaceIgnoreCase(clean,UserProfileDir,"%USERPROFILE%");
            string escaped=UserProfileDir.Replace("\\","\\\\");
            if(!string.Equals(escaped,UserProfileDir,StringComparison.Ordinal))
                clean=ReplaceIgnoreCase(clean,escaped,"%USERPROFILE%");
        }
        return clean;
    }

    static string ReplaceIgnoreCase(string input,string search,string replacement){
        int idx=input.IndexOf(search,StringComparison.OrdinalIgnoreCase);
        if(idx<0)return input;
        var sb=new StringBuilder(input.Length);
        int pos=0;
        while(idx>=0){
            sb.Append(input,pos,idx-pos);
            sb.Append(replacement);
            pos=idx+search.Length;
            idx=input.IndexOf(search,pos,StringComparison.OrdinalIgnoreCase);
        }
        sb.Append(input,pos,input.Length-pos);
        return sb.ToString();
    }

    static void WriteInternal(string source,string summary,string detail,DateTime utcNow,bool bypassCooldown){
        string tag=string.IsNullOrWhiteSpace(source)?"App":source.Trim();
        if(tag.Length>64)tag=tag.Substring(0,64);
        string cleanSummary=Sanitize(summary).Replace("\r"," ").Replace("\n"," ");
        if(cleanSummary.Length>MaxSummaryChars)cleanSummary=cleanSummary.Substring(0,MaxSummaryChars)+"...(truncated)";
        string key=tag+"|"+cleanSummary;
        lock(Sync){
            try{
                int suppressed=0;
                if(!bypassCooldown){
                    EntryThrottle t;
                    if(Throttles.TryGetValue(key,out t)){
                        if(utcNow-t.LastUtc<RepeatCooldown){
                            t.Suppressed++;
                            return;
                        }
                        suppressed=t.Suppressed;
                        t.Suppressed=0;
                        t.LastUtc=utcNow;
                    }else{
                        if(Throttles.Count>=64)Throttles.Clear();
                        Throttles[key]=new EntryThrottle{LastUtc=utcNow};
                    }
                }
                string dir=Path.GetDirectoryName(activePath);
                if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
                RotateIfNeeded(activePath);

                var sb=new StringBuilder();
                if(!headerWritten){
                    headerWritten=true;
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "[{0:yyyy-MM-dd HH:mm:ss}Z] [Session] v{1} | OS={2} | {3}\r\n",
                        utcNow,appVersion,Environment.OSVersion.Version,Environment.Is64BitProcess?"x64":"x86");
                }
                sb.AppendFormat(CultureInfo.InvariantCulture,"[{0:yyyy-MM-dd HH:mm:ss}Z] [{1}] {2}",utcNow,tag,cleanSummary);
                if(suppressed>0)sb.AppendFormat(CultureInfo.InvariantCulture," (+{0} repeated)",suppressed);
                sb.Append("\r\n");
                if(!string.IsNullOrWhiteSpace(detail)){
                    string cleanDetail=Sanitize(detail).Trim();
                    if(cleanDetail.Length>MaxEntryChars)cleanDetail=cleanDetail.Substring(0,MaxEntryChars)+"...(truncated)";
                    sb.Append(cleanDetail).Append("\r\n");
                }
                File.AppendAllText(activePath,sb.ToString(),Utf8NoBom);
                RotateIfNeeded(activePath);
            }catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(ArgumentException){}
        }
    }

    static void RotateIfNeeded(string path){
        try{
            var info=new FileInfo(path);
            if(!info.Exists || info.Length<=MaxFileBytes)return;
            string backup=path+".1";
            if(File.Exists(backup))File.Delete(backup);
            File.Move(path,backup);
            headerWritten=false;
        }catch(IOException){}
        catch(UnauthorizedAccessException){}
    }

    internal static void OpenInExplorer(){
        try{
            string path=CurrentPath;
            string dir=Path.GetDirectoryName(path);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            if(File.Exists(path)){
                Process.Start(new ProcessStartInfo("explorer.exe","/select,\""+path+"\""){UseShellExecute=true});
            }else if(!string.IsNullOrEmpty(dir)){
                Process.Start(new ProcessStartInfo("explorer.exe","\""+dir+"\""){UseShellExecute=true});
            }
        }catch(Exception){}
    }
}
