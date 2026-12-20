using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

internal static class WindowsCompatAudit {
    static void Check(bool condition,string message){
        if(!condition)throw new Exception("WindowsCompatAudit: "+message);
    }

    static void TestProcessPathLookup(){
        using(var self=Process.GetCurrentProcess()){
            string expected=Assembly.GetExecutingAssembly().Location;
            string path;bool denied;
            Check(Quota.TryGetProcessPath(self.Id,out path,out denied) && !denied &&
                !string.IsNullOrEmpty(path) && File.Exists(path) &&
                string.Equals(Path.GetFullPath(path),Path.GetFullPath(expected),StringComparison.OrdinalIgnoreCase),
                "QueryFullProcessImageName resolves current executable path cleanly");
            for(int i=0;i<50;i++){
                Check(Quota.TryGetProcessPath(self.Id,out path,out denied) && !denied,
                    "repeated QueryFullProcessImageName lookups remain stable");
            }
        }
        string missing;bool missingDenied;
        Check(!Quota.TryGetProcessPath(0,out missing,out missingDenied) && missing==null && !missingDenied,
            "PID 0 returns false without reporting access denied");
        Check(!Quota.TryGetProcessPath(-1,out missing,out missingDenied) && missing==null && !missingDenied,
            "negative PID returns false without reporting access denied");
        Check(!Quota.TryGetProcessPath(int.MaxValue-3,out missing,out missingDenied) && missing==null && !missingDenied,
            "non-existent PID returns false without reporting access denied");
    }

