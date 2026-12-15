using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Globalization;
using System.Security.Cryptography;
using System.IO;
using System.IO.Compression;

// The topology in End() only applies to the verified 22-thread 155H.
// A completed iteration is sampled on the logical processor that returned it.
// This estimates placement, not continuous per-core time. Package energy is measured in J.
public static partial class EnergyWork {
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessorNumber();
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern IntPtr SetThreadAffinityMask(IntPtr thread,IntPtr mask);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    static PackageMeter pkg=new PackageMeter(); static CoreMeter ia=new CoreMeter();
    static Process proc=Process.GetCurrentProcess();
    static long iv,kv,uv,ev,bv,ei,bi,pc;
    static Stopwatch timer=new Stopwatch();
    static int[] totals=new int[22];
    static double[] times;
    static long ops;
    [ThreadStatic] static uint sink;
    static byte[] buf;
    public const string Header="sec,pkgW,iaW,joule,busy,process_ms,work,rate,jPerUnit,p50ms,p95ms,p99ms,pctP,pctFav,pctE,pctLP,errors";
    static void Begin(){
        Array.Clear(totals,0,22);times=null;ops=0;
        proc.Refresh();pc=proc.TotalProcessorTime.Ticks;
        GetSystemTimes(out iv,out kv,out uv);ev=pkg.Read();bv=pkg.LastBase;ei=ia.Read();bi=ia.LastBase;
        timer.Restart();
    }
    static string End(){
        double dt=timer.Elapsed.TotalSeconds;
        long de=pkg.Read()-ev,db=pkg.LastBase-bv,di=ia.Read()-ei,bd=ia.LastBase-bi;
        long i,k,u; GetSystemTimes(out i,out k,out u);
        proc.Refresh();double cpu=(proc.TotalProcessorTime.Ticks-pc)*.0001;
        double power=db>0?de/1000.0/db:-1, core=bd>0?di/1000.0/bd:-1;
        double busy=100.0*(1-(i-iv)/(double)(k-kv+u-uv));
        int p=0,e=0,f=0,l=0;
        for(int j=0;j<22;j++){
            if(j>=20)l+=totals[j];else if(j>=2&&j<=9)e+=totals[j];else p+=totals[j];
            if(j>=10&&j<=13)f+=totals[j];
        }
        double x=100.0/Math.Max(1,p+e+l),a=0,b=0,c=0;
        if(times!=null){
           Array.Sort(times);int n=times.Length;
           a=times[(n-1)/2];b=times[(int)Math.Ceiling(.95*n)-1];c=times[(int)Math.Ceiling(.99*n)-1];
        }
        return string.Format(CultureInfo.InvariantCulture,
        "{0:F4},{1:F3},{2:F3},{3:F3},{4:F2},{5:F2},{6},{7:F2},{8:F5},{9:F3},{10:F3},{11:F3},{12:F1},{13:F1},{14:F1},{15:F1},{16}",
        dt,power,core,dt*power,busy,cpu,ops,ops/dt,ops>0?dt*power/ops:0,a,b,c,p*x,f*x,e*x,l*x,power>0&&power<130&&core>=0&&busy>=0&&busy<101?0:1);
    }
    static void Calc(int n){
        uint a=991,b=77,c=398,d=1;
        for(int k=0;k<n;k++){
            for(int j=0;j<16384;j++){
                a=(a*1664525u+1013904223u)^d; b=(b<<11|b>>21)+a; c^=(a<<7|a>>25)+b; d+=c^(b>>13);
            }
        }
        sink=a^b^c^d;
    }
    static void Pulse(int repeat,int steps,int interval) {
        times=new double[repeat];
        for(int k=0;k<repeat;k++){
            int left=interval*k-(int)timer.ElapsedMilliseconds;if(left>0)Thread.Sleep(left);
            long start=Stopwatch.GetTimestamp();
            Calc(steps);
            times[k]=1000.0*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency;
            totals[GetCurrentProcessorNumber()]++; ops++;
        }
        int rest=interval*repeat-(int)timer.ElapsedMilliseconds;if(rest>0)Thread.Sleep(rest);
    }
    static void Work(string task,int n,int loops) {
        // For the pooled test, workers draw from one finite queue instead of
        // waiting for the slowest hardware thread to finish an equal share.
        // Full is an opt-in control run. Only these transient test threads
        // get an affinity mask; no other process or thread is modified.
        bool full=task.StartsWith("full-",StringComparison.Ordinal);
        if(full && n!=22)throw new ArgumentOutOfRangeException("n");
        int affinityErrors=0;
        bool pooled=full || task.StartsWith("pool-",StringComparison.Ordinal);
        if(pooled)task=task.Substring(5);
        int claimed=0;
        var e=new ManualResetEvent(false);var ready=new CountdownEvent(n);var threads=new Thread[n];
        var byCpu=new int[n,22];var nums=new uint[n];
        for(int j=0;j<n;j++){
            int t=j;
            threads[j]=new Thread(()=>{
                if(full && SetThreadAffinityMask(GetCurrentThread(),(IntPtr)(1L<<t))==IntPtr.Zero)Interlocked.Increment(ref affinityErrors);
                byte[] local=new byte[buf.Length];Array.Copy(buf,local,buf.Length);if(!pooled)local[0]=(byte)t;
                using(var hash=SHA256.Create()){
                    ready.Signal();e.WaitOne();
                    uint r=0;
                    for(int z=0;pooled?Interlocked.Increment(ref claimed)<=n*loops:z<loops;z++){
                        if(task=="hash")r+=hash.ComputeHash(local)[0];
                        else if(task=="zip"){
                            using(var ms=new MemoryStream()){
                                using(var stream=new DeflateStream(ms,CompressionLevel.Fastest,true))stream.Write(local,0,local.Length);
                                r+=(uint)ms.Length;
                            }
                        }else if(task=="float"){
                            double x=.04,y=.05,v=.13,q=.01;
                            for(int m=0;m<262144;m++){x=x*.9999+y*.00012;y=y*.9999+v*.00009;v=v*.9998+q*.0001;q=q*.9997+x*.0002+.000001;}
                            r+=(uint)(x*1e8);
                        }else{Calc(45);r+=sink;}
                        byCpu[t,GetCurrentProcessorNumber()]++;
                    }
                    nums[t]=r;
                }
            });
            threads[j].IsBackground=true;if(n>=8)threads[j].Priority=ThreadPriority.BelowNormal;threads[j].Start();
        }
        ready.Wait();Begin();e.Set();
        foreach(var t in threads)t.Join();
        for(int j=0;j<n;j++){sink+=nums[j];for(int k=0;k<22;k++)totals[k]+=byCpu[j,k];}
        ops=loops*n;
        long done=0;
        for(int j=0;j<totals.Length;j++)done+=totals[j];
        if(done!=ops)throw new InvalidOperationException("Incomplete workload");
        ready.Dispose();e.Dispose();
        if(affinityErrors!=0)throw new InvalidOperationException("Could not place all test threads.");
    }
    public static void Warmup(){
        buf=new byte[98304];var rng=new Random(88);rng.NextBytes(buf);
        for(int j=1024;j<buf.Length;j++)if((j%8192)>2300)buf[j]=buf[j%1024];
        Begin();Pulse(2,32,1);End();
        Work("zip",2,2);End(); Work("hash",1,2);End();Work("int",1,4);End();Work("float",1,3);End();
    }
    public static string Run(string mode){
        string[] z=mode.Split(':');string kind=z[0];
        PaceData=",,,"; if(kind=="pace"){Pace(int.Parse(z[1]),int.Parse(z[2]),int.Parse(z[3]));}
        else if(kind=="idle"){Begin();Thread.Sleep(z.Length==1?3000:int.Parse(z[1]));}
        else if(kind=="pulse"){ Begin();Pulse(z.Length<2?48:int.Parse(z[1]),z.Length<3?54:int.Parse(z[2]),z.Length<4?57:int.Parse(z[3]));}
        else Work(kind,int.Parse(z[1]),int.Parse(z[2]));
        return End();
    }
}
