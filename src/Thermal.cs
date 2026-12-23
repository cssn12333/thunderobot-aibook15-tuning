using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Security.Cryptography;

// Single owner. All operations run on the control thread except emergency process teardown.
internal sealed class Thermal {
    public bool Active{get;private set;}
    public bool Assisting{get{return Active && curve!=null && curve.Assisting;}}
    public int Temp,Case,Wifi,Body,F1,F2,A,B;
    public string Reason="等待驱动";
    int originalMode,lastChange,row,attempt,tries,leadSeconds,airHold,computeHold,partialSeconds;
    byte[] baseline,applied;
    int[] stock;
    int warmSamples,warmHold;
    Heat curve;
    bool dc,disabled,driverPending;
    Stopwatch lastRepair,preAir;
    // Optional 22 s head start before launching a job. A repeated click does
    // not extend it. All writes still go through HostAir and its owner checks.
    public bool RequestAir(){
        lock(this){
            if(!Active || dc || disabled || driverPending || transition!=null || curve==null ||
                !curve.Host || !Device.HostTable(applied) || OnBattery())return false;
            if(preAir!=null && preAir.ElapsedMilliseconds<22000)return false;
            preAir=Stopwatch.StartNew();
            return true;
        }
    }
    bool repairedOnDC;
    // This process can leave its own DC limits in place when sleeping. Only
    // reclaim them with the expected full table, both limits and timing intact.
    int[] suspendedDC;
    static bool Balance(int[] pl){return pl!=null && pl[0]==32768+360 && pl[1]==32768+480;}
    // The observed 45/28 W combination is the only malformed register
    // pair eligible for recovery. A new supply transition permits one repair.
    bool RepairSplit(Policy p,byte[] table){
        if(p.DC!=OnBattery() || !Device.IsSplitResume())return false;
        if(lastRepair!=null && lastRepair.Elapsed.TotalSeconds<60)return false;
        bool factory=Device.Same(table,Device.Factory);
        bool ourDC=Active && originalMode==0 && Device.Same(applied,Device.DC) && Device.Same(table,applied);
        if(!(factory||ourDC) || Device.Mode()!=0 || Device.MaxFan())return false;
        bool done=p.DC ? Device.RepairBattery(()=>OnBattery(),table)
                        : factory && Device.RepairFactoryAC(()=>!OnBattery());
        if(done){
            lastRepair=Stopwatch.StartNew();repairedOnDC=p.DC;
            Install.Log(p.DC?"离电唤醒 45/28 已降至 18/28 W":"插电唤醒 45/28 已恢复原厂 45/60 W");
        }
        return done;
    }
    // A power transition can be followed by a delayed firmware reload. Check once,
    // only after a supply change/resume, and only accept a matching factory state.
    Stopwatch transition;
    public void CheckAfterTransition(){preAir=null;transition=Stopwatch.StartNew();}
    void Recheck(Policy p){
        transition=null;
        if(p.DC!=OnBattery() || disabled)return;
        if(!Active){Start(p);return;}
        int mode=Device.Mode();
        if(Device.MaxFan() || (mode!=0 && !(mode==3 && p.DC)))return;
        var table=Device.ReadTable();
        if(RepairSplit(p,table)){Start(p);return;}
        var cur=Device.Limits();
        bool same=Device.Same(table,applied);
        if(mode==originalMode && same && cur[0]==32768+A*8 && cur[1]==32768+B*8)return;
        bool balance=mode==0 && (Device.Same(table,Device.Factory)||same)
            && cur[0]==32768+360 && cur[1]==32768+480;
        bool quiet=p.DC && mode==3 && !Known(table) && GoodTable(table)
            && cur[0]>=32768+15*8 && cur[0]<=32768+25*8;
        if(balance||quiet){Install.Log("供电切换后检测到原厂重载");Start(p);}
    }
    static bool OnBattery(){return SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online;}
    static bool Known(byte[] b){return Device.Same(b,Device.Day)||Device.Same(b,Device.DayLoad)||Device.HostTable(b)||Device.Same(b,Device.DC);}
    static bool GoodTable(byte[] table){
        for(int i=0;i<10;i++){
            int j=i*13;
            if(table[j]!=i || table[j+1]>56||table[j+2]>56||table[j+3]>10||table[j+4]>20)return false;
            for(int s=5;s<13;s+=2)if(table[j+s]>table[j+s+1]||table[j+s+1]>125)return false;
        }
        return true;
    }
    void Sense(){
        Temp=Device.Temp(0);Case=Device.Temp(1);Wifi=Device.Temp(2);Body=Device.Temp(3);
        F1=Device.Fan(1);F2=Device.Fan(2);
        if(Temp<10||Temp>110||Case<5||Case>105||Body<5||Body>90||Wifi<5||Wifi>100||F1>6500||F2>6500)
            throw new Exception("传感器读数异常");
    }
    const int ParallelPeak=24;
    int Target1 {get{return dc?Math.Min(curve.PL1,(stock[0]-32768)/8):curve.PL1;}}
    int Target2(bool wide){
        if(!dc)return curve.PL2;
        int allowed=Math.Min(curve.PL2,(stock[1]-32768)/8);
        return wide?Math.Min(ParallelPeak,allowed):allowed;
    }
    void SetBudget(bool wide=false){
        int x=Target1,y=Target2(wide);
        if(x==A&&y==B)return;
        if(dc!=OnBattery())throw new Exception("电源正在切换");
        Device.SetLimits(x,y);A=x;B=y;
        Install.Log(String.Format("PL {0}/{1} W  CPU {2} C  CPUS {3} C  RPM {4}/{5}  CHIS {6} C  WLAS {7} C{8}",A,B,Temp,Case,F1,F2,Body,Wifi,String.IsNullOrEmpty(curve.Reason)?"":"  "+LimitNote));
    }
    public static void Recover(){
        try{
            Device.Verify();
            if(Device.Mode()!=0||!Known(Device.ReadTable()))return;
            if(!OnBattery())Device.SetLimits(45,60);
            Device.SetTable(Device.Factory);
        }catch(Exception ex){Install.Log("未接管 "+ex.Message);}
    }
    public void Retry(){disabled=false;attempt=tries=0;lastRepair=null;}
    // Never start a vendor application or repeatedly restart a stopped service.
    // If the OEM driver returns, only resume our exact values or an OEM baseline.
    void DriverReturned(Policy p){
        try{
            Device.Verify();
            int mode=Device.Mode();
            byte[] table=Device.ReadTable();
            bool resumed=RepairSplit(p,table);
            int[] pl=Device.Limits();
            if(p.DC!=OnBattery())return;
            bool own=applied!=null && curve!=null && baseline!=null && stock!=null &&
                mode==originalMode && Device.Same(table,applied) &&
                pl[0]==32768+A*8 && pl[1]==32768+B*8;
            bool factory=mode==0 && Device.Same(table,Device.Factory) &&
                pl[0]==32768+360 && pl[1]==32768+480;
            bool quiet=p.DC && mode==3 && !Known(table) && GoodTable(table) &&
                pl[0]>=32768+15*8 && pl[0]<=32768+25*8;
            driverPending=false;
            if(Device.MaxFan() || !(own || factory || quiet || resumed)){
                disabled=true;Reason="外部控制已接管";Install.Log(Reason);return;
            }
            if(own)Active=true;
            attempt=tries=0;Install.Log("原厂驱动已恢复，重新校验调度");
            Start(p);
        }catch(Device.DriverUnavailable){driverPending=true;tries=Math.Min(3,tries+1);}
        catch(Exception ex){driverPending=false;Fail(ex);}
    }
    public void Start(Policy p) {
        lock(this){
            if(disabled)return;
            if(driverPending){DriverReturned(p);return;}
            try{
                dc=p.DC;
                Device.Verify();Sense();
                int mode=Device.Mode();
                if(Device.MaxFan()||(!dc && mode!=0)||(dc && mode!=0 && mode!=3))throw new Exception("原厂模式优先");
                var current=Device.ReadTable();
                if(RepairSplit(p,current)){
                    current=Device.ReadTable();Sense();
                    if(Device.Mode()!=mode || Device.MaxFan() || dc!=OnBattery())throw new Exception("恢复时状态变化");
                }
                int[] cur=Device.Limits();
                bool retained=!Active && mode==0 && suspendedDC!=null && Device.Same(current,Device.Factory)
                    && suspendedDC[0]==cur[0] && suspendedDC[1]==cur[1] && Device.FactoryTiming();
                bool repaired=dc && repairedOnDC && mode==0 && Device.FactoryTiming()
                    && cur[0]==32768+18*8 && cur[1]==32768+28*8
                    && (Device.Same(current,Device.Factory) || Device.Same(current,Device.DC));
                repairedOnDC=false;suspendedDC=null;
                if(!Active || originalMode!=mode || !Known(current)){
                    if(mode==0 && Known(current)){
                        // Recover the exact Balance state captured on this verified machine after a crash.
                        baseline=Device.Factory;
                        stock=new int[]{32768+45*8,32768+60*8};
                    }else{
                        if((mode==0&&!Device.Same(current,Device.Factory)) || !GoodTable(current)||Known(current))
                            throw new Exception("检测到其他曲线");
                        if(cur[0]<32768+15*8||cur[1]>32768+90*8)throw new Exception("原厂功耗状态未知");
                        baseline=current;stock=cur;
                    }
                    originalMode=mode;
                }
                bool own=Active && cur[0]==32768+A*8 && cur[1]==32768+B*8;
                if(retained || repaired)stock=new[]{32768+360,32768+480};
                if(!dc && !Balance(stock)){
                    if(mode==0 && (Device.Same(current,Device.Factory)||Known(current)) && cur[0]==32768+360 && cur[1]==32768+480)stock=cur;
                    else throw new Exception("等待原厂均衡功耗");
                }
                if(dc && !retained && !repaired && !own && (cur[0]<stock[0] || cur[1]<stock[1]))stock=cur;
                if(dc && stock[0]<32768+15*8)throw new Exception("原厂离电限制优先");
                if(dc!=OnBattery())return;
                curve=new Heat(p.Host,dc);
                curve.Update(Temp,Case,Wifi,Body,F1,F2,0,0,0);
                airHold=p.Host && Temp>Heat.FanAbove?8:0;
                byte[] next=dc?Device.DC:p.Host?(airHold>0?Device.DeskHot:Device.Desk):Device.Day;
                Active=true; A=B=0;row=leadSeconds=computeHold=partialSeconds=warmSamples=warmHold=0;preAir=null;
                if(!p.Host || (Target1*8+32768<=cur[0] && Target2(false)*8+32768<=cur[1]))SetBudget();
                Device.SetTable(next);applied=next;
                SetBudget();Reason="";tries=attempt=lastChange=0;
                Install.Log("EC 130 字节回读通过  "+(dc?"DC":p.Game?"游戏":p.Host?"多核":"日用"));
            }catch(Exception ex){Fail(ex);}
        }
    }
    void Fail(Exception e){
        Reason=e.Message;
        Install.Log("硬件暂停  "+Reason);
        Stop();
        if(e is Device.DriverUnavailable){
            driverPending=true;Reason="等待 BOE 驱动恢复";attempt=tries=0;transition=null;return;
        }
        if(++tries>=3)disabled=true;
    }
    // A single failed byte comparison should not disable the controller
    // for the rest of a session. Re-read only. Never repair an unknown state.
    bool ConfirmOwner(){
        if(dc!=OnBattery() || Device.Mode()!=originalMode || Device.MaxFan())return false;
        int[] pl=Device.Limits();
        if(pl[0]!=32768+8*A || pl[1]!=32768+8*B || !Device.Same(Device.ReadTable(),applied))return false;
        return dc==OnBattery() && Device.Mode()==originalMode && !Device.MaxFan();
    }
    // A shortcut can arrive before the periodic ownership check. Re-read the
    // entire pair and table. Preserve heat history on an exact match, and
    // release only our own settings before the normal guarded startup path.
    public bool CheckSelection(){
        lock(this){
            if(!Active)return false;
            try{
                if(ConfirmOwner() || ConfirmOwner())return true;
                Install.Log("手动切档时检测到硬件状态变化，重新核验");
                Stop();Reason="供电、功耗或风扇状态已改变";
            }catch(Exception ex){Fail(ex);}
            return false;
        }
    }
    // Fan-only assistance after a burst. Count real samples rather than
    // attributing an entire delayed interval to one reading. Never touch PL.
    bool WarmAir(double watts,double busy,int step){
        bool light=watts>0 && watts<32 && busy<45 && Temp<=85;
        bool warm=Body>=45 || (Body>=42 && Case>=60);
        warmSamples=light && warm?Math.Min(3,warmSamples+1):0;
        if(warmSamples==3)warmHold=20;
        else if(Body<=42 && Case<=56)warmHold=0;
        else warmHold=Math.Max(0,warmHold-step);
        return warmHold>0;
    }
    void HostAir(bool game,double watts,double busy,int step){
        if(dc || disabled || !Active || transition!=null || !Device.HostTable(applied))return;
        bool parallel=(busy>=60 && watts>=42) || (busy>=80 && watts>=30);
        // Games can saturate the package without occupying most threads. Ignore
        // isolated launch spikes and require two consecutive powered samples.
        bool partial=game && ((busy>=10 && watts>=40) || (busy>=5 && watts>=47) || (Temp>=86 && watts>=36));
        partialSeconds=partial?Math.Min(2,partialSeconds+1):0;
        if(!game && busy>=70 && watts>=46)computeHold=8;
        else computeHold=Math.Max(0,computeHold-step);
        if(parallel || partialSeconds==2)leadSeconds=14;
        else leadSeconds=Math.Max(0,leadSeconds-step);
        bool hot=Device.Same(applied,Device.DeskHot);
        airHold=Temp>Heat.FanAbove?8:Math.Max(0,airHold-step);
        // Only CPU temperature latches the high-airflow override. The EC
        // continues to select speed from all four sensors within each table.
        bool max=airHold>0 || (hot && Temp>93);
        bool lead=leadSeconds>0 || ((hot || Device.Same(applied,Device.DeskLoad) || Device.Same(applied,Device.DeskCompute)) && (Temp>=86 || busy>=48));
        if(preAir!=null && preAir.ElapsedMilliseconds>=22000)preAir=null;
        bool early=preAir!=null || computeHold>0;
        bool warm=WarmAir(watts,busy,step);
        byte[] next=max?Device.DeskHot:early?Device.DeskCompute:lead?Device.DeskLoad:
                    warm?Device.DeskWarm:Device.Desk;
        if(!ChangeAir(next))return;
        Install.Log(max?"高温双风扇目标 5300 RPM":preAir!=null?"手动提前散热 4700 / 4800 RPM":computeHold>0?"多核预升速 4700 / 4800 RPM":lead?"性能档按负载预升速":warm?"机身余热散热，最低目标 3300 / 3500 RPM":"恢复常规风扇曲线");
    }
    bool ChangeAir(byte[] next){
        if(Device.Same(applied,next) || transition!=null || dc)return false;
        if(OnBattery() || Device.Mode()!=originalMode || Device.MaxFan())return false;
        int[] pl=Device.Limits();
        if(pl[0]!=32768+8*A || pl[1]!=32768+8*B || !Device.Same(Device.ReadTable(),applied)){
            if(!ConfirmOwner()){Stop();Reason="风扇切档前检测到外部控制";disabled=true;return false;}
        }
        if(OnBattery() || Device.Mode()!=originalMode || Device.MaxFan())return false;
        Device.SetTable(next);
        applied=next;row=0;
        return true;
    }
    public void Tick(Policy p,double watts,double busy,double dt,bool interacting=false,bool supplemental=false){
        int step=Math.Max(1,(int)Math.Round(dt));
        lock(this){
            if(disabled)return;
            if(driverPending){
                attempt+=step;
                if(attempt>=(tries>=2?60:15)){attempt=0;DriverReturned(p);}
                return;
            }
            if(transition!=null && transition.ElapsedMilliseconds>=3200){
                try{Recheck(p);}catch(Exception ex){Fail(ex);}
                if(!Active)return;
            }
            if(!Active){attempt+=step;if(attempt>=15){attempt=0;Start(p);}return;}
            try{
                if(dc!=OnBattery())return;
                Sense();
                if(Device.Mode()!=originalMode||Device.MaxFan()){
                    if(transition!=null && !Device.MaxFan())return;
                    Stop(); Reason="原厂模式接管";disabled=true;return;
                }
                lastChange+=step;
                if(p.Host)curve.CheckAdapter(supplemental,step);
                bool wide=p.NextWide(busy,dt);
                bool day=!dc && !p.Host;
                curve.Update(Temp,Case,Wifi,Body,F1,F2,watts,busy,step,interacting,
                    day && wide && transition==null,day && applied==Device.DayLoad,
                    supplemental || (day && transition!=null));
                // Verify the entire 130-byte image once on the rising edge,
                // including rows outside the normal rotating ownership check.
                bool dailyRise=day && Target1>A && (A<33 || Target1==Heat.DailyLimit);
                if(dailyRise && !ConfirmOwner() && !ConfirmOwner()){
                    Stop();Reason="日用升功耗前检测到外部控制";disabled=true;return;
                }
                if(lastChange>=10 || Target1!=A || Target2(wide)!=B){
                    lastChange=0;
                    if(Device.IsSplitResume() && RepairSplit(p,Device.ReadTable())){Start(p);return;}
                    var cur=Device.Limits();
                    if(!Device.CheckRow(applied,row) || cur[0]!=32768+A*8||cur[1]!=32768+B*8){
                        if(transition!=null)return;
                        if(!ConfirmOwner()){
                            Stop(); Reason="功耗墙或风扇表已由外部接管";disabled=true;return;
                        }
                        Install.Log("单次回读不一致，已复核当前曲线和功耗");
                    }
                    row=(row+3)%10;
                }
                SetBudget(wide);
                if(p.Host)HostAir(p.Game,watts,busy,step);
                else if(day && ChangeAir(curve.DailyAir?Device.DayLoad:Device.Day))
                    Install.Log(curve.DailyAir?"日用多核预升速，双扇目标 3500 RPM":"日用恢复常规风扇曲线");
            }catch(Exception ex){Fail(ex);}
        }
    }
    public void Stop(){
        lock(this){
            preAir=null;
            if(!Active)return;
            try{
                if(Device.Mode()==originalMode){
                    bool ownsPower=false,ownsFan=false,raise=false,ourDC=false;
                    suspendedDC=null;
                    bool canRaise=!OnBattery()||stock[0]<=32768+25*8;
                    try{
                        int[] cur=Device.Limits();
                        ownsPower=cur[0]==32768+A*8 && cur[1]==32768+B*8;
                        raise=stock[0]>cur[0]||stock[1]>cur[1];
                        if(ownsPower && canRaise && !raise)Device.Restore(stock);
                    }finally{
                        byte[] actual=Device.ReadTable();
                        ownsFan=Device.Mode()==originalMode && Known(actual);
                        ourDC=ownsFan && originalMode==0 && Device.Same(actual,Device.DC)
                            && Device.Same(applied,Device.DC) && Device.Same(baseline,Device.Factory);
                        if(ownsFan)Device.SetTable(baseline);
                    }
                    if(ownsPower && canRaise && raise && Device.Mode()==originalMode)Device.Restore(stock);
                    if(ownsPower && ourDC && !canRaise && Balance(stock) && OnBattery() && Device.FactoryTiming())
                        suspendedDC=new[]{32768+8*A,32768+8*B};
                    Install.Log("退出硬件调度，曲线归还="+ownsFan+"，原功耗 "+(ownsPower&&canRaise?"已恢复":"由系统管理"));
                }else Install.Log("原厂模式已改变，未覆盖新模式");
            }catch(Exception ex){
                Install.Log("还原异常  "+ex.Message);
                Reason="请检查原厂温控";
            }
            Active=false;
        }
    }
    public string LimitNote {
        get{
            if(Active && !dc && curve!=null && !curve.Host && A<33)
                return "日用降温    /    条件达标后自动恢复";
            if(Active && applied==Device.DayLoad){
                if(A==Heat.DailyLimit)return "日用持续多核    /    44 W    /    双扇约 3500 转";
                if(curve.DailyPreparing)return "日用多核预散热    /    等待转速和温度达标";
            }
            if(!Active || curve==null || !curve.Host || String.IsNullOrEmpty(curve.Reason))return "";
            return curve.Reason+"保护    /    "+(curve.HoldSeconds>0?"冷却至少 "+curve.HoldSeconds+" 秒":Temp>100?"等待温度回落":"逐步恢复功耗");
        }
    }
    public string Sensors {
        get{
            if(!Active)return "";
            string note=Device.Same(applied,Device.DeskWarm)?"    余热散热":"";
            return String.Format("CPUS 热敏 {0} °C     CHIS 机身 {1} °C     WLAS {2} °C{3}",Case,Body,Wifi,note);
        }
    }
    public string Detail(){
        return Active?String.Format("{0} °C    双风扇 {1} / {2} RPM    功耗墙 {3} / {4} W",Temp,F1,F2,A,B):"系统调度   ·   "+Reason;
    }
}
