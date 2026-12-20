using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

internal class EditorWindow : Window {
    const int DwmwaUseImmersiveDarkMode=20;
    const int DwmwaUseImmersiveDarkModeBefore20H1=19;
    const int WmNcActivate=0x0086;
    static readonly int OsBuild=Environment.OSVersion.Version.Build;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr z,int x,int y,int cx,int cy,uint flags);
    bool currentDark;
    bool appliedTitleBarSet,appliedTitleBarDark;

    protected EditorWindow(ResourceDictionary theme,bool dark){
        currentDark=dark;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=13;
        UseLayoutRounding=true;
        if(SystemParameters.HighContrast)return;
        Resources.MergedDictionaries.Add(theme);
        SetResourceReference(BackgroundProperty,"EditorCanvas");
        SetResourceReference(ForegroundProperty,"MenuInk");
        SourceInitialized+=(s,e)=>RefreshTitleBarTheme(currentDark);
        ContentRendered+=(s,e)=>{
            if(!SystemParameters.HighContrast && NeedsWin10TitleBarRepaint(OsBuild) && currentDark){
                RepaintWin10TitleBar(new WindowInteropHelper(this).Handle);
            }
        };
    }
    internal static bool NeedsWin10TitleBarRepaint(int osBuild){
        // Windows 11 repaints the title bar automatically on DwmSetWindowAttribute;
        // Windows 10 (<22000) keeps the stale caption color until a non-client frame refresh.
        return osBuild>0 && osBuild<22000;
    }
    static void RepaintWin10TitleBar(IntPtr hwnd){
        if(hwnd==IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))return;
        bool active=GetActiveWindow()==hwnd;
        SendMessage(hwnd,WmNcActivate,active?IntPtr.Zero:new IntPtr(1),IntPtr.Zero);
        SendMessage(hwnd,WmNcActivate,active?new IntPtr(1):IntPtr.Zero,IntPtr.Zero);
        SetWindowPos(hwnd,IntPtr.Zero,0,0,0,0,0x0037); // SWP_NOSIZE|SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED
    }
    internal void RefreshTitleBarTheme(bool dark){
        currentDark=dark;
        if(SystemParameters.HighContrast)return;
        var hwnd=new WindowInteropHelper(this).Handle;
        if(hwnd==IntPtr.Zero)return;
        if(appliedTitleBarSet && appliedTitleBarDark==dark)return;
        if(ApplyDarkTitleBar(hwnd,dark)){
            appliedTitleBarSet=true;
            appliedTitleBarDark=dark;
        }
    }
    internal static bool ApplyDarkTitleBar(IntPtr hwnd,bool dark){
        if(hwnd==IntPtr.Zero)return false;
        int value=dark?1:0;
        // Win10 20H1+ and Win11 use attribute 20; Win10 1809-1909 used undocumented attribute 19.
        bool applied=DwmSetWindowAttribute(hwnd,DwmwaUseImmersiveDarkMode,ref value,sizeof(int))==0
            || DwmSetWindowAttribute(hwnd,DwmwaUseImmersiveDarkModeBefore20H1,ref value,sizeof(int))==0;
        if(applied && NeedsWin10TitleBarRepaint(OsBuild))RepaintWin10TitleBar(hwnd);
        return applied;
    }
}
