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
        Check(Budget(h,70,80),"host starts at 70 W PL1 and 80 W PL2");
        for(int j=0;j<900;j++)h.Update(78,58,37,41,3680,3900,63,92,1);
        Check(Budget(h,70,80),"15 minutes of cool parallel work allow the full budget");

        // Replay the cold-load ramp and a full-load to single-core transition.
        int[] temps={72,78,84,91,99,101,96,95,91,89,87};
        int[] fans={3312,3302,3348,3444,3558,4400,4700,5300,5300,4750,4300};
        bool unchanged=true;
        for(int i=0;i<temps.Length;i++){
            h.Update(temps[i],64,40,47,fans[i],Math.Min(5300,fans[i]+200),i<6?65:38,i<6?99:14,1);
            unchanged &= Budget(h,70,80);
        }
        Check(unchanged,"fan spin-up, rapid heating and a warm serial handover keep both limits open");
        for(int j=0;j<12;j++)h.Update(95,64,40,47,4700,4800,45,20,1);
        Check(Budget(h,70,80),"a sustained single-core hotspot below 102 C has no extra package cap");
        for(int j=0;j<300;j++)h.Update(95,64,40,47,4700,4780,55,99,1);
        Check(Budget(h,70,80),"the recorded 47 C chassis and 95 C CPU plateau no longer force 50 W");

        foreach(int rpm in new[]{1200,2750,3999,4000,4900,5300}){
            var sweep=new Heat(true,false);
            bool open=true;
            for(int t=60;t<=98;t++){
                sweep.Update(t,68,56,48,rpm,rpm,64,99,1);
                open &= Budget(sweep,70,80);
            }
            Check(open,"through 98 C with both fans at "+rpm+" RPM and all secondary sensors in range");
        }
        foreach(int busy in new[]{10,42,99}){
            var hot=new Heat(true,false);
            hot.Update(101,68,56,48,4000,4000,0,0,0);
            Check(Budget(hot,70,80),"a 101 C startup allows the rated budget before "+busy+" percent load");
            bool full=true;
            for(int j=0;j<60;j++){
                hot.Update(99+j%3,68,56,48,4000,5300,busy==99?65:44,busy,1);
                full &= Budget(hot,70,80);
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
        Check(Budget(lateSample,70,80),"a delayed first sample cannot establish eight seconds of low fan speed");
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
            partial |= recover.PL1>60 && recover.PL1<70;
            ordered &= prior<=recover.PL1 && recover.PL1<=70 && recover.PL1<=recover.PL2 && recover.PL2<=80;
        }
        Check(partial && ordered,"steady 100 C permits gradual recovery with no overshoot");
        var cool=new Heat(true,false);
        cool.Update(102,64,40,46,5300,5300,65,99,1);
        for(int j=0;j<5;j++)cool.Update(61,48,35,39,2700,2900,12,8,1);
        Check(Budget(cool,70,80),"a cool light load restores burst headroom within five seconds");

        var emergency=new Heat(true,false);
        emergency.Update(105,64,40,46,5300,5300,65,99,1);
        bool held=true;
        for(int j=0;j<23;j++){
            emergency.Update(61,48,35,39,2700,2900,12,8,1);
            held &= Budget(emergency,24,26);
        }
        Check(held,"cool samples cannot bypass the 24 second emergency hold");
        for(int j=0;j<10;j++)emergency.Update(61,48,35,39,2700,2900,12,8,1);
        Check(Budget(emergency,70,80),"emergency hold eventually releases under a cool light load");
    }
    static void HostProtections(){
        var ad=new Heat(true,false);
        for(int j=0;j<2;j++){ad.CheckAdapter(true,1);ad.Update(66,53,32,39,2600,2840,30,15,1);}
        Check(Budget(ad,70,80),"ignore a two second battery supplement");
        ad.CheckAdapter(true,1);ad.Update(67,54,32,40,2600,2840,32,16,1);
        Check(Budget(ad,40,42),"AC battery drain backoff after three seconds");
        bool held=true;
        for(int j=0;j<29;j++){
            ad.CheckAdapter(false,1);ad.Update(67,54,32,40,2600,2840,32,16,1);
            held &= Budget(ad,40,42);
        }
        Check(held,"cold light work cannot bypass the 30 second adapter hold");
        for(int j=0;j<6;j++){ad.CheckAdapter(false,1);ad.Update(67,54,32,40,2600,2840,32,16,1);}
        Check(Budget(ad,70,80),"AC budget returns after adapter cooldown");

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
            Check(Budget(slow,70,80),fan+" gets seven seconds to accelerate above 98 C");
            slow.Update(98,64,40,46,a,b,60,99,1);
            for(int j=0;j<7;j++)slow.Update(101,64,40,46,a,b,60,99,1);
            Check(Budget(slow,70,80),fan+" slow interval resets at 98 C");
            slow.Update(101,64,40,46,a,b,60,99,1);
            Check(Budget(slow,40,42),fan+" still below 4000 RPM after eight hot seconds limits power");
        }
        var combined=new Heat(true,false);
        combined.CheckAdapter(true,3);
        combined.Update(102,69,40,46,5300,5300,60,99,1);
        Check(combined.PL1==40 && combined.PL2>=40 && combined.PL2<=42,"adapter restriction takes priority over a milder CPU temperature limit");
        combined.Update(105,64,40,46,5300,5300,40,99,1);
        Check(Budget(combined,24,26),"a simultaneous AC shortfall cannot mask the CPU emergency");
        var stopped=new Heat(true,false);
        stopped.CheckAdapter(true,3);
        stopped.Update(101,64,40,46,0,5300,65,99,1);
        Check(Budget(stopped,24,26),"adapter shortfall cannot mask a stalled fan");
    }
    static void HostTemperatureInputs(){
        // Five real old-version contacts at CPU 101 / CPUS 69 C. No separate
        // software trip or countdown may be started by a chassis reading.
        int[,] samples={{36,43,5220,5272},{39,46,5233,5246},{40,47,5246,5246},
                        {41,48,5246,5220},{41,49,5259,5220}};
        for(int k=0;k<samples.GetLength(0);k++){
            var h=new Heat(true,false);
            h.Update(101,68,samples[k,0],samples[k,1],samples[k,2],samples[k,3],61,88,1);
            for(int i=0;i<300;i++)h.Update(101,69,samples[k,0],samples[k,1],samples[k,2],samples[k,3],58,88,1);
            Check(Budget(h,70,80) && h.HoldSeconds==0 && h.Reason=="",
                "five-minute simulated load has no time or board cap, CHIS "+samples[k,1]);
        }
        // Compare otherwise identical thermal histories. Exercise startup,
        // CPU backoff, timeouts, gradual recovery and immediate idle recovery.
        int[] trace={101,101,102,102,101,100,98,95,93,86,78,74,71,72,73,74,75,
                     103,104,105,103,102,101,98,89,87,74,69,67,65};
        foreach(int cpus in new[]{45,68,69,70,72,76,84}){
            foreach(int body in new[]{40,48,49,52,58,62}){
                bool same=true;
                foreach(int wifi in new[]{36,57,60,65,72}){
                    var a=new Heat(true,false);var b=new Heat(true,false);
                    for(int i=0;i<trace.Length+31;i++){
                        int t=i<trace.Length?trace[i]:65,step=i==0?0:1;
                        int load=t<=78?8:90,power=t<=78?18:59;
                        a.Update(t,50,35,38,5250,5300,power,load,step);
                        b.Update(t,cpus,wifi,body,5250,5300,power,load,step);
                        same &= Budget(b,a.PL1,a.PL2) && a.HoldSeconds==b.HoldSeconds && a.Reason==b.Reason;
                    }
                    same &= Budget(b,70,80);
                }
                Check(same,"CPU-only caps and recovery, CPUS "+cpus+" CHIS "+body);
            }
        }
        var seq=new Heat(true,false);
        seq.Update(102,67,39,45,5272,5208,61,87,1);
        seq.Update(102,68,39,45,5233,5246,58,87,1);
        Check(Budget(seq,58,58),"successive CPU trips still lower both limits");
        for(int i=0;i<3;i++)seq.Update(101,i==2?69:68,39,46,5233,5246,56,87,1);
        Check(Budget(seq,58,58) && seq.Reason=="CPU 温度","keep the CPU limit through the recorded CPUS crossing");
        seq.Update(102,69,57,49,5233,5246,56,87,1);
        Check(Budget(seq,56,56),"the next CPU trip starts from the CPU budget");
        for(int i=0;i<5;i++)seq.Update(67,70,57,49,3400,3500,16,12,1);
        Check(Budget(seq,70,80) && seq.Reason=="","no auxiliary lockout on a cool CPU");
        var daily=new Heat(false,false);
        var battery=new Heat(true,true);
        for(int deg=68;deg<=69;deg++){
            daily.Update(89,deg,36,43,5100,5100,55,90,1);
            battery.Update(89,deg,36,43,5100,5100,55,90,1);
        }
        Check(Budget(daily,26,28) && Budget(battery,15,18),"daily and battery temperatures retain their old limits");
    }
    static void HostFans(){
        foreach(var table in new[]{Device.Desk,Device.DeskWarm,Device.DeskLoad,Device.DeskCompute,Device.DeskHot}){
            Check(Device.HostTable(table) && table[8*13+6]==99 && table[9*13+5]==93,
                "recognized host table requests the last step beyond 98 C and releases at 93 C");
        }
        bool floor=true;
        for(int j=0;j<130;j++){
            int field=j%13;
            int expected=(j<4*13 && (field==1||field==2))?(field==1?35:33):Device.Desk[j];
            floor &= Device.DeskWarm[j]==expected;
        }
        Check(floor,"case cooling changes only the first four fan targets to 3300 and 3500 RPM");
        var partial=(byte[])Device.DeskWarm.Clone();partial[1]--;
        Check(!Device.HostTable(partial),"an inexact cooling table cannot be reclaimed");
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
        Check(!Device.HostTable(Device.Factory) && !Device.HostTable(Device.Day) && !Device.HostTable(Device.DayLoad) && !Device.HostTable(Device.DC),
            "factory, daily and battery tables remain outside host control");
    }
    static Heat DailyAt44(){
        var h=new Heat(false,false);
        for(int i=0;i<6;i++)h.Update(74,60,40,42,3520,3470,35,90,2,false,i>=1,i>=2);
        if(!Budget(h,44,44))throw new Exception("not in sustained daily state");
        return h;
    }
    static void DailyParallel(){
        bool exact=Device.DayLoad.Length==130 && !Device.Same(Device.Day,Device.DayLoad);
        for(int j=0;j<130;j++){
            int expected=j<91 && (j%13==1 || j%13==2)?35:Device.Day[j];
            exact &= Device.DayLoad[j]==expected;
        }
        Check(exact,"daily floor changes only 14 speed bytes and preserves all high rows");
        var h=new Heat(false,false);
        for(int i=0;i<20;i++)h.Update(66,55,40,40,2200,2300,38,15,2);
        Check(!h.DailyAir && Budget(h,33,35),"package-heavy serial work leaves daily fans alone");
        for(int i=0;i<20;i++)h.Update(66,55,40,40,2200,2300,25,95,2,false,true);
        Check(!h.DailyAir && h.PL1==33,"parallelism alone does not request airflow");
        h.Update(66,55,40,40,2200,2300,35,95,11,false,true);
        Check(!h.DailyAir && h.PL1==33,"delayed sample cannot arm daily lift");
        for(int i=0;i<5;i++)h.Update(66,55,40,40,3500,3500,35,95,2,false,true,false);
        Check(h.DailyAir && Budget(h,33,35),"no extra watts without confirmed fan image");
        h.Update(73,61,40,42,3400,3600,35,95,2,false,true,true);
        Check(Budget(h,33,35),"one in-band fan sample is insufficient");
        h.Update(74,62,40,42,3600,3400,35,95,2,false,true,true);
        Check(Budget(h,44,44),"both in-band edges qualify");
        for(int i=0;i<600;i++)h.Update(78,68,42,44,3534,3494,44,91,1,false,true,true);
        Check(Budget(h,44,44) && h.DailyAir,"thermal headroom to hold at 68 C is distinct from entry");
        h.Update(77,66,41,43,3534,3395,44,91,1,false,true,true);
        Check(Budget(h,44,44),"one 3395 RPM sample does not chatter");
        h.Update(77,66,41,43,3534,3395,44,91,1,false,true,true);
        Check(Budget(h,33,35),"two consecutive low samples withdraw sustained power");
        h.Update(77,66,41,43,3534,3500,35,91,2,false,true,true);
        Check(Budget(h,33,35),"withdrawal requires another pair of good samples");
        h.Update(77,66,41,43,3534,3500,35,91,2,false,true,true);
        Check(Budget(h,44,44),"power can return after both fans recover");
        int[,] guards={
            // CPU, CPUS, WLAS, CHIS, fan1, fan2, watts, AC drain, PL1, PL2
            {79,69,42,44,3552,3494,46,0,26,28},{78,69,42,44,3558,3500,46,0,26,28},
            {84,64,40,43,3500,3500,44,0,33,35},{90,64,40,43,3500,3500,44,0,30,32},
            {70,58,40,47,3500,3500,44,0,30,32},{70,58,40,51,3500,3500,44,0,26,28},
            {70,58,55,43,3500,3500,44,0,33,35},{70,58,65,43,3500,3500,44,0,24,26},
            {70,58,40,43,3500,3601,44,0,30,32},{70,58,40,43,3299,3500,44,0,33,35},
            {70,58,40,43,0,3500,44,0,33,35},{70,58,40,43,3500,3500,-1,0,33,35},
            {70,58,40,43,3500,3500,44,1,33,35}
        };
        for(int i=0;i<guards.GetLength(0);i++){
            var g=DailyAt44();
            g.Update(guards[i,0],guards[i,1],guards[i,2],guards[i,3],guards[i,4],guards[i,5],
                guards[i,6],92,1,false,true,true,guards[i,7]==1);
            Check(Budget(g,guards[i,8],guards[i,9]),"daily immediate fallback "+i);
        }
        var leftover=DailyAt44();
        leftover.Update(76,62,41,42,3500,3500,31,15,1,true,true,true);
        for(int i=0;i<4;i++)leftover.Update(76,62,41,42,3500,3500,28,49,1,false,true,true);
        Check(leftover.DailyAir && leftover.PL1==33,"fan tail alone cannot re-arm a medium workload");
        for(int i=0;i<6;i++)leftover.Update(76,62,41,42,3500,3500,28,49,1,false,true,true);
        Check(!leftover.DailyAir && leftover.PL1==33,"medium load cannot hold the cooling tail forever");
        var tail=DailyAt44();
        tail.Update(78,67,42,44,3534,3494,31,12,1,true,true,true);
        Check(Budget(tail,33,46) && tail.DailyAir,"restore serial peak before releasing fan floor");
        for(int i=0;i<4;i++)tail.Update(64,60,40,42,3534,3494,16,9,2,false,false,true);
        Check(!tail.DailyAir && Budget(tail,33,46),"quiet fan floor expires during reading");
    }
    static Heat HotDay(){
        var h=new Heat(false,false);
        h.Update(95,80,44,53,5246,5337,0,0,0);
        return h;
    }
    static void DailyRecovery(){
        // Recorded switch conditions and elapsed energy-segment means;
        // the intervening cooldown samples are synthetic.
        var h=HotDay();
        Check(Budget(h,24,26) && !h.DailyAir,"hot daily handoff still applies the immediate cut");
        h.Update(88,77,44,52,4990,5100,23.2,63,2,false,false,false);
        h.Update(76,73,43,50,4500,4600,24.08,75.41,2,false,true,false);
        Check(Budget(h,24,26) && h.DailyAir,"a 24 W cap cannot block the sustained fan floor");
        for(int i=0;i<90;i++)h.Update(66,61,42,47,3500,3500,24.08,75.41,1,false,true,true);
        Check(h.DailyAir && Budget(h,24,26),"hot case keeps cooling but never grants early power");
        h.Update(56,55,42,44,3500,3500,24.08,75.41,1,false,true,true);
        Check(h.DailyPreparing && Budget(h,33,35),"first cool sample restores base even above 3350 RPM");
        h.Update(58,55,42,44,3500,3500,33,75.41,1,false,true,true);
        Check(Budget(h,44,44),"second cool sample restores 44 W with proven airflow");
        foreach(int cut in new[]{24,26,30}){
            var g=DailyAt44();
            g.Update(78,cut==24?76:cut==26?69:65,42,cut==30?47:44,3500,3500,44,90,1,false,true,true);
            Check(Budget(g,cut,cut+2),"thermal tier retained "+cut);
            g.Update(81,67,42,45,3400,3600,cut,90,1,false,true,true);
            Check(Budget(g,33,35),"first qualifying read leaves "+cut+" W");
            g.Update(81,67,42,45,3400,3600,33,90,1,false,true,true);
            Check(Budget(g,44,44),"second qualifying read leaves "+cut+" W");
        }
        var warm=DailyAt44();
        for(int i=0;i<50;i++){
            warm.Update(78,69,42,44,3500,3500,33,80,1,false,true,true);
            warm.Update(78,67,42,44,3500,3500,26,80,1,false,true,true);
            if(!Budget(warm,33,35))throw new Exception("one cool sample cannot re-arm under fluctuating temperatures");
        }
        Check(warm.DailyAir && warm.DailyPreparing,"no repeated 44 W peaks on alternating hot and cool readings");
        int[,] fail={{84,67,41,44,3500,3500},{78,69,41,44,3500,3500},{78,67,55,44,3500,3500},
                    {78,67,41,47,3500,3500},{78,67,41,44,0,3500},{78,67,41,44,3500,3601}};
        for(int j=0;j<fail.GetLength(0);j++){
            var f=HotDay();
            for(int i=0;i<16;i++)f.Update(fail[j,0],fail[j,1],fail[j,2],fail[j,3],fail[j,4],fail[j,5],
                24,85,1,false,true,true);
            Check(Budget(f,24,26),"unresolved thermal or airflow issue "+j);
        }
        var dry=HotDay();
        for(int i=0;i<10;i++)dry.Update(60,54,40,42,3500,3500,24,75,1,false,true,true,true);
        Check(Budget(dry,24,26) && !dry.DailyAir,"no recovery during AC battery drain");
        for(int i=0;i<10;i++)dry.Update(60,54,40,42,3500,3500,-1,75,1,false,true,true);
        Check(Budget(dry,24,26) && !dry.DailyAir,"missing meter cannot authorize a power increase");
        dry.Update(60,54,40,42,3500,3500,24,75,12,false,true,true);
        Check(Budget(dry,24,26) && !dry.DailyAir,"long pause is not evidence of cooling");
        var single=HotDay();
        single.Update(70,56,42,43,2600,2757,18,13,1,true,false,false);
        Check(Budget(single,33,46) && !single.DailyAir,"first safe serial read returns normal short peak");
        var late=HotDay();
        for(int i=0;i<8;i++)late.Update(70,60,42,45,2616,2757,late.PL1,77,1,false,true,true);
        Check(Budget(late,33,35) && late.DailyPreparing,"a lagging fan holds 33 W while the floor catches up");
        late.Update(72,63,42,45,3500,3500,33,75,1,false,true,true);
        late.Update(72,63,42,45,3500,3395,33,75,1,false,true,true);
        late.Update(72,63,42,45,3500,3500,33,75,1,false,true,true);
        Check(Budget(late,33,35),"interrupted good fan samples cannot stack");
        late.Update(72,63,42,45,3500,3500,33,75,1,false,true,true);
        Check(Budget(late,44,44),"fast lift after two new confirmed reads");
    }
    static void Main(){
        DailyRecovery();
        DailyParallel();
        HostRange();
        HostTemperature();
        HostProtections();
        HostTemperatureInputs();
        HostFans();
        var mobile=new Heat(true,true);
        Check(mobile.PL1==18&&mobile.PL2==28,"battery first");
        var quiet=new Heat(false,false);quiet.Update(91,54,38,39,2600,2820,39,18,2);
        Check(quiet.PL1<=30,"quiet response");
        foreach(var curve in new[]{Device.Day,Device.DayLoad,Device.Desk,Device.DeskLoad,Device.DeskCompute,Device.DeskHot,Device.DC}){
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
        warm.Update(102,62,38,41,3700,3970,44,70,1);
        for(int j=0;j<6;j++)warm.Update(66,65,37,53,3700,3900,18,10,1);
        Check(Budget(warm,70,80),"warm chassis cannot block recovery after a CPU excursion");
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
