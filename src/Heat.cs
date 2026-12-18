using System;

// The EC handles fan hysteresis autonomously. This slower controller controls heat input.
// Rise slowly under sustained work; keep room for short tasks when the chassis has cooled.
internal sealed class Heat {
    public readonly bool Host,DC;
    public int PL1,PL2;
    int recovery,light,hot,localHeat,stalled,seconds;
    int assist,delay,previousTemp;
    public bool Assisting {get{return assist>0;}}
    public Heat(bool host,bool dc) {
        Host=host&&!dc; DC=dc;
        Reset();
    }
    void Reset(){ PL1=DC?18:Host?HostLimit:33;PL2=DC?28:Host?HostPeak:46;recovery=hot=localHeat=light=seconds=assist=0; }
    void Cut(int a,int b){
        // Re-observing a looser ceiling must not cancel an ongoing recovery.
        if(PL1>a || PL2>b)recovery=0;
        PL1=Math.Min(a,PL1);PL2=Math.Min(b,PL2);
    }
    public void Update(int temp,int cpuCase,int wifi,int body,int fan1,int fan2,double w,double busy,int step,bool interacting=false){
        bool steep=previousTemp>0 && temp>=76 && temp-previousTemp>=7;
        int rise=previousTemp>0?temp-previousTemp:0;
        previousTemp=temp;
        seconds+=step;
        bool easy=temp<=76 && cpuCase<65 && body<45 && wifi<55 && (w<0?busy<18:w<(DC?12:Host?35:24));
        light=easy?light+step:0;
        hot=temp>=96?hot+step:0;
        localHeat=Host && temp>=93 && busy<47?localHeat+step:0;
        stalled=(temp>=83 && (fan1<1000||fan2<1000))?stalled+step:0;
        // Refresh the short budget on demand instead of leaving it at 35 W
        // throughout a session with a moderately busy desktop.
        if(!DC && !Host){
            delay=Math.Max(0,delay-step);
            if(assist>0){
                assist=Math.Max(0,assist-step);
                if(!interacting || busy>=54 || steep || temp>=80 || cpuCase>=62 || wifi>=55 ||
                    body>=45 || fan2>=3350 || fan1<1200 || fan2<1200 || w<0 || light>=4)assist=0;
                if(assist==0){Cut(33,35);delay=18;}
                else return;
            }
        }
        if(temp>=100 || cpuCase>=76 || wifi>=65 || body>=58 || stalled>=6){
            if(Host){hold=24;recovery=0;}
            Cut(DC?15:24,DC?18:26);return;
        }
        if(Host){HostBudget(temp,cpuCase,wifi,body,fan1,fan2,w,busy,step,rise);return;}
        if(light>=4){Reset();return;}
        if(DC){
            if(temp>=90||cpuCase>=66||body>=49)Cut(15,18);
            else if(temp>=82||body>=45)Cut(18,21);
            return;
        }
        if(!Host){
            if(temp>=95||body>=51||cpuCase>=69){Cut(26,28);return;}
            if(temp>=90||fan2>3600||body>=47){Cut(30,32);return;}
            if(interacting && delay==0 && seconds>=4 && PL1==33 && PL2<=35 && w>=32 && busy>=8 && busy<47 &&
               temp<=72 && cpuCase<=58 && wifi<53 && body<44 && fan1>=1300 && fan2>=1300 && fan2<3200){
                PL1=36;PL2=48;assist=8;return;
            }
            if(temp>=84||w>34){Cut(33,35);}
            if(temp<=82 && fan2<3350 && cpuCase<=63 && body<45 && PL1<33){
                recovery+=step;
                if(recovery>=14){PL1=Math.Min(33,PL1+2);PL2=PL1+2;recovery=0;}
            }else if(temp>82)recovery=0;
            return;
        }
    }
    // 65 W is the upper PL1 request. Keep the v5 66 W transient limit.
    // Never force the package to consume a minimum amount of power.
    const int HostLimit=65,HostPeak=66;
    int hold,auxDrain;
    public void CheckAdapter(bool discharging,int secondsOnAC){
        if(!Host)return;
        auxDrain=discharging?Math.Min(30,auxDrain+secondsOnAC):0;
    }
    void HostBudget(int temp,int cpuCase,int wifi,int body,int f1,int f2,double w,double busy,int step,int rise){
        hold=Math.Max(0,hold-step);
        if(f1<1200 || f2<1200){
            Cut(temp>=83?24:42,temp>=83?26:45);hold=16;recovery=0;return;
        }
        if(auxDrain>=3){
            Cut(40,42);hold=30;recovery=0;return;
        }
        if(localHeat>=3){Cut(40,42);hold=15;recovery=0;return;}
        if(temp>=98 || hot>=5 || f2>=4580 || f1>=4580 || body>=52 || cpuCase>=72 || wifi>=60){
            Cut(42,43);hold=20;recovery=0;return;
        }
        if(temp>=96 || f2>4400 || f1>4400 || body>=49 || cpuCase>=69 || wifi>=57){
            Cut(46,46);hold=12;recovery=0;return;
        }
        bool ramp=f1<3000 || f2<3150;
        if(temp>=92 && ramp){Cut(44,46);hold=10;recovery=0;return;}
        if(temp>=93){Cut(48,48);hold=9;recovery=0;return;}

        // Let a cold, adequately cooled system keep PL1 even through long work.
        // Open only after checking all sensors. Protect a warm or fast-rising package.
        bool cool=temp<=76 && cpuCase<=61 && body<=44 && wifi<=52 && f1>=1600 && f2>=1600 && f1<4200 && f2<4200;
        if(step==0){
            if(!cool)Cut(56,60);
        }else if(hold==0 && light>=5 && cool && auxDrain==0 && w>=0){
            Reset();return;
        }
        bool partial=busy<52;
        bool fast=rise>=5 && temp>=82;
        // On this machine CHIS oscillates between 44 and 45 C even with
        // the CPU below 80 C and the fans already up. Qualify that band
        // with actual airflow and the other three temperature sensors.
        bool airflow=!ramp && temp<=80 && cpuCase<=61 && wifi<=52 && f1<=4200 && f2<=4200;
        int target=HostLimit,peak=HostPeak;
        if(temp>=90 || body>=47 || cpuCase>=66 || wifi>=55){
            target=50;peak=52;
        }else if(temp>=87 || (body>=46 && !airflow) || cpuCase>=65 || f2>4250 || f1>4250){
            target=53;peak=55;
        }else if(temp>=84 || (body>=45 && !airflow) || cpuCase>=63 || wifi>52){
            target=56;peak=58;
        }else if(body>=46){
            target=58;peak=60;
        }else if(temp>=81 || cpuCase>=62){
            target=60;peak=62;
        }
        if(step>0 && (w<0 || (ramp && (w>=48 || busy>=40)))){
            target=Math.Min(target,50);peak=Math.Min(peak,52);
        }else if(step>0 && (w>=50 || busy>=48) && (f1<3350 || f2<3500)){
            target=Math.Min(target,56);peak=Math.Min(peak,58);
        }
        if(fast || (partial && temp>=85 && w>=44)){
            target=Math.Min(target,partial?46:50);
            peak=Math.Min(peak,partial?48:52);
            hold=Math.Max(hold,5);
        }
        if(hold>0){target=Math.Min(target,50);peak=Math.Min(peak,52);}
        if(PL1>target || PL2>peak){Cut(target,peak);return;}
        if(step==0 || PL1>=target || rise>=3 || w<0 || auxDrain!=0){
            recovery=0;return;
        }
        // Retain the old heat-soaked limit. Above 50 W require measured
        // airflow and progressively more room before raising a warm limit.
        if(PL1<40){
            if(temp<=82 && !ramp && cpuCase<66 && body<46 && stalled==0){
                recovery+=step;
                if(recovery>=5){PL1=42;PL2=44;recovery=0;}
            }else recovery=0;
            return;
        }
        int ceiling=Math.Min(target,temp>=90?48:temp>=87?50:temp>=84?53:temp>=81?56:temp>=79?60:HostLimit);
        if(ramp)ceiling=Math.Min(ceiling,temp<=83?48:PL1);
        if(!cool && (!airflow || f1<3200 || f2<3400))ceiling=Math.Min(ceiling,56);
        if(cpuCase>=67 || body>=48 || f2>=4350 || PL1>=ceiling){recovery=0;return;}
        recovery+=step;
        if(recovery>=(ramp?10:6)){
            PL1=Math.Min(PL1+2,ceiling);
            PL2=PL1<=50?PL1:Math.Min(PL1+2,peak);
            recovery=0;
        }
    }
}
