using System;
using System.Threading;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
// C10 main stream. Keep at most one compressed GOP in RAM and never write
// video. Only a new, complete frame arriving AFTER the cover goes away can win.
sealed class ExitC10 : IDisposable {
    readonly string LocalIp, Host, Url, Encoder;
    internal static string ReadAddress(string value) {
        IPAddress ip;
        if (!IPAddress.TryParse(value, out ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            ip.ToString() != value || ip.Equals(IPAddress.Any) || ip.GetAddressBytes()[0] >= 224)
            throw new ArgumentException("请检查 DESKVEIL_BIND 和 DESKVEIL_CAMERA 的 IPv4 地址。");
        return ip.ToString();
    }

    const int BufferLimit=4*1024*1024;
    const int AimMs=280;
    readonly string directory;
    readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
    readonly byte[] packet=new byte[65536], prefix={0,0,0,1};
    readonly MemoryStream group=new MemoryStream(65536);
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    readonly ManualResetEvent fresh=new ManualResetEvent(false);
    readonly object gate=new object();
    readonly Thread receiver;
    TcpClient client;
    long trigger=-1,frameTime=-1;
    DateTime received;
    int pictureCount;
    bool finished;
    public long ElapsedToFrame {get {return frameTime-trigger;}}
    public long ElapsedToSave {get;private set;}
    public int BufferBytes {get{return group.Capacity;}}
    public string Saved {get;private set;}
    public ExitC10(string dir) {
        LocalIp = ReadAddress(Environment.GetEnvironmentVariable("DESKVEIL_BIND"));
        Host = ReadAddress(Environment.GetEnvironmentVariable("DESKVEIL_CAMERA"));
        Url = "rtsp://" + Host + "/stream=0";
        Encoder = Environment.GetEnvironmentVariable("DESKVEIL_FFMPEG");
        if (String.IsNullOrEmpty(Encoder) || Encoder.Length < 4 || Encoder[1] != ':' ||
            Encoder[2] != '\\' || !File.Exists(Encoder) ||
            !String.Equals(Path.GetFileName(Encoder), "ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请将 DESKVEIL_FFMPEG 指向本机可信的 ffmpeg.exe 绝对路径。");
        directory=dir;
        receiver=new Thread(Receive){Name="C10 compressed stream",IsBackground=true};
    }
    public void Start() {
        receiver.Start();
    }
    static int U16(byte[] b,int pos){return (b[pos]<<8)|b[pos+1];}
    static uint U32(byte[] b,int pos){return ((uint)U16(b,pos)<<16)|(uint)U16(b,pos+2);}
    static void ReadBytes(Stream s,byte[] b,int offset,int count) {
        while(count>0){
            int got=s.Read(b,offset,count);
            if(got<=0)throw new EndOfStreamException();
            offset+=got; count-=got;
        }
    }
    static void Send(Stream s,string method,string url,int n,string headers) {
        byte[] bytes=Encoding.ASCII.GetBytes(method+" "+url+" RTSP/1.0\r\nCSeq: "+n+
            "\r\nUser-Agent: C10-Exit-Photo\r\n"+headers+"\r\n");
        s.Write(bytes,0,bytes.Length);
    }
    string Response(Stream s,int first) {
        if(first!='R')throw new IOException();
        int i=1;
        packet[0]=(byte)first;
        while(i<8192) {
            int c=s.ReadByte();
            if(c<0)throw new IOException();
            packet[i++]=(byte)c;
            if(i>=4 && U32(packet,i-4)==0x0d0a0d0a)break;
        }
        string header=Encoding.ASCII.GetString(packet,0,i);
        if(i>=8192 || !header.StartsWith("RTSP/1.0 200"))throw new IOException();
        string session="";
        foreach(string line in header.Split('\n')){
            if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)){
                int length=Int32.Parse(line.Substring(15).Trim());
                if(length<0 || length>packet.Length)throw new IOException();
                ReadBytes(s,packet,0,length);
            }
            if(line.StartsWith("Session:",StringComparison.OrdinalIgnoreCase))
                session=line.Substring(8).Split(';')[0].Trim();
        }
        return session;
    }
    void Receive() {
        while(!stop.WaitOne(0)) {
            try {
                using(var tcp=new TcpClient(new IPEndPoint(IPAddress.Parse(LocalIp),0))) {
                    lock(gate){ if(finished)return;client=tcp; }
                    tcp.ReceiveTimeout=1800; tcp.SendTimeout=800; tcp.NoDelay=true;
                    tcp.Connect(IPAddress.Parse(Host),554);
                    using(NetworkStream s=tcp.GetStream()) {
                        Send(s,"DESCRIBE",Url,1,"Accept: application/sdp\r\n");
                        Response(s,s.ReadByte());
                        Send(s,"SETUP",Url+"/trackID=1",2,"Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
                        string id=Response(s,s.ReadByte());
                        if(id.Length==0 || id.Length>256 || id.Contains("\r"))throw new IOException();
                        string session="Session: "+id+"\r\n";
                        Send(s,"PLAY",Url,3,session+"Range: npt=0.000-\r\n");
                        Response(s,s.ReadByte());
                        ReadStream(s,session);
                    }
                }
            } catch(Exception) { /* Disconnected: do not reuse any previous picture. */ }
            lock(gate){client=null; if(finished)return;}
            if(stop.WaitOne(1600))return;
        }
    }
    void ReadStream(NetworkStream s,string session) {
        group.SetLength(0);
        pictureCount=0;
        int previous=-1,frag=-1,paramsSeen=0,cseq=4;
        long keepAt=clock.ElapsedMilliseconds+20000,prevTime=-1;
        uint lastPts=0,fragmentPts=0;
        double jitter=0;
        while(!stop.WaitOne(0)) {
            int first=s.ReadByte();
            if(first!='$'){Response(s,first);continue;}
            ReadBytes(s,packet,0,3);
            int channel=packet[0],end=U16(packet,1);
            ReadBytes(s,packet,0,end);
            if(channel!=0 || end<14 || (packet[1]&127)!=96)continue;
            if(clock.ElapsedMilliseconds>=keepAt) {
                Send(s,"OPTIONS",Url,cseq++,session);
                keepAt=clock.ElapsedMilliseconds+20000;
            }
            int seq=U16(packet,2);
            if(previous>=0 && seq!=((previous+1)&65535))throw new IOException();
            previous=seq;
            int pos=12+4*(packet[0]&15);
            if((packet[0]&16)!=0)pos+=4+4*U16(packet,pos+2);
            if((packet[0]&32)!=0)end-=packet[end-1];
            if(pos+2>end || (packet[0]>>6)!=2)throw new IOException();
            bool mark=(packet[1]&128)!=0;
            uint pts=U32(packet,4);
            int kind=(packet[pos]>>1)&63;
            bool start=true;
            if(kind==49) {
                if(pos+3>=end)throw new IOException();
                int f=packet[pos+2]; kind=f&63; start=(f&128)!=0;
                if(start){
                    if(frag>=0)throw new IOException();
                    frag=kind;fragmentPts=pts;
                    packet[pos+2]=packet[pos+1];
                    packet[pos+1]=(byte)((packet[pos]&129)|(kind<<1));
                    pos++;
                } else {
                    if(frag!=kind || pts!=fragmentPts)throw new IOException();
                    pos+=3;
                }
                if((f&64)!=0)frag=-1;
            } else if(kind>=48 || frag>=0) throw new IOException();
            if(kind==32 && start){
                group.SetLength(0);pictureCount=0;paramsSeen=1;
            }
            if(kind==33)paramsSeen|=2;
            if(kind==34)paramsSeen|=4;
            if((paramsSeen&1)==0)continue;
            if(group.Length+end-pos+4>BufferLimit)throw new IOException();
            if(start)group.Write(prefix,0,4);
            group.Write(packet,pos,end-pos);
            if(!mark || kind>=32)continue;
            if(frag>=0 || paramsSeen!=7)throw new IOException();
            if(pictureCount==0 && (kind<16 || kind>23)){paramsSeen=0;continue;}
            pictureCount++;
            long now=clock.ElapsedMilliseconds;
            // Reject a backed-up TCP stream, duplicate timestamps and stalled frames.
            if(prevTime>=0){
                double span=unchecked(pts-lastPts)/90.0;
                if(span<=0 || span>1500)throw new IOException();
                jitter=Math.Max(0,jitter+now-prevTime-span);
                if(jitter>450)throw new IOException();
            }
            prevTime=now;lastPts=pts;
            long edge=Interlocked.Read(ref trigger);
            if(edge<0 || now-edge<AimMs+jitter || now-edge>=1000)continue;
            lock(gate) {
                if(finished)return;
                frameTime=now;
                received=DateTime.Now;
                finished=true;
                fresh.Set();
            }
            try {Send(s,"TEARDOWN",Url,cseq,session);}catch{}
            return;
        }
    }
    byte[] Encode() {
        string filter="select=eq(n\\,"+(pictureCount-1)+"),hflip,vflip";
        using(var p=new System.Diagnostics.Process()) {
            p.StartInfo=new System.Diagnostics.ProcessStartInfo(Encoder,
                "-nostdin -hide_banner -loglevel error -xerror -f hevc -threads 3 -i pipe:0 -an -vf "+
                filter+" -frames:v 1 -c:v mjpeg -threads 2 -q:v 2 -f image2pipe pipe:1"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true};
            p.Start();p.BeginErrorReadLine();
            using(var limit=new System.Threading.Timer(delegate{try{if(!p.HasExited)p.Kill();}catch{}},null,1800,-1))
            using(var jpg=new MemoryStream()){
                try {
                    using(Stream input=p.StandardInput.BaseStream)group.WriteTo(input);
                    p.StandardOutput.BaseStream.CopyTo(jpg);
                    if(!p.WaitForExit(400)||p.ExitCode!=0)throw new IOException();
                    byte[] buf=jpg.ToArray();
                    if(buf.Length<512 || buf[0]!=255 || buf[1]!=216 || buf[buf.Length-2]!=255 || buf[buf.Length-1]!=217)
                        throw new IOException();
                    return buf;
                } finally {try{if(!p.HasExited)p.Kill();}catch{}}
            }
        }
    }
    public void BeginCapture() {
        Interlocked.CompareExchange(ref trigger,clock.ElapsedMilliseconds,-1);
    }
    public string Capture() {
        long begin=Interlocked.Read(ref trigger);
        if(!fresh.WaitOne(1000) || frameTime<begin || frameTime-begin>=1000)
            return "C10 在解除黑屏后 1 秒内没有返回新画面，未保存照片。请检查相机供电及有线网口。";
        try {
            byte[] jpeg=Encode();
            Directory.CreateDirectory(directory);
            string path=Path.Combine(directory,"C10_"+received.ToString("yyyyMMdd_HHmmss_fff",System.Globalization.CultureInfo.InvariantCulture)+"_+"+ElapsedToFrame+"ms.jpg");
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                file.Write(jpeg,0,jpeg.Length);
                file.Flush(true);
            }
            Saved=path;
            ElapsedToSave=clock.ElapsedMilliseconds-begin;
            return null;
        } catch(Exception e) {
            return "C10 照片保存失败。请检查 FFmpeg 和项目 off-photos 文件夹。\r\n"+e.Message;
        }
    }
    public void Dispose() {
        stop.Set();
        lock(gate){
            finished=true;
            if(client!=null)try{client.Close();}catch{}
        }
        if(!receiver.IsAlive || receiver.Join(150)){
            fresh.Dispose();stop.Dispose();group.Dispose();
        }
    }
}
