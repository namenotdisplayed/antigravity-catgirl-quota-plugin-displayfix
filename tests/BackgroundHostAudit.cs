using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

internal static class BackgroundHostAudit {
    delegate IntPtr WndProc(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WindowClass {
        public uint style;public WndProc proc;public int classBytes,windowBytes;
        public IntPtr instance,icon,cursor,background;public string menu,name;
    }
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass cls);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool UnregisterClass(string cls,IntPtr instance);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr w,uint m,IntPtr a,IntPtr b);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex,string cls,string title,int style,
        int x,int y,int width,int height,IntPtr owner,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32")] static extern bool EnableWindow(IntPtr window,bool enable);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr window,uint relation);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32")] static extern IntPtr GetParent(IntPtr window);
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    static IntPtr FirstVisibleAbove(IntPtr window){
        for(IntPtr prev=GetWindow(window,3);prev!=IntPtr.Zero;prev=GetWindow(prev,3))
            if(IsWindowVisible(prev))return prev;
        return IntPtr.Zero;
    }
    static bool IsAbove(IntPtr upper,IntPtr lower){
        for(IntPtr next=GetWindow(upper,2);next!=IntPtr.Zero;next=GetWindow(next,2))
            if(next==lower)return true;
        return false;
    }
    internal static void Run(){
        var cls=new WindowClass{name="Chrome_WidgetWin_1",proc=DefWindowProc,instance=Marshal.GetHINSTANCE(typeof(BackgroundHostAudit).Module)};
        if(RegisterClass(ref cls)==0)throw new Exception("Could not register test host class");
        var host=IntPtr.Zero;var popup=IntPtr.Zero;var sibling=IntPtr.Zero;var otherTop=IntPtr.Zero;
        try{
            host=CreateWindowEx(0,cls.name,"Quota test frame",0x00cf0000,-8000,-8000,700,500,IntPtr.Zero,IntPtr.Zero,cls.instance,IntPtr.Zero);
            popup=CreateWindowEx(0,"STATIC","Test popup",unchecked((int)0x80000000),-8000,-8000,20,20,host,IntPtr.Zero,cls.instance,IntPtr.Zero);
            sibling=CreateWindowEx(0,"STATIC","Render child",0x50000000,0,0,700,500,host,IntPtr.Zero,cls.instance,IntPtr.Zero);
            otherTop=CreateWindowEx(0,"STATIC","Unrelated top window",0x00cf0000,-8000,-8000,700,500,IntPtr.Zero,IntPtr.Zero,cls.instance,IntPtr.Zero);
            if(host==IntPtr.Zero || popup==IntPtr.Zero || sibling==IntPtr.Zero || otherTop==IntPtr.Zero)
                throw new Exception("Could not create background test windows");
            ShowWindow(host,4);
            ShowWindow(otherTop,4);
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"}))
            using(var process=Process.GetCurrentProcess()){
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                ((DispatcherTimer)typeof(Widget).GetField("tick",flags).GetValue(widget)).Stop();
                typeof(Widget).GetField("nextDiscovery",flags).SetValue(widget,TimeSpan.MaxValue);
                widget.Attach(host,process.Id);
                var child=HwndSource.FromVisual(widget) as HwndSource;
                widget.FollowWindow(GetDesktopWindow());
                if(!IsWindowVisible(child.Handle) || GetWindow(child.Handle,4)!=host)throw new Exception("Lost attached widget on desktop click");
                // Raising a child inside host cannot bury the owned top-level popup.
                SetWindowPos(sibling,IntPtr.Zero,0,0,0,0,0x0013);
                widget.FollowWindow(GetDesktopWindow());
                if(!IsWindowVisible(child.Handle) || FirstVisibleAbove(host)!=child.Handle)throw new Exception("Owned overlay did not stay directly above host");
                // An unrelated app window above host must cover both host and the owned overlay.
                SetWindowPos(otherTop,IntPtr.Zero,0,0,0,0,0x0013);
                SetWindowPos(host,otherTop,0,0,0,0,0x0013);
                widget.FollowWindow(GetDesktopWindow());
                if(FirstVisibleAbove(host)!=child.Handle || !IsAbove(otherTop,child.Handle))
                    throw new Exception("Owned overlay must sit directly above host and below unrelated foreground windows");
                // Externally disabled or hidden surface must self-heal.
                EnableWindow(child.Handle,false);
                ShowWindow(child.Handle,0);
                widget.FollowWindow(GetDesktopWindow());
                if(!IsWindowEnabled(child.Handle) || !IsWindowVisible(child.Handle))throw new Exception("Disabled or externally hidden widget did not self-heal");
                // Stuck pressed state without capture must clear automatically.
                typeof(Widget).GetField("pressed",flags).SetValue(widget,true);
                typeof(Widget).GetField("dragging",flags).SetValue(widget,true);
                widget.FollowWindow(GetDesktopWindow());
                if((bool)typeof(Widget).GetField("pressed",flags).GetValue(widget) ||
                   (bool)typeof(Widget).GetField("dragging",flags).GetValue(widget))
                    throw new Exception("Stuck pressed state did not self-heal");
                // Environment wake/unlock/display change must cleanly reattach the owned layered overlay
                // while preserving the active model skin on the same host.
                widget.SetSelectedModel("Gemini 4 Argon High");
                var portrait=(System.Windows.Controls.Image)((System.Windows.Controls.Button)((System.Windows.Controls.Canvas)widget.Child).Children[0]).Content;
                var argonSource=portrait.Source;
                typeof(Widget).GetField("reattachNeeded",flags).SetValue(widget,true);
                widget.FollowWindow(GetDesktopWindow());
                var refreshed=HwndSource.FromVisual(widget) as HwndSource;
                if(refreshed==null || refreshed==child || !child.IsDisposed || !IsWindowVisible(refreshed.Handle) ||
                   GetWindow(refreshed.Handle,4)!=host || FirstVisibleAbove(host)!=refreshed.Handle)
                    throw new Exception("Environment recovery did not recreate a healthy owned overlay");
                if(!ReferenceEquals(portrait.Source,argonSource) ||
                   !Equals(typeof(Widget).GetField("currentModel",flags).GetValue(widget),"Gemini 4 Argon High"))
                    throw new Exception("Same-host environment reattach must preserve the current model skin");
                child=refreshed;
                ShowWindow(popup,4);widget.FollowWindow(popup);
                if(IsWindowVisible(child.Handle))throw new Exception("Widget visible during host popup");
                // Moving host while hidden for a host popup must NOT resurrect the overlay via EVENT_OBJECT_LOCATIONCHANGE.
                SetWindowPos(host,IntPtr.Zero,-7960,-7960,0,0,0x0015);
                Pump(40);
                if(IsWindowVisible(child.Handle))throw new Exception("Host move during popup resurrected hidden overlay");
                SetWindowPos(host,IntPtr.Zero,-8000,-8000,0,0,0x0015);
                ShowWindow(popup,0);
                // Topmost promotion and demotion must stay synchronized with host WS_EX_TOPMOST.
                widget.FollowWindow(GetDesktopWindow());
                SetWindowPos(host,new IntPtr(-1),0,0,0,0,0x0213); // HWND_TOPMOST | SWP_NOOWNERZORDER
                widget.FollowWindow(GetDesktopWindow());
                if((GetWindowLong(child.Handle,-20)&0x00000008)==0)
                    throw new Exception("Overlay did not promote with topmost host");
                SetWindowPos(host,new IntPtr(-2),0,0,0,0,0x0213); // HWND_NOTOPMOST | SWP_NOOWNERZORDER
                widget.FollowWindow(GetDesktopWindow());
                if((GetWindowLong(child.Handle,-20)&0x00000008)!=0)
                    throw new Exception("Overlay stayed topmost after host unpinned");
                ShowWindow(host,7);widget.FollowWindow(GetDesktopWindow());
                if(IsWindowVisible(child.Handle))throw new Exception("Widget visible while host is minimized");
                ShowWindow(host,4);widget.FollowWindow(GetDesktopWindow());
                if(!IsWindowVisible(child.Handle) || GetWindow(child.Handle,4)!=host)throw new Exception("Background restore did not restore widget");
                // Destroying the host window must dispose the owned overlay via EVENT_OBJECT_DESTROY.
                DestroyWindow(host);host=IntPtr.Zero;
                Pump(40);
                if(!child.IsDisposed)throw new Exception("Destroying host did not dispose owned overlay");
            }
        }finally{
            if(otherTop!=IntPtr.Zero)DestroyWindow(otherTop);
            if(sibling!=IntPtr.Zero)DestroyWindow(sibling);
            if(popup!=IntPtr.Zero)DestroyWindow(popup);
            if(host!=IntPtr.Zero)DestroyWindow(host);
            UnregisterClass(cls.name,cls.instance);GC.KeepAlive(cls.proc);
        }
    }
}
