using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

// CPU wake-up and completion relative to a fixed schedule. No window, input,
// compositor, or GPU work is generated. Uses a private high-resolution timer.
public static partial class EnergyWork {
    [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW",SetLastError=true,ExactSpelling=true)]
    static extern IntPtr NewTimer(IntPtr security,IntPtr name,uint flags,uint access);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetWaitableTimer(IntPtr h,ref long due,int period,IntPtr callback,IntPtr arg,bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint timeout);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public const string PaceHeader=",wake_p95_ms,calc_p95_ms,over_count";
    public static string PaceData=",,,";
    static void WaitUntil(IntPtr handle,double seconds){
        double left=seconds-timer.ElapsedTicks/(double)Stopwatch.Frequency;
        if(left<=0)return;
        long due=-Math.Max(1,(long)Math.Ceiling(left*10000000.0));
        if(!SetWaitableTimer(handle,ref due,0,IntPtr.Zero,IntPtr.Zero,false)||WaitForSingleObject(handle,1000)!=0)
            throw new Exception("Waitable timer failed");
    }
    public static void PreparePacing(){
        Pace(120,6,30);
        PaceData=",,,";
    }
    static void Pace(int hz,int n,int steps){
        if((hz!=60&&hz!=120)||n<1||n>600||steps<1||steps>128)throw new ArgumentOutOfRangeException();
        double[] wake=new double[n],calc=new double[n],finish=new double[n];
        int missed=0;
        IntPtr handle=NewTimer(IntPtr.Zero,IntPtr.Zero,2,0x100002);
        if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try{
            double tickMs=1000.0/Stopwatch.Frequency;
            // Allow a full interval before the first release to include wake-up latency.
            Begin();times=finish;
            for(int i=0;i<n;i++){
                double t=(i+1)/(double)hz;
                WaitUntil(handle,t);
                long start=timer.ElapsedTicks;
                Calc(steps);
                long end=timer.ElapsedTicks;
                totals[GetCurrentProcessorNumber()]++; ops++;
                wake[i]=start*tickMs-t*1000;
                calc[i]=(end-start)*tickMs;
                finish[i]=end*tickMs-t*1000;
                if(finish[i]>1000.0/hz)missed++;
            }
            WaitUntil(handle,(n+1)/(double)hz);
            Array.Sort(wake); Array.Sort(calc);
            int p=(int)Math.Ceiling(.95*n)-1;
            PaceData=String.Format(CultureInfo.InvariantCulture,",{0:F3},{1:F3},{2}",wake[p],calc[p],missed);
        }finally{CloseHandle(handle);}
    }
}
