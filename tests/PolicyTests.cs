using System;
class PolicyTests {
    static void Check(bool ok,string title){
        if(!ok)throw new Exception("FAILED: "+title);
        Console.WriteLine("PASS "+title);
    }
    static void Main(){
        var h=new Heat(true,false);
        Check(h.PL1>48 && h.PL2>h.PL1,"cool host burst headroom");
        h.Update(94,62,38,43,4000,4220,53,91,2);
        Check(h.PL1==48 && h.PL2==48,"hot host plateau");
        h.Update(96,64,37,41,4000,4300,48,90,2);
        Check(h.PL1<=46,"thermal backoff");
        h.Update(100,66,38,42,4120,4300,46,90,1);
        Check(h.PL1<=24,"emergency backoff");
        for(int k=0;k<6;k++)h.Update(61,48,35,39,2700,2900,12,8,1);
        Check(h.PL1>48,"cooldown recovery");
        for(int k=0;k<7;k++)h.Update(87,54,37,41,0,1500,47,75,1);
        Check(h.PL2<=26,"fan stall");
        var mobile=new Heat(true,true);
        Check(mobile.PL1==18&&mobile.PL2==28,"battery first");
        var quiet=new Heat(false,false);quiet.Update(91,54,38,39,2600,2820,39,18,2);
        Check(quiet.PL1<=30,"quiet response");
        foreach(var curve in new[]{Device.Day,Device.Desk,Device.DC}){
            bool safe=curve.Length==130&&curve[9*13+2]==53&&curve[8*13+6]<=99;
            for(int i=1;i<10;i++){
                int j=i*13;
                safe &= curve[j]==i&&curve[j+3]==1&&curve[j+1]>=curve[j-12]&&curve[j+2]>=curve[j-11];
                for(int m=j+5;m<j+13;m+=2)safe &= curve[m]<curve[m-12] && curve[m+1]>curve[m-12];
            }
            Check(safe,"monotonic fan table and hysteresis");
        }
        var burst=new Policy(true,false);
        Check(burst.Hotspot(97,19,2)&&burst.Limit.P<=4000,"local hotspot cap");
        burst.Hotspot(75,5,6);Check(burst.Limit.P==0,"hotspot release");
        var retry=new Heat(true,false);retry.Update(98,61,39,41,3500,3800,51,92,1);
        for(int k=0;k<18;k++)retry.Update(90,61,39,41,3650,3800,43,92,1);
        Check(retry.PL1==48,"recover past a repeated warm ceiling");
        var multi=new Policy(false,false);multi.UpdateLive(true,80,33,72,4);
        Check(multi.Wide && multi.Preference(1)==49 && multi.Preference(0)==52,"wide daily EPP");
        multi.UpdateLive(true,75,21,12,4);
        Check(!multi.Wide && multi.Preference(1)==52,"light EPP recovery");
        var day=new Policy(false,false);
        var desk=new Policy(true,false);
        var a=new Policy(false,true);
        var b=new Policy(true,true);
        Check(a.Limit.P==b.Limit.P&&a.Preference(1)==b.Preference(1)&&!b.Host,"AC preference never leaks into DC");
        Check(desk.Limit.P==0&&desk.Limit.E==0,"unrestricted host burst");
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
