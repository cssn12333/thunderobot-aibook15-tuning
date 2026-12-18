using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// A read-only CPU-Z companion. A sampled ideal processor, system-wide load
// or soft CPU set is never presented as a thread's past execution location.
internal static class CpuZObservation {
    [StructLayout(LayoutKind.Sequential)] struct Processor { public ushort group;public byte number,reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Affinity { public UIntPtr mask;public ushort group,a,b,c; }
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access,bool inherit,uint id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr h,out long created,out long ended,out long system,out long user);
    [DllImport("kernel32.dll")] static extern bool GetThreadGroupAffinity(IntPtr h,out Affinity a);
    [DllImport("kernel32.dll")] static extern bool GetThreadIdealProcessorEx(IntPtr h,out Processor p);
    [DllImport("kernel32.dll")] static extern bool GetThreadSelectedCpuSets(IntPtr h,uint[] ids,uint count,out uint actual);
    internal struct Info {
        public int Id;
        public long Created,Ticks;
        public string Mask,Ideal,Only,Sets;
    }
    internal static string Decode(ulong m){
        if(m==0 || (m&(m-1))!=0)return "";
        int n=0;while((m>>=1)!=0)n++;return n.ToString(CultureInfo.InvariantCulture);
    }
    internal static bool Read(int id,out Info entry){
        entry=new Info{Id=id};
        IntPtr h=OpenThread(0x0800,false,(uint)id);
        if(h==IntPtr.Zero)return false;
        try{
            long end,sys,usr;
            if(!GetThreadTimes(h,out entry.Created,out end,out sys,out usr) || end!=0)return false;
            entry.Ticks=sys+usr;
            Processor p; Affinity a;
            if(GetThreadIdealProcessorEx(h,out p) && p.group==0)entry.Ideal=p.number.ToString();
            if(GetThreadGroupAffinity(h,out a) && a.group==0){
                ulong m=a.mask.ToUInt64();
                entry.Mask="0x"+m.ToString("X");
                entry.Only=Decode(m);
            }
            uint count;
            if(GetThreadSelectedCpuSets(h,new uint[64],64,out count))entry.Sets=count.ToString();
            return true;
        }finally{CloseHandle(h);}
    }
    internal sealed class Observer {
        Dictionary<int,Info> previous=new Dictionary<int,Info>();
        Stopwatch clock=Stopwatch.StartNew();
        int lastCount;
        public int Readable,Full,Single,Restricted,OnZero,OnFav;
        public void Tick(Process p,TextWriter csv){
            p.Refresh();var snap=new Dictionary<int,Info>();
            int total=0;
            foreach(ProcessThread th in p.Threads){
                using(th){
                    total++;Info e;
                    try{if(Read(th.Id,out e))snap[e.Id]=e;}
                    catch(InvalidOperationException){}
                }
            }
            double elapsed=clock.Elapsed.TotalSeconds;
            clock.Restart();
            int pairs=0;double sum=0,top=0;
            Info peak=new Info();string stable="";
            foreach(var x in snap.Values){
                Info old;
                if(!previous.TryGetValue(x.Id,out old) || x.Created!=old.Created || x.Ticks<old.Ticks)continue;
                double ratio=(x.Ticks-old.Ticks)*1e-7/Math.Max(elapsed,.001);
                pairs++;sum+=ratio;
                if(ratio>top){top=ratio;peak=x;stable=x.Mask!=null && old.Mask==x.Mask ? x.Only:"";}
            }
            int prior=lastCount;lastCount=total;previous=snap;
            if(elapsed<.20 || elapsed>2.0 || pairs==0)return;
            Readable++;
            // Demand complete coverage for a claim about the process at both samples.
            bool complete=prior==total && total==pairs && snap.Count==total;
            if(complete)Full++;
            bool one=complete && sum>=.72 && sum<=1.40 && top>=.68;
            if(one){
                Single++;
                if(!String.IsNullOrEmpty(stable)){
                    Restricted++;
                    if(stable=="0" || stable=="1")OnZero++;
                    if(stable=="10" || stable=="11" || stable=="12" || stable=="13")OnFav++;
                }
            }
            csv.WriteLine("{0:HH:mm:ss.fff},{1:F3},{2},{3},{4:F3},{5:F3},{6},{7},{8},{9},{10}",
                DateTime.Now,elapsed,total,pairs,sum,top,peak.Mask,peak.Ideal,peak.Sets,stable,one?1:0);
        }
    }
    static int Main(string[] args){
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        try{
            int seconds;
            if(args.Length!=2 || !int.TryParse(args[0],out seconds) || seconds<5 || seconds>180 || IntPtr.Size!=8 ||
                Environment.ProcessorCount!=22 || !(Convert.ToString(Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",""))).Contains("155H"))
                throw new Exception("仅适用于本机 155H 的 22 线程布局。");
            var names=new[]{"cpuz_x64","cpuz_x32","cpuz_x86","cpuz","cpu-z"};
            var candidates=names.SelectMany(s=>Process.GetProcessesByName(s)).ToArray();
            if(candidates.Length!=1)throw new Exception("请先打开一个 CPU-Z 实例。观察工具不会启动、修改或结束它。");
            var tool=new Observer();
            using(var proc=candidates[0])
            using(var file=new StreamWriter(new FileStream(args[1],FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false))){
                file.WriteLine("time,dt,threads,paired,process_cores,top_thread_cores,top_allowed_mask,top_ideal_lp,top_selected_set_count,only_lp_both_samples,single_candidate");
                Console.WriteLine("可在 CPU-Z 的 Bench 页运行测试。采样 {0} 秒，读取线程时间和允许范围。",seconds);
                var sw=Stopwatch.StartNew();
                while(sw.Elapsed.TotalSeconds<seconds && !proc.HasExited){
                    try{tool.Tick(proc,file);}
                    catch(InvalidOperationException){if(!proc.HasExited)throw;break;}
                    Thread.Sleep(400);
                }
            }
            if(tool.Readable==0)throw new Exception("没有可读的线程时间样本，可能是权限或进程已退出。");
            Console.WriteLine("可读 {0} 段，线程覆盖完整 {1} 段，疑似单线程负载 {2} 段。",tool.Readable,tool.Full,tool.Single);
            Console.WriteLine("其中主忙线程在两端只允许相同一个逻辑处理器的有 {0} 段。CPU 0/1 共 {1} 段，CPU 10–13 共 {2} 段。",tool.Restricted,tool.OnZero,tool.OnFav);
            Console.WriteLine("允许范围和理想处理器均不能还原区间内的实际迁移，也不能判定约束的来源。");
            Console.WriteLine(args[1]);return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
    }
}