    static void TestToastCandidateOrderAndFallback(){
        var w10Old=DesktopAlert.CandidateAppIds(17763);
        var w10Latest=DesktopAlert.CandidateAppIds(19045);
        Check(w10Old.SequenceEqual(new[]{DesktopAlert.FallbackAppId,DesktopAlert.AppId}) &&
            w10Latest.SequenceEqual(new[]{DesktopAlert.FallbackAppId,DesktopAlert.AppId}),
            "Windows 10 prioritizes Antigravity registered AppID before custom HKCU AppID");

        var w11First=DesktopAlert.CandidateAppIds(22000);
        var w11Current=DesktopAlert.CandidateAppIds(22631);
        var w11Next=DesktopAlert.CandidateAppIds(26300);
        Check(w11First.SequenceEqual(new[]{DesktopAlert.AppId,DesktopAlert.FallbackAppId}) &&
            w11Current.SequenceEqual(new[]{DesktopAlert.AppId,DesktopAlert.FallbackAppId}) &&
            w11Next.SequenceEqual(new[]{DesktopAlert.AppId,DesktopAlert.FallbackAppId}),
            "Windows 11 preserves custom catgirl AppID first with Antigravity fallback");

        // Dynamic Win10 resolution: prefer discovered Start Menu AUMID if installed, otherwise custom AppId with .lnk.
        Check(DesktopAlert.ResolveCandidateAppIds(19045,DesktopAlert.FallbackAppId)
                .SequenceEqual(new[]{DesktopAlert.FallbackAppId,DesktopAlert.AppId}),
            "Win10 with installed Antigravity shortcut keeps Antigravity AppID first");
        Check(DesktopAlert.ResolveCandidateAppIds(19045,"Google.Antigravity.New")
                .SequenceEqual(new[]{"Google.Antigravity.New",DesktopAlert.AppId,DesktopAlert.FallbackAppId}),
            "Win10 adapts automatically if Antigravity Start Menu shortcut changes AppID");
        Check(DesktopAlert.ResolveCandidateAppIds(19045,null)
                .SequenceEqual(new[]{DesktopAlert.AppId,DesktopAlert.FallbackAppId}),
            "Win10 without Antigravity Start Menu shortcut prefers custom shortcut-backed AppID");
        Check(DesktopAlert.ResolveCandidateAppIds(22631,null)
                .SequenceEqual(new[]{DesktopAlert.AppId,DesktopAlert.FallbackAppId}),
            "Win11 ignores Start Menu discovery and uses custom AppID first");

        // Verify WinRT isolation: DesktopAlert class fields must not directly reference Windows.* WinRT types
        // so PlayChime and pure-Win32 helpers cannot trigger TypeInitializationException on stripped OSes.
        foreach(var f in typeof(DesktopAlert).GetFields(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance)){
            string typeName=f.FieldType.FullName??"";
            Check(!typeName.Contains("Windows.UI.Notifications") && !typeName.Contains("Windows.Data.Xml"),
                "DesktopAlert fields isolate WinRT types inside nested bridge: "+f.Name+" -> "+typeName);
        }

        // Verify Start Menu .lnk creation and PKEY_AppUserModel_ID round-trip on an MTA ThreadPool thread.
        string lnkDir=Path.Combine(Path.GetTempPath(),"qb-lnk-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(lnkDir);
        try{
            string lnkPath=Path.Combine(lnkDir,"QuotaBuddyTest.lnk");
            string selfExe=Assembly.GetExecutingAssembly().Location;
            bool roundTrip=Task.Run(()=>{
                if(!DesktopAlert.EnsureStartMenuShortcut(lnkPath,DesktopAlert.AppId,selfExe))return false;
                string readId,readTarget;
                if(!DesktopAlert.TryReadShortcutInfo(lnkPath,out readId,out readTarget))return false;
                if(!string.Equals(readId,DesktopAlert.AppId,StringComparison.Ordinal))return false;
                if(!string.Equals(Path.GetFullPath(readTarget),Path.GetFullPath(selfExe),StringComparison.OrdinalIgnoreCase))return false;
                // Idempotent re-call should succeed without rewriting.
                return DesktopAlert.EnsureStartMenuShortcut(lnkPath,DesktopAlert.AppId,selfExe);
            }).GetAwaiter().GetResult();
            Check(roundTrip,"Start Menu .lnk writes and reads PKEY_AppUserModel_ID cleanly from MTA ThreadPool thread");
        }finally{if(Directory.Exists(lnkDir))Directory.Delete(lnkDir,true);}

        // 1. Synchronous throw on first candidate falls back cleanly to second candidate.
        var attempts=new List<string>();
        int fallbacks=0;
        bool ok=DesktopAlert.DispatchWithFallback(new[]{"A","B"},(id,onFail)=>{
            attempts.Add(id);
            if(id=="A")throw new InvalidOperationException("simulated sync failure");
            return true;
        },()=>fallbacks++);
        Check(ok && attempts.SequenceEqual(new[]{"A","B"}) && fallbacks==0,
            "sync throw falls back to second candidate without triggering chime fallback");

        // 2. Synchronous failure on all candidates triggers onFallback exactly once.
        attempts.Clear();fallbacks=0;
        ok=DesktopAlert.DispatchWithFallback(new[]{"A","B"},(id,onFail)=>{
            attempts.Add(id);
            return false;
        },()=>fallbacks++);
        Check(!ok && attempts.SequenceEqual(new[]{"A","B"}) && fallbacks==1,
            "all sync failures trigger onFallback once");

        // 3. Asynchronous Failed on candidate 0 retries candidate 1 once; duplicate Failed is ignored.
        attempts.Clear();fallbacks=0;
        Action failA=null,failB=null;
        ok=DesktopAlert.DispatchWithFallback(new[]{"A","B"},(id,onFail)=>{
            attempts.Add(id);
            if(id=="A")failA=onFail;
            else failB=onFail;
            return true;
        },()=>fallbacks++);
        Check(ok && attempts.SequenceEqual(new[]{"A"}) && failA!=null && fallbacks==0,
            "initial async-capable send accepts first candidate");
        failA();
        failA();
        Check(attempts.SequenceEqual(new[]{"A","B"}) && failB!=null && fallbacks==0,
            "async Failed retries second candidate exactly once");
        failB();
        failB();
        Check(attempts.SequenceEqual(new[]{"A","B"}) && fallbacks==1,
            "async Failed on final candidate invokes onFallback exactly once");

        // 4. Re-entrant onAsyncFailed invoked before trySend returns still advances once cleanly.
        attempts.Clear();fallbacks=0;
        ok=DesktopAlert.DispatchWithFallback(new[]{"A","B"},(id,onFail)=>{
            attempts.Add(id);
            if(id=="A"){onFail();return true;}
            return true;
        },()=>fallbacks++);
        Check(ok && attempts.SequenceEqual(new[]{"A","B"}) && fallbacks==0,
            "re-entrant async failure before return advances cleanly without double-send");
    }

    static void TestMixedDpiCompensation(){
        double kx,ky;
        foreach(double s in new[]{1.0,1.25,1.5,2.0}){
            Widget.ComputeDpiCompensation(s,new Matrix(s,0,0,s,0,0),out kx,out ky);
            Check(kx==1.0 && ky==1.0,"identical host and surface DPI yields exact identity compensation");
        }
        // Host on 100% monitor, popup crosses onto 150% monitor.
        var scale150=new Matrix(1.5,0,0,1.5,0,0);
        Widget.ComputeDpiCompensation(1.0,scale150,out kx,out ky);
        Check(Math.Abs(130.0*kx*scale150.M11-130.0)<0.0001 && Math.Abs(128.0*ky*scale150.M22-128.0)<0.0001,
            "100% host with 150% surface renders exact 100% physical mascot dimensions");

        // Host on 150% monitor, popup crosses onto 100% monitor.
        var scale100=new Matrix(1.0,0,0,1.0,0,0);
        Widget.ComputeDpiCompensation(1.5,scale100,out kx,out ky);
        Check(Math.Abs(130.0*kx*scale100.M11-195.0)<0.0001 && Math.Abs(128.0*ky*scale100.M22-192.0)<0.0001,
            "150% host with 100% surface renders exact 150% physical mascot dimensions");

        // Guard invalid zero scales safely.
        Widget.ComputeDpiCompensation(0,scale100,out kx,out ky);
        Check(kx==1.0 && ky==1.0,"zero host scale safely falls back to identity");
        Widget.ComputeDpiCompensation(1.5,new Matrix(0,0,0,0,0,0),out kx,out ky);
        Check(kx==1.0 && ky==1.0,"zero surface scale safely falls back to identity");

        // Verify live Widget applies and clears layout.RenderTransform without touching identity fast path.
        using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"})){
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var apply=typeof(Widget).GetMethod("ApplyDpiCompensation",flags);
            var layout=(Canvas)widget.Child;
            apply.Invoke(widget,new object[]{1.0,scale100});
            Check(ReferenceEquals(layout.RenderTransform,Transform.Identity),
                "same-DPI fast path keeps singleton Transform.Identity");

            apply.Invoke(widget,new object[]{1.0,scale150});
            var mapped=layout.RenderTransform.Transform(new Point(130,128));
            var physical=scale150.Transform(mapped);
            Check(!layout.RenderTransform.Value.IsIdentity &&
                Math.Abs(physical.X-130.0)<0.0001 && Math.Abs(physical.Y-128.0)<0.0001,
                "mixed-DPI compensation maps layout DIPs to exact host physical pixels");

            apply.Invoke(widget,new object[]{1.5,scale150});
            Check(ReferenceEquals(layout.RenderTransform,Transform.Identity),
                "returning to matching DPI restores singleton Transform.Identity");
        }
    }

