using System;

// The EC handles fan hysteresis autonomously. This slower controller controls heat input.
// Keep fan preparation independent of the thermal budget that is being recovered.
internal sealed class Heat {
    public readonly bool Host,DC;
    public int PL1,PL2;
    int recovery,light,stalled,seconds;
    int assist,delay,previousTemp;
    public bool Assisting {get{return assist>0;}}
    public Heat(bool host,bool dc) {
        Host=host&&!dc; DC=dc;
        Reset();
    }
    void Reset(){ Reason="";PL1=DC?18:Host?HostLimit:33;PL2=DC?28:Host?HostPeak:46;recovery=light=seconds=assist=0; }
    void Cut(int a,int b){
        // Re-observing a looser ceiling must not cancel an ongoing recovery.
        if(PL1>a || PL2>b)recovery=0;
        PL1=Math.Min(a,PL1);PL2=Math.Min(b,PL2);
    }
    public const int DailyLimit=44;
    const int AirTail=8;
    int demandSamples,airSeconds,readySamples,slowSamples,releaseCap;
    public bool DailyPreparing {get{return airSeconds==AirTail && PL1==33 && PL2==35;}}
    public bool DailyAir {get{return airSeconds>0;}}
    // A throttled 24 W job cannot satisfy a fixed 30 W test. Detect
    // demand relative to the actual cap, even while a hot sensor prevents
    // any power increase. Only the low seven speed rows are raised.
    bool DailyDemand(double w,double busy,int step,bool wide,bool supplemental){
        bool valid=step>0 && step<=4 && w>0 && w<=135 && !supplemental;
        // The first energy interval after release may still include time
        // at the old limit. Allow it once for an already active load.
        int near=Math.Min(30,(releaseCap>0?Math.Min(releaseCap,PL1):PL1)-3);
        releaseCap=0;
        demandSamples=valid && busy>=62 && w>=near ? Math.Min(2,demandSamples+1):0;
        bool continuing=airSeconds==AirTail && busy>=46 && w>=Math.Min(26,near);
        bool demand=valid && wide && (demandSamples==2 || continuing);
        airSeconds=demand?AirTail:Math.Max(0,airSeconds-step);
        return demand;
    }
    bool DailyBudget(int temp,int cpuCase,int wifi,int body,int f1,int f2,double w,double busy,
                     int step,bool demand,bool airApplied,bool supplemental){
        bool raised=PL1==DailyLimit;
        bool safe=step>0 && step<=4 && w>0 && w<=135 && !supplemental &&
            temp<84 && cpuCase<69 && body<47 && wifi<55 &&
            Math.Min(f1,f2)>=1200 && Math.Max(f1,f2)<=3600;
        bool start=safe && temp<=81 && cpuCase<=67 && body<=45;
        // Recover the normal pair as soon as the cut has cleared. A fan
        // already in the 3500 RPM band must not have to slow down first.
        if(PL1<33 && safe){
            if(demand)releaseCap=PL1;
            PL1=33;PL2=busy<46 && start?46:35;
        }
        if(!demand || !safe){
            readySamples=slowSamples=0;
            if(raised){
                Cut(33,35);
                // Restore the usual short window immediately on a clean
                // handoff to a few threads, even while the case cools.
                if(safe && busy<46){PL2=46;return true;}
            }
            return false;
        }
        // Two measured samples on our confirmed table before admitting
        // 44 W. Tolerate one minor undershoot, not a stall or a hot row.
        int slower=Math.Min(f1,f2);
        bool ready=airApplied && slower>=3400;
        readySamples=ready && start?Math.Min(2,readySamples+1):0;
        slowSamples=ready?0:Math.Min(2,slowSamples+1);
        bool keep=raised && airApplied && slower>=3300 && slowSamples<2;
        if(keep || readySamples==2){
            PL1=PL2=DailyLimit;
        }else Cut(33,35);
        return true;
    }
    public void Update(int temp,int cpuCase,int wifi,int body,int fan1,int fan2,double w,double busy,int step,
                       bool interacting=false,bool wide=false,bool airApplied=false,bool supplemental=false){
        if(Host){
            HostBudget(temp,fan1,fan2,w,busy,step);
            return;
        }
        bool steep=previousTemp>0 && temp>=76 && temp-previousTemp>=7;
        previousTemp=temp;
        seconds+=step;
        bool easy=temp<=76 && cpuCase<65 && body<45 && wifi<55 && (w<0?busy<18:w<(DC?12:24));
        light=easy?light+step:0;
        stalled=(temp>=83 && (fan1<1000||fan2<1000))?stalled+step:0;
        // Refresh the short budget on demand instead of leaving it at 35 W
        // throughout a session with a moderately busy desktop.
        if(!DC){
            delay=Math.Max(0,delay-step);
            if(assist>0){
                assist=Math.Max(0,assist-step);
                if(supplemental || !interacting || busy>=54 || steep || temp>=80 || cpuCase>=62 || wifi>=55 ||
                    body>=45 || fan2>=3350 || fan1<1200 || fan2<1200 || w<0 || light>=4)assist=0;
                if(assist==0){Cut(33,35);delay=18;}
                else {
                    airSeconds=Math.Max(0,airSeconds-step);
                    return;
                }
            }
        }
        bool demand=!DC && DailyDemand(w,busy,step,wide,supplemental);
        if(temp>=100 || cpuCase>=76 || wifi>=65 || body>=58 || stalled>=6){
            readySamples=slowSamples=0;
            Cut(DC?15:24,DC?18:26);return;
        }
        if(!DC && DailyBudget(temp,cpuCase,wifi,body,fan1,fan2,w,busy,step,demand,airApplied,supplemental))return;
        if(light>=4 && (DC || PL1>=33)){Reset();return;}
        if(DC){
            if(temp>=90||cpuCase>=66||body>=49)Cut(15,18);
            else if(temp>=82||body>=45)Cut(18,21);
            return;
        }
        if(!Host){
            if(temp>=95||body>=51||cpuCase>=69){Cut(26,28);return;}
            if(temp>=90||fan2>3600||body>=47){Cut(30,32);return;}
            if(!supplemental && interacting && delay==0 && seconds>=4 && PL1==33 && PL2<=35 && w>=32 && busy>=8 && busy<47 &&
               temp<=72 && cpuCase<=58 && wifi<53 && body<44 && fan1>=1300 && fan2>=1300 && fan2<3200){
                PL1=36;PL2=48;assist=8;return;
            }
            if(temp>=84||w>34){Cut(33,35);}
            return;
        }
    }
    // Only the AC host uses these limits. The CPU channel is the EC reading,
    // not a core DTS setpoint. No firmware temperature registers are changed.
    const int HostLimit=70,HostPeak=80;
    public const int FanAbove=98, BackoffAt=102;
    int hold,auxDrain,poorAir,over;
    public void CheckAdapter(bool discharging,int secondsOnAC){
        if(Host)auxDrain=discharging?Math.Min(30,auxDrain+secondsOnAC):0;
    }
    public string Reason {get;private set;}
    public int HoldSeconds {get{return hold;}}
    void Protect(int sustained,int peak,int cooldown,string why){
        if(PL1>=sustained || PL2>peak || String.IsNullOrEmpty(Reason))Reason=why;
        Cut(sustained,peak);
        hold=Math.Max(hold,cooldown);
        recovery=0;
    }
    // AC performance profiles use only EC CPU temperature for software thermal
    // limits. The EC still uses all four fan sensors. Firmware retains control
    // of its own thermal policies. Supply and fan fault checks stay independent.
    void HostBudget(int temp,int f1,int f2,double w,double busy,int step){
        hold=Math.Max(0,hold-step);
        // A high fan speed is desired. Give both rotors time to reach speed.
        int slower=Math.Min(f1,f2);
        poorAir=temp>FanAbove && slower<4000 ? (poorAir==0?1:Math.Min(8,poorAir+step)) : 0;
        bool idle=temp<=78 && (w<0?busy<18:w<36) && busy<40 && auxDrain==0 && slower>=1200;
        light=idle?Math.Min(5,light+step):0;
        // These independent faults may only tighten the thermal decision.
        if(auxDrain>=3)Protect(40,42,30,"插电时电池放电");
        if(slower<1200){
            if(temp>=83)Protect(24,26,16,"风扇转速过低");
            else Protect(42,45,16,"风扇转速过低");
        }
        if(poorAir>=8)Protect(40,42,12,"高温时风扇升速不足");

        // On first contact lower both windows, then follow sustained heat
        // in small steps. Never wait for a fan to catch up at the trip point.
        if(temp>=BackoffAt){
            over=over==0?1:Math.Min(12,over+Math.Max(1,step));
            if(temp>=105)Protect(24,26,24,"CPU 紧急高温");
            else if(temp>=104 || over>=12)Protect(over>=12?32:42,over>=12?33:43,8,"CPU 持续高温");
            else {
                int target=Math.Min(temp>=103?54:60,Math.Max(40,PL1-(temp>=103?4:2)));
                Protect(target,target,2,"CPU 温度");
            }
            return;
        }
        over=0;
        if(hold>0 || auxDrain>0 || temp>100 || step<=0){recovery=0;return;}
        if(light>=5){Reset();return;}
        if(PL1==HostLimit && PL2==HostPeak)return;
        recovery+=step;
        if(recovery<(temp>=99?5:temp>=94?3:2))return;
        recovery=0;
        PL1=Math.Min(HostLimit,PL1+(temp>=94?1:temp>=86?2:4));
        // Keep the original 0/2/5 W steps until sustained power has recovered.
        int gap=temp>=99?0:temp>=94?2:PL1<HostLimit?5:HostPeak-HostLimit;
        PL2=Math.Max(PL2,Math.Min(HostPeak,PL1+gap));
        if(PL1==HostLimit && PL2==HostPeak)Reason="";
    }
}
