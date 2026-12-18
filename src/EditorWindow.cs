using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

internal class EditorWindow : Window {
    const int DwmwaUseImmersiveDarkMode=20;
    const int DwmwaUseImmersiveDarkModeBefore20H1=19;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    protected EditorWindow(ResourceDictionary theme,bool dark){
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=13;
        UseLayoutRounding=true;
        if(SystemParameters.HighContrast)return;
        Resources.MergedDictionaries.Add(theme);
        SetResourceReference(BackgroundProperty,"EditorCanvas");
        SetResourceReference(ForegroundProperty,"MenuInk");
        SourceInitialized+=(s,e)=>RefreshTitleBarTheme(dark);
    }
    internal void RefreshTitleBarTheme(bool dark){
        if(SystemParameters.HighContrast)return;
        var hwnd=new WindowInteropHelper(this).Handle;
        if(hwnd==IntPtr.Zero)return;
        ApplyDarkTitleBar(hwnd,dark);
    }
    internal static bool ApplyDarkTitleBar(IntPtr hwnd,bool dark){
        if(hwnd==IntPtr.Zero)return false;
        int value=dark?1:0;
        // Win10 20H1+ and Win11 use attribute 20; Win10 1809-1909 used undocumented attribute 19.
        if(DwmSetWindowAttribute(hwnd,DwmwaUseImmersiveDarkMode,ref value,sizeof(int))==0)return true;
        return DwmSetWindowAttribute(hwnd,DwmwaUseImmersiveDarkModeBefore20H1,ref value,sizeof(int))==0;
    }
}