    static void WriteSimplePcmWav(string path,int sampleRate,short channels,short bitsPerSample,int frames){
        int dataBytes=frames*channels*(bitsPerSample/8);
        using(var fs=File.Create(path))
        using(var bw=new BinaryWriter(fs,Encoding.ASCII)){
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36+dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write(channels);
            bw.Write(sampleRate);
            bw.Write(sampleRate*channels*(bitsPerSample/8));
            bw.Write((short)(channels*(bitsPerSample/8)));
            bw.Write(bitsPerSample);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            bw.Write(new byte[dataBytes]);
        }
    }

    static void TestSoftwareRenderMode(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-swrender-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            string alertsFile=Path.Combine(dir,"alerts.txt");
            Check(!AlertSettings.Load(alertsFile).SoftwareRender,"SoftwareRender defaults to false");
            File.WriteAllText(alertsFile,"refillToast=1\r\nminiPeek=0\r\n");
            Check(!AlertSettings.Load(alertsFile).SoftwareRender,"legacy alerts.txt keeps SoftwareRender false");
            var cfg=new AlertSettings{SoftwareRender=true};
            cfg.Save(alertsFile);
            Check(AlertSettings.Load(alertsFile).SoftwareRender,"SoftwareRender persists to alerts.txt");

            var hostParams=new HwndSourceParameters("qb-swrender-host");
            hostParams.SetPosition(-8000,-8000);
            hostParams.SetSize(640,480);
            hostParams.WindowStyle=unchecked((int)0x90000000);
            using(var host=new HwndSource(hostParams))
            using(var widget=new Widget(null,w=>new Quota.Balance{Error="test"},Path.Combine(dir,"appearance.txt"))){
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                ((System.Windows.Threading.DispatcherTimer)typeof(Widget).GetField("tick",flags).GetValue(widget)).Stop();
                widget.Attach(host.Handle);
                var surface=(HwndSource)PresentationSource.FromVisual(widget);
                var portrait=(Image)typeof(Widget).GetField("portrait",flags).GetValue(widget);
                Check(surface.CompositionTarget.RenderMode==RenderMode.Default && portrait.CacheMode is BitmapCache,
                    "default render mode keeps hardware acceleration and BitmapCache");

                var cat=(Button)((Canvas)widget.Child).Children[0];
                var settingsItem=cat.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"设置中心…"));
                settingsItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var sw=(SettingsWindow)typeof(Widget).GetField("settingsWindow",flags).GetValue(widget);
                var chkSw=(CheckBox)typeof(SettingsWindow).GetField("chkSoftwareRender",flags).GetValue(sw);
                Check(chkSw!=null && chkSw.IsChecked==false,"SettingsWindow exposes SoftwareRender checkbox unchecked by default");

