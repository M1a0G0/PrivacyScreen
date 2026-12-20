using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class OffStatus {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect {
        public int left,top,right,bottom;
        public Rect(int l,int t,int r,int b) {left=l;top=t;right=r;bottom=b;}
    }
    delegate bool MonitorProc(IntPtr h, IntPtr dc, ref Rect r, IntPtr param);
    delegate bool WindowProc(IntPtr h, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,MonitorProc fn,IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc fn,IntPtr p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowLongW(IntPtr h,int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out int data,int size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr OpenEvent(uint access,bool inherit,string name);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public static int Covered(List<Rect> monitors,List<Rect> layers) {
        int n=0;
        foreach(var m in monitors) foreach(var w in layers)
            if(w.left<=m.left && w.right>=m.right && w.top<=m.top && w.bottom>=m.bottom) {n++;break;}
        return n;
    }
    static string Read(out bool complete) {
        complete=false;
        // Request SYNCHRONIZE only. Opening this handle cannot signal the exit event.
        IntPtr ev=OpenEvent(0x100000,false,@"Local\DeskVeil.Switch.v1");
        if(ev==IntPtr.Zero)
            return Marshal.GetLastWin32Error()==2 ? "未检测到 DeskVeil 运行" : "无法读取运行状态";
        try {
            var monitors=new List<Rect>();
            var layers=new List<Rect>();
            if(!EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr h,IntPtr dc,ref Rect r,IntPtr p){
                monitors.Add(r);return true;
            },IntPtr.Zero) || monitors.Count==0) return "暂时无法读取屏幕布局";
            const uint style=0x080800A8;
            if(!EnumWindows(delegate(IntPtr h,IntPtr p){
                if((GetWindowLongW(h,-20)&style)!=style || !IsWindowVisible(h) || IsIconic(h))return true;
                int pid,cloaked;
                GetWindowThreadProcessId(h,out pid);
                if(pid<=0 || (DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0))return true;
                try {
                    using(var proc=System.Diagnostics.Process.GetProcessById(pid)) {
                        if(!String.Equals(proc.ProcessName,"DeskVeil",StringComparison.OrdinalIgnoreCase))return true;
                    }
                } catch(Exception) {return true;}
                Rect r;
                if(GetWindowRect(h,out r))layers.Add(r);
                return true;
            },IntPtr.Zero))return "无法读取遮罩窗口";
            if(WaitForSingleObject(ev,0)!=258)return "脚本正在退出或状态不可用";
            int n=Covered(monitors,layers);
            complete=n==monitors.Count;
            return String.Format("检测到遮罩覆盖 {0}/{1} 块活动屏幕",n,monitors.Count);
        } finally { CloseHandle(ev); }
    }
    public static string Snapshot() {
        IntPtr old=SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {bool yes;return Read(out yes);}
        finally {if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    }
}
