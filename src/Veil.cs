using System;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.IO;
using System.Text;
// No display mode changes. The non-activating windows pass input through.
public sealed class Veil : Form
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint state);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [StructLayout(LayoutKind.Sequential)] struct Device {
        public ushort page, usage;
        public uint flags;
        public IntPtr target;
    }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Device[] list, uint count, int size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint header);

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get {
            var p = base.CreateParams;
            // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT
            p.ExStyle |= 0x080800A0;
            return p;
        }
    }
    public Veil(Rectangle bounds) {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        TopMost = true;
        Bounds = bounds;
    }
    public void Display(Rectangle bounds) {
        if (!SetLayeredWindowAttributes(Handle, 0, 255, 2) ||
            !SetWindowDisplayAffinity(Handle, 0x11))
            throw new InvalidOperationException("Windows could not enable the click-through capture-excluded layer.");
        Show();
        Bounds = bounds;
    }

    [DllImport("user32.dll", CharSet=CharSet.Unicode, EntryPoint="GetRawInputDeviceInfoW", ExactSpelling=true)]
    static extern uint DeviceName(IntPtr handle, uint query, System.Text.StringBuilder text, ref uint capacity);
    public static bool LocalDevice(string name) {
        if (String.IsNullOrEmpty(name)) return false;
        string path=name.ToUpperInvariant();
        return !path.Contains("HID_DEVICE_SYSTEM_VHF") && !path.Contains("#VHF#")
            && !path.Contains("ROOT#RDP") && !path.Contains("VIRTUAL");
    }
    static bool LocalDevice(IntPtr handle) {
        if (handle==IntPtr.Zero) return false;
        uint size=1024;
        var name=new System.Text.StringBuilder((int)size);
        uint n=DeviceName(handle,0x20000007,name,ref size);
        return n!=0 && n!=uint.MaxValue && LocalDevice(name.ToString());
    }
    // Observe raw hardware activity without taking focus or storing keystrokes.
    public static bool wake;
    public void Listen() {
        Device[] devices = {
            new Device {page=1, usage=2, flags=0x100, target=Handle},
            new Device {page=1, usage=6, flags=0x100, target=Handle}
        };
        if (!RegisterRawInputDevices(devices,2,Marshal.SizeOf(typeof(Device))))
            throw new InvalidOperationException("Input notifications are unavailable.");
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x0010) wake=true; // WM_CLOSE on the cover
        if (m.Msg == 0x00FF && !wake) {
            uint header = (uint)(8 + 2 * IntPtr.Size);
            uint size = 64;
            IntPtr p = Marshal.AllocHGlobal((int)size);
            try {
                uint read = GetRawInputData(m.LParam, 0x10000003, p, ref size, header);
                if (read != uint.MaxValue && read >= header+6) {
                    int kind = Marshal.ReadInt32(p);
                    // Ignore key releases (including Enter used to launch) and mouse movement.
                    bool keyDown=kind==1 && (Marshal.ReadInt16(p,(int)header+2) & 1)==0;
                    bool click=kind==0 && (Marshal.ReadInt16(p,(int)header+4) & 0x155)!=0;
                    if ((keyDown || click) && LocalDevice(Marshal.ReadIntPtr(p,8)))
                        wake = true;
                }
            } finally { Marshal.FreeHGlobal(p); }
        }
        base.WndProc(ref m);
    }
    static bool Down(int key) { return GetAsyncKeyState(key)<0; }
    static void Clear(List<Veil> layers) {
        foreach (var layer in layers) layer.Dispose();
        layers.Clear();
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int left,top,right,bottom; }
    delegate bool MonitorCallback(IntPtr display, IntPtr dc, ref Rect bounds, IntPtr data);
    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,MonitorCallback callback,IntPtr data);
    static Rectangle[] LayoutNow() {
        var screens=new List<Rectangle>();
        MonitorCallback add=delegate(IntPtr display,IntPtr dc,ref Rect rect,IntPtr data) {
            if (rect.right>rect.left && rect.bottom>rect.top)
                screens.Add(Rectangle.FromLTRB(rect.left,rect.top,rect.right,rect.bottom));
            return true;
        };
        if (!EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,add,IntPtr.Zero)) return new Rectangle[0];
        return screens.ToArray();
    }

    // Keep existing covers up while Windows switches monitors or resolutions.
    static void UpdateCovers(List<Veil> layers,Rectangle[] screens) {
        if (screens.Length==0) return;
        bool same=screens.Length==layers.Count;
        for (int i=0;same && i<screens.Length;i++)
            same=layers[i].Visible && layers[i].Bounds==screens[i];
        if (same) return;
        var next=new List<Veil>();
        try {
            foreach (var rect in screens) {
                var cover=new Veil(rect);
                next.Add(cover);
                cover.Display(rect);
            }
            next[0].Listen();
        } catch { Clear(next); throw; }
        Clear(layers);
        layers.AddRange(next);
    }

    internal static readonly string LogFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskVeil", "logs");
    static bool logError;
    static void RecordSwitch(bool on) {
        try { AppendSwitch(LogFolder, on); }
        catch (IOException) { logError=true; }
        catch (UnauthorizedAccessException) { logError=true; }
    }

    internal static void AppendSwitch(string folder, bool on) {
        string line=DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture)
            +(on?" 开\r\n":" 关\r\n");
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"off.log");
        var info=new FileInfo(file);
        if(info.Exists && info.Length+32>256*1024) {
            string last=Path.Combine(folder,"off.previous.log");
            if(File.Exists(last))File.Replace(file,last,null);
            else File.Move(file,last);
        }
        File.AppendAllText(file,line,new UTF8Encoding(false));
    }

    internal static string PhotoDirectory {
        get { return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "off-photos")); }
    }

    internal static bool ParseOptions(string[] args) {
        if (args.Length == 0) return false;
        if (args.Length == 1 && args[0] == "--camera") return true;
        throw new ArgumentException("PrivacyScreen.exe [--status | --camera]");
    }

    [STAThread]
    public static void Main(string[] args) {
        try {
            if (args.Length == 1 && args[0] == "--status") {
                MessageBox.Show(OffStatus.Snapshot(), "防窥屏");
                return;
            }
            Run(args);
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"防窥屏", MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
    public static void Run(string[] args) {
        bool useCamera = ParseOptions(args);
        bool first;
        using (var stop=new EventWaitHandle(false,EventResetMode.ManualReset,
                   @"Local\DeskVeil.Switch.v1",out first)) {
            if (!first) { stop.Set(); return; }
            IntPtr context=SetThreadDpiAwarenessContext((IntPtr)(-4));
            uint prior=SetThreadExecutionState(0x80000003);
            var layers=new List<Veil>();
            ExitC10 camera=null;
            bool armed=false;
            string photoError=null;
            try {
                if (useCamera) {
                    string folder = PhotoDirectory;
                    camera = new ExitC10(folder);
                }
                if (prior==0 || context==IntPtr.Zero)
                    throw new InvalidOperationException("Unable to initialize desktop display mode.");
                UpdateCovers(layers,LayoutNow());
                if(layers.Count>0){armed=true;RecordSwitch(true);}

                if (camera != null) camera.Start();
                using (var timer=new System.Windows.Forms.Timer()) {
                    timer.Interval=120;
                    Exception failure=null;
                    timer.Tick+=delegate {
                        try {
                            if (wake || stop.WaitOne(0) || (Down(17) && Down(18) && Down(121))) {
                                Application.ExitThread();
                                return;
                            }
                            UpdateCovers(layers,LayoutNow());
                            if(!armed && layers.Count>0){armed=true;RecordSwitch(true);}
                        } catch (Exception e) { failure=e; Application.ExitThread(); }
                    };
                    timer.Start();
                    Application.Run();
                    if (failure!=null) throw failure;
                }
            } finally {
                // Remove the overlay first. A monitor layout update alone never fires the camera.
                Clear(layers);
                if(armed) {
                    if(camera!=null)camera.BeginCapture();
                    RecordSwitch(false);
                }
                if (prior!=0) SetThreadExecutionState(prior | 0x80000000);
                if (context!=IntPtr.Zero) SetThreadDpiAwarenessContext(context);
                if(camera!=null) {
                    using(camera) {
                        if(armed)photoError=camera.Capture();
                    }
                }
            }
            if(logError)photoError=(photoError==null?"":photoError+"\r\n")+"防窥屏开关日志写入失败，请检查 "+LogFolder;
            if(photoError!=null) throw new IOException(photoError);
        }
    }
}
