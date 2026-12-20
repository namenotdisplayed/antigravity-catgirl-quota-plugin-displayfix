using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class MultiSession {
    internal sealed class WindowEntry {
        internal IntPtr Handle;
        internal string Title;
        internal bool IsCurrent;
        internal bool WaitingApproval;
        internal string Model;
    }

    delegate bool EnumProc(IntPtr hwnd,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w,int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w,uint relation);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder text,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,StringBuilder text,int capacity);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w,int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);

    static readonly string[] TitleSuffixes=new[]{" — Google Antigravity"," - Google Antigravity"," — Antigravity"," - Antigravity"};

    internal static string ShortTitle(string raw){
        if(string.IsNullOrWhiteSpace(raw))return "Antigravity 窗口";
        string s=raw.Trim();
        foreach(string suf in TitleSuffixes){
            if(s.EndsWith(suf,StringComparison.OrdinalIgnoreCase) && s.Length>suf.Length){
                s=s.Substring(0,s.Length-suf.Length).Trim();
                break;
            }
        }
        if(s.StartsWith("Google Antigravity — ",StringComparison.OrdinalIgnoreCase))s=s.Substring(21).Trim();
        else if(s.StartsWith("Google Antigravity - ",StringComparison.OrdinalIgnoreCase))s=s.Substring(21).Trim();
        if(s.Length==0)return "Antigravity 窗口";
        if(s.Length>22){
            int cut=char.IsHighSurrogate(s[20])?20:21;
            return s.Substring(0,cut)+"…";
        }
        return s;
    }

    internal static List<WindowEntry> EnumerateAntigravityWindows(IntPtr currentHost){
        var list=new List<WindowEntry>();
        var pidCache=new Dictionary<int,bool>();
        int mySession=-1;
        try{using(var self=Process.GetCurrentProcess())mySession=self.SessionId;}catch(Exception){}
        var cls=new StringBuilder(64);
        var title=new StringBuilder(256);

        EnumWindows((hwnd,lp)=>{
            if(hwnd==IntPtr.Zero || !IsWindowVisible(hwnd))return true;
            int pid;
            if(GetWindowThreadProcessId(hwnd,out pid)==0 || pid==0)return true;
            cls.Length=0;
            GetClassName(hwnd,cls,cls.Capacity);
            if(!Widget.IsMainSurface(cls.ToString(),GetWindowLong(hwnd,-16),GetWindowLong(hwnd,-20),
                GetWindow(hwnd,4)!=IntPtr.Zero,false))return true;
            bool isAg;
            if(!pidCache.TryGetValue(pid,out isAg)){
                isAg=false;
                try{
                    using(var p=Process.GetProcessById(pid)){
                        isAg=p.ProcessName.Equals("Antigravity",StringComparison.OrdinalIgnoreCase)
                            && (mySession<0 || p.SessionId==mySession);
                    }
                }catch(Exception){}
                pidCache[pid]=isAg;
            }
            if(!isAg)return true;
            title.Length=0;
            GetWindowText(hwnd,title,title.Capacity);
            list.Add(new WindowEntry{
                Handle=hwnd,
                Title=ShortTitle(title.ToString()),
                IsCurrent=hwnd==currentHost
            });
            return list.Count<12;
        },IntPtr.Zero);
        return list;
    }

    internal static bool IsAlive(IntPtr hwnd){
        return hwnd!=IntPtr.Zero && IsWindow(hwnd);
    }

    internal static List<WindowEntry> ScanWindows(IntPtr currentHost,bool currentWaiting,string currentModel,bool probeOthers){
        var windows=EnumerateAntigravityWindows(currentHost);
        int probed=0;
        foreach(var w in windows){
            if(w.IsCurrent){
                w.WaitingApproval=currentWaiting;
                w.Model=currentModel;
            }else if(probeOthers && probed<4 && !IsIconic(w.Handle)){
                probed++;
                try{
                    var st=ApprovalPrompt.ReadWindow(w.Handle);
                    if(st!=null){
                        w.WaitingApproval=st.Waiting;
                        w.Model=st.Model;
                    }
                }catch(Exception){}
            }
        }
        // Sort approval-waiting windows first, then current window, then others.
        windows.Sort((a,b)=>{
            int cmp=b.WaitingApproval.CompareTo(a.WaitingApproval);
            if(cmp!=0)return cmp;
            return b.IsCurrent.CompareTo(a.IsCurrent);
        });
        return windows;
    }

    internal static bool ActivateWindow(IntPtr hwnd){
        if(hwnd==IntPtr.Zero || !IsWindow(hwnd))return false;
        if(IsIconic(hwnd))ShowWindow(hwnd,9); // SW_RESTORE
        return SetForegroundWindow(hwnd);
    }
}
