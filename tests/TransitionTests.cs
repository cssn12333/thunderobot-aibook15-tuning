using System;
using System.Threading;

// This executable links neither the hardware adapter nor WinForms.
// The mock tables are identifiers, never sent to the physical EC.
namespace System.Windows.Forms {
    enum PowerLineStatus { Online, Offline }
    static class SystemInformation {
        public static class PowerStatus { public static PowerLineStatus PowerLineStatus; }
    }
}
static class Install { public static void Log(string s){} }
static class Device {
    public sealed class DriverUnavailable : System.IO.IOException {}
    public static byte[] Factory=Table(20),Day=Table(21),DayLoad=Table(30),Desk=Table(22),DeskWarm=Table(29),DeskLoad=Table(26),DeskCompute=Table(28),DeskHot=Table(27),DC=Table(23),Quiet=Table(24),Other=Table(25);
    public static bool HostTable(byte[] b){return Same(b,Desk)||Same(b,DeskWarm)||Same(b,DeskLoad)||Same(b,DeskCompute)||Same(b,DeskHot);}
    static byte[] Table(byte id){
        var b=new byte[130];
        for(int i=0;i<10;i++){b[i*13]=(byte)i;b[i*13+1]=id;}
        return b;
    }
    public static int mode;
    public static bool force,locked,offline;
    public static int probes;
    public static bool FactoryTiming(){return matchingWords;}
    static byte[] current=Factory;
    static int[] limits=new[]{32768+360,32768+480};
    public static void Verify(){}
    public static int Mode(){probes++;if(offline)throw new DriverUnavailable();return mode;}
    public static bool MaxFan(){return force;}
    public static int temp=64,fan=2000,body=37,cpus=37,wifi=37,tableWrites; public static int Temp(int i){return i==0?temp:i==3?body:i==1?cpus:wifi;}
    public static int Fan(int i){return fan;}
    public static bool matchingWords=true;
    public static int repairCount;
    public static bool IsSplitResume(){return matchingWords && !locked && limits[0]==0x8168 && limits[1]==0x80E0;}
    public static bool RepairFactoryAC(Func<bool> ac){
        if(!ac() || !IsSplitResume() || mode!=0 || force || current!=Factory)return false;
        repairCount++;SetLimits(45,60);return true;
    }
    public static bool RepairBattery(Func<bool> dc,byte[] expected){
        if(!dc() || !IsSplitResume() || mode!=0 || force || current!=expected || (expected!=DC && expected!=Factory))return false;
        repairCount++;SetLimits(18,28);return true;
    }
    public static int[] Limits(){
        if(locked || limits[0]>limits[1])throw new Exception("locked or invalid");
        return limits;
    }
    public static void SetLimits(int a,int b){limits=new[]{32768+a*8,32768+b*8};}
    public static void Restore(int[] old){limits=old;}
    public static bool Same(byte[] a,byte[] b){return a==b;}
    public static byte[] ReadTable(){return current;}
    public static void SetTable(byte[] t){current=t;tableWrites++;}
    public static bool simulateGlitch;
    public static bool CheckRow(byte[] t,int i){
        if(simulateGlitch){simulateGlitch=false;return false;}
        return Same(t,current);
    }
    public static bool Is(byte[] t,int a,int b){return Same(t,current)&&limits[0]==32768+a*8&&limits[1]==32768+b*8;}
}
class TransitionTests {
    static void Check(bool yes,string title){
        if(!yes){Console.Error.WriteLine("FAIL "+title);throw new Exception("FAILED "+title);}
        Console.WriteLine("PASS "+title);
    }
    static void Battery(bool on){
        System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus=on?
          System.Windows.Forms.PowerLineStatus.Offline:System.Windows.Forms.PowerLineStatus.Online;
    }
    static void DailySample(Thermal t,Policy p,double w,double busy,double seconds,bool drain=false){
        t.Tick(p,w,busy,seconds,false,drain);
        p.UpdateLive(t.Active,t.Temp,w,busy,seconds,50);
    }
    static void DailyHotHandoff(){
        Battery(false);
        var t=new Thermal();
        var p=new Policy(false,false);
        Device.temp=95;Device.cpus=80;Device.body=53;Device.wifi=44;Device.fan=5300;
        t.Start(new Policy(true,false));
        t.Start(p);
        int orig=Device.tableWrites;
        Check(t.Active && Device.Is(Device.Day,24,26) && t.LimitNote.Contains("降温"),
            "hot compute to daily handoff announces the temporary cut");
        DailySample(t,p,23.2,63,2);
        DailySample(t,p,24.08,75.41,2);
        Check(p.Wide && Device.Is(Device.DayLoad,24,26) && Device.tableWrites==orig+1,
            "pre-cool at the reduced limit before restoring power");
        Device.temp=66;Device.cpus=61;Device.body=47;Device.wifi=42;Device.fan=3500;
        for(int i=0;i<90;i++)DailySample(t,p,24.08,75.41,1);
        Check(Device.Is(Device.DayLoad,24,26) && Device.tableWrites==orig+1,
            "case still warm, retain cooling without repeated writes");
        Device.temp=56;Device.cpus=55;Device.body=44;
        DailySample(t,p,24.08,75.41,1);
        Check(Device.Is(Device.DayLoad,33,35) && t.LimitNote.Contains("预散热"),
            "first cool read restores the daily base at full fan target");
        DailySample(t,p,24.08,75.41,1);
        Check(Device.Is(Device.DayLoad,44,44) && p.Wide && Device.tableWrites==orig+1,
            "second cool read recovers even with one lagging power interval");
        DailySample(t,p,24.08,75.41,1);
        Check(Device.Is(Device.DayLoad,33,35),"old power readings cannot sustain the lift indefinitely");
        Device.cpus=76;
        DailySample(t,p,33,80,1);
        Check(Device.Is(Device.DayLoad,24,26),"new hot event cuts immediately after recovery");
        Device.cpus=58;
        DailySample(t,p,24,80,1,true);
        Check(Device.Is(Device.DayLoad,24,26),"battery assistance blocks the early release");
        t.CheckAfterTransition();
        DailySample(t,p,24,80,1);
        Check(Device.Is(Device.DayLoad,24,26),"mains transition cannot release the cut");
        Battery(true);
        t.Start(new Policy(false,true));
        Check(Device.Is(Device.DC,18,28),"unplug during recovery stays on battery limits");
        Battery(false);t.Stop();
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);
        t=new Thermal();p=new Policy(false,false);Device.cpus=76;
        t.Start(p);
        Check(Device.Is(Device.Day,24,26),"hot daily startup");
        Device.cpus=58;
        Device.SetTable(Device.Other);Device.SetLimits(22,24);
        DailySample(t,p,23,80,1);
        Check(!t.Active && Device.Is(Device.Other,22,24),"external control prevents even the 33 W release");
        Device.temp=64;Device.cpus=Device.wifi=Device.body=37;Device.fan=2000;
        Device.SetLimits(45,60);Device.SetTable(Device.Factory);
        Device.tableWrites=0;
    }
    static void DailyTransitions(){
        Battery(false);
        var p=new Policy(false,false);
        var t=new Thermal();
        Device.temp=62;Device.cpus=52;Device.fan=2200;
        t.Start(p);
        int orig=Device.tableWrites;
        DailySample(t,p,39,93,2);
        Check(Device.Is(Device.Day,33,35) && !p.Wide,"first short job stays quiet");
        DailySample(t,p,35,93,2);
        Check(Device.Is(Device.DayLoad,33,35) && p.Wide && Device.tableWrites==orig+1 && t.LimitNote.Contains("预散热"),
            "daily fan lead begins on the same sample as wide policy");
        for(int i=0;i<5;i++){Device.fan=2400+i*200;DailySample(t,p,35,88,2);}
        Check(Device.Is(Device.DayLoad,33,35),"no daily power ramp while EC spins up");
        Device.fan=3460;
        DailySample(t,p,35,90,2);
        Check(Device.Is(Device.DayLoad,33,35),"first fan confirmation at hardware boundary");
        DailySample(t,p,35,90,2);
        Check(Device.Is(Device.DayLoad,44,44) && t.CheckSelection(),"verified lift to equal daily windows");
        Device.temp=77;Device.cpus=67;Device.body=43;
        for(int i=0;i<600;i++)DailySample(t,p,44,90,1);
        Check(t.Active && Device.Is(Device.DayLoad,44,44) && Device.tableWrites==orig+1 && t.LimitNote.Contains("44 W"),
            "ten simulated minutes hold power without repeating fan writes");
        DailySample(t,p,31,15,1);
        Check(Device.Is(Device.DayLoad,33,46),"serial peak restored in the first light sample");
        Device.temp=65;Device.cpus=57;
        for(int i=0;i<4;i++)DailySample(t,p,19,15,2);
        Check(Device.Is(Device.Day,33,46) && !p.Wide && p.Limit.P==4400 && Device.tableWrites==orig+2,
            "normal daily table and interactive clock return once");
        for(int i=0;i<5;i++)DailySample(t,p,35,90,2);
        Check(Device.Is(Device.DayLoad,44,44),"second sustained job can arm");
        DailySample(t,p,43,90,1,true);
        Check(Device.Is(Device.DayLoad,33,35),"AC battery supplementation withdraws 44 W");
        for(int i=0;i<3;i++)DailySample(t,p,35,90,2);
        Check(Device.Is(Device.DayLoad,44,44),"valid mains and fan samples rearm");
        var dc=new Policy(false,true);
        Battery(true);t.Start(dc);
        Check(t.Active && Device.Is(Device.DC,18,28),"unplug directly from daily 44 W");
        Battery(false);p=new Policy(false,false);t.Start(p);
        Check(Device.Is(Device.Day,33,46),"replug does not inherit daily lift");
        for(int i=0;i<4;i++)DailySample(t,p,35,82,2);
        Check(Device.Is(Device.DayLoad,44,44),"parallel job after replug");
        var host=new Policy(true,false);
        t.Start(host);
        Check(t.Active && Device.Is(Device.Desk,70,80),"daily floor yields to compute mode");
        p=new Policy(false,false);t.Start(p);
        for(int i=0;i<4;i++)DailySample(t,p,35,90,2);
        t.Stop();
        Check(Device.Is(Device.Factory,45,60),"sleep or exit releases both daily windows and table");
        Device.SetTable(Device.DayLoad);Device.SetLimits(44,44);
        Thermal.Recover();
        Check(Device.Is(Device.Factory,45,60),"exact daily load image is recoverable");
        p=new Policy(false,false);t.Start(p);
        for(int i=0;i<3;i++)DailySample(t,p,35,90,2);
        Check(Device.Is(Device.DayLoad,33,35),"interrupt just before the 44 W raise");
        Device.SetTable(Device.Other);Device.SetLimits(31,34);
        DailySample(t,p,35,90,2);
        Check(!t.Active && Device.Is(Device.Other,31,34),"no takeover during daily power rise");
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);t.Retry();p=new Policy(false,false);t.Start(p);
        DailySample(t,p,35,90,2);Device.SetTable(Device.Other);
        DailySample(t,p,35,90,2);
        Check(!t.Active && Device.Is(Device.Other,45,60),"foreign fan owner wins before daily pre-cooling");
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);t.Retry();
        Device.temp=64;Device.fan=2000;Device.body=Device.cpus=37;
        Device.tableWrites=0;
    }
    static void Main(){
        DailyHotHandoff();
        DailyTransitions();
        var ac=new Policy(false,false);var dc=new Policy(true,true);var host=new Policy(true,false);
        var reset=new Thermal();
        Device.SetLimits(45,28);
        reset.Start(host);
        Check(reset.Active && Device.repairCount==1 && Device.Is(Device.Desk,70,80),"AC recovery of confirmed 45/28 split");
        reset.Stop();Check(Device.Is(Device.Factory,45,60),"AC recovery stores correct baseline");
        Battery(true);Device.SetLimits(45,28);reset.Retry();reset.Start(dc);
        Check(reset.Active && Device.repairCount==2 && Device.Is(Device.DC,18,28),"DC recovery only lowers PL1");
        Battery(false);reset.Retry();reset.Start(host);
        Check(reset.Active && Device.Is(Device.Desk,70,80),"host resumes after DC repair");
        reset.Stop();Check(Device.Is(Device.Factory,45,60),"restore AC after DC repair");
        Battery(true);reset.Retry();reset.Start(dc);
        Device.SetLimits(45,28);reset.Tick(dc,15,22,11);
        Check(Device.repairCount==3 && Device.Is(Device.DC,18,28),"delayed firmware PL1 reload on own DC table");
        Device.SetLimits(45,28);reset.Tick(dc,15,22,11);
        Check(!reset.Active && Device.repairCount==3,"do not compete with repeated writes");
        Battery(false);reset.Retry();Device.SetTable(Device.Other);Device.SetLimits(45,28);
        reset.Start(host);Check(!reset.Active && Device.Is(Device.Other,45,28),"foreign curve blocks recovery");
        Device.SetTable(Device.Factory);Device.SetLimits(45,21);reset.Retry();reset.Start(host);
        Check(!reset.Active && Device.Is(Device.Factory,45,21),"unknown split left untouched");
        Device.SetLimits(45,28);Device.matchingWords=false;reset.Retry();reset.Start(host);
        Check(!reset.Active && Device.Is(Device.Factory,45,28),"different timing bits block repair");
        Device.matchingWords=true;Device.force=true;reset.Retry();reset.Start(host);
        Check(!reset.Active && Device.Is(Device.Factory,45,28),"forced fan blocks recovery");
        Device.force=false;Device.locked=true;reset.Retry();reset.Start(host);
        Check(!reset.Active && Device.Is(Device.Factory,45,28),"locked limits block recovery");
        Device.locked=false;Device.SetLimits(45,60);reset.Retry();reset.Start(host);
        reset.Tick(host,20,12,3,false,true);
        Check(Device.Is(Device.Desk,40,42),"adapter shortfall reaches PL controller");
        reset.Stop();
        var doze=new Thermal();Battery(true);Device.SetLimits(45,28);
        doze.Start(dc);doze.Stop();Battery(false);doze.Start(host);
        Check(doze.Active && Device.Is(Device.Desk,70,80),"DC repair and another sleep before replug");
        doze.Stop();
        var sleep=new Thermal();
        sleep.Start(host);Battery(true);sleep.Start(dc);sleep.Stop();
        Check(Device.Is(Device.Factory,18,28),"sleep on DC never raises power");
        Battery(false);sleep.Start(host);
        Check(sleep.Active && Device.Is(Device.Desk,70,80),"replug while sleeping recovers only our own DC limits");
        Battery(true);sleep.Start(dc);sleep.Stop();sleep.Start(dc);sleep.Stop();Battery(false);
        sleep.Start(ac);Check(sleep.Active && Device.Is(Device.Day,33,46),"repeated battery sleep retains AC provenance");
        Battery(true);sleep.Start(dc);sleep.Stop();Device.SetLimits(17,25);Battery(false);
        sleep.Start(host);Check(!sleep.Active && Device.Is(Device.Factory,17,25),"changed sleep limits are not raised");
        Device.SetLimits(45,60);sleep.Retry();sleep.Start(host);Battery(true);sleep.Start(dc);sleep.Stop();
        Device.matchingWords=false;Battery(false);sleep.Start(host);
        Check(!sleep.Active && Device.Is(Device.Factory,18,28),"changed timing on wake prevents takeover");
        Device.matchingWords=true;sleep.Retry();sleep.Start(host);
        Check(!sleep.Active && Device.Is(Device.Factory,18,28),"no reuse of invalidated sleep marker");
        Device.SetLimits(45,60);sleep.Retry();sleep.Start(host);Battery(true);Device.SetLimits(18,28);
        sleep.Start(dc);Battery(false);sleep.Start(host);
        Check(!sleep.Active && Device.Is(Device.Factory,18,28),"third-party 18/28 is not proof of AC ownership");
        Device.SetLimits(45,60);
        var highest=new Thermal();
        highest.Start(host);
        int checkWrites=Device.tableWrites;
        Check(highest.CheckSelection() && Device.tableWrites==checkWrites,"matched manual re-selection is read only");
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);
        Check(!highest.CheckSelection() && !highest.Active && Device.Is(Device.Factory,45,60),"shortcut sees an early factory reset");
        highest.Retry();highest.Start(host);
        Check(highest.Active && Device.Is(Device.Desk,70,80),"manual re-selection can restore performance after a reset");
        Device.SetLimits(39,40);
        Check(!highest.CheckSelection() && Device.Is(Device.Factory,39,40),"shortcut respects another power owner");
        highest.Retry();highest.Start(host);
        Check(!highest.Active && Device.Is(Device.Factory,39,40),"normal startup cannot raise a foreign limit");
        Device.SetLimits(45,60);highest.Retry();highest.Start(host);checkWrites=Device.tableWrites;
        Device.simulateGlitch=true;highest.Tick(host,24,10,10);
        Check(highest.Active && !Device.simulateGlitch && Device.Is(Device.Desk,70,80) && checkWrites==Device.tableWrites,
            "a single spurious row mismatch triggers full readback without a write");
        Device.SetLimits(39,40);highest.Tick(host,24,10,10);
        Check(!highest.Active && Device.Is(Device.Factory,39,40),"never replace a persistent external power limit");
        Device.SetLimits(45,60);highest.Retry();
        Device.temp=98;Device.fan=4780;
        highest.Start(host);
        highest.Tick(host,63,99,1);
        Check(Device.Is(Device.DeskCompute,70,80),"98 C keeps parallel pre-cooling and both power windows");
        Device.temp=99;
        highest.Tick(host,64,99,1);
        Check(Device.Is(Device.DeskHot,70,80),"99 C requests highest row at every level");
        int written=Device.tableWrites;
        Device.fan=5310;
        for(int temp=100;temp<=101;temp++){
            Device.temp=temp;
            for(int i=0;i<12;i++)highest.Tick(host,65,100,1);
            Check(Device.Is(Device.DeskHot,70,80),"keep 70 W with high fans through "+temp);
        }
        highest.Tick(host,32,10,1);
        Check(Device.Is(Device.DeskHot,70,80),"no early single-thread cap on actual write path");
        Device.temp=102;highest.Tick(host,65,100,1);
        Check(Device.Is(Device.DeskHot,60,60),"102 C writes both power windows");
        Device.temp=101;highest.Tick(host,60,99,2);
        Check(Device.Is(Device.DeskHot,60,60),"101 C after contact holds without restart");
        Device.temp=96;highest.Tick(host,56,99,9);
        Check(Device.tableWrites==written,"stay on max curve during hysteresis without repeated writes");
        Device.temp=93;highest.Tick(host,54,96,1);
        Check(Device.Same(Device.ReadTable(),Device.DeskCompute),"leave maximum once safe but keep parallel lead");
        Device.temp=71;highest.Tick(host,18,12,15);
        Check(Device.Is(Device.Desk,70,80),"quiet after hot work");
        Device.temp=99;highest.Tick(host,26,9,1);
        Check(Device.Is(Device.DeskHot,70,80),"short hotspot also raises fans");
        Device.temp=73;highest.Tick(host,19,11,7);
        Check(Device.Same(Device.ReadTable(),Device.DeskHot),"eight seconds minimum fan hold");
        highest.Tick(host,19,11,1);
        Check(Device.Is(Device.Desk,70,80),"brief peak cannot latch fan high");
        Device.temp=102;highest.Start(host);
        Check(Device.Is(Device.DeskHot,60,60),"hot start applies both limits before first timer tick");
        Device.temp=105;highest.Tick(host,59,90,1);
        Check(Device.Is(Device.DeskHot,24,26),"stronger backoff at 105");
        Battery(true);Device.temp=64;highest.Start(dc);
        Check(Device.Is(Device.DC,18,28),"battery overrides highest curve");
        Battery(false);Device.temp=100;highest.Start(host);
        Check(Device.Is(Device.DeskHot,70,80),"hot replug uses highest curve");
        Device.temp=64;highest.Start(ac);
        Check(Device.Is(Device.Day,30,32),"daily profile replaces highest curve and respects its high fan limit");
        Device.temp=100;highest.Start(host);highest.Stop();
        Check(Device.Is(Device.Factory,45,60),"release from highest curve restores factory pair");
        Device.temp=64;Device.fan=2000;
        var game=new Policy(true,false,true);
        var play=new Thermal();
        play.Start(game);
        play.Tick(game,48,18,1);
        Check(Device.Is(Device.Desk,70,80),"single high-power frame does not change the curve");
        play.Tick(game,49,19,1);
        Check(Device.Is(Device.DeskLoad,70,80),"sustained game draw can start lead without 60 percent CPU load");
        play.Tick(game,40,63,1);
        Check(Device.Is(Device.DeskLoad,70,80),"game preserves lead");
        Device.temp=99;play.Tick(game,49,16,1);
        Check(Device.Is(Device.DeskHot,70,80),"game keeps the 99 C fan step");
        Device.temp=102;play.Tick(game,49,16,1);
        Check(Device.Is(Device.DeskHot,60,60),"game applies the same thermal trip");
        game.SwitchGame(false);Device.temp=101;play.Tick(game,51,88,1);
        Check(Device.Is(Device.DeskHot,60,60),"mode change does not erase thermal history");
        Device.temp=64;play.Stop();
        int normalFan=Device.fan;
        foreach(var profile in new[]{host,new Policy(true,false,true)}){
            string tag=profile.Game?" game":" compute";
            Device.fan=5233;Device.temp=101;Device.cpus=69;Device.body=49;Device.wifi=57;
            var board=new Thermal();board.Start(profile);
            Check(Device.Is(Device.DeskHot,70,80) && board.LimitNote=="" && board.Sensors.Contains("69") &&
                board.Sensors.Contains("49") && board.Sensors.Contains("57"),"warm start preserves sensor display and full limits"+tag);
            int writes=Device.tableWrites;
            for(int i=0;i<300;i++){
                Device.cpus=68+i%4;Device.body=47+i%3;
                board.Tick(profile,profile.Game?50:61,profile.Game?20:92,1);
            }
            Check(Device.Is(Device.DeskHot,70,80) && Device.tableWrites==writes && board.LimitNote=="",
                "no timer, power reduction or repeated table write during five minutes of simulated high demand"+tag);
            Device.temp=102;board.Tick(profile,58,91,1);
            Check(Device.Is(Device.DeskHot,60,60) && board.LimitNote.Contains("CPU 温度"),
                "only the CPU trip cuts the simulated package"+tag);
            Device.temp=101;Device.cpus=76;Device.body=58;Device.wifi=65;
            board.Tick(profile,58,91,1);
            Check(Device.Is(Device.DeskHot,60,60),"auxiliary readings cannot add a cut"+tag);
            Device.temp=93;board.Tick(profile,54,91,9);
            Check(Device.Is(profile.Game?Device.DeskLoad:Device.DeskCompute,62,67),
                "CPU hysteresis releases maximum fan table while other sensors remain warm"+tag);
            Device.temp=71;Device.cpus=61;Device.body=45;Device.wifi=38;
            for(int i=0;i<15;i++)board.Tick(profile,19,9,1);
            Check(Device.Is(Device.DeskWarm,70,80) && board.Sensors.Contains("余热") && board.LimitNote=="",
                "light work uses the cooling floor and restores the entire burst budget"+tag);
            writes=Device.tableWrites;
            for(int i=0;i<20;i++)board.Tick(profile,19,9,1);
            Check(Device.Is(Device.DeskWarm,70,80) && Device.tableWrites==writes,"stable cooling is read only"+tag);
            Device.temp=82;
            if(profile.Game){board.Tick(profile,49,19,1);board.Tick(profile,49,19,1);}
            else board.Tick(profile,57,89,1);
            Check(Device.Is(profile.Game?Device.DeskLoad:Device.DeskCompute,70,80),
                "renewed work preempts the cooling floor without a power delay"+tag);
            Device.temp=99;board.Tick(profile,49,21,1);
            Check(Device.Is(Device.DeskHot,70,80),"CPU fan override wins when returning to a burst"+tag);
            board.Stop();
            Check(Device.Is(Device.Factory,45,60),"restore factory pair after a burst"+tag);
        }
        Device.temp=72;Device.fan=3030;Device.body=45;Device.cpus=54;Device.wifi=37;
        var skin=new Thermal();skin.Start(host);
        skin.Tick(host,20,12,10);skin.Tick(host,20,12,1);
        Check(Device.Is(Device.Desk,70,80),"one delayed poll cannot imply three low-demand readings");
        skin.Tick(host,20,12,1);
        Check(Device.Is(Device.DeskWarm,70,80),"chassis alone can request low-load fan assistance");
        Device.body=43;Device.cpus=55;skin.Tick(host,20,12,19);
        Check(Device.Is(Device.DeskWarm,70,80),"small thermal variations do not chatter the fan curve");
        skin.Tick(host,20,12,1);
        Check(Device.Is(Device.Desk,70,80),"stale warmth expires after the fan-only hold");
        Device.body=42;Device.cpus=60;
        for(int i=0;i<3;i++)skin.Tick(host,21,12,1);
        Check(Device.Is(Device.DeskWarm,70,80),"CPU thermistor can assist while the case is moderately warm");
        Device.cpus=56;skin.Tick(host,18,10,1);
        Check(Device.Is(Device.Desk,70,80),"both readings cool release the floor promptly");
        Device.body=45;Device.cpus=64;
        for(int i=0;i<4;i++){skin.Tick(host,-1,12,1);skin.Tick(host,32,12,1);skin.Tick(host,22,45,1);}
        Check(Device.Is(Device.Desk,70,80),"missing power, high watts or high utilization cannot arm light cooling");
        for(int i=0;i<3;i++)skin.Tick(host,18,10,1);
        Check(Device.Is(Device.DeskWarm,70,80),"return to warm case curve");
        Device.SetLimits(54,54);Device.temp=102;skin.Tick(host,53,85,1);
        Check(!skin.Active && Device.Is(Device.Factory,54,54),"an independent power cut survives a simultaneous CPU trip");
        Device.SetLimits(45,60);Device.temp=73;skin.Retry();skin.Start(host);
        for(int i=0;i<3;i++)skin.Tick(host,18,10,1);
        Device.SetLimits(39,40);Device.SetTable(Device.Other);
        Device.temp=99;skin.Tick(host,52,85,1);
        Check(!skin.Active && Device.Is(Device.Other,39,40),"do not overwrite a foreign table or limit on fan boost");
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);
        Device.temp=65;skin.Retry();skin.Start(host);
        for(int i=0;i<3;i++)skin.Tick(host,20,8,1);
        Battery(true);skin.Start(dc);
        Check(Device.Is(Device.DC,18,21),"unplugging restores the battery curve and its 45 C chassis limit");
        Battery(false);Device.body=37;Device.cpus=37;Device.temp=64;Device.fan=normalFan;
        skin.Start(host);skin.Stop();
        Check(Device.Is(Device.Factory,45,60),"replug and stop after chassis cooling");

        var air=new Thermal();
        Check(!air.RequestAir(),"no airflow when controller is inactive");
        air.Start(ac);
        Check(!air.RequestAir() && Device.Is(Device.Day,33,46),"quiet mode denies manual airflow");
        air.Start(host);
        int countAir=Device.tableWrites;
        Check(air.RequestAir() && !air.RequestAir() && Device.tableWrites==countAir,
            "request only arms next sample and cannot be extended by repeated clicks");
        air.Tick(host,13,4,1);
        Check(Device.Is(Device.DeskCompute,70,80),"airflow while idle keeps both limits");
        air.Tick(host,13,4,1);
        Check(Device.tableWrites==countAir+1,"no repeated airflow writes");
        Device.temp=102;air.Tick(host,65,90,1);
        Check(Device.Is(Device.DeskHot,60,60),"CPU protection wins over manual airflow");
        Device.temp=64;Battery(true);air.Start(dc);
        Check(!air.RequestAir() && Device.Is(Device.DC,18,28),"no manual airflow on battery");
        Battery(false);air.Start(host);air.Tick(host,18,8,1);
        Check(Device.Is(Device.Desk,70,80),"power changes cancel the one-shot request");
        air.CheckAfterTransition();
        Check(!air.RequestAir(),"no airflow during a supply transition");
        air.Stop();
        var airOwner=new Thermal();airOwner.Start(host);
        Check(airOwner.RequestAir(),"fresh request on active host");
        Device.SetLimits(39,40);airOwner.Tick(host,18,8,1);
        Check(!airOwner.Active && Device.Is(Device.Factory,39,40),"never pre-cool over a foreign power limit");
        Device.SetLimits(45,60);
        var t=new Thermal();
        t.Start(host);Check(Device.Is(Device.Desk,70,80),"cold host");
        t.Tick(host,50,82,1);
        Check(Device.Same(Device.ReadTable(),Device.DeskCompute),"parallel load targets 4700 and 4800 before temperature rises");
        t.Tick(host,22,12,12);
        Check(Device.Same(Device.ReadTable(),Device.DeskLoad),"fan lead does not chatter");
        t.Tick(host,22,12,3);
        Check(Device.Same(Device.ReadTable(),Device.Desk),"lead releases on a quiet sensor");
        t.Tick(host,51,90,1);
        Check(Device.Same(Device.ReadTable(),Device.DeskCompute),"parallel lead can rearm");
        Battery(true);t.Start(new Policy(true,true));
        Check(Device.Is(Device.DC,18,28),"battery overrides the host choice");
        Battery(false);t.Start(host);
        Check(Device.Is(Device.Desk,70,80),"replug resumes the host choice");
        t.Start(ac);
        Battery(true);t.Start(new Policy(false,true));
        Check(Device.Is(Device.DC,18,28),"battery overrides the daily choice");
        Battery(false);t.Start(ac);
        Check(Device.Is(Device.Day,33,46),"replug resumes the daily choice");
        t.Start(host);
        Battery(true);t.Start(dc);t.CheckAfterTransition();
        Check(Device.Is(Device.DC,18,28),"unplug before OEM reload");
        t.Tick(dc,19,68,5);dc.UpdateLive(true,64,19,68,5);
        Check(dc.Wide && Device.Is(Device.DC,18,24),"battery wide cap in same sample");
        t.Tick(dc,10,12,5);dc.UpdateLive(true,64,10,12,5);
        Check(!dc.Wide && Device.Is(Device.DC,18,28),"battery burst restored on serial work");
        Device.mode=3;Device.SetTable(Device.Quiet);Device.SetLimits(20,45);
        Thread.Sleep(3300);t.Tick(dc,14,20,4);
        Check(t.Active && Device.Is(Device.DC,18,28),"delayed quiet curve");
        t.Stop();Check(Device.Is(Device.Quiet,20,45),"restore OEM quiet on sleep");
        t.Start(dc);Check(Device.Is(Device.DC,18,28),"resume on battery");
        Battery(false);t.Retry();t.Start(ac);t.CheckAfterTransition();
        Device.mode=0;Device.SetTable(Device.Factory);Device.SetLimits(45,60);
        Thread.Sleep(3300);t.Tick(ac,23,20,4);
        Check(t.Active && Device.Is(Device.Day,33,46),"replug before balance arrives");
        t.Stop();Check(Device.Is(Device.Factory,45,60),"original AC power and fan");
        t.Start(ac);t.Tick(ac,35,24,2,false);t.Tick(ac,32,24,2,true);
        Check(t.Active && Device.Is(Device.Day,36,48),"responsive budget reaches hardware adapter");
        t.Tick(ac,34,75,1,true);
        Check(t.Active && Device.Is(Device.Day,33,35),"parallel load releases temporary interactive budget");
        t.Stop();Check(Device.Is(Device.Factory,45,60),"restore after dynamic interactive budget");
        t.Start(ac);Device.SetTable(Device.Other);Device.SetLimits(29,42);t.Tick(ac,33,30,11);
        Check(!t.Active && Device.Is(Device.Other,29,42),"external tool wins");
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);t.Retry();t.Start(ac);
        Device.force=true;t.Tick(ac,33,10,1);
        Check(!t.Active && Device.Is(Device.Factory,45,60),"OEM max fan priority");
        Device.force=false;t.Retry();t.Start(host);Device.locked=true;t.Stop();Device.locked=false;
        Check(!t.Active && Device.Same(Device.ReadTable(),Device.Factory),"fan restored even if PL locked");
        Device.SetLimits(45,60);t.Retry();t.Start(ac);Battery(true);Device.SetLimits(16,19);t.Start(dc);
        Check(t.Active && Device.Is(Device.DC,16,19),"retain tighter battery limits");
        t.Tick(dc,17,70,5);dc.UpdateLive(true,64,17,70,5);
        Check(t.Active && Device.Is(Device.DC,16,19),"lower OEM limit wins in parallel work");
        t.Stop();Check(Device.Is(Device.Factory,16,19),"restore tighter battery limits");
        Device.SetLimits(13,17);t.Start(dc);
        Check(!t.Active && Device.Is(Device.Factory,13,17),"very low factory power is untouched");
        Battery(false);Device.SetLimits(45,60);t.Retry();t.Start(ac);
        Device.offline=true;t.Tick(ac,16,8,2);
        Check(!t.Active && Device.Is(Device.Day,33,46),"missing driver suspends control without changing limits");
        t.Tick(ac,16,8,15);t.Tick(ac,16,8,15);
        int probes=Device.probes;
        for(int j=0;j<29;j++)t.Tick(ac,16,8,2);
        Check(Device.probes==probes,"offline driver is checked at low rate");
        Device.offline=false;t.Tick(ac,16,8,2);
        Check(t.Active && Device.Is(Device.Day,33,46),"resume owned daily values after driver comes back");
        t.Stop();Check(Device.Is(Device.Factory,45,60),"driver recovery preserves factory restore");
        Device.offline=true;t.Start(ac);
        Device.offline=false;t.Tick(ac,16,8,15);
        Check(t.Active && Device.Is(Device.Day,33,46),"driver arriving after application startup");
        Device.offline=true;t.Tick(ac,16,8,2);
        Device.offline=false;Device.SetLimits(31,35);
        t.Tick(ac,16,8,15);t.Tick(ac,16,8,75);
        Check(!t.Active && Device.Is(Device.Day,31,35),"intervening external limits win after driver outage");
    }
}
