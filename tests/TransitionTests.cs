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
    public static byte[] Factory=Table(20),Day=Table(21),Desk=Table(22),DeskLoad=Table(26),DeskHot=Table(27),DC=Table(23),Quiet=Table(24),Other=Table(25);
    public static bool HostTable(byte[] b){return Same(b,Desk)||Same(b,DeskLoad)||Same(b,DeskHot);}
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
    public static int temp=64,fan=2000,body=37,tableWrites; public static int Temp(int i){return i==0?temp:i==3?body:37;}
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
    public static bool CheckRow(byte[] t,int i){return Same(t,current);}
    public static bool Is(byte[] t,int a,int b){return Same(t,current)&&limits[0]==32768+a*8&&limits[1]==32768+b*8;}
}
class TransitionTests {
    static void Check(bool yes,string title){
        if(!yes)throw new Exception("FAILED "+title);
        Console.WriteLine("PASS "+title);
    }
    static void Battery(bool on){
        System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus=on?
          System.Windows.Forms.PowerLineStatus.Offline:System.Windows.Forms.PowerLineStatus.Online;
    }
    static void Main(){
        var ac=new Policy(false,false);var dc=new Policy(true,true);var host=new Policy(true,false);
        var reset=new Thermal();
        Device.SetLimits(45,28);
        reset.Start(host);
        Check(reset.Active && Device.repairCount==1 && Device.Is(Device.Desk,65,70),"AC recovery of confirmed 45/28 split");
        reset.Stop();Check(Device.Is(Device.Factory,45,60),"AC recovery stores correct baseline");
        Battery(true);Device.SetLimits(45,28);reset.Retry();reset.Start(dc);
        Check(reset.Active && Device.repairCount==2 && Device.Is(Device.DC,18,28),"DC recovery only lowers PL1");
        Battery(false);reset.Retry();reset.Start(host);
        Check(reset.Active && Device.Is(Device.Desk,65,70),"host resumes after DC repair");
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
        Check(doze.Active && Device.Is(Device.Desk,65,70),"DC repair and another sleep before replug");
        doze.Stop();
        var sleep=new Thermal();
        sleep.Start(host);Battery(true);sleep.Start(dc);sleep.Stop();
        Check(Device.Is(Device.Factory,18,28),"sleep on DC never raises power");
        Battery(false);sleep.Start(host);
        Check(sleep.Active && Device.Is(Device.Desk,65,70),"replug while sleeping recovers only our own DC limits");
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
        Device.temp=98;Device.fan=4780;
        highest.Start(host);
        highest.Tick(host,63,99,1);
        Check(Device.Is(Device.DeskLoad,65,70),"98 C keeps lead curve and both power windows");
        Device.temp=99;
        highest.Tick(host,64,99,1);
        Check(Device.Is(Device.DeskHot,65,70),"99 C requests highest row at every level");
        int written=Device.tableWrites;
        Device.fan=5310;
        for(int temp=100;temp<=101;temp++){
            Device.temp=temp;
            for(int i=0;i<12;i++)highest.Tick(host,65,100,1);
            Check(Device.Is(Device.DeskHot,65,70),"keep 65 W with high fans through "+temp);
        }
        highest.Tick(host,32,10,1);
        Check(Device.Is(Device.DeskHot,65,70),"no early single-thread cap on actual write path");
        Device.temp=102;highest.Tick(host,65,100,1);
        Check(Device.Is(Device.DeskHot,60,60),"102 C writes both power windows");
        Device.temp=101;highest.Tick(host,60,99,2);
        Check(Device.Is(Device.DeskHot,60,60),"101 C after contact holds without restart");
        Device.temp=96;highest.Tick(host,56,99,9);
        Check(Device.tableWrites==written,"stay on max curve during hysteresis without repeated writes");
        Device.temp=93;highest.Tick(host,54,96,1);
        Check(Device.Same(Device.ReadTable(),Device.DeskLoad),"leave maximum once safe but keep parallel lead");
        Device.temp=71;highest.Tick(host,18,12,15);
        Check(Device.Is(Device.Desk,65,70),"quiet after hot work");
        Device.temp=99;highest.Tick(host,26,9,1);
        Check(Device.Is(Device.DeskHot,65,70),"short hotspot also raises fans");
        Device.temp=73;highest.Tick(host,19,11,7);
        Check(Device.Same(Device.ReadTable(),Device.DeskHot),"eight seconds minimum fan hold");
        highest.Tick(host,19,11,1);
        Check(Device.Is(Device.Desk,65,70),"brief peak cannot latch fan high");
        Device.temp=102;highest.Start(host);
        Check(Device.Is(Device.DeskHot,60,60),"hot start applies both limits before first timer tick");
        Device.temp=105;highest.Tick(host,59,90,1);
        Check(Device.Is(Device.DeskHot,24,26),"stronger backoff at 105");
        Battery(true);Device.temp=64;highest.Start(dc);
        Check(Device.Is(Device.DC,18,28),"battery overrides highest curve");
        Battery(false);Device.temp=100;highest.Start(host);
        Check(Device.Is(Device.DeskHot,65,70),"hot replug uses highest curve");
        Device.temp=64;highest.Start(ac);
        Check(Device.Is(Device.Day,30,32),"daily profile replaces highest curve and respects its high fan limit");
        Device.temp=100;highest.Start(host);highest.Stop();
        Check(Device.Is(Device.Factory,45,60),"release from highest curve restores factory pair");
        Device.temp=64;Device.fan=2000;
        var t=new Thermal();
        t.Start(host);Check(Device.Is(Device.Desk,65,70),"cold host");
        t.Tick(host,50,82,1);
        Check(Device.Same(Device.ReadTable(),Device.DeskLoad),"parallel load triggers lead fan curve before temperature rises");
        t.Tick(host,22,12,12);
        Check(Device.Same(Device.ReadTable(),Device.DeskLoad),"fan lead does not chatter");
        t.Tick(host,22,12,3);
        Check(Device.Same(Device.ReadTable(),Device.Desk),"lead releases on a quiet sensor");
        t.Tick(host,51,90,1);
        Check(Device.Same(Device.ReadTable(),Device.DeskLoad),"fan lead can rearm");
        Battery(true);t.Start(new Policy(true,true));
        Check(Device.Is(Device.DC,18,28),"battery overrides the host choice");
        Battery(false);t.Start(host);
        Check(Device.Is(Device.Desk,65,70),"replug resumes the host choice");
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
