using System;
using System.Runtime.InteropServices;
using System.Diagnostics;

internal sealed class Sample : IDisposable {
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    PackageMeter meter = new PackageMeter();
    long idle,kernel,user,energy,basis;
    Stopwatch clock=Stopwatch.StartNew();
    public double Watts=-1,Busy,Seconds;
    public bool Tick() {
        long i,k,u;
        if(!GetSystemTimes(out i,out k,out u))return false;
        long e=meter.Read(),b=meter.LastBase,delta=k+u-kernel-user;
        Seconds=clock.Elapsed.TotalSeconds; clock.Restart();
        bool valid=kernel!=0 && delta>0 && Seconds>0.25 && Seconds<30;
        Busy=valid?Math.Min(100,Math.Max(0,100.0*(delta-i+idle)/delta)):0;
        // PDH raw Power uses the counter's own base. The resulting ratio is milliwatts.
        double value=valid&&energy>0&&e>energy&&b>basis ? (e-energy)/1000.0/(b-basis) : -1;
        Watts=value>=0.1 && value<=135 ? value : -1;
        idle=i;kernel=k;user=u;energy=e;basis=b;
        return valid;
    }
    public void Dispose(){meter.Dispose();}
}
internal struct Cap {
    public readonly int P,E;
    public Cap(int p,int e){P=p;E=e;}
    public override string ToString(){
        if(P==0)return "按需睿频";
        if(E==0)return String.Format("P 请求 {0} MHz，E 不限",P);
        return String.Format("P / E 请求 {0} / {1} MHz",P,E);
    }
}
internal sealed class Policy {
    // Index zero is the interactive state. Higher indices trade frequency for less package heat.
    static readonly Cap[] Day={new Cap(4400,3300), new Cap(3100,2400),new Cap(2600,2000),new Cap(2400,1800),new Cap(2200,1600),new Cap(2000,1500)};
    static readonly Cap[] Desk={new Cap(0,0),new Cap(4000,3200),new Cap(3600,2900),new Cap(3300,2700),new Cap(3000,2400)};
    static readonly Cap[] Battery={new Cap(3400,2200),new Cap(2500,1900),new Cap(2000,1600),new Cap(1800,1400)};
    public readonly bool Host,DC;
    public bool Game {get;private set;}
    public void SwitchGame(bool game){Game=Host && game;}
    public int Index{get;private set;}
    readonly Cap[] table;
    readonly double top,low,enter;
    double over,under,light,age,avg=-1;
    int lastHot;
    double hold;
    public Policy(bool host,bool dc,bool game=false) {
        DC=dc;Host=host&&!dc;SwitchGame(game);
        table=DC?Battery:Host?Desk:Day;
        top=DC?21:Host?54:34.5;
        low=DC?14:Host?43:26;
        enter=DC?6:Host?11:3.5;
    }
    // With live power control, use EPP to tune parallelism without stacking the
    // software-only fallback frequency steps on top of the package limit.
    double parallelTime,serialTime,lightTime,workTime,cooldown;
    public bool Wide {get;private set;}
    public bool Economy {get;private set;}
    // Let Windows distribute sustained compute work by QoS. A zero runtime
    // threshold delegates all positive runtime estimates to LongPolicy.
    public int ShortUs {get{return Game||(!DC && !Host && Wide)?0:4500;}}
    public int MinActive {get{return DC||Economy?0:15;}}
    public int LongPolicy {get{return Game?2:DC && !Wide?4:5;}}
    public int SmtPolicy {get{return Host && !Game?2:0;}}
    double WideThreshold {get{return DC?54:62;}}
    double ReleaseThreshold {get{return DC?38:46;}}
    // Budget and frequency requests must use the same sample, including at a boundary.
    public bool NextWide(double busy,double dt){
        if(busy>=WideThreshold && parallelTime+dt>=4)return true;
        if(busy<ReleaseThreshold && serialTime+dt>=4)return false;
        return Wide;
    }
    public string Label {get{return Hot?"局部控温":Wide||Index>0?"持续负载":Economy?"轻载节能":"按需响应";}}
    // Use the same dwell time whether input or a periodic sample ends reading mode.
    public bool EndEconomy(){
        if(!Economy || DC || Host)return false;
        Economy=false;cooldown=24;lightTime=workTime=0;
        return true;
    }
    public bool UpdateLive(bool active,int temp,double watts,double busy,double dt,double idle=0){
        bool wasWide=Wide;
        bool prior=Economy;
        int oldIndex=Index;
        bool heat=Hotspot(active?temp:0,busy,dt);
        if(!active){
            Economy=Wide=false;parallelTime=serialTime=lightTime=workTime=cooldown=0;
            bool changed=Step(watts,busy,dt);
            return changed||wasWide||prior||heat;
        }
        Wide=NextWide(busy,dt);
        parallelTime=busy>=WideThreshold?parallelTime+dt:0;
        serialTime=busy<ReleaseThreshold?serialTime+dt:0;
        // Keep the first interactive burst quick, even while reading. Never lower
        // host performance merely because a compile runs without keyboard input.
        if(!DC&&!Host){
            cooldown=Math.Max(0,cooldown-dt);
            // An interactive EPP can sustain ~25 W at only 8% busy. Requiring
            // <20 W before allowing the economy EPP would lock that state out.
            lightTime=busy<13 && watts>0 && watts<34 ? lightTime+dt : 0;
            workTime=busy>=18 || (busy>=13 && watts>22) || watts>34 ? workTime+dt : 0;
            if(Economy){
                if(idle<5||Wide||Hot||busy>=35||workTime>=4||watts<0){
                    EndEconomy();
                }
            }else if(cooldown<=0 && idle>=35 && !Wide && !Hot && lightTime>=10){
                Economy=true;workTime=0;
            }
        }
        Index=0;
        return heat||wasWide!=Wide||oldIndex!=0||prior!=Economy;
    }
    double coolTime;
    public bool Hot {get;private set;}
    public bool Hotspot(int temp,double busy,double dt){
        // EC temperature can lag a 22-to-1 thread transition by seconds.
        // The AC host already has a package governor. A second P-core clock
        // clamp carried the previous job's heat into the next single thread.
        if(Host || temp<=0){bool old=Hot;Hot=false;coolTime=0;return old;}
        if(!Hot && temp>=(DC?86:89) && busy<47){
            coolTime=0; Hot=true; return true;
        }
        if(!Hot)return false;
        bool cool=!DC&&!Host ? temp<=74 || (temp<78 && busy<45) : temp<(DC?73:84) && busy<25;
        coolTime=(cool || busy>60)?coolTime+dt:0;
        if(coolTime>=(!DC&&!Host?4:5)){Hot=false;return true;}
        return false;
    }
    public Cap Limit{
        get{
            Cap baseCap=table[Index];
            if(Economy)baseCap=new Cap(4200,3100);
            if(Wide)baseCap=DC?new Cap(2600,2000):Host?new Cap(0,0):new Cap(4200,3300);
            if(!Hot)return baseCap;
            int max=DC?2600:3500;
            return new Cap(baseCap.P==0?max:Math.Min(max,baseCap.P),baseCap.E);
        }
    }
    public int Preference(int index){
        if(DC)return Wide?(index==0?72:60):(index==0?78:62);
        if(Game)return index==0?24:8;
        if(Host)return 20;
        if(Wide)return index==0?46:49;
        if(Economy)return index==0?64:52;
        if(Index>0)return 55;
        // The AC pulse tests use this value only outside sustained work and reading.
        return index==0?50:42;
    }
    public bool Step(double watts,double busy,double dt){
        int before=Index;
        if(dt>25||dt<=0)return false;
        age+=dt;hold=Math.Max(0,hold-dt);
        double power=watts;
        if(watts<0) {
            // With no usable sensor, limit only extended parallel work. Do not ratchet down blindly.
            power=busy>48?(Index==0?top+6:top-1):(busy<17?low-8:low+1);
        }
        avg=avg<0?power:avg+(power-avg)*(1-Math.Exp(-dt/3.0));
        bool high=power>top && avg>top-2 && (busy>=18 || (busy>=12 && power>top+10));
        bool done=busy<12 || (busy<17 && power<top-1) || (busy<28 && power<low-6);
        // Require sustained heat, avoid interpreting reduced watts under a cap as the job ending.
        over=high?over+dt:Math.Max(0,over-2*dt);
        under=power<low && avg<low && watts>=0?under+dt:0;
        light=done?light+dt:0;
        if(Index>0 && light>=3.5){
            lastHot=Index;hold=25; Index=0;
        } else if(Index==0 && over>=enter){
            Index=hold>0?Math.Max(1,lastHot):((!Host && busy>=55 && watts>=top+8)?2:1);
        } else if(Index>0 && over>=(Host?7:3.5) && age>=(Host?9:3.5) && Index+1<table.Length && watts>=0){
            Index++;
        } else if(Index>1 && under>=18 && age>=22) {
            Index--;
        }
        if(before==Index)return false;
        age=light=under=over=0;avg=-1;
        return true;
    }
}
