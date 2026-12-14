using System;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
using System.Globalization;
public class Lab { public static bool FloatWork; static double guard;
 [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
 [DllImport("kernel32.dll")] static extern IntPtr SetThreadAffinityMask(IntPtr thread, IntPtr mask);
 [DllImport("kernel32.dll")] static extern uint GetCurrentProcessorNumber();
 [DllImport("kernel32.dll")] static extern uint SetThreadIdealProcessor(IntPtr h,uint n);
 [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
 static volatile bool running;
 static Thread[] workers;
 static long[] work;
 static int bad;
 static long[] loads;
 static void Do(int id,int cpu,bool hint){
   if(cpu>=0){
    if(hint){if(SetThreadIdealProcessor(GetCurrentThread(),(uint)cpu)==0xffffffff)Interlocked.Increment(ref bad);}
    else if(SetThreadAffinityMask(GetCurrentThread(),(IntPtr)(1<<cpu))==IntPtr.Zero)Interlocked.Increment(ref bad);
   }
   uint a=17,b=53,c=1,d=77;
   var tab=new uint[4096];
   double u=0.003,v=0.067,q=0.22,r=0.76; while(running){
     if(FloatWork){
        for(int j=0;j<32768;j++){
          u=0.9999*u+v*0.00007;
          v=0.9998*v+q*0.00013;
          q=0.9997*q+r*0.00029;
          r=0.9996*r+u*0.00043+0.000001;
        }
        guard=u+v+q+r;
     }else for(int j=0;j<32768;j++){
       a=(a*1664525u+1013904223u)^d; b=(b<<11 | b>>21)+c; c^=(a<<7 | a>>25)+b;
       d+=tab[(a>>20)]+c;tab[j&4095]=b^a;
     }
     int lp=(int)GetCurrentProcessorNumber();
     Interlocked.Increment(ref loads[lp]);
     Interlocked.Increment(ref work[id*16]);
   }
 }
 public static void Start(int[] cpus,bool hint=false) {
   bad=0;workers=new Thread[cpus.Length];work=new long[(cpus.Length+1)*16];loads=new long[64];running=true;
   for(int i=0;i<workers.Length;i++){int k=i;workers[k]=new Thread(()=>Do(k,cpus[k],hint));workers[k].IsBackground=true;workers[k].Start();}
 }
 public static void Stop(){running=false;if(workers!=null)foreach(Thread t in workers) t.Join(1500);}
 static PackageMeter pkg=new PackageMeter();
 static CoreMeter ia=new CoreMeter();
 static long Sum(long[] x){long v=0;foreach(long n in x)v+=n;return v;}
 public static string Measure(int ms) {
   long i0,k0,u0,i1,k1,u1; GetSystemTimes(out i0,out k0,out u0);
   long e=pkg.Read(),b=pkg.LastBase,ie=ia.Read(),ib=ia.LastBase;
   long[] start=(long[])loads.Clone();long w=Sum(work),first=work[0];
   var t=Stopwatch.StartNew();Thread.Sleep(ms); double dt=t.Elapsed.TotalSeconds;
   long dn=Sum(work)-w,lead=work[0]-first;long[] end=(long[])loads.Clone();
   long de=pkg.Read()-e,db=pkg.LastBase-b,die=ia.Read()-ie,dib=ia.LastBase-ib;
   GetSystemTimes(out i1,out k1,out u1);
   long fav=0,tot=0;int mode=-1;long max=0;
   for(int j=0;j<22;j++){long x=end[j]-start[j];tot+=x;if(j>=10&&j<=13)fav+=x;if(x>max){mode=j;max=x;}}
   return String.Format(CultureInfo.InvariantCulture,"{0:F2},{1:F2},{2:F2},{3:F2},{4:F2},{5:F2},{6},{7:F1},{8}",dt,dn*0.032768/dt,lead*0.032768/dt,db>0?de/1000.0/db:-1,dib>0?die/1000.0/dib:-1,100*(1-(i1-i0)/(double)(k1-k0+u1-u0)),mode,tot==0?0:100.0*fav/tot,bad);
 }
 public static string Run(int[] cpus,int ms,bool hint=false){
   Start(cpus,hint);
   try{Thread.Sleep(260);return Measure(ms);}finally{Stop();}
 }
}
