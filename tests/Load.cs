using System;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
public class MeasureLoad {
 static volatile bool running;
 static long blocks;
 static int sink;
 static void Work(){
  uint a=17,b=53,c=1,d=77;
  var tab=new uint[4096];
  long local=0;
  while(running){
   for(int j=0;j<32768;j++){
    a=(a*1664525u+1013904223u)^d;
    b=(b<<11 | b>>21)+c;
    c^=(a<<7 | a>>25)+b;
    d+=tab[(a>>20)]+c;tab[j&4095]=b^a;
   }
   local++;
  }
  Interlocked.Add(ref blocks,local);Interlocked.Exchange(ref sink,(int)(a^b^c^d));
 }
 [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long i,out long k,out long u);
 public static string Run(int n,int ms){
  Thread[] ts=new Thread[n];
  using(var m=new PackageMeter()){
   m.Read();
   running=true;
   for(int i=0;i<n;i++){ts[i]=new Thread(Work);ts[i].IsBackground=true;ts[i].Start();}
   Thread.Sleep(350);
   blocks=0;
   long i0,k0,u0,i1,k1,u1;
   GetSystemTimes(out i0,out k0,out u0); long e=m.Read(), b0=m.LastBase; var t=Stopwatch.StartNew();
   Thread.Sleep(ms);
   running=false;long end=m.Read();double time=t.Elapsed.TotalSeconds;
   GetSystemTimes(out i1,out k1,out u1);
   foreach(var th in ts) th.Join();
   return String.Format(System.Globalization.CultureInfo.InvariantCulture,"{0},{1:F1},{2:F2},{3:F1}",n,blocks*0.032768/(time+0.35),(end-e)/1000.0/(m.LastBase-b0),100*(1-(i1-i0)/(double)(k1-k0+u1-u0)));
  }
 }
}
