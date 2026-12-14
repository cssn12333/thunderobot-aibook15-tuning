using System;
class PolicyTests {
    static void Check(bool ok,string title){
        if(!ok)throw new Exception("FAILED: "+title);
        Console.WriteLine("PASS "+title);
    }
    static void Main(){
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
