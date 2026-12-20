using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// PCM buffers submitted to one output device are played consecutively by Windows.
internal sealed class GestureOutput : IDisposable {
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format {
        public ushort tag,channels;
        public uint rate,bytesPerSecond;
        public ushort align,bits,extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        public IntPtr data;
        public uint length,recorded;
        public UIntPtr user;
        public uint flags,loops;
        public IntPtr next,reserved;
    }
    [DllImport("winmm.dll")] static extern uint waveOutOpen(out IntPtr device,uint id,ref Format format,IntPtr signal,IntPtr instance,uint flags);
    [DllImport("winmm.dll")] static extern uint waveOutPrepareHeader(IntPtr device,IntPtr header,uint size);
    [DllImport("winmm.dll")] static extern uint waveOutUnprepareHeader(IntPtr device,IntPtr header,uint size);
    [DllImport("winmm.dll")] static extern uint waveOutWrite(IntPtr device,IntPtr header,uint size);
    [DllImport("winmm.dll")] static extern uint waveOutClose(IntPtr device);
    [DllImport("winmm.dll")] static extern uint waveOutReset(IntPtr device);
    [DllImport("winmm.dll",CharSet=CharSet.Unicode,EntryPoint="mciSendStringW",ExactSpelling=true)]
    static extern uint Mci(string command,StringBuilder result,int capacity,IntPtr callback);
    static readonly uint HeaderSize=(uint)Marshal.SizeOf(typeof(Header));
    readonly Dictionary<string,byte[]> clips=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> clipOrder=new Queue<string>();
    readonly Queue<KeyValuePair<IntPtr,GCHandle>> queued=new Queue<KeyValuePair<IntPtr,GCHandle>>();
    readonly AutoResetEvent completed=new AutoResetEvent(false);
    IntPtr device;

    internal void Prepare(){
        if(device!=IntPtr.Zero)return;
        var pcm=new Format{tag=1,channels=2,rate=48000,bytesPerSecond=192000,align=4,bits=16};
        if(waveOutOpen(out device,UInt32.MaxValue,ref pcm,completed.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000)!=0) // CALLBACK_EVENT
            device=IntPtr.Zero;
    }
    // Media Foundation may add metadata chunks ahead of the PCM samples.
    byte[] ReadClip(string path){
        byte[] bytes;
        if(clips.TryGetValue(path,out bytes))return bytes;
        var info=new FileInfo(path);
        if(!info.Exists || info.Length<48 || info.Length>1024*1024)return null;
        bytes=File.ReadAllBytes(path);
        if(bytes.Length<12 || BitConverter.ToUInt32(bytes,0)!=0x46464952 || BitConverter.ToUInt32(bytes,8)!=0x45564157)return null;
        bool pcm=false;
        for(int offset=12;offset<=bytes.Length-8;){
            uint type=BitConverter.ToUInt32(bytes,offset);
            int length=BitConverter.ToInt32(bytes,offset+4);
            offset+=8;
            if(length<0 || length>bytes.Length-offset)return null;
            if(type==0x20746d66 && length>=16)
                pcm=BitConverter.ToUInt16(bytes,offset)==1 && BitConverter.ToUInt16(bytes,offset+2)==2 &&
                    BitConverter.ToUInt32(bytes,offset+4)==48000 && BitConverter.ToUInt16(bytes,offset+14)==16;
            if(type==0x61746164 && pcm && length>0 && length%4==0){
                var samples=new byte[length];
                Buffer.BlockCopy(bytes,offset,samples,0,length);
                if(clips.Count>=12 && clipOrder.Count>0){
                    string oldest=clipOrder.Dequeue();
                    clips.Remove(oldest);
                }
                clips[path]=samples;
                clipOrder.Enqueue(path);
                return samples;
            }
            offset+=length+(length&1);
        }
        return null;
    }
    void Reap(){
        while(queued.Count>0){
            var buffer=queued.Peek();
            // The driver plays headers in submission order.
            if(waveOutUnprepareHeader(device,buffer.Key,HeaderSize)!=0)break;
            queued.Dequeue();buffer.Value.Free();Marshal.FreeHGlobal(buffer.Key);
        }
    }
    internal void Reset(){
        Reap();
        if(queued.Count>0){waveOutReset(device);Reap();}
    }
    internal bool Play(string path,Func<bool> cancelled){
        if(string.IsNullOrWhiteSpace(path))return false;
        byte[] bytes=null;
        try{bytes=ReadClip(path);}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
        catch(ArgumentException){}
        catch(NotSupportedException){}
        catch(System.Security.SecurityException){}
        Reap();
        if(bytes!=null){
            Prepare();
            if(device!=IntPtr.Zero){
                var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
                IntPtr buffer=Marshal.AllocHGlobal((int)HeaderSize);
                var header=new Header{data=pin.AddrOfPinnedObject(),length=(uint)bytes.Length};
                Marshal.StructureToPtr(header,buffer,false);
                if(waveOutPrepareHeader(device,buffer,HeaderSize)==0){
                    if(waveOutWrite(device,buffer,HeaderSize)==0){queued.Enqueue(new KeyValuePair<IntPtr,GCHandle>(buffer,pin));return true;}
                    waveOutUnprepareHeader(device,buffer,HeaderSize);
                }
                Marshal.FreeHGlobal(buffer);pin.Free();
            }
        }
        while(queued.Count>0 && !cancelled()){completed.WaitOne(10);Reap();}
        if(cancelled())return false;
        // Keep custom WAV playback interruptible as well. Closing the alias stops it.
        string alias="qb"+Guid.NewGuid().ToString("N");
        if(Mci("open \""+path+"\" type waveaudio alias "+alias,null,0,IntPtr.Zero)!=0)return false;
        try{
            if(cancelled() || Mci("play "+alias,null,0,IntPtr.Zero)!=0)return false;
            var mode=new StringBuilder(32);
            while(!cancelled()){
                mode.Length=0;
                if(Mci("status "+alias+" mode",mode,mode.Capacity,IntPtr.Zero)!=0)return false;
                if(!string.Equals(mode.ToString(),"playing",StringComparison.OrdinalIgnoreCase))return true;
                Thread.Sleep(10);
            }
            return false;
        }finally{Mci("close "+alias,null,0,IntPtr.Zero);}
    }
    public void Dispose(){
        bool canDisposeEvent=true;
        if(device!=IntPtr.Zero){
            waveOutReset(device);Reap();
            uint closeResult=waveOutClose(device);
            if(closeResult==0)device=IntPtr.Zero;
            else canDisposeEvent=false; // Driver may still hold the callback event handle.
        }
        clips.Clear();
        clipOrder.Clear();
        if(canDisposeEvent)completed.Dispose();
    }
}
