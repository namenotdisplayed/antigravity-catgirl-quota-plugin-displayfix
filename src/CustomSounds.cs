using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

internal sealed class SoundClip {
    internal readonly string Path,Name;
    internal SoundClip(string path,string name){Path=path;Name=name;}
}

internal sealed class CustomSounds {
    readonly string folder;
    readonly SemaphoreSlim saveGate=new SemaphoreSlim(1,1);
    internal bool Enabled {get;private set;}
    internal SoundClip Press {get;private set;}
    internal SoundClip Release {get;private set;}
    internal Func<string,string,CancellationToken,Task> TestTranscoderOverride {get;set;}
    internal CustomSounds(string folder){this.folder=folder;}
    internal void Load(){
        if(folder==null)return;
        bool safeToClean=false;
        try{
            var rows=File.ReadAllLines(Path.Combine(folder,"settings.txt"));
            if(rows.Length==5){
                Enabled=rows[0]=="custom";
                Press=Enabled?ReadSlot(rows[1],rows[2]):null;
                Release=Enabled?ReadSlot(rows[3],rows[4]):null;
                safeToClean=true;
            }else{
                Enabled=false;Press=null;Release=null;
                ErrorLog.Write("CustomSounds.Load","settings.txt malformed ("+rows.Length+" lines); skipped orphan cleanup");
            }
        }catch(FileNotFoundException){Enabled=false;Press=null;Release=null;safeToClean=true;}
        catch(DirectoryNotFoundException){Enabled=false;Press=null;Release=null;}
        catch(IOException ex){ErrorLog.Write("CustomSounds.Load",ex);}
        catch(UnauthorizedAccessException ex){ErrorLog.Write("CustomSounds.Load",ex);}
        if(safeToClean)CleanupOrphans();
    }
    void CleanupOrphans(){
        if(folder==null || !Directory.Exists(folder))return;
        try{
            foreach(string file in Directory.EnumerateFiles(folder,"*.wav")){
                string name=Path.GetFileName(file);
                Guid id;
                if(name.Length!=36 || !name.EndsWith(".wav",StringComparison.Ordinal) ||
                    !Guid.TryParseExact(name.Substring(0,32),"N",out id))continue;
                if(Press!=null && string.Equals(Press.Path,file,StringComparison.OrdinalIgnoreCase))continue;
                if(Release!=null && string.Equals(Release.Path,file,StringComparison.OrdinalIgnoreCase))continue;
                DeleteImported(file);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    SoundClip ReadSlot(string file,string name){
        Guid id;
        if(file.Length!=36 || !file.EndsWith(".wav",StringComparison.Ordinal) ||
            !Guid.TryParseExact(file.Substring(0,32),"N",out id))return null;
        var path=Path.Combine(folder,file);
        return File.Exists(path)?new SoundClip(path,name):null;
    }
    static void DeleteImported(string file){
        try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal async Task SaveAsync(bool enabled,SoundClip press,SoundClip release,CancellationToken cancel){
        if(string.IsNullOrWhiteSpace(folder))throw new InvalidOperationException("音效目录不可用。");
        await saveGate.WaitAsync(cancel);
        try{
            Directory.CreateDirectory(folder);
            var created=new List<string>();
            var manifest=Path.Combine(folder,"settings.txt");
            var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try{
                SoundClip down=null,up=null;
                if(enabled){
                    down=await Import(press,created,cancel);
                    up=SameFile(press,release)?down:await Import(release,created,cancel);
                }
                cancel.ThrowIfCancellationRequested();
                File.WriteAllLines(temp,new[]{enabled?"custom":"default",down==null?"":Path.GetFileName(down.Path),down==null?"":down.Name,
                    up==null?"":Path.GetFileName(up.Path),up==null?"":up.Name});
                if(File.Exists(manifest))File.Replace(temp,manifest,null);else File.Move(temp,manifest);
                created.Clear();
                var oldPress=Press;var oldRelease=Release;
                Enabled=enabled;Press=down;Release=up;
                foreach(var old in new[]{oldPress,oldRelease}){
                    if(old!=null && !SameFile(old,down) && !SameFile(old,up))DeleteImported(old.Path);
                }
                CleanupOrphans();
            }finally{
                DeleteImported(temp);
                foreach(var file in created)DeleteImported(file);
            }
        }finally{saveGate.Release();}
    }
    static void ClearReadOnly(string path){
        try{
            var attrs=File.GetAttributes(path);
            if((attrs & System.IO.FileAttributes.ReadOnly)!=0)File.SetAttributes(path,attrs & ~System.IO.FileAttributes.ReadOnly);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static bool SameFile(SoundClip first,SoundClip second){
        return first!=null && second!=null && string.Equals(first.Path,second.Path,StringComparison.OrdinalIgnoreCase);
    }
    static bool ReadExact(Stream stream,byte[] buffer,int count){
        int read=0;
        while(read<count){
            int n=stream.Read(buffer,read,count-read);
            if(n<=0)return false;
            read+=n;
        }
        return true;
    }
    internal static bool TryInspectPcmWav(string path,out bool isFastPath48kStereo16){
        isFastPath48kStereo16=false;
        if(string.IsNullOrEmpty(path))return false;
        try{
            using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(fs.Length<44 || fs.Length>50L*1024*1024)return false;
                var riff=new byte[12];
                if(!ReadExact(fs,riff,12))return false;
                if(BitConverter.ToUInt32(riff,0)!=0x46464952 || BitConverter.ToUInt32(riff,8)!=0x45564157)return false;
                var chunk=new byte[8];
                var fmt=new byte[16];
                bool hasFmt=false,hasData=false;
                ushort channels=0,blockAlign=0,bitsPerSample=0;
                uint sampleRate=0,dataLength=0;
                int count=0;
                while(fs.Position<=fs.Length-8 && ++count<=256){
                    if(!ReadExact(fs,chunk,8))return false;
                    uint type=BitConverter.ToUInt32(chunk,0);
                    uint length=BitConverter.ToUInt32(chunk,4);
                    long dataStart=fs.Position;
                    if(length>(ulong)(fs.Length-dataStart))return false;
                    if(type==0x20746d66){ // "fmt "
                        if(length<16 || length>4096 || !ReadExact(fs,fmt,16))return false;
                        ushort tag=BitConverter.ToUInt16(fmt,0);
                        ushort ch=BitConverter.ToUInt16(fmt,2);
                        uint rate=BitConverter.ToUInt32(fmt,4);
                        ushort align=BitConverter.ToUInt16(fmt,12);
                        ushort bits=BitConverter.ToUInt16(fmt,14);
                        if(tag!=1 || (ch!=1 && ch!=2) || rate<8000 || rate>192000 || (bits!=8 && bits!=16) || align!=ch*(bits/8))
                            return false;
                        hasFmt=true;channels=ch;sampleRate=rate;blockAlign=align;bitsPerSample=bits;
                    }else if(type==0x61746164){ // "data"
                        if(!hasFmt || length==0 || blockAlign==0 || (length%blockAlign)!=0)return false;
                        hasData=true;dataLength=length;
                        break;
                    }
                    long next=dataStart+(long)length+(long)(length&1);
                    if(next>=fs.Length)break;
                    fs.Position=next;
                }
                if(!hasFmt || !hasData)return false;
                isFastPath48kStereo16=fs.Length>=48 && fs.Length<=1024*1024 &&
                    channels==2 && sampleRate==48000 && bitsPerSample==16 && (dataLength%4)==0;
                return true;
            }
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    static bool IsMissingMediaRuntime(Exception e){
        if(e is TypeLoadException || e is PlatformNotSupportedException || e is BadImageFormatException || e is FileNotFoundException)
            return true;
        var com=e as COMException;
        if(com!=null){
            int hr=com.HResult;
            return hr==unchecked((int)0x80040154) // REGDB_E_CLASSNOTREG
                || hr==unchecked((int)0x80040111) // CLASS_E_CLASSNOTAVAILABLE
                || hr==unchecked((int)0x80004002) // E_NOINTERFACE
                || hr==unchecked((int)0xC00D36B0); // MF_E_PLATFORM_NOT_INITIALIZED
        }
        return false;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task TranscodeWithWinRtAsync(string fullSource,string fullDestination,CancellationToken cancel){
        var source=await Finish(StorageFile.GetFileFromPathAsync(fullSource));
        var destination=await Finish(StorageFile.GetFileFromPathAsync(fullDestination));
        var profile=MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
        profile.Audio=AudioEncodingProperties.CreatePcm(48000,2,16);
        var job=await Finish(new MediaTranscoder().PrepareFileTranscodeAsync(source,destination,profile));
        if(!job.CanTranscode)throw new InvalidDataException("Windows 无法解码这个音频。");
        var operation=job.TranscodeAsync();
        var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Completed=(op,status)=>{
            if(status==AsyncStatus.Canceled){completion.TrySetCanceled(cancel);return;}
            try{op.GetResults();completion.TrySetResult(true);}catch(Exception e){completion.TrySetException(e);}
        };
        using(cancel.Register(()=>{try{operation.Cancel();}catch(Exception){}})){await completion.Task;}
    }
    async Task<SoundClip> Import(SoundClip clip,List<string> created,CancellationToken cancel){
        if(clip==null || ((SameFile(clip,Press) || SameFile(clip,Release)) && File.Exists(clip.Path)))return clip;
        cancel.ThrowIfCancellationRequested();
        string fullSource=Path.GetFullPath(clip.Path);
        if(!File.Exists(fullSource))throw new FileNotFoundException("找不到指定的音频文件。",fullSource);
        bool isFastPath;
        bool isValidPcmWav=TryInspectPcmWav(fullSource,out isFastPath);
        string path=Path.Combine(folder,Guid.NewGuid().ToString("N")+".wav");
        created.Add(path);
        if(isValidPcmWav && isFastPath){
            // Already matches GestureOutput's 48kHz/16-bit/stereo PCM fast path: skip WinRT MediaTranscoder
            // so Windows N/KN/LTSC editions without Media Feature Pack import cleanly with zero overhead.
            File.Copy(fullSource,path,true);
            ClearReadOnly(path);
            return new SoundClip(path,clip.Name);
        }
        using(File.Create(path)){}
        try{
            var transcoder=TestTranscoderOverride;
            if(transcoder!=null)await transcoder(fullSource,path,cancel);
            else await TranscodeWithWinRtAsync(fullSource,Path.GetFullPath(path),cancel);
            return new SoundClip(path,clip.Name);
        }catch(OperationCanceledException){throw;}
        catch(Exception e){
            if(cancel.IsCancellationRequested)throw new OperationCanceledException(cancel);
            if(isValidPcmWav){
                // Media Foundation unavailable (e.g. Windows N/KN/LTSC): fall back to direct PCM WAV copy
                // which GestureOutput plays via winmm.dll.
                File.Copy(fullSource,path,true);
                ClearReadOnly(path);
                return new SoundClip(path,clip.Name);
            }
            if(IsMissingMediaRuntime(e))
                throw new InvalidDataException("系统缺少媒体解码组件（Windows N/KN 或精简版 LTSC 常见），请改用标准 .wav 音频或安装媒体功能包。",e);
            throw;
        }
    }
    static Task<T> Finish<T>(IAsyncOperation<T> operation){
        var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Completed=(op,status)=>{
            try{completion.TrySetResult(op.GetResults());}catch(Exception e){completion.TrySetException(e);}
        };
        return completion.Task;
    }
}
