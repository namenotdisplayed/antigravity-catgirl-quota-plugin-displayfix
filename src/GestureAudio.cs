using System;
using System.Collections.Generic;
using System.Threading;

// One worker owns the audio device. Only clips from the same gesture queue together.
internal sealed class GestureAudio : IDisposable {
    readonly GestureOutput output;
    readonly Queue<Tuple<string,string>> clips=new Queue<Tuple<string,string>>();
    readonly Func<string,Func<bool>,bool> play;
    readonly Action reset;
    volatile int gesture;
    bool running,closed,resetPending;
    internal GestureAudio(){output=new GestureOutput();play=output.Play;reset=output.Reset;}
    internal GestureAudio(Func<string,Func<bool>,bool> play,Action reset){this.play=play;this.reset=reset;}
    internal void BeginGesture(){
        lock(clips){
            if(closed)return;
            gesture++;
            clips.Clear();
            resetPending=true;
            StartWorker();
        }
    }
    void StartWorker(){
        if(running)return;
        running=true;
        ThreadPool.QueueUserWorkItem(Drain);
    }
    internal void Enqueue(string path,string fallback=null){
        if(path==null)return;
        lock(clips){
            if(closed)return;
            clips.Enqueue(Tuple.Create(path,fallback));
            StartWorker();
        }
    }
    void Drain(object state){
        try{
            while(true){
                Tuple<string,string> clip=null;
                int current;
                lock(clips){
                    current=gesture;
                    if(resetPending){resetPending=false;}
                    else if(clips.Count>0){clip=clips.Dequeue();}
                    else{running=false;if(closed && output!=null)output.Dispose();return;}
                }
                if(clip==null){
                    try{reset();}catch(Exception ex){ErrorLog.Write("GestureAudio.Reset",ex);}
                    continue;
                }
                Func<bool> cancelled=()=>current!=gesture;
                try{
                    if(!cancelled() && !play(clip.Item1,cancelled) && clip.Item2!=null &&
                       !string.Equals(clip.Item2,clip.Item1,StringComparison.OrdinalIgnoreCase) && !cancelled())
                        play(clip.Item2,cancelled);
                }catch(Exception ex){
                    ErrorLog.Write("GestureAudio.Play",ex);
                }
            }
        }finally{
            lock(clips){
                if(running){
                    running=false;
                    if(closed && output!=null)output.Dispose();
                }
            }
        }
    }
    public void Dispose(){lock(clips){if(closed)return;closed=true;gesture++;resetPending=false;clips.Clear();if(!running && output!=null)output.Dispose();}}
}
