using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Rect = OffStatus.Rect;

internal static class Tests {
    static int count;
    static void Check(bool pass, string name) {
        if (!pass) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        count++;
    }

    static bool Rejects(Action action) {
        try { action(); }
        catch (ArgumentException) { return true; }
        return false;
    }

    static void Main() {
        var project = Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        Check(Veil.PhotoDirectory == Path.Combine(project.FullName, "off-photos"), "workspace photo directory");
        Check(!Veil.ParseOptions(new string[0]), "camera off by default");
        Check(Veil.ParseOptions(new[]{"--camera"}), "explicit camera");
        Check(Rejects(() => Veil.ParseOptions(new[]{"--cam"})), "unknown option");
        Check(Rejects(() => ExitC10.ReadAddress(null)), "missing address");
        Check(Rejects(() => ExitC10.ReadAddress("example.org/path")), "non-IP input");
        Check(ExitC10.ReadAddress("192.0.2.1") == "192.0.2.1", "IPv4");
        Check(!Veil.LocalDevice("ROOT#RDP") && !Veil.LocalDevice("hid#vhf#mouse")
            && !Veil.LocalDevice("virtual") && !Veil.LocalDevice(""), "virtual input");
        Check(Veil.LocalDevice("HID#VID_TEST"), "local input");
        var screens = new List<Rect> { new Rect(-800,0,0,600), new Rect(0,0,800,600) };
        var layers = new List<Rect> { new Rect(-800,0,0,600), new Rect(0,0,799,600) };
        Check(OffStatus.Covered(screens, layers) == 1, "one pixel gap");
        layers.Add(new Rect(0,0,800,600));
        Check(OffStatus.Covered(screens, layers) == 2, "two monitors");

        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PrivacyScreen-" + Guid.NewGuid().ToString("N"));
        try {
            string file = Path.Combine(dir,"off.log");
            string prev = Path.Combine(dir,"off.previous.log");
            Veil.AppendSwitch(dir, true);
            Veil.AppendSwitch(dir, false);
            string[] lines = File.ReadAllLines(file);
            Check(lines.Length == 2 && Regex.IsMatch(lines[0], @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} 开$")
                && lines[1].EndsWith(" 关"), "switch timestamps only");
            for (int i = 0; i < 2; i++) {
                using (var stream = File.OpenWrite(file)) stream.SetLength(256 * 1024);
                Veil.AppendSwitch(dir, true);
                Check(new FileInfo(prev).Length == 256 * 1024 && File.ReadAllLines(file).Length == 1
                    && Directory.GetFiles(dir).Length == 2, "rotation " + (i+1));
            }
        } finally {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        Console.WriteLine("{0} checks passed", count);
    }
}
