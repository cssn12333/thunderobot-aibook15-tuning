using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;

// Battery state comes from the system power manager. No WMI polling and no new timer.
[StructLayout(LayoutKind.Sequential)]
internal struct BatteryReading {
    public byte AC,Present,Charging,Discharging;
    public uint Spare;
    public uint MaxMWh,RemainingMWh;
    public int Rate;
    public uint Estimated,Alert1,Alert2;
    [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level,IntPtr input,uint cbIn,out BatteryReading info,uint cbOut);
    public static BatteryReading Read(){
        BatteryReading v;
        if(CallNtPowerInformation(5,IntPtr.Zero,0,out v,(uint)Marshal.SizeOf(typeof(BatteryReading)))!=0)return new BatteryReading();
        return v;
    }
    public bool SupplementingAC {get{return AC!=0 && Present!=0 && Discharging!=0 && Charging==0 && Rate<=-3000 && Rate>=-180000;}}
    public bool Valid {get{return AC==0&&Present!=0&&Discharging!=0&&Charging==0&&MaxMWh>=10000&&MaxMWh<180000&&RemainingMWh<=MaxMWh;}}
    public double Watts {get{return Valid&&Rate<=-200&&Rate>=-180000?-Rate*.001:-1;}}
}

internal sealed class Energy {
    public const string Header="end_local,mode,seconds,package_w,cpu_busy_pct,battery_w,drain_mwh,fan1_rpm,fan2_rpm,eco_seconds,wide_seconds";
    readonly string path;
    readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    double age,pkgSeconds,pkgJ,busy,fanSeconds,rpm1,rpm2,eco,wide;
    double dischargeSeconds,dischargeJ;
    int from=-1,last=-1;
    string mode;
    public double RecentPkg=-1,RecentDC=-1,CurrentDC=-1;
    public double Package {get{return pkgSeconds>0?pkgJ/pkgSeconds:-1;}}
    public double Discharge {get{return dischargeSeconds>0?dischargeJ/dischargeSeconds:-1;}}
    public double Seconds {get{return age;}}
    public string FileName {get{return path;}}
    public Energy(string root){path=Path.Combine(root,"energy.csv");}
    public void Begin(string profile,BatteryReading battery){
        End();
        // "host" identifies pre-v6 records on disk. Keep it as the IPC
        // and preference key, and start a new history group for computation.
        if(profile=="host")profile="compute";
        if(mode!=profile){RecentPkg=RecentDC=-1;}
        mode=profile;
        if(mode=="battery"&&battery.Valid){from=last=(int)battery.RemainingMWh;CurrentDC=battery.Watts;}
    }
    public void Tick(double dt,double pkg,double load,int f1,int f2,bool quiet,bool parallel,BatteryReading battery){
        if(mode==null)return;
        if(!(dt>0&&dt<30)){Begin(mode,battery);return;}
        age+=dt;
        if(pkg>=0.1&&pkg<=135){pkgJ+=pkg*dt;pkgSeconds+=dt;}
        busy+=Math.Min(100,Math.Max(0,load))*dt;
        if(f1>=0 && f2>=0){rpm1+=dt*f1;rpm2+=dt*f2;fanSeconds+=dt;}
        if(quiet)eco+=dt;
        if(parallel)wide+=dt;
        if(mode=="battery"){
            CurrentDC=battery.Watts;
            if(CurrentDC>0){dischargeJ+=dt*CurrentDC;dischargeSeconds+=dt;}
            if(!battery.Valid||battery.RemainingMWh>last)from=-1;
            last=battery.Valid?(int)battery.RemainingMWh:-1;
        }
        if(age>=300)Begin(mode,battery);
    }
    string Num(double x){return x>=0?x.ToString("F2",Invariant):"";}
    public void End(){
        if(age>=30){
            RecentPkg=pkgSeconds>=age*.90?Package:-1;
            RecentDC=dischargeSeconds>=age*.80?Discharge:-1;
            int used=from>=0&&last>=0&&from>=last?from-last:-1;
            // Reject bogus jumps in the capacity gauge. Do not fill missing battery data with zeros.
            if(used>0&&used*3.6/age>180)used=-1;
            string row=String.Join(",",DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",Invariant),mode,
                Num(age),Num(RecentPkg),Num(busy/age),Num(RecentDC),used<0?"":used.ToString(Invariant),
                Num(fanSeconds>0?rpm1/fanSeconds:-1),Num(fanSeconds>0?rpm2/fanSeconds:-1),Num(eco),Num(wide));
            try{
                if(File.Exists(path)&&new FileInfo(path).Length>262144){
                    File.Copy(path,Path.ChangeExtension(path,"prev.csv"),true);
                    File.Delete(path);
                }
                string h=File.Exists(path)?"":Header+Environment.NewLine;
                File.AppendAllText(path,h+row+Environment.NewLine,new UTF8Encoding(false));
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        age=pkgSeconds=pkgJ=busy=rpm1=rpm2=fanSeconds=eco=wide=dischargeJ=dischargeSeconds=0;
        last=from=-1;CurrentDC=-1;
    }
    public string Describe(bool dc){
        double p=pkgSeconds>=15?Package:RecentPkg;
        string left=p>0?string.Format("近期封装均值 {0:F1} W",p):"正在汇总封装能耗";
        if(!dc)return left+"    ·    插电";
        return left+(CurrentDC>0?string.Format("    ·    电池放电 {0:F1} W",CurrentDC):"    ·    等待电池读数");
    }
}

// Keep the latest session separate from a previous AC/DC period or sleep.
// Only read on demand, so opening the history is the only operation that scans the log.
internal sealed class RecentUse {
    public static string ModeName(string key){
        return key=="battery"?"续航":key=="host"?"主机":key=="compute"?"多核":key=="game"?"游戏":key=="daily"?"日用":null;
    }
    public int Rows;
    public string Mode;
    public double Duration;
    double package,charged,pkgTime,dcTime,drain,drainTime;
    public double Package { get {return pkgTime>0 && pkgTime>=Duration*.90?package/pkgTime:-1;} }
    public double Battery { get {return dcTime>0 && dcTime>=Duration*.80?charged/dcTime:-1;} }
    public double Drain { get {return Duration>0 && drainTime==Duration?drain:-1;} }
    static double Number(string s,double maximum){
        double result;
        return double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out result)
                && result>=0 && result<=maximum?result:-1;
    }
    public RecentUse(string[] rows){
        DateTime start=DateTime.MinValue;
        for(int i=rows.Length-1;i>0 && Rows<6;i--){
            var v=rows[i].Split(',');
            DateTime end;
            if(v.Length!=11 || !DateTime.TryParseExact(v[0],"yyyy-MM-dd HH:mm:ss",
               CultureInfo.InvariantCulture,DateTimeStyles.None,out end))break;
            if(ModeName(v[1])==null)break;
            double duration=Number(v[2],330);
            if(duration<30 || end.Ticks<TimeSpan.TicksPerSecond*duration)break;
            if(Rows==0)Mode=v[1];
            else if(v[1]!=Mode || Math.Abs((start-end).TotalSeconds)>12)break;
            start=end.AddSeconds(-duration);
            double p=Number(v[3],135),d=Number(v[5],180),used=Number(v[6],180*duration/3.6);
            if(p>0){package+=p*duration;pkgTime+=duration;}
            if(Mode=="battery"){
                if(d>0){charged+=d*duration;dcTime+=duration;}
                if(used>=0){drain+=used;drainTime+=duration;}
            }
            Duration+=duration; Rows++;
        }
    }
    public override string ToString(){
        if(Rows==0)return "还没有完整记录。运行约 5 分钟后可点刷新。";
        string label=Mode=="battery"?"离电":ModeName(Mode);
        string text=string.Format("最近一段{0}记录    {1:F1} 分钟",label,Duration/60);
        if(Package>0)text+=string.Format("    封装均值 {0:F1} W",Package);
        if(Battery>0)text+=string.Format("    电池均值 {0:F1} W",Battery);
        if(Drain>=0)text+=string.Format("    容量减少 {0:F0} mWh",Drain);
        return text;
    }
}
