using System;
class PolicyTests {
    static void Check(bool ok,string title){
        if(!ok){Console.Error.WriteLine("FAIL "+title);throw new Exception("FAILED "+title);}
        Console.WriteLine("PASS "+title);
    }
    static bool Budget(Heat h,int sustained,int peak){
        return h.PL1==sustained && h.PL2==peak;
    }
    static void HostRange(){
        var h=new Heat(true,false);
        Check(Budget(h,65,70),"host starts at 65 W PL1 and 70 W PL2");
        for(int j=0;j<900;j++)h.Update(78,58,37,41,3680,3900,63,92,1);
        Check(Budget(h,65,70),"15 minutes of cool parallel work allow the full budget");

        // Replay the cold-load ramp and a full-load to single-core transition.
        int[] temps={72,78,84,91,99,101,96,95,91,89,87};
        int[] fans={3312,3302,3348,3444,3558,4400,4700,5300,5300,4750,4300};
        bool unchanged=true;
        for(int i=0;i<temps.Length;i++){
            h.Update(temps[i],64,40,47,fans[i],Math.Min(5300,fans[i]+200),i<6?65:38,i<6?99:14,1);
            unchanged &= Budget(h,65,70);
        }
        Check(unchanged,"fan spin-up, rapid heating and a warm serial handover keep both limits open");
        for(int j=0;j<12;j++)h.Update(95,64,40,47,4700,4800,45,20,1);
        Check(Budget(h,65,70),"a sustained single-core hotspot below 102 C has no extra package cap");
        for(int j=0;j<300;j++)h.Update(95,64,40,47,4700,4780,55,99,1);
        Check(Budget(h,65,70),"the recorded 47 C chassis and 95 C CPU plateau no longer force 50 W");

        foreach(int rpm in new[]{1200,2750,3999,4000,4900,5300}){
            var sweep=new Heat(true,false);
            bool open=true;
            for(int t=60;t<=98;t++){
                sweep.Update(t,68,56,48,rpm,rpm,64,99,1);
                open &= Budget(sweep,65,70);
            }
            Check(open,"through 98 C with both fans at "+rpm+" RPM and all secondary sensors in range");
        }
        foreach(int busy in new[]{10,42,99}){
            var hot=new Heat(true,false);
            hot.Update(101,68,56,48,4000,4000,0,0,0);
            Check(Budget(hot,65,70),"a 101 C startup allows the rated budget before "+busy+" percent load");
            bool full=true;
            for(int j=0;j<60;j++){
                hot.Update(99+j%3,68,56,48,4000,5300,busy==99?65:44,busy,1);
                full &= Budget(hot,65,70);
            }
            Check(full,"sustained 99 to 101 C with healthy airflow at "+busy+" percent load");
            hot.Update(102,68,56,48,5300,5300,55,busy,1);
            Check(Budget(hot,60,60),"first 102 C reading controls both limits at "+busy+" percent load");
        }
    }
    static void HostTemperature(){
        var start=new Heat(true,false);
        start.Update(102,64,40,46,4600,4700,0,0,0);
        Check(Budget(start,60,60),"a hot restart enforces the trip point even before the first timed sample");

        var lateSample=new Heat(true,false);
        lateSample.Update(99,64,40,46,2800,3200,60,99,15);
        Check(Budget(lateSample,65,70),"a delayed first sample cannot establish eight seconds of low fan speed");
        lateSample.Update(102,64,40,46,5300,5300,63,100,18);
        Check(Budget(lateSample,60,60),"first 102 C sample does not assume an unobserved overheat interval");
        var gate=new Heat(true,false);
        gate.Update(102,64,40,46,3700,3900,64,99,1);
        Check(Budget(gate,60,60),"102 C reacts immediately even while both fans are still accelerating");
        bool monotonic=true;
        for(int j=0;j<30;j++){
            int a=gate.PL1,b=gate.PL2;
            gate.Update(102,64,40,46,5300,5300,a,99,1);
            monotonic &= gate.PL1<=a && gate.PL2<=b && gate.PL1>=15 && gate.PL1<=gate.PL2;
        }
        Check(monotonic && gate.PL1<60 && gate.PL2<60,"persistent 102 C progressively lowers power within the device range");

        foreach(int t in new[]{103,104,105,110}){
            var h=new Heat(true,false);
            h.Update(t,64,40,46,5300,5300,65,99,1);
            int upper=t==103?54:t==104?42:24;
            Check(h.PL1<=upper && h.PL1>=15 && h.PL1<=h.PL2 && h.PL2<=(t==103?54:t==104?43:26),"a jump directly to "+t+" C takes effect in one sample");
            if(t>=105)Check(Budget(h,24,26),"emergency package limits at "+t+" C");
        }
        var recover=new Heat(true,false);
        recover.Update(102,64,40,46,5300,5300,65,99,1);
        recover.Update(101,64,40,46,5300,5300,60,99,1);
        Check(Budget(recover,60,60),"one 101 C reading does not cancel thermal control");
        bool partial=false,ordered=true;
        for(int j=0;j<90;j++){
            int prior=recover.PL1;
            recover.Update(100,64,40,46,5300,5300,prior,99,1);
            partial |= recover.PL1>60 && recover.PL1<65;
            ordered &= prior<=recover.PL1 && recover.PL1<=65 && recover.PL1<=recover.PL2 && recover.PL2<=70;
        }
        Check(partial && ordered,"steady 100 C permits gradual recovery with no overshoot");
        var cool=new Heat(true,false);
        cool.Update(102,64,40,46,5300,5300,65,99,1);
        for(int j=0;j<5;j++)cool.Update(61,48,35,39,2700,2900,12,8,1);
        Check(Budget(cool,65,70),"a cool light load restores burst headroom within five seconds");

        var emergency=new Heat(true,false);
        emergency.Update(105,64,40,46,5300,5300,65,99,1);
        bool held=true;
        for(int j=0;j<23;j++){
            emergency.Update(61,48,35,39,2700,2900,12,8,1);
            held &= Budget(emergency,24,26);
        }
        Check(held,"cool samples cannot bypass the 24 second emergency hold");
        for(int j=0;j<10;j++)emergency.Update(61,48,35,39,2700,2900,12,8,1);
        Check(Budget(emergency,65,70),"emergency hold eventually releases under a cool light load");
    }
    static void HostProtections(){
        var ad=new Heat(true,false);
        for(int j=0;j<2;j++){ad.CheckAdapter(true,1);ad.Update(66,53,32,39,2600,2840,30,15,1);}
        Check(Budget(ad,65,70),"ignore a two second battery supplement");
        ad.CheckAdapter(true,1);ad.Update(67,54,32,40,2600,2840,32,16,1);
        Check(Budget(ad,40,42),"AC battery drain backoff after three seconds");
        bool held=true;
        for(int j=0;j<29;j++){
            ad.CheckAdapter(false,1);ad.Update(67,54,32,40,2600,2840,32,16,1);
            held &= Budget(ad,40,42);
        }
        Check(held,"cold light work cannot bypass the 30 second adapter hold");
        for(int j=0;j<6;j++){ad.CheckAdapter(false,1);ad.Update(67,54,32,40,2600,2840,32,16,1);}
        Check(Budget(ad,65,70),"AC budget returns after adapter cooldown");

        foreach(bool first in new[]{true,false}){
            string fan=first?"fan 1":"fan 2";
            int a=first?1199:5300,b=first?5300:1199;
            var stall=new Heat(true,false);
            stall.Update(82,64,40,46,a,b,60,99,1);
            Check(Budget(stall,42,45),fan+" under 1200 RPM blocks the high budget");
            stall.Update(83,64,40,46,a,b,42,99,1);
            Check(Budget(stall,24,26),fan+" fault at 83 C immediately enforces emergency limits");
            var slow=new Heat(true,false);
            a=first?3999:5300;b=first?5300:3999;
            for(int j=0;j<7;j++)slow.Update(99,64,40,46,a,b,60,99,1);
            Check(Budget(slow,65,70),fan+" gets seven seconds to accelerate above 98 C");
            slow.Update(98,64,40,46,a,b,60,99,1);
            for(int j=0;j<7;j++)slow.Update(101,64,40,46,a,b,60,99,1);
            Check(Budget(slow,65,70),fan+" slow interval resets at 98 C");
            slow.Update(101,64,40,46,a,b,60,99,1);
            Check(Budget(slow,40,42),fan+" still below 4000 RPM after eight hot seconds limits power");
        }
        int[,] trips={{49,69,57,46,46},{52,72,60,42,43},{58,76,65,24,26}};
        string[] names={"CHIS","CPUS","WLAS"};
        for(int i=0;i<3;i++)for(int k=0;k<3;k++){
            var sensor=new Heat(true,false);
            sensor.Update(95,k==1?trips[i,k]:64,k==2?trips[i,k]:40,k==0?trips[i,k]:46,5300,5300,65,99,1);
            Check(Budget(sensor,trips[i,3],trips[i,4]),names[k]+" independently limits power at "+trips[i,k]+" C");
        }
        var combined=new Heat(true,false);
        combined.CheckAdapter(true,3);
        combined.Update(102,69,40,46,5300,5300,60,99,1);
        Check(combined.PL1==40 && combined.PL2>=40 && combined.PL2<=42,"adapter restriction takes priority over milder CPU and CPUS restrictions");
        combined.Update(105,64,40,46,5300,5300,40,99,1);
        Check(Budget(combined,24,26),"a simultaneous AC shortfall cannot mask the CPU emergency");
        var stopped=new Heat(true,false);
        stopped.CheckAdapter(true,3);
        stopped.Update(101,64,40,46,0,5300,65,99,1);
        Check(Budget(stopped,24,26),"adapter shortfall cannot mask a stalled fan");
        var chassis=new Heat(true,false);
        chassis.Update(102,64,40,58,5300,5300,65,99,1);
        Check(Budget(chassis,24,26),"the chassis emergency overrides the first CPU power step");
    }
    static Heat WarmCpus(){
        var h=new Heat(true,false);
        h.Update(101,68,36,43,5246,5284,56.8,91,1);
        return h;
    }
    static Heat CpuBeforeCpus(int tripCount,int coolCount){
        var h=new Heat(true,false);
        for(int i=0;i<tripCount;i++)h.Update(102,i==0?67:68,39,45,5233,5246,61,87,1);
        for(int i=0;i<coolCount;i++)h.Update(101,68,39,45,5233,5246,57,87,1);
        return h;
    }
    static void CpusAfterCpu(){
        for(int pulses=1;pulses<=3;pulses++){
            var h=CpuBeforeCpus(pulses,2);
            int cap=62-2*pulses;
            Check(Budget(h,cap,cap) && h.HoldSeconds==0,"initial CPU cuts are unchanged, pulse "+pulses);
            h.Update(101,69,39,46,5233,5246,56,87,1);
            int target=pulses<=2?50:46;
            Check(Budget(h,target,target),"only mild CPU cuts can precede a softer crossing, pulse "+pulses);
            for(int i=0;i<3;i++)h.Update(101,69,39,46,5233,5246,49,87,1);
            Check(Budget(h,46,46),"no extra samples after CPU cuts, pulse "+pulses);
        }
        var held=CpuBeforeCpus(2,1);
        held.Update(101,69,39,46,5233,5246,56,87,1);
        Check(Budget(held,46,46),"a 68 C reading inside the CPU hold cannot enable the exception");
        var deep=CpuBeforeCpus(3,2);
        for(int i=0;i<10;i++)deep.Update(100,68,39,46,5233,5246,56,87,1);
        Check(Budget(deep,58,58),"recovery reaches 58 W after a deeper cut");
        deep.Update(101,68,39,46,5233,5246,56,87,1);
        deep.Update(101,69,39,46,5233,5246,56,87,1);
        Check(Budget(deep,46,46),"passing 58 W during recovery cannot rearm the exception");
        var again=CpuBeforeCpus(2,2);
        again.Update(101,69,39,46,5233,5246,56,87,1);
        for(int i=0;i<19;i++)again.Update(88,66,39,46,5220,5246,49,87,1);
        Check(again.PL1>=58 && again.PL1<65,"partial recovery after a brief thermistor trip");
        again.Update(101,68,39,46,5233,5246,56,87,1);
        again.Update(101,69,39,46,5233,5246,56,87,1);
        Check(Budget(again,46,46),"a previous 50 W step blocks a second exception during recovery");
        for(int i=0;i<15;i++)again.Update(65,57,37,40,2600,2700,16,8,1);
        again.Update(101,68,39,46,5233,5246,56,87,1);
        again.Update(101,69,39,46,5233,5246,56,87,1);
        Check(Budget(again,50,50),"full recovery unlocks a new crossing");
    }
    static void CpusSteps(){
        var h=WarmCpus();
        for(int i=1;i<=3;i++){
            h.Update(101,69,36,43,5220,5272,i==1?56.8:46.2,91,1);
            Check(Budget(h,50,50) && h.HoldSeconds==12 && h.Reason.Contains("CPUS"),
                "first thermistor step, sample "+i);
        }
        for(int i=0;i<10;i++)h.Update(99,69,36,43,5220,5272,48,91,1);
        Check(Budget(h,46,46) && h.HoldSeconds==12,"persistent 69 C returns to 46 W without rearming");
        var brief=WarmCpus();
        brief.Update(101,69,54,46,5000,5000,48,90,1);
        Check(Budget(brief,50,50),"exact qualified boundary");
        for(int i=0;i<11;i++)brief.Update(77,64,36,43,4100,4200,33,16,1);
        Check(Budget(brief,50,50) && brief.HoldSeconds==1,"a brief touch still holds the reduced budget");
        brief.Update(68,57,35,37,2500,2650,12,7,1);
        Check(Budget(brief,65,70) && brief.Reason=="","a cooled machine can recover normally");
        brief.Update(100,68,36,43,5100,5100,59,88,1);
        brief.Update(101,69,36,43,5100,5100,59,88,1);
        Check(Budget(brief,50,50),"a fresh crossing is eligible after recovery");
        brief.Update(98,68,36,43,5100,5100,48,88,1);
        brief.Update(99,69,36,43,5100,5100,48,88,1);
        Check(Budget(brief,46,46),"68/69 oscillation cannot refresh the softer step");
        foreach(int deg in new[]{70,71,72,75,76}){
            var rise=WarmCpus();
            rise.Update(101,deg,36,43,5200,5200,60,90,1);
            Check(deg>=76?Budget(rise,24,26):deg>=72?Budget(rise,42,43):Budget(rise,46,46),
                "CPUS jump to "+deg+" C bypasses the softer step");
        }
        for(int i=0;i<2;i++){
            var weak=WarmCpus();
            weak.Update(101,69,36,43,i==0?4999:5200,i==1?4999:5200,60,90,1);
            Check(Budget(weak,46,46),"either slow rotor disqualifies a crossing, rotor "+(i+1));
        }
        foreach(int skipped in new[]{0,2,8}){
            var gap=WarmCpus();
            gap.Update(101,69,36,43,5100,5100,60,90,skipped);
            Check(Budget(gap,46,46),"nonstandard sample, step "+skipped);
        }
        foreach(double watts in new[]{-1,0,47.9,135.1,Double.NaN}){
            var low=WarmCpus();
            low.Update(101,69,36,43,5100,5100,watts,90,1);
            Check(Budget(low,46,46),"no qualifying package power, watts "+watts);
        }
        for(int j=0;j<4;j++){
            var prev=new Heat(true,false);
            prev.Update(100,j==0?67:68,36,43,j==1?4900:5200,5200,j==2?-1:57,90,1,false,j!=3);
            prev.Update(101,69,36,43,5100,5100,60,90,1);
            Check(Budget(prev,46,46),"requires a valid preceding 68 C sample "+j);
        }
        for(int j=0;j<9;j++){
            var unsafeNow=WarmCpus();
            unsafeNow.Update(101,69,36,43,5100,5100,60,90,1);
            if(j==5)unsafeNow.CheckAdapter(true,1);
            unsafeNow.Update(j==0?102:101,j==1?70:69,j==2?55:36,j==3?47:43,5100,j==4?4900:5100,
                j==6?-1:49,90,j==7?2:1,false,j!=8);
            Check(unsafeNow.PL1<=46 && unsafeNow.PL2<=46,"heat, airflow, power or timing change ends first step "+j);
        }
        var overlap=WarmCpus();
        overlap.Update(102,69,36,43,5100,5100,59,90,1);
        Check(Budget(overlap,44,44),"simultaneous 102 C uses the original 46 W base");
        var late=WarmCpus();
        late.Update(101,69,36,43,5100,5100,59,90,1);
        late.Update(102,68,36,43,5100,5100,49,90,1);
        Check(Budget(late,44,44),"CPU trip during the cooldown keeps the original backoff");
        var prior=WarmCpus();
        prior.Update(101,69,36,43,5100,5100,59,90,1);
        prior.Update(101,72,36,43,5100,5100,49,90,1);
        prior.Update(101,68,36,43,5100,5100,48,90,1);
        prior.Update(101,69,36,43,5100,5100,48,90,1);
        Check(Budget(prior,42,43) && prior.HoldSeconds>=18,"no relaxation of an earlier, stronger trip");
        var daily=new Heat(false,false);
        var battery=new Heat(true,true);
        for(int deg=68;deg<=69;deg++){
            daily.Update(89,deg,36,43,5100,5100,55,90,1);
            battery.Update(89,deg,36,43,5100,5100,55,90,1);
        }
        Check(Budget(daily,26,28) && Budget(battery,15,18),"daily and battery temperatures retain their old limits");
    }
    static void HostFans(){
        foreach(var table in new[]{Device.Desk,Device.DeskLoad,Device.DeskCompute,Device.DeskHot}){
            Check(Device.HostTable(table) && table[8*13+6]==99 && table[9*13+5]==93,
                "recognized host table requests the last step beyond 98 C and releases at 93 C");
        }
        bool compute=true;
        for(int j=0;j<130;j++){
            int field=j%13;
            int expected=field==1?48:47;
            compute &= field==1 || field==2 ? Device.DeskCompute[j]==(j>=117?53:expected) :
                       Device.DeskCompute[j]==Device.Desk[j];
        }
        Check(compute,"parallel pre-cooling only changes verified fan targets and retains the top row");
        bool hot=true;
        for(int j=0;j<130;j++){
            int field=j%13;
            hot &= (field==1 || field==2) ? Device.DeskHot[j]==53 : Device.DeskHot[j]==Device.DeskLoad[j];
        }
        Check(hot,"hot override requests both 5300 RPM targets at every level without changing any thresholds");
        foreach(var old in new[]{Device.Desk54,Device.DeskLoad54}){
            var copy=(byte[])old.Clone();
            Check(copy[8*13+6]==99 && copy[9*13+5]==96 && Device.HostTable(copy),
                "exact previous host table is recognized after upgrade");
            copy[0]^=1;
            Check(!Device.HostTable(copy),"a partially matching previous host table remains foreign");
        }
        Check(!Device.HostTable(Device.Factory) && !Device.HostTable(Device.Day) && !Device.HostTable(Device.DC),
            "factory, daily and battery tables remain outside host control");
    }
    static void Main(){
        HostRange();
        HostTemperature();
        HostProtections();
        CpusSteps();
        CpusAfterCpu();
        HostFans();
        var mobile=new Heat(true,true);
        Check(mobile.PL1==18&&mobile.PL2==28,"battery first");
        var quiet=new Heat(false,false);quiet.Update(91,54,38,39,2600,2820,39,18,2);
        Check(quiet.PL1<=30,"quiet response");
        foreach(var curve in new[]{Device.Day,Device.Desk,Device.DeskLoad,Device.DeskCompute,Device.DeskHot,Device.DC}){
            bool safe=curve.Length==130&&curve[9*13+2]==53&&curve[8*13+6]<=99;
            for(int i=1;i<10;i++){
                int j=i*13;
                safe &= curve[j]==i&&curve[j+3]==1&&curve[j+1]>=curve[j-12]&&curve[j+2]>=curve[j-11];
                for(int m=j+5;m<j+13;m+=2)safe &= curve[m]<curve[m-12] && curve[m+1]>curve[m-12];
            }
            Check(safe,"monotonic fan table and hysteresis");
        }
        Check(Device.Desk[8*13+2]==47 && Device.Desk[8*13+1]==48 && Device.Desk[9*13+1]==53 && Device.Desk[9*13+2]==53,"host limits sustained fan noise and preserves emergency speed");
        bool lead=true;
        for(int j=0;j<130;j++){
            int f=j%13;
            if(f==1 || f==2)lead &= Device.DeskLoad[j]>=Device.Desk[j] && (j/13==9 || Device.DeskLoad[j]<=48);
            else lead &= Device.DeskLoad[j]==Device.Desk[j];
        }
        Check(lead && Device.DeskLoad[4*13+2]>=45,"lead curve changes only speed fields while retaining emergency behavior");
        var burst=new Policy(true,false);
        Check(!burst.Hotspot(97,19,2) && burst.Limit.P==0,"host controls heat by package, not a second P clock cap");
        burst.Hotspot(75,5,6);Check(burst.Limit.P==0,"host frequency stays open after a hotspot");
        for(int i=0;i<12;i++)burst.UpdateLive(true,94,48,99,1);
        Check(burst.Wide && burst.Limit.P==0,"no P clock clamp during a parallel job");
        bool serialOpen=true;
        for(int i=0;i<18;i++){
            burst.UpdateLive(true,i<4?96:87,38,14,1);
            serialOpen &= !burst.Hot && burst.Limit.P==0 && burst.Limit.E==0;
        }
        Check(serialOpen && !burst.Wide,"warm parallel to single handover stays uncapped");
        bool fastTable=true;
        for(int j=1;j<10;j++){
            fastTable &= Device.Desk[j*13+3]==1 && Device.Desk[j*13+4]==1;
            fastTable &= Device.Day[j*13+4]==(j<=6?5:3) && Device.DC[j*13+4]==(j<=6?5:3);
        }
        Check(fastTable,"fast EC timer pair on host only");
        Check(Device.Desk[5*13+6]<=85 && Device.Desk[6*13+2]>=40 && Device.Desk[7*13+1]<=46,"host fan ramp starts before heat cuts");
        var study=new Heat(false,false);
        study.Update(67,54,38,40,2450,2610,35,24,2,false);
        Check(study.PL2==35 && !study.Assisting,"background task does not get interactive budget");
        study.Update(67,54,38,40,2450,2610,34,24,2,true);
        Check(study.PL1==36 && study.PL2==48 && study.Assisting,"cool interactive budget");
        for(int j=0;j<8;j++)study.Update(69,55,38,40,2470,2810,35,24,1,true);
        Check(study.PL1==33 && study.PL2==35 && !study.Assisting,"eight second limit");
        for(int j=0;j<8;j++)study.Update(67,54,38,40,2450,2610,33,24,2,true);
        Check(!study.Assisting,"minimum delay between bursts");
        study.Update(67,54,38,40,2450,2610,33,24,2,true);
        Check(study.Assisting,"interactive headroom re-arms");
        study.Update(90,55,38,40,2500,2700,33,23,1,true);
        Check(study.PL1<=30 && !study.Assisting,"heat ends burst immediately");
        var hotStudy=new Heat(false,false);
        hotStudy.Update(67,54,38,40,2450,2610,32,24,4,true);
        Check(!hotStudy.Assisting && hotStudy.PL2==46,"no redundant boost with the full 46 W peak");
        hotStudy.Update(67,54,38,40,2450,2610,35,24,2,false);
        hotStudy.Update(67,54,38,40,2450,2610,30,24,2,true);
        Check(!hotStudy.Assisting && hotStudy.PL2==35,"do not boost a light foreground task");
        hotStudy.Update(67,54,38,40,2450,2610,32,24,2,true);
        Check(hotStudy.Assisting,"near-wall interaction gets a temporary allowance");
        hotStudy.Update(100,54,38,40,2450,2610,32,24,1,true);
        Check(hotStudy.PL1<=24 && !hotStudy.Assisting,"emergency still overrides interaction");
        var warmStart=new Heat(false,false);
        warmStart.Update(76,57,38,40,2333,2542,35,19,1,true);
        Check(!warmStart.Assisting,"no boost during first reading after session change");
        warmStart.Update(76,57,38,40,2333,2542,34,19,5,true);
        Check(!warmStart.Assisting,"do not repeat marginal 76 C launch");
        warmStart.Update(70,57,38,40,2333,2542,34,19,2,true);
        Check(warmStart.Assisting,"headroom available at lower temperatures");
        warmStart.Update(77,57,38,40,2333,2542,35,19,1,true);
        Check(!warmStart.Assisting && warmStart.PL2==35,"steep temperature rise withdraws headroom");
        var recovery=new Policy(false,false);
        recovery.UpdateLive(true,92,34,18,1);
        recovery.UpdateLive(true,75,29,33,2);
        Check(recovery.Hot,"one cool reading does not flap");
        recovery.UpdateLive(true,74,29,38,2);
        Check(!recovery.Hot && recovery.Limit.P==4400,"responsive again once cool even at moderate busy");
        var multi=new Policy(false,false);multi.UpdateLive(true,80,33,72,4);
        Check(multi.Wide && multi.Preference(1)==49 && multi.Preference(0)==46,"wide daily EPP");
        Check(multi.ShortUs==0 && multi.MinActive==15 && multi.LongPolicy==5,"tested daily all-core policy");
        multi.UpdateLive(true,75,21,12,4);
        Check(multi.ShortUs==4500 && multi.MinActive==15 && multi.LongPolicy==5,"restore parking and short task preference");
        Check(!multi.Wide && multi.Preference(1)==42,"light EPP recovery");
        var reader=new Policy(false,false);
        for(int j=0;j<16;j++)reader.UpdateLive(true,62,16,10,2,1);
        Check(!reader.Economy && reader.Limit.P==4400,"recent input keeps interactive cap");
        reader.UpdateLive(true,62,16,10,2,35);
        Check(reader.Economy && reader.Limit.P==4200 && reader.Preference(1)==52 && reader.MinActive==0,"reading state");
        Check(reader.Preference(0)==64 && reader.Preference(2)==52,"reading permits lower idle package power");
        var focus=new Policy(false,false);
        Check(focus.Preference(0)==50 && focus.Preference(1)==42 && focus.Preference(2)==42
              && focus.Limit.P==4400 && focus.Limit.E==3300 && focus.SmtPolicy==0,"daily interactive class requests");
        Check(!focus.EndEconomy(),"no accidental interactive reset");
        Check(focus.UpdateLive(true,52,14,4,12,45) && focus.Economy && focus.EndEconomy() &&
              !focus.Economy && focus.Preference(0)==50 && focus.Limit.P==4400,"input restores interactive requests");
        Check(!new Policy(true,false).EndEconomy() && !new Policy(false,true).EndEconomy(),"input watcher excludes host and battery");
        reader.UpdateLive(true,70,32,32,2,27);
        Check(reader.Economy,"isolated activity does not churn plan");
        reader.UpdateLive(true,70,32,33,2,29);
        Check(!reader.Economy,"sustained work exits reading state");
        for(int j=0;j<10;j++)reader.UpdateLive(true,62,16,10,2,40);
        Check(!reader.Economy,"hold after a burst");
        reader.UpdateLive(true,62,16,10,4,44);
        Check(reader.Economy && reader.UpdateLive(true,60,14,10,2,1) && !reader.Economy,"input restores normal cap");
        reader.UpdateLive(true,62,15,8,24,70);
        reader.UpdateLive(true,80,33,88,4,74);
        Check(reader.Wide && !reader.Economy,"parallel work cancels economy");
        reader.UpdateLive(false,0,22,30,1,80);
        Check(!reader.Economy&&!reader.Wide,"no stale state on driver failure");
        var compute=new Policy(false,false);
        for(int j=0;j<20;j++)compute.UpdateLive(true,63,24,15,2,70);
        Check(!compute.Economy && compute.Limit.P==4400,"unattended two-thread work stays responsive");
        compute.UpdateLive(true,64,15,9,10,80);
        Check(compute.Economy,"reading begins only under light load");
        compute.UpdateLive(true,69,24,15,4,82);
        Check(!compute.Economy,"sustained power ends reading");
        var warmIdle=new Policy(false,false);
        for(int j=1;j<=17;j++)warmIdle.UpdateLive(true,68,25,8,2,j*2);
        Check(!warmIdle.Economy,"warm idle waits for the input timeout");
        warmIdle.UpdateLive(true,68,25,8,2,36);
        Check(warmIdle.Economy,"a high interactive baseline cannot lock out reading");
        for(int j=1;j<=25;j++)warmIdle.UpdateLive(true,68,25,8,2,36+j*2);
        Check(warmIdle.Economy,"no policy oscillation at 25 W and 8 percent busy");
        warmIdle.UpdateLive(true,70,35,10,4,90);
        Check(!warmIdle.Economy,"sustained near-wall power releases reading even with low busy");
        for(int j=1;j<=20;j++)warmIdle.UpdateLive(true,68,25,8,2,-1);
        Check(!warmIdle.Economy,"a failed input timer cannot enable reading mode");
        var portable=new Policy(true,true);
        portable.UpdateLive(true,60,16,56,3);
        Check(!portable.Wide && portable.NextWide(54,1),"battery predicts parallel transition");
        portable.UpdateLive(true,60,19,54,1);
        Check(portable.Wide && portable.Limit.P==2600 && portable.Limit.E==2000
              && portable.Preference(0)==72 && portable.Preference(1)==60 && portable.LongPolicy==5,"battery parallel policy");
        portable.UpdateLive(true,60,17,45,8);
        Check(portable.Wide,"battery workload deadband");
        portable.UpdateLive(true,60,13,21,4);
        Check(!portable.Wide && portable.LongPolicy==4 && portable.Preference(1)==62 && portable.Limit.P==3400,"battery recovers short burst");
        var premium=new Policy(true,false);
        for(int j=0;j<60;j++)premium.UpdateLive(true,65,12,6,2,200);
        Check(!premium.Economy && premium.Limit.P==0,"unattended host stays uncapped");
        var missing=new Policy(false,false);
        for(int j=0;j<40;j++)missing.UpdateLive(true,65,-1,10,2,180);
        Check(!missing.Economy,"invalid package data never enables reading state");
        var warm=new Heat(true,false);
        warm.Update(99,62,38,41,3700,3970,44,70,1);
        for(int j=0;j<6;j++)warm.Update(66,65,37,53,3700,3900,18,10,1);
        Check(warm.PL1<=42,"warm body blocks premature burst restoration");
        var day=new Policy(false,false);
        var desk=new Policy(true,false);
        var a=new Policy(false,true);
        var b=new Policy(true,true);
        Check(a.Limit.P==b.Limit.P&&a.Preference(1)==b.Preference(1)&&!b.Host,"AC preference never leaks into DC");
        Check(desk.Limit.P==0&&desk.Limit.E==0,"unrestricted host burst");
        Check(a.LongPolicy==4 && a.ShortUs==4500 && a.MinActive==0,"DC short and long scheduling");
        Check(desk.LongPolicy==5 && desk.ShortUs==4500 && desk.MinActive==15 && desk.SmtPolicy==2,"parallel work uses automatic long scheduling and round robin SMT unpark");
        Check(!desk.Game && desk.Preference(0)==20 && desk.Preference(1)==20 && desk.Preference(2)==20,"compute EPP");
        desk.SwitchGame(true);
        Check(desk.Game && desk.LongPolicy==2 && desk.ShortUs==0 && desk.MinActive==15 && desk.SmtPolicy==0,"game prefers fast cores without hard affinity");
        Check(desk.Preference(0)==24 && desk.Preference(1)==8 && desk.Preference(2)==8,"game EPP");
        desk.UpdateLive(true,95,63,84,5);
        Check(desk.Wide && desk.Limit.P==0 && desk.Limit.E==0 && desk.LongPolicy==2 && desk.ShortUs==0,"game keeps burst limits in wide load");
        desk.SwitchGame(false);
        Check(desk.Wide && desk.Limit.P==0 && desk.Limit.E==0 && desk.LongPolicy==5 && desk.ShortUs==4500 && desk.SmtPolicy==2,"switch to compute retains load without a clock ceiling");
        desk.UpdateLive(true,72,12,10,6);
        var unpluggedGame=new Policy(true,true,true);
        Check(!unpluggedGame.Game && !unpluggedGame.Host && unpluggedGame.LongPolicy==4 && unpluggedGame.Preference(1)==62,"game selection never changes DC policy");
        day.Step(60,90,2);
        Check(day.Index==0,"2 second peak ignored");
        day.Step(60,90,2);
        Check(day.Index==2,"daily skips mild step for heavy work");
        for(int i=0;i<60;i++)day.Step(i%2==0?34:31,80,2);
        Check(day.Index==2,"stable under high demand in deadband");
        for(int i=0;i<32;i++)day.Step(51,85,2);
        Check(day.Index==5,"bounded response");
        day.Step(14,8,2);day.Step(17,9,2);
        Check(day.Index==0,"interactive recovery");
        for(int i=0;i<40;i++)day.Step(37,10,2);
        Check(day.Index==0,"single-thread stays responsive");
        for(int i=0;i<5;i++)desk.Step(61,86,2);
        Check(desk.Index==0,"host allows longer bursts");
        desk.Step(60,90,2);
        Check(desk.Index==1,"host sustained protection");
        for(int i=0;i<20;i++)a.Step(28,85,4);
        Check(a.Index==3,"DC long job");
        a.Step(8,10,4);Check(a.Index==0,"DC recovery");
        var fb=new Policy(false,false);
        for(int i=0;i<50;i++)fb.Step(-1,75,2);
        Check(fb.Index==1,"sensor loss does not ratchet");
        fb.Step(-1,7,2);fb.Step(-1,7,2);
        Check(fb.Index==0,"sensor loss recovery");
        Check(!fb.Step(70,85,240),"standby interval ignored");
    }
}
