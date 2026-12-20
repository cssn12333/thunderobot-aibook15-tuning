using System;
using System.IO;
class PowerIOTests {
    static void Check(bool ok,string test){
        if(!ok){Console.Error.WriteLine("FAIL "+test);throw new Exception("FAILED "+test);}
        Console.WriteLine("PASS "+test);
    }
    static void Init(byte[] curve){
        Device.writes=Device.failAt=0;
        var m=Device.mem=new byte[4,256];
        for(int i=0;i<130;i++)m[2,i]=curve[i];
        var state=new byte[]{0x68,0x81,0xDD,0,0xE0,0x80,0x42,0};
        for(int i=0;i<8;i++)m[3,i+160]=state[i];
        m[0,0]=65;m[0,1]=54;m[0,2]=38;m[0,3]=42;
        m[0,152]=9;m[0,248]=10;
    }
    static bool Match(int x,int y){
        var v=Device.Limits();
        return v[0]==32768+8*x && v[1]==32768+8*y && Device.mem[3,162]==0xDD && Device.mem[3,166]==0x42;
    }
    static void Main(){
        Init(Device.Factory);
        Check(Device.IsSplitResume(),"exact register pattern");
        Check(!Device.RepairFactoryAC(()=>false) && Device.writes==0,"offline never raises PL2");
        Check(Device.RepairFactoryAC(()=>true) && Device.writes==1 && Match(45,60),"AC restores one byte, preserves both time windows");
        Check(!Device.RepairFactoryAC(()=>true) && Device.writes==1,"no second correction");
        Device.SetLimits(70,80);
        Check(Match(70,80),"70 W crosses 64 W byte boundary");
        Device.SetLimits(18,28);Check(Match(18,28),"unplug from 70 W");
        Device.SetLimits(70,80);Check(Match(70,80),"replug from battery");
        Device.SetLimits(45,60);Check(Match(45,60),"release to stock");
        bool denied=false;
        try{Device.SetLimits(71,80);}catch(ArgumentOutOfRangeException){denied=true;}
        Check(denied && Match(45,60),"deny PL1 above 70 W");
        denied=false;
        try{Device.SetLimits(70,81);}catch(ArgumentOutOfRangeException){denied=true;}
        Check(denied && Match(45,60),"deny PL2 above 80 W");
        Init(Device.Factory);Device.mem[3,167]=128;
        Check(!Device.RepairFactoryAC(()=>true)&&Device.writes==0,"respect lock");
        Init(Device.Factory);Device.mem[3,166]=0x43;
        Check(!Device.RepairFactoryAC(()=>true)&&Device.writes==0,"respect unrelated timing changes");
        Init(Device.Factory);Device.mem[2,129]=0;
        Check(!Device.RepairFactoryAC(()=>true)&&Device.writes==0,"verify all fan table bytes");
        Init(Device.Factory);Device.mem[0,0]=93;
        Check(!Device.RepairFactoryAC(()=>true)&&Device.writes==0,"no AC recovery during excess heat");
        Init(Device.Factory);Device.mem[0,248]=0;
        Check(!Device.RepairFactoryAC(()=>true)&&Device.writes==0,"no AC recovery with a stopped fan");
        Init(Device.Factory);Device.mem[1,90]=1;
        Check(!Device.RepairFactoryAC(()=>true)&&Device.writes==0,"respect manual full-speed mode");
        Init(Device.Factory);int calls=0;
        Check(!Device.RepairFactoryAC(()=>(++calls)<4)&&Device.writes==0,"power change during verification");
        Init(Device.DC);Check(Device.RepairBattery(()=>true,Device.DC) && Match(18,28),"DC repairs split by lowering PL1");
        Init(Device.Factory);Check(Device.RepairBattery(()=>true,Device.Factory) && Match(18,28),"DC repair after factory reload");
        Init(Device.Desk);Check(!Device.RepairBattery(()=>true,Device.Desk)&&Device.writes==0,"unrecognized transition untouched");
        Init(Device.Factory);Device.failAt=1;bool rejected=false;
        try{Device.RepairFactoryAC(()=>true);}catch(IOException){rejected=true;}
        Check(rejected && Device.IsSplitResume(),"failed correction is reported and leaves split unchanged");
        foreach(var prev in new[]{Device.Day,Device.DayLoad,Device.Desk,Device.DeskWarm,Device.DeskLoad,Device.DeskCompute,Device.DeskHot}){
            foreach(var next in new[]{Device.Day,Device.DayLoad,Device.Desk,Device.DeskWarm,Device.DeskLoad,Device.DeskCompute,Device.DeskHot}){
                Init(prev);
                Device.SetTable(next);
                Check(Device.Same(Device.ReadTable(),next),"exact 130-byte fan readback");
                int count=Device.writes;
                if(prev==next)Check(count==0,"no writes to an active curve");
                else {
                    bool restored=count>0;
                    for(int i=1;i<=count;i++){
                        Init(prev);Device.failAt=i;
                        bool failed=false;
                        try{Device.SetTable(next);}catch(IOException){failed=true;}
                        restored &= failed && Device.Same(Device.ReadTable(),prev);
                    }
                    Check(restored,"each failed fan write recovers the exact prior table");
                }
            }
        }
        Init(Device.Factory);Device.mem[3,164]=0xE0;Device.mem[3,165]=0x81;
        Device.SetLimits(33,35);Device.SetLimits(44,44);
        Check(Match(44,44),"daily sustained pair retains OEM timing bytes");
        Device.SetLimits(33,46);Check(Match(33,46),"serial burst after daily parallel workload");
        Device.SetLimits(44,44);Device.SetLimits(26,28);
        Check(Match(26,28),"daily case protection crosses byte boundary downwards");
        Device.SetLimits(44,44);Device.SetLimits(18,28);
        Check(Match(18,28),"battery transition from sustained daily pair");
        Device.SetLimits(70,80);Device.SetLimits(60,60);
        Check(Match(60,60),"first 102 C cut crosses byte boundary with factory timing intact");
        Device.SetLimits(58,58);Device.SetLimits(24,26);
        Check(Match(24,26),"emergency step preserves both windows");
        Device.SetLimits(70,80);
        Check(Match(70,80),"return from emergency supports full host budget");
    }
}
