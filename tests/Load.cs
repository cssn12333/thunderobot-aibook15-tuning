using System;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Globalization;
public class MeasureLoad {
    static volatile bool running;
    static long[] blocks;
    static int sink;
    static void Work(int id) {
        uint a=17,b=53,c=1,d=77;
        var tab=new uint[4096];
        long local=0;
        while(running) {
            for(int j=0;j<32768;j++){
                a=(a*1664525u+1013904223u)^d;
                b=(b<<11 | b>>21)+c;
                c^=(a<<7 | a>>25)+b;
                d+=tab[(a>>20)]+c;tab[j&4095]=b^a;
            }
            Volatile.Write(ref blocks[id*16], ++local);
        }
        Interlocked.Exchange(ref sink,(int)(a^b^c^d));
    }
    static long Count(){
        long total=0;
        for(int j=0;j<blocks.Length;j+=16)total+=Volatile.Read(ref blocks[j]);
        return total;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long i,out long k,out long u);
    public static string Run(int n,int ms){
        if(n<0 || n>22 || ms<1)throw new ArgumentOutOfRangeException();
        Thread[] ts=new Thread[n];
        blocks=new long[n*16];
        using(var m=new PackageMeter()){
            m.Read();
            running=true;
            try {
                for(int i=0;i<n;i++){
                    int id=i;
                    ts[i]=new Thread(()=>Work(id)){IsBackground=true};
                    ts[i].Start();
                }
                Thread.Sleep(350);
                // Snapshot the same running counters after warmup and before teardown.
                long i0,k0,u0,i1,k1,u1;
                bool ok=GetSystemTimes(out i0,out k0,out u0);
                long e=m.Read(),b0=m.LastBase,start=Count();
                var t=Stopwatch.StartNew();
                Thread.Sleep(ms);
                double time=t.Elapsed.TotalSeconds;
                long delta=Count()-start,end=m.Read(),db=m.LastBase-b0;
                ok=GetSystemTimes(out i1,out k1,out u1) && ok;
                long cpu=k1-k0+u1-u0;
                double watts=(e>=0 && end>=e && db>0)?(end-e)/1000.0/db:-1;
                double busy=ok && cpu>0?100*(1-(i1-i0)/(double)cpu):-1;
                return String.Format(CultureInfo.InvariantCulture,"{0},{1:F1},{2:F2},{3:F1}",n,delta*0.032768/time,watts,busy);
            }finally{
                running=false;
                foreach(var th in ts)if(th!=null&&th.IsAlive)th.Join();
            }
        }
    }
}