                chkSw.IsChecked=true;
                Check(surface.CompositionTarget.RenderMode==RenderMode.SoftwareOnly && portrait.CacheMode==null &&
                    AlertSettings.Load(alertsFile).SoftwareRender,
                    "enabling SoftwareRender immediately switches HwndTarget to SoftwareOnly, drops BitmapCache and persists");

                widget.Attach(host.Handle);
                var reattached=(HwndSource)PresentationSource.FromVisual(widget);
                Check(reattached.CompositionTarget.RenderMode==RenderMode.SoftwareOnly,
                    "reattaching surface preserves SoftwareOnly render mode");

                chkSw.IsChecked=false;
                Check(reattached.CompositionTarget.RenderMode==RenderMode.Default && portrait.CacheMode is BitmapCache &&
                    !AlertSettings.Load(alertsFile).SoftwareRender,
                    "disabling SoftwareRender restores Default render mode and BitmapCache");
                sw.Close();
            }
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestZOrderInsertAfterFiltering(){
        IntPtr host=new IntPtr(100);
        IntPtr overlay=new IntPtr(200);
        IntPtr cloakedUwp=new IntPtr(301);
        IntPtr cloakedOtherDesktop=new IntPtr(302);
        IntPtr hiddenWnd=new IntPtr(303);
        IntPtr normalChrome=new IntPtr(304);
        IntPtr topmostTray=new IntPtr(305);

        // 1. Cloaked & hidden windows sitting between host and overlay must NOT trigger Z-order churn.
        var chain1=new Dictionary<IntPtr,IntPtr>{
            {host,hiddenWnd},{hiddenWnd,cloakedUwp},{cloakedUwp,cloakedOtherDesktop},{cloakedOtherDesktop,overlay},{overlay,topmostTray}
        };
        var visible=new HashSet<IntPtr>{cloakedUwp,cloakedOtherDesktop,overlay,normalChrome,topmostTray};
        var cloaked=new HashSet<IntPtr>{cloakedUwp,cloakedOtherDesktop};
        var topmost=new HashSet<IntPtr>{topmostTray};
        Func<Dictionary<IntPtr,IntPtr>,Func<IntPtr,IntPtr>> nav=map=>w=>{IntPtr n;return map.TryGetValue(w,out n)?n:IntPtr.Zero;};

        bool already;
        IntPtr res=Widget.SelectInsertAfter(host,overlay,false,nav(chain1),visible.Contains,topmost.Contains,cloaked.Contains,out already);
        Check(already && res==IntPtr.Zero,
            "cloaked/hidden windows between host and overlay still report alreadyPlaced=true");

        // 2. Host is topmost non-topmost window, overlay is below host, only cloaked & topmost windows exist above host -> HWND_TOP (IntPtr.Zero), never topmostTray or cloakedUwp!
        var chain2=new Dictionary<IntPtr,IntPtr>{
            {host,cloakedUwp},{cloakedUwp,topmostTray}
        };
        res=Widget.SelectInsertAfter(host,overlay,false,nav(chain2),visible.Contains,topmost.Contains,cloaked.Contains,out already);
        Check(!already && res==IntPtr.Zero,
            "non-topmost host stops at topmost Z-band and skips cloaked windows instead of selecting them as insertAfter");

        // 3. Background host covered by normal Chrome with cloaked UWP in between -> returns normalChrome.
        var chain3=new Dictionary<IntPtr,IntPtr>{
            {host,cloakedUwp},{cloakedUwp,normalChrome},{normalChrome,overlay},{overlay,topmostTray}
        };
        res=Widget.SelectInsertAfter(host,overlay,false,nav(chain3),visible.Contains,topmost.Contains,cloaked.Contains,out already);
        Check(!already && res==normalChrome,
            "overlay above a covering normal window drops behind that real normal window while ignoring cloaked UWP");

        // 4. Overlay separated from host by >128 hidden windows (Win11 reality) is still found cleanly.
        var chain4=new Dictionary<IntPtr,IntPtr>();
        IntPtr cur=host;
        for(int i=0;i<220;i++){
            IntPtr h=new IntPtr(1000+i);
            chain4[cur]=h;cur=h;
        }
        chain4[cur]=overlay;
        res=Widget.SelectInsertAfter(host,overlay,false,nav(chain4),visible.Contains,topmost.Contains,cloaked.Contains,out already);
        Check(already && res==IntPtr.Zero,
            "Z-order scan handles >128 intervening hidden HWNDs without false truncation");

        // 5. Topmost host still honors topmost neighbors and falls back to HWND_TOPMOST (-1).
        var chain5=new Dictionary<IntPtr,IntPtr>{{host,cloakedUwp}};
        res=Widget.SelectInsertAfter(host,overlay,true,nav(chain5),visible.Contains,topmost.Contains,cloaked.Contains,out already);
        Check(!already && res==new IntPtr(-1),
            "topmost host with only cloaked windows above returns HWND_TOPMOST");
    }

    static void TestDarkTitleBarHelper(){
        bool dark;
        Check(!EditorWindow.ApplyDarkTitleBar(IntPtr.Zero,true),"ApplyDarkTitleBar guards null HWND");
        Check(!Widget.TryReadDarkFrame(IntPtr.Zero,out dark),"TryReadDarkFrame guards null HWND");
        Check(EditorWindow.NeedsWin10TitleBarRepaint(17763) && EditorWindow.NeedsWin10TitleBarRepaint(19045),
            "Windows 10 builds enable explicit non-client titlebar repaint");
        Check(!EditorWindow.NeedsWin10TitleBarRepaint(22000) && !EditorWindow.NeedsWin10TitleBarRepaint(22631) && !EditorWindow.NeedsWin10TitleBarRepaint(26300),
            "Windows 11 builds skip unnecessary titlebar repaint workaround");

        // Verify Win10 host surface color fallback parser (6-digit, 3-digit, 8-digit, light vs dark, invalid).
        Check(Widget.TryParseSurfaceDarkColor("{\"hubSurfaceBackgroundColor\":\"#1E1F20\"}",out dark) && dark,
            "dark hex surface color resolves to dark theme");
        Check(Widget.TryParseSurfaceDarkColor("{\"hubSurfaceBackgroundColor\": \"#FFFFFF\"}",out dark) && !dark,
            "white hex surface color resolves to light theme");
        Check(Widget.TryParseSurfaceDarkColor("{\"hubSurfaceBackgroundColor\":\"#111\"}",out dark) && dark,
            "3-digit dark hex resolves cleanly");
        Check(Widget.TryParseSurfaceDarkColor("{\"hubSurfaceBackgroundColor\":\"#F5F7FCFF\"}",out dark) && !dark,
            "8-digit light hex resolves cleanly");
        Check(!Widget.TryParseSurfaceDarkColor("{\"other\":\"#000000\"}",out dark),
            "missing hubSurfaceBackgroundColor returns false so OS registry fallback takes over");

        var p=new HwndSourceParameters("qb-dark-frame-test");
        p.SetPosition(-8000,-8000);p.SetSize(200,120);p.WindowStyle=0x00CF0000;
        bool isWin11=Environment.OSVersion.Version.Build>=22000;
        using(var win=new HwndSource(p)){
            Check(EditorWindow.ApplyDarkTitleBar(win.Handle,true),"ApplyDarkTitleBar succeeds on top-level HWND");
            bool readOn=Widget.TryReadDarkFrame(win.Handle,out dark);
            Check(isWin11?(readOn && dark):(!readOn || dark),
                "TryReadDarkFrame reads dark frame=true on Win11 and degrades cleanly on write-only Win10");
            Check(EditorWindow.ApplyDarkTitleBar(win.Handle,false),"ApplyDarkTitleBar toggles light titlebar");
            bool readOff=Widget.TryReadDarkFrame(win.Handle,out dark);
            Check(isWin11?(readOff && !dark):(!readOff || !dark),
                "TryReadDarkFrame reads dark frame=false on Win11 and degrades cleanly on write-only Win10");
        }
    }

    static void TestPcmWavDirectImport(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-wav-direct-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            string wav48=Path.Combine(dir,"fast48k.wav");
            string wav44Mono=Path.Combine(dir,"mono44k.wav");
            string truncated=Path.Combine(dir,"truncated.wav");
            string fakeMp3=Path.Combine(dir,"sample.mp3");
            WriteSimplePcmWav(wav48,48000,2,16,480);
            WriteSimplePcmWav(wav44Mono,44100,1,16,441);
            File.WriteAllBytes(truncated,File.ReadAllBytes(wav48).Take(52).ToArray());
            File.WriteAllBytes(fakeMp3,new byte[]{0x49,0x44,0x33,0x03,0x00,0x00,0x00,0x00,0x00,0x00});

            bool fast;
            Check(CustomSounds.TryInspectPcmWav(wav48,out fast) && fast,"48kHz stereo 16-bit PCM WAV detected as fast path");
            Check(CustomSounds.TryInspectPcmWav(wav44Mono,out fast) && !fast,"44.1kHz mono 16-bit PCM WAV detected as valid non-fast-path PCM");
            Check(!CustomSounds.TryInspectPcmWav(truncated,out fast),"truncated WAV rejected");
            Check(!CustomSounds.TryInspectPcmWav(fakeMp3,out fast),"non-WAV file rejected");

            string soundsDir=Path.Combine(dir,"sounds");
            var sounds=new CustomSounds(soundsDir);
            int transcoderCalls=0;
            sounds.TestTranscoderOverride=(src,dst,ct)=>{
                transcoderCalls++;
                throw new COMException("Media Feature Pack missing",unchecked((int)0x80040154));
            };

            // 1. 48kHz stereo 16-bit PCM WAV imports directly without invoking MediaTranscoder at all.
            Task.Run(()=>sounds.SaveAsync(true,new SoundClip(wav48,"fast48k.wav"),null,CancellationToken.None)).GetAwaiter().GetResult();
            Check(transcoderCalls==0 && sounds.Press!=null && File.Exists(sounds.Press.Path),
                "48kHz stereo 16-bit WAV bypasses WinRT MediaTranscoder completely");

            // 2. Valid 44.1kHz mono PCM WAV falls back to direct copy when MediaTranscoder is unavailable (Windows N/LTSC).
            Task.Run(()=>sounds.SaveAsync(true,new SoundClip(wav44Mono,"mono44k.wav"),null,CancellationToken.None)).GetAwaiter().GetResult();
            Check(transcoderCalls==1 && sounds.Press!=null && File.Exists(sounds.Press.Path),
                "non-48kHz valid PCM WAV falls back to direct copy when Media Foundation is missing");

            // 3. MP3 on system without Media Feature Pack throws user-friendly InvalidDataException and rolls back.
            int beforeCount=Directory.GetFiles(soundsDir,"*.wav").Length;
            InvalidDataException caught=null;
            try{
                Task.Run(()=>sounds.SaveAsync(true,new SoundClip(fakeMp3,"sample.mp3"),null,CancellationToken.None)).GetAwaiter().GetResult();
            }catch(InvalidDataException ex){caught=ex;}
            Check(caught!=null && caught.Message.Contains("缺少媒体解码组件"),
                "missing Media Feature Pack on non-WAV reports clear Chinese guidance");
            Check(Directory.GetFiles(soundsDir,"*.wav").Length==beforeCount,
                "failed non-WAV import rolls back temporary WAV file cleanly");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    static void TestBoundedErrorLog(){
        string dir=Path.Combine(Path.GetTempPath(),"qb-errlog-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string logPath=Path.Combine(dir,"error.log");
        string prevPath=ErrorLog.CurrentPath;
        try{
            ErrorLog.Configure(logPath,"0.8.2");
            // 1. Privacy sanitization: strips Bearer/csrf tokens and masks UserProfile path
            string userDir=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string sanitized=ErrorLog.Sanitize("Bearer secret_tok_123 csrf_token=abc999 path="+userDir+"\\AppData");
            Check(!sanitized.Contains("secret_tok_123") && !sanitized.Contains("abc999") && sanitized.Contains("[REDACTED]"),
                "ErrorLog.Sanitize redacts auth and CSRF tokens");
            if(!string.IsNullOrEmpty(userDir) && userDir.Length>3){
                Check(!sanitized.Contains(userDir) && sanitized.Contains("%USERPROFILE%"),
                    "ErrorLog.Sanitize masks Windows user profile directory");
            }

            // 2. Deduplication / 60s repeat cooldown
            var t0=new DateTime(2026,12,13,12,0,0,DateTimeKind.Utc);
            ErrorLog.WriteAt("Quota","timeout",null,t0);
            ErrorLog.WriteAt("Quota","timeout",null,t0.AddSeconds(5));
            ErrorLog.WriteAt("Quota","timeout",null,t0.AddSeconds(10));
            string firstRead=File.ReadAllText(logPath);
            Check(firstRead.Split(new[]{"[Quota]"},StringSplitOptions.None).Length-1==1,
                "identical repeating errors within 60s are throttled to one disk write");
            ErrorLog.WriteAt("Quota","timeout",null,t0.AddSeconds(65));
            string secondRead=File.ReadAllText(logPath);
            Check(secondRead.Contains("(+2 repeated)"),
                "after cooldown expires, suppressed repeat count is reported cleanly");

            // 3. Hard disk-space cap: writing ~360 KB rotates into single .1 backup and stays <= 264 KB total
            string bigDetail=new string('X',1800);
            for(int i=0;i<200;i++){
                ErrorLog.WriteAt("Stress","err-"+i,bigDetail,t0.AddMinutes(i+2),true);
            }
            string bakPath=logPath+".1";
            Check(File.Exists(bakPath),"oversized error.log rotates into error.log.1");
            long totalBytes=(File.Exists(logPath)?new FileInfo(logPath).Length:0)+(File.Exists(bakPath)?new FileInfo(bakPath).Length:0);
            Check(totalBytes<=ErrorLog.MaxFileBytes*2+8192,
                "error.log + error.log.1 total disk usage stays strictly bounded (~256 KB cap), actual="+totalBytes);
        }finally{
            ErrorLog.Configure(prevPath);
            if(Directory.Exists(dir))Directory.Delete(dir,true);
        }
    }

    internal static void Run(){
        TestProcessPathLookup();
        TestToastCandidateOrderAndFallback();
        TestZOrderInsertAfterFiltering();
        TestMixedDpiCompensation();
        TestSoftwareRenderMode();
        TestDarkTitleBarHelper();
        TestPcmWavDirectImport();
        TestBoundedErrorLog();
        Console.WriteLine("PASS windows compatibility audit (QueryFullProcessImageName, Win10 toast+shortcut+WinRT isolation, Z-order cloaked/topmost filter, mixed-DPI compensation, software render toggle, DWM dark Win10/11 fallback, PCM WAV direct import, bounded error log)");
    }
}
